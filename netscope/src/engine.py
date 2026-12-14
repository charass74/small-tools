"""Shared scan and latency state for the native and browser clients."""
import json
import re
import secrets
import socket
import threading
import time

import ipintel
import latency
import probes as p

SOURCES = {item[0]: item for item in p.SITES}
STATES = {"cors": "浏览器未能读取响应，可能与网络、跨域策略或扩展有关。", "timeout": "等待该站响应超时。",
          "format": "检查站响应中没有可验证的公网 IP。", "http": "检查站没有返回成功状态。"}


def background(fn, *args):
    thread = threading.Thread(target=fn, args=args, daemon=True)
    thread.start()
    return thread


class Tickets:
    def __init__(self):
        self.lock = threading.Lock()
        self.used = {}

    def issue(self, stop):
        for attempt in range(3):
            if stop.is_set():
                raise InterruptedError()
            ticket = p.https_text("https://bash.ws/id", 4).strip()
            if not re.fullmatch(r"[a-zA-Z0-9-]{1,59}", ticket) or ticket.startswith("-") or ticket.endswith("-"):
                raise ValueError("invalid DNS test id")
            now = time.monotonic()
            with self.lock:
                self.used = {k: ts for k, ts in self.used.items() if ts > now - 1800}
                if ticket not in self.used:
                    self.used[ticket] = now
                    return ticket
            stop.wait(1.1)
        raise ValueError("duplicate DNS test id")


class Scan:
    handles_client_sites = False

    def __init__(self, ranges, tickets, client="", browser="浏览器"):
        self.id = secrets.token_hex(12)
        self.lock = threading.RLock()
        self.stop = threading.Event()
        self.browser_fired = threading.Event()
        self.browser_ticket = None
        self.tickets = tickets
        self.client = client
        self.browser = browser
        self.ranges = ranges
        self.version = 0
        self.rows = {key: p.result("working", "检测中") for key in SOURCES}
        self.started = time.time()
        self.ended = None
        self.cancelled = False
        self.ip_round = 0
        self.profiles = {}
        self.profile_queue = []
        self.profile_generation = 0
        self.profile_idle = threading.Event()
        self.profile_idle.set()
        self.superseded = False

    def start(self, terminal=False):
        background(self.watchdog,self.stop,self.ip_round,40)
        for key in SOURCES:
            browser_key = key in p.BROWSER_KEYS or key in p.BROWSER_PLATFORMS
            if terminal and (browser_key or key == "dns-browser"):
                self.put(key, p.result("skipped", "终端模式未采样", "浏览器样本需要从面板发起。"))
                continue
            if not browser_key or self.handles_client_sites:
                background(self.worker,key,self.ip_round,self.stop)

    def watchdog(self, stop, epoch, seconds):
        if not stop.wait(seconds):
            with self.lock:
                if epoch == self.ip_round:
                    self.finish_pending("本项在本轮时间内未取得结果。")

    def retry_ips(self, client):
        with self.lock:
            if client != self.client:
                raise ValueError("请在发起检测的标签页重试 IP。")
            if self.ended is None or self.cancelled or self.superseded:
                raise ValueError("请在本轮检测结束后重试 IP。")
            keys = [key for key,row in self.rows.items() if SOURCES[key][1]=="ip" and row["status"] in ("fail","unknown")]
            if not keys:
                return
            self.ip_round += 1
            self.ended = None
            self.stop = threading.Event()
            for key in keys:
                self.rows[key] = p.result("working","正在重试")
            self.version += 1
            background(self.watchdog,self.stop,self.ip_round,30)
            for key in keys:
                if key in p.APP_IP_URLS or self.handles_client_sites:
                    background(self.worker,key,self.ip_round,self.stop)

    def finish_pending(self, note, cancel=False):
        with self.lock:
            if cancel:
                self.cancelled = True
                self.profile_generation += 1
                self.profile_queue.clear()
                for ip, data in self.profiles.items():
                    if data["status"] == "working":
                        self.profiles[ip] = {"ip":ip,"status":"stopped","error":"已停止评分，可重新分析此地址。"}
                self.version += 1
            if self.ended is not None:
                return
            self.cancelled = cancel
            for key, row in self.rows.items():
                if row["status"] == "working":
                    self.rows[key] = p.result("skipped" if cancel else "unknown", "已停止" if cancel else "未取得结果", note)
            self.complete()

    def put(self, key, row, epoch=None):
        with self.lock:
            if (epoch is not None and epoch != self.ip_round) or self.ended is not None or self.rows[key]["status"] != "working":
                return
            self.rows[key] = row
            self.version += 1
            if all(r["status"] != "working" for r in self.rows.values()):
                self.complete()
            elif SOURCES[key][1] in ("ip","udp"):
                self.score_preferred_exit()

    def exits(self):
        seen = {}
        for key, row in self.rows.items():
            if SOURCES[key][1] not in ("ip","udp"):
                continue
            for addr in row["addresses"]:
                if addr and p.public_ip(addr) == addr:
                    seen.setdefault(addr,[]).append(key)
        def order(item):
            addr, keys = item
            web = sum(k in p.BROWSER_KEYS for k in keys)
            native = sum(k in p.APP_IP_URLS for k in keys)
            path = 0 if web else 1 if native else 2
            return (path, ":" in addr, -(web or native or len(keys)))
        return [{"ip":addr,"keys":keys} for addr,keys in sorted(seen.items(),key=order)]

    def score_preferred_exit(self):
        if self.cancelled or self.superseded or any(self.rows[k]["status"]=="working" for k in p.BROWSER_KEYS):
            return
        exits = self.exits()
        if not exits:
            return
        ip, keys = exits[0]["ip"], exits[0]["keys"]
        if ip in self.profiles:
            return
        if not any(k in p.BROWSER_KEYS for k in keys):
            if any(self.rows[k]["status"]=="working" for k in p.APP_IP_URLS):
                return
            if all(k in p.UDP_HOSTS for k in keys) and any(self.rows[k]["status"]=="working" for k in p.UDP_HOSTS):
                return
        self.request_profile(ip)

    def complete(self):
        self.ended = time.time()
        self.version += 1
        self.score_preferred_exit()
        self.stop.set()

    def request_profile(self, ip):
        with self.lock:
            if not isinstance(ip,str) or ip not in [item["ip"] for item in self.exits()]:
                raise ValueError("只能分析本轮实际观察到的出口 IP。")
            if self.superseded or self.profiles.get(ip,{}).get("status") in ("working","done"):
                return
            self.profiles[ip] = {"status":"working","ip":ip}
            self.profile_queue.append(ip)
            self.version += 1
            if self.profile_idle.is_set():
                self.profile_idle.clear()
                background(self.profile_worker)

    def profile_worker(self):
        while True:
            with self.lock:
                if self.superseded or not self.profile_queue:
                    self.profile_idle.set()
                    return
                addr = self.profile_queue.pop(0)
                generation = self.profile_generation
            try:
                data = ipintel.profile(addr)
            except Exception:
                data = {"ip":addr,"status":"error","error":"本轮资料查询未完成，可以重新检测。"}
            with self.lock:
                if generation == self.profile_generation and not self.superseded:
                    self.profiles[addr] = data
                    self.version += 1

    def snapshot(self, client=""):
        with self.lock:
            verdict = p.dns_verdict([r for key, r in self.rows.items() if SOURCES[key][1] == "dns"], self.ranges)
            return {"id": self.id, "version": self.version, "started": self.started, "ended": self.ended, "cancelled": self.cancelled,
                    "rows": self.rows.copy(), "dns": verdict, "ranges": [str(n) for n in self.ranges],
                    "exits": self.exits(), "profiles":self.profiles.copy(), "ip_round":self.ip_round,
                    "ownsBrowser": client == self.client, "browser": self.browser,
                    "ticket": self.browser_ticket if client == self.client and not self.browser_fired.is_set() and self.rows["dns-browser"]["status"]=="working" else None}

    def set_policy(self, ranges):
        with self.lock:
            self.ranges = ranges
            self.version += 1

    def accept_browser(self, key, data):
        if key in p.BROWSER_PLATFORMS:
            if data.get("reach") == "response":
                self.put(key,p.result("partial","浏览器收到入口响应","跨站响应的 HTTP 状态不可读，登录与内容加载需在官方页面确认。",phase="opaque"))
            else:
                why = "浏览器等待响应超时。" if data.get("reach") == "timeout" else "浏览器未取得响应，网络或浏览器策略均可能影响本项。"
                self.put(key,p.result("unknown","浏览器未确认入口",why,phase="network"))
            return
        if key not in p.BROWSER_KEYS:
            raise ValueError("未知的浏览器检查站。")
        epoch = data.get("ip_round",0)
        if type(epoch) is not int:
            raise ValueError("IP 检测轮次无效。")
        attempts = 2 if data.get("attempts") == 2 else 1
        addr = p.public_ip(data.get("ip"))
        if addr and ((key == "web-v6" and ":" not in addr) or (key in ("web-ipify", "web-ipleak") and ":" in addr)):
            addr = None
        if addr:
            meta = " · ".join(filter(None, [p.clean(data.get("country"), 8), p.clean(data.get("org"), 90)]))
            meta = meta or ("IPv6" if ":" in addr else "IPv4")
            if attempts == 2:
                meta += " · 重试成功"
            self.put(key,p.result("ok",addr,meta,[addr],attempts=attempts),epoch)
        else:
            code = data.get("error")
            detail = STATES.get(code if isinstance(code, str) else "", STATES["format"])
            http = data.get("http")
            if code == "http" and type(http) is int and 100 <= http <= 599:
                detail = "检查站返回 HTTP %d。" % http
            if attempts == 2:
                detail += " 已重试一次。"
            if key == "web-v6":
                detail += " 本项仅检查到 IPv6 专站的浏览器路径。"
            self.put(key,p.result("unknown","未取得 IPv6" if key == "web-v6" else "未取得地址",detail,attempts=attempts),epoch)

    def worker(self, key, epoch, stop):
        try:
            if key in p.TCP_HOSTS:
                row = p.tcp_test(p.TCP_HOSTS[key])
            elif key in p.UDP_HOSTS:
                row = p.udp_test(p.UDP_HOSTS[key])
            elif key in p.PLATFORMS:
                row = p.platform_test(key)
            elif key == "dns-akamai":
                row = p.akamai()
            elif key.startswith("dns-"):
                row = self.bash_test(key == "dns-browser",stop)
            else:
                row = p.application_ip(key,stop)
        except Exception as exc:
            row = p.result("unknown", "未取得结果", p.reason(exc))
        self.put(key,row,epoch)

    def client_dns(self, ticket, stop):
        with self.lock:
            self.browser_ticket = ticket
            self.version += 1
        fire_deadline = time.monotonic() + 12
        while not self.browser_fired.wait(0.2):
            if stop.is_set():
                raise InterruptedError()
            if time.monotonic() >= fire_deadline:
                return False
        return True

    def bash_test(self, in_browser, stop):
        ticket = self.tickets.issue(stop)
        if in_browser:
            if not self.client_dns(ticket, stop):
                return p.sample({}, "客户端未完成本次测试查询。")
        else:
            events = []
            def lookup(name, event):
                try:
                    p.resolve(name, 0, socket.SOCK_STREAM, timeout=3)
                except OSError:
                    pass  # NXDOMAIN can still be a successful authoritative observation.
                finally:
                    event.set()
            for idx in range(1, 5):
                event = threading.Event()
                events.append(event)
                background(lookup, "%d.%s.bash.ws" % (idx, ticket), event)
            for event in events:
                event.wait(3.3)
        evidence = {}
        for delay in (0.6, 1.2, 1.7):
            if stop.wait(delay):
                raise InterruptedError()
            payload = json.loads(p.https_text("https://bash.ws/dnsleak/test/%s?json" % ticket, 4))
            evidence.update(p.bash_records(payload))
            if evidence:
                break
        if evidence:
            return p.sample(evidence, "权威服务器从本轮专用查询名观察到的递归解析器。")
        return p.sample({}, "检查站未返回本轮查询的解析器记录。")


class App:
    def __init__(self, scan_type=Scan, sites=p.SITES, client_name=None):
        self.scan_type = scan_type
        self.sites = sites
        self.client_name = client_name
        self.lock = threading.RLock()
        self.active = None
        self.tickets = Tickets()
        self.latency = latency.Measurements()
        self.secret = secrets.token_urlsafe(32)
        self.last_seen = time.monotonic()

    def dispatch(self, op, data):
        with self.lock:
            self.last_seen = time.monotonic()
            scan = self.active
            client = data.get("client", "")
            if op == "state":
                return {"scan": scan.snapshot(client) if scan else None, "sites": self.sites,
                        "cities": latency.CITIES, "latency": self.latency.snapshot()}
            if op in ("city-ping", "stop-city-ping"):
                mode = data.get("mode")
                if mode not in ("local", "remote"):
                    raise ValueError("请选择测量方向")
                if mode == "remote":
                    if not scan or data.get("id") != scan.id:
                        raise ValueError("请先检测并选择本轮实际观察到的出口 IP")
                    if op == "city-ping":
                        with scan.lock:
                            if data.get("ip") not in [item["ip"] for item in scan.exits()]:
                                raise ValueError("只能回测本轮实际观察到的出口 IP")
                if op == "city-ping":
                    self.latency.start(mode, data.get("family") if mode == "local" else data.get("ip"))
                else:
                    self.latency.stop(mode)
                return {"latency": self.latency.snapshot()}
            if op == "policy" and scan is None:
                p.policy_input(data.get("policy", ""))
                return {"scan": None}
            if op == "start":
                if scan and not scan.snapshot()["ended"]:
                    raise ValueError("已有检测正在进行。")
                if not isinstance(client, str) or not re.fullmatch("[a-f0-9]{24}", client):
                    raise ValueError("请刷新当前浏览器标签页。")
                ranges = p.policy_input(data.get("policy", ""))
                browser = data.get("browser")
                browser = browser if browser in ("Chrome", "Safari", "Edge", "Firefox", "浏览器") else "浏览器"
                if scan:
                    with scan.lock:
                        scan.superseded = True
                scan = self.active = self.scan_type(ranges, self.tickets, client, self.client_name or browser)
                self.latency.new_scan(scan.id)
                scan.start()
            else:
                if not scan or data.get("id") != scan.id:
                    raise ValueError("这轮检测已结束，请刷新面板。")
                if op in ("browser", "dns-fired") and client != scan.client:
                    raise ValueError("只有启动本轮检测的标签页能提交浏览器样本。")
                if op == "browser":
                    key = data.get("key")
                    if not isinstance(key, str):
                        raise ValueError("检查站标识无效。")
                    scan.accept_browser(key, data)
                elif op == "dns-fired":
                    if data.get("ticket") and data["ticket"] == scan.browser_ticket:
                        scan.browser_fired.set()
                elif op == "cancel":
                    scan.finish_pending("本轮检测由你停止。", cancel=True)
                elif op == "policy":
                    scan.set_policy(p.policy_input(data.get("policy", "")))
                elif op == "profile":
                    scan.request_profile(data.get("ip"))
                elif op == "retry-ip":
                    scan.retry_ips(client)
                else:
                    raise ValueError("无效的操作。")
            reply = {"scan": scan.snapshot(client)}
            if op == "start":
                reply["latency"] = self.latency.snapshot()
            return reply
