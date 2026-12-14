"""Fixed city measurement targets and low-volume ICMP/TCP measurements."""
import copy
import gzip
import io
import ipaddress
import json
import locale
import math
import os
import re
import shutil
import socket
import ssl
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request

import probes as p


CITIES = {
    "shanghai": dict(name="上海", city="Shanghai", country="CN", site="阿里云上海地域",
                     host="cn-shanghai.oss.aliyuncs.com", source="https://www.alibabacloud.com/help/zh/oss/user-guide/regions-and-endpoints"),
    "tokyo": dict(name="东京", city="Tokyo", country="JP", site="阿里云东京地域",
                  host="oss-ap-northeast-1.aliyuncs.com", source="https://www.alibabacloud.com/help/zh/oss/user-guide/regions-and-endpoints"),
    "washington": dict(name="华盛顿特区", city="Washington", state="DC", country="US", site="MetTel 华盛顿特区测速站",
                       host="dc-speedtest.metconnect.net", source="https://dc-speedtest.metconnect.net/speedtest/index"),
    "san-francisco": dict(name="旧金山", city="San Francisco", state="CA", country="US", site="Wikimedia 旧金山机房",
                          host="text-lb.ulsfo.wikimedia.org", tls_name="www.wikipedia.org", ipv4="198.35.26.96",
                          source="https://wikitech.wikimedia.org/wiki/Ulsfo_data_center"),
    "london": dict(name="伦敦", city="London", country="GB", site="HostUS 伦敦 Docklands",
                   host="lon-lg.hostus.us", ipv4="83.143.116.6", ipv6="2a0b:7080:20::1:749f",
                   source="https://hostus.us/london-united-kingdom-datacenter.php"),
}
COUNT = 3
PORT = 443
API = "https://api.globalping.io/v1/measurements"
REMOTE_HTTP_LIMIT = threading.BoundedSemaphore(3)


def city_address(city, version):
    """Pin both local protocols to the same public address for the whole run."""
    family = socket.AF_INET if version == 4 else socket.AF_INET6
    host = city["host"]
    try:
        for _, _, _, peer in p.resolve(host, PORT, socket.SOCK_STREAM, family, timeout=3):
            addr = p.public_ip(peer[0])
            if addr and ipaddress.ip_address(addr).version == version:
                return addr, "系统 DNS"
    except OSError:
        pass
    published = city.get("ipv%d" % version)
    if published:
        return published, "测点公开地址"
    # Fake-IP DNS answers (e.g. 198.18.0.0/15) must never be ping targets.
    query = urllib.parse.urlencode({"name": host, "type": "A" if version == 4 else "AAAA"})
    try:
        dns = json.loads(p.https_text("https://dns.google/resolve?" + query, 3))
        if isinstance(dns, dict) and dns.get("Status") == 0:
            for record in dns.get("Answer") or []:
                if isinstance(record, dict) and record.get("type") == (1 if version == 4 else 28):
                    addr = p.public_ip(record.get("data"))
                    if addr and ipaddress.ip_address(addr).version == version:
                        return addr, "Google 公共 DNS（DoH）"
    except (ValueError, OSError):
        pass
    raise ValueError("未取得此测点的公网 IPv%d 地址" % version)


def format_ms(value):
    """Readable milliseconds for terminal output: 0.42, 4.2, 42.1, 1234."""
    if value < 1:
        return "%.3f" % value
    if value < 1000:
        return ("%.1f" % value).rstrip("0").rstrip(".")
    return "%d" % round(value)


def unavailable(note):
    return {"status": "unavailable", "note": note}


def sample_summary(samples, attempts, note=""):
    """A censored observation, e.g. Windows '<1 ms', remains an upper bound."""
    ordered = sorted(samples, key=lambda s: (s["ms"], not s.get("lt")))
    out = {"status": "done", "attempts": attempts, "received": len(samples),
           "samples": samples, "median_ms": None, "upper_bound": False, "note": note}
    if ordered:
        left, right = ordered[(len(ordered) - 1) // 2], ordered[len(ordered) // 2]
        out["median_ms"] = (left["ms"] + right["ms"]) / 2
        out["upper_bound"] = bool(left.get("lt") or right.get("lt"))
    return out


def ping_command(address):
    version = ipaddress.ip_address(address).version
    if sys.platform == "win32":
        exe = os.path.join(os.environ.get("SystemRoot", r"C:\Windows"), "System32", "PING.EXE")
        return [exe, "-%d" % version, "-n", "1", "-w", "2000", address]
    if sys.platform == "darwin":
        exe = "/sbin/ping6" if version == 6 else "/sbin/ping"
        return [exe, "-n", "-c", "1"] + (["-W", "2000"] if version == 4 else []) + [address]
    exe = shutil.which("ping")
    if version == 6 and not exe:
        return [shutil.which("ping6") or "ping6", "-n", "-c", "1", address]
    return [exe or "ping"] + (["-6"] if version == 6 else []) + ["-n", "-c", "1", address]


def decode_ping(data):
    if not data:
        return ""
    if isinstance(data, str):
        return data
    encoding = "oem" if os.name == "nt" else locale.getpreferredencoding(False)
    return data.decode(encoding, errors="replace")


def ping_reply(output, address):
    target = ipaddress.ip_address(address)
    for line in output.splitlines():
        # Replies on Windows include the responder and timing on the same line.
        # POSIX error packets can quote a router or the original IP header.
        if "icmp_seq" in line and "bytes from" not in line.lower():
            continue
        if any(token in line.lower() for token in ("unreachable", "time to live exceeded", "超时", "无法访问")):
            continue
        responder = False
        for token in re.findall(r"[0-9A-Fa-f:.]+", line):
            for candidate in (token, token[:-1] if token.endswith(":") else ""):
                try:
                    responder = ipaddress.ip_address(candidate) == target
                except ValueError:
                    continue
                if responder:
                    break
            if responder:
                break
        if not responder:
            continue
        timing = re.search(r"([=<])\s*(\d+(?:[.,]\d+)?)\s*(?:ms\b|毫秒|ミリ秒|мс)", line, re.I)
        if timing:
            return {"ms": float(timing[2].replace(",", ".")), "lt": timing[1] == "<"}
    return None


def local_ping(address, stop):
    args = ping_command(address)
    env = dict(os.environ, LC_ALL="C", LANG="C")
    samples = []
    note = ""
    attempts = 0
    for _ in range(COUNT):
        if stop.is_set():
            break
        try:
            run = subprocess.run(args, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=2.8,
                                 env=env, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
            output = decode_ping(run.stdout)
            code = run.returncode
        except subprocess.TimeoutExpired as exc:
            output, code = decode_ping(exc.output), None
        except FileNotFoundError:
            return unavailable("系统未安装 ping")
        except OSError as exc:
            return unavailable(p.reason(exc))
        lower = output.lower()
        if any(s in lower for s in ("permission denied", "operation not permitted", "access is denied", "权限不足")):
            note = "系统没有授予 ICMP 权限"
        elif any(s in lower for s in ("network is unreachable", "no route to host", "cannot assign requested address",
                                      "general failure", "常规故障")):
            note = "系统无法通过此路由发包"
        if note:
            if not attempts:
                return unavailable(note)
            break
        reply = ping_reply(output, address)
        if reply:
            samples.append(reply)
        elif code == 0 and not any(s in lower for s in ("unreachable", "expired", "无法访问", "超时")):
            note = "系统 Ping 输出中没有可核验的目标回包"
            if not attempts:
                return unavailable(note)
            break
        attempts += 1
        if attempts < COUNT and stop.wait(0.3):
            break
    if not samples and not note:
        note = "目标未返回可核验的 Echo Reply，可能存在 ICMP 过滤"
    return sample_summary(samples, attempts, note)


def local_tcp(address, stop, hostname):
    samples, attempts, note = [], 0, ""
    tls_samples, tls_attempts, tls_note = [], 0, ""
    family = socket.AF_INET6 if ":" in address else socket.AF_INET
    context = ssl.create_default_context()
    for _ in range(COUNT):
        if stop.is_set():
            break
        try:
            with socket.socket(family, socket.SOCK_STREAM) as sock:
                sock.settimeout(2.5)
                start = time.perf_counter()
                sock.connect((address, PORT))
                elapsed = (time.perf_counter() - start) * 1000
                samples.append({"ms": elapsed})
                if not stop.is_set():
                    tls_attempts += 1
                    try:
                        with context.wrap_socket(sock, server_hostname=hostname, do_handshake_on_connect=False) as tls:
                            begin_tls = time.perf_counter()
                            tls.do_handshake()
                            tls_samples.append({"ms": (time.perf_counter() - begin_tls) * 1000})
                    except OSError as exc:
                        tls_note = p.reason(exc)
        except PermissionError as exc:
            if not attempts:
                return unavailable(p.reason(exc))
            note = p.reason(exc)
            break
        except OSError as exc:
            note = p.reason(exc)
        attempts += 1
        if attempts < COUNT and stop.wait(0.3):
            break
    out = sample_summary(samples, attempts, note)
    if tls_attempts:
        out["tls"] = sample_summary(tls_samples, tls_attempts, tls_note)
    return out


def api_json(measurement_id="", payload=None, etag=None):
    """One bounded request to the public API. POST is never retried."""
    url = API + ("/" + measurement_id if measurement_id else "")
    headers = {"Accept": "application/json", "User-Agent": p.USER_AGENT, "Accept-Encoding": "gzip"}
    if etag:
        headers["If-None-Match"] = etag
    body = None
    if payload is not None:
        headers["Content-Type"] = "application/json"
        body = json.dumps(payload).encode()

    def fetch():
        req = urllib.request.Request(url, data=body, headers=headers)
        try:
            with urllib.request.build_opener(p.NoRedirect()).open(req, timeout=5) as response:
                limit = 131072
                raw = response.read(limit + 1)
                if len(raw) > limit:
                    raise ValueError("oversized result")
                if response.headers.get("Content-Encoding", "").lower() == "gzip":
                    raw = gzip.GzipFile(fileobj=io.BytesIO(raw)).read(limit + 1)
                if len(raw) > limit:
                    raise ValueError("oversized result")
                data = json.loads(raw)
                if not isinstance(data, dict):
                    raise ValueError("invalid result")
                return data, response.headers.get("ETag")
        except urllib.error.HTTPError as exc:
            if exc.code == 304:
                return None, etag
            raise
    return p.timed(fetch, 5.3, REMOTE_HTTP_LIMIT)


def matching_city(probe):
    name = re.sub("[^a-z]", "", str(probe.get("city", "")).lower())
    for key, city in CITIES.items():
        if probe.get("country") != city["country"]:
            continue
        names = ("washington", "washingtondc") if key == "washington" else (city["city"].lower().replace(" ", ""),)
        if name not in names:
            continue
        if city.get("state") and probe.get("state") != city["state"]:
            continue
        return key
    return None


def remote_sample(result, target):
    if result.get("status") not in ("finished", "failed"):
        return unavailable("探针未完成测量")
    resolved = result.get("resolvedAddress")
    if resolved and p.public_ip(resolved) != target:
        return unavailable("探针回报的目标与所选 IP 不一致")
    stats = result.get("stats") or {}
    if not isinstance(stats, dict):
        return unavailable("探针回包统计无法核验")
    sent, received = stats.get("total"), stats.get("rcv")
    if type(sent) is not int or type(received) is not int or not 0 <= received <= sent <= COUNT or not sent:
        return unavailable("探针未返回有效的发包与回包计数")
    samples = []
    for item in result.get("timings") or []:
        rtt = item.get("rtt") if isinstance(item, dict) else None
        if type(rtt) in (int, float) and math.isfinite(rtt) and rtt >= 0:
            samples.append({"ms": rtt})
    if len(samples) != received:
        return unavailable("探针的计数与逐包时延不一致")
    return sample_summary(samples, sent, "" if received else "出口没有回应本次 ICMP 探测")


def remote_measure(target, stop, update):
    # The caller must also restrict target to exits observed in the current scan.
    if not target or p.public_ip(target) != target:
        raise ValueError("目标必须为本轮出口的公网 IP")
    locations = [{k: city[k] for k in ("city", "country", "state") if k in city} | {"limit": 1}
                 for city in CITIES.values()]
    payload = {"type": "ping", "target": target, "locations": locations,
               "measurementOptions": {"packets": COUNT, "ipVersion": ipaddress.ip_address(target).version}}
    if stop.is_set():
        return
    created, _ = api_json(payload=payload)
    mid = created.get("id")
    if not isinstance(mid, str) or not re.fullmatch("[a-zA-Z0-9_-]{1,80}", mid):
        raise ValueError("无效的测量编号")
    deadline = time.monotonic() + 36
    recorded, etag = set(), None
    while time.monotonic() < deadline and not stop.wait(1):
        try:
            data, etag = api_json(mid, etag=etag)
        except urllib.error.HTTPError as exc:
            if exc.code not in (500, 502, 503, 504):
                raise
            continue
        except OSError:
            continue
        if data is None:
            continue
        if data.get("id") != mid or data.get("type") != "ping" or p.public_ip(data.get("target")) != target:
            raise ValueError("测量目标不一致")
        for entry in data.get("results", []):
            probe, result = entry.get("probe", {}), entry.get("result", {})
            key = matching_city(probe)
            if not key or key in recorded or result.get("status") == "in-progress":
                continue
            point = " · ".join(str(value) for value in (probe.get("city"), probe.get("state"), probe.get("country"),
                               ("AS%d" % probe["asn"]) if type(probe.get("asn")) is int else "", p.clean(probe.get("network"), 80)) if value)
            update(key, {"probe": point, "measurement_id": mid, "icmp": remote_sample(result, target)})
            recorded.add(key)
        if data.get("status") == "finished":
            for key in CITIES.keys() - recorded:
                update(key, {"icmp": unavailable("本轮未分配到该城市的匹配探针")})
            return
    if not stop.is_set():
        raise TimeoutError()


def remote_error(exc):
    if isinstance(exc, urllib.error.HTTPError):
        if exc.code == 429:
            return "Globalping 已限流，请稍后重测"
        if exc.code == 422:
            return "Globalping 未接受本次测量，可能没有匹配探针或目标不受支持"
    return "Globalping · " + p.reason(exc)


class Measurements:
    """Local runs are independent of IP discovery. Remote runs belong to one scan."""
    def __init__(self):
        self.lock = threading.RLock()
        self.version = 0
        self.scan_id = None
        self.jobs = {"local": {}, "remote": {}}
        self.active = {}

    def snapshot(self):
        with self.lock:
            return dict(version=self.version, scan_id=self.scan_id, **copy.deepcopy(self.jobs))

    def stop(self, mode):
        with self.lock:
            active = self.active.pop(mode, None)
            if active is None:
                return
            job, cancel = active
            cancel.set()
            job.update(status="stopped", ended=time.time())
            for row in job["rows"].values():
                for proto in ("icmp", "tcp"):
                    if row.get(proto, {}).get("status") == "working":
                        row[proto] = {"status": "stopped", "note": "已停止等待"}
            self.version += 1

    def new_scan(self, scan_id):
        with self.lock:
            if self.scan_id is not None:
                self.stop("local")
                self.jobs["local"].clear()
            self.stop("remote")
            self.jobs["remote"].clear()
            self.scan_id = scan_id
            self.version += 1

    def start(self, mode, value):
        if mode == "local":
            if type(value) is not int or value not in (4, 6):
                raise ValueError("请选择 IPv4 或 IPv6")
        elif mode != "remote" or not isinstance(value, str) or p.public_ip(value) != value:
            raise ValueError("城市探针的目标无效")
        with self.lock:
            if mode in self.active:
                if self.active[mode][0]["target"] == value:
                    return
                raise ValueError("该方向已有测量，请等待完成或先停止")
            rows = {}
            for key in CITIES:
                rows[key] = {"icmp": {"status": "working"}}
                if mode == "local":
                    rows[key]["tcp"] = {"status": "working"}
            job = {"target": value, "started": time.time(), "ended": None, "status": "working", "rows": rows}
            self.jobs[mode][str(value)] = job
            cancel = threading.Event()
            self.active[mode] = (job, cancel)
            self.version += 1

        def update(key, fields):
            with self.lock:
                if cancel.is_set() or job["status"] != "working":
                    return
                rows[key].update(fields)
                if all(result.get("status") != "working" for row in rows.values()
                       for result in (row.get("icmp", {}), row.get("tcp", {}))):
                    job.update(status="done", ended=time.time())
                    self.active.pop(mode, None)
                self.version += 1

        if mode == "remote":
            def run_remote():
                try:
                    remote_measure(value, cancel, update)
                except Exception as exc:
                    error = unavailable(remote_error(exc))
                    for key in CITIES:
                        with self.lock:
                            if rows[key]["icmp"]["status"] == "working":
                                update(key, {"icmp": error})
            threading.Thread(target=run_remote, daemon=True).start()
        else:
            for key, city in CITIES.items():
                threading.Thread(target=self.local_city, args=(key, city, value, cancel, update), daemon=True).start()

    @staticmethod
    def local_city(key, city, version, stop, update):
        try:
            address, resolver = city_address(city, version)
        except Exception as exc:
            note = str(exc) if isinstance(exc, ValueError) else p.reason(exc)
            update(key, {"icmp": unavailable(note), "tcp": unavailable(note)})
            return
        if stop.is_set():
            return
        update(key, {"address": address, "resolver": resolver})

        def measure(proto, function, *extra):
            try:
                result = function(address, stop, *extra)
            except Exception as exc:
                result = unavailable(p.reason(exc))
            update(key, {proto: result})

        threading.Thread(target=measure, args=("tcp", local_tcp, city.get("tls_name", city["host"])), daemon=True).start()
        measure("icmp", local_ping)
