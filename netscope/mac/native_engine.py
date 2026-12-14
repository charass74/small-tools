"""Local pipe entry point for the macOS app. Stdout carries one JSON reply per line."""
import ctypes
import json
import os
import secrets
import sys
import threading
from pathlib import Path

from engine import App, Scan, background
import probes as p

CLIENT_IP = {
    "web-ipify": "https://api.ipify.org/?format=json",
    "web-ipleak": "https://ipv4.ipleak.net/json/",
    "web-ifconfig": "https://ifconfig.co/json",
    "web-ipsb": "https://api.ip.sb/jsonip",
    "web-v6": "https://api6.ipify.org/?format=json",
}
NAMES = {"dns-browser": "bash.ws · 客户端"}
SITES = [(key, group, NAMES.get(key, name), "客户端 HTTPS" if key in CLIENT_IP or key in p.BROWSER_PLATFORMS
          else "客户端域名解析" if key == "dns-browser" else "引擎 HTTPS" if key in p.APP_IP_URLS or key in p.PLATFORMS
          else path, url) for key, group, name, path, url in p.SITES]
OPS = {"state", "start", "cancel", "retry-ip", "policy", "profile", "city-ping", "stop-city-ping"}
NETWORK_ERRORS = {-1001: "请求超时", -1003: "域名解析失败", -1004: "连接失败", -1005: "网络连接中断",
                  -1009: "当前网络离线", -1200: "TLS 握手失败", -1202: "TLS 证书校验失败"}


class ClientError(OSError):
    def __init__(self, code):
        self.code = code
        super().__init__(NETWORK_ERRORS.get(code, "客户端没有取得响应"))


class FoundationHTTP:
    def __init__(self, library):
        self.lib = ctypes.CDLL(str(library))
        ptr = ctypes.POINTER(ctypes.c_int)
        self.get = self.lib.netscope_get
        self.get.argtypes = [ctypes.c_char_p, ctypes.c_int, ctypes.c_void_p, ctypes.c_int, ptr, ptr,
                             ctypes.c_void_p, ctypes.c_int, ptr]
        self.get.restype = ctypes.c_int

    def fetch(self, url, seconds, limit):
        body = ctypes.create_string_buffer(limit)
        path = ctypes.create_string_buffer(2048)
        size, status, clipped = ctypes.c_int(), ctypes.c_int(), ctypes.c_int()
        error = self.get(url.encode(), seconds, body, limit, ctypes.byref(size), ctypes.byref(status),
                         path, len(path), ctypes.byref(clipped))
        if error:
            raise ClientError(error)
        return status.value, body.raw[:size.value], path.value.decode("utf-8", "replace"), bool(clipped.value)


def client_ip(key, fetch, stop):
    for attempt, timeout in enumerate((5, 9), 1):
        if stop.is_set():
            return p.result("skipped", "已停止")
        try:
            code, body, _, clipped = fetch(CLIENT_IP[key], timeout, 65536)
            transient = code in (408, 500, 502, 503, 504)
            detail = "HTTP %d" % code
            if 200 <= code < 300 and not clipped:
                data = json.loads(body)
                ip = p.public_ip(data.get("ip")) if isinstance(data, dict) else None
                if ip and (key != "web-v6" or ":" in ip) and (key not in ("web-ipify", "web-ipleak") or ":" not in ip):
                    return p.result("ok", ip, " · ".join(filter(None, ["IPv6" if ":" in ip else "IPv4",
                                p.clean(data.get("country_code") or data.get("country"), 50),
                                "重试成功" if attempt == 2 else ""])), [ip], attempts=attempt)
                detail = "站点未回报该地址族的有效公网 IP"
        except ClientError as exc:
            transient = exc.code in (-1001, -1003, -1004, -1005, -1009)
            detail = str(exc)
        except (ValueError, UnicodeError):
            transient, detail = False, "站点返回的数据无法识别"
        if attempt == 1 and transient:
            stop.wait(0.5)
            continue
        return p.result("unknown", "未取得 IPv6" if key == "web-v6" else "未取得地址",
                        detail + (" · 已重试一次" if attempt == 2 else ""), attempts=attempt)


class NativeScan(Scan):
    handles_client_sites = True

    def worker(self, key, epoch, stop):
        if key not in CLIENT_IP and key not in p.BROWSER_PLATFORMS:
            return super().worker(key, epoch, stop)
        try:
            if key in CLIENT_IP:
                row = client_ip(key, self.fetch, stop)
            else:
                site = "site-" + key.removeprefix("browser-")
                status, body, path, _ = self.fetch(p.PLATFORMS[site][0], 6, 32768)
                row = p.platform_response(status, body, path)
        except ClientError as exc:
            row = p.result("unknown", "未取得网络响应", str(exc), phase="network")
        except Exception as exc:
            row = p.result("unknown", "未取得结果", p.reason(exc))
        self.put(key, row, epoch)

    def client_dns(self, ticket, stop):
        def query(index):
            if not stop.is_set():
                try:
                    self.fetch("https://%d.%s.bash.ws/" % (index, ticket), 3, 64)
                except ClientError:
                    pass  # An NXDOMAIN still reaches the authoritative DNS server.
        threads = [background(query, i) for i in range(1, 5)]
        for thread in threads:
            thread.join()
        return not stop.is_set()


def serve(inp, out, fetch):
    class ClientScan(NativeScan):
        pass
    ClientScan.fetch = staticmethod(fetch)
    app = App(scan_type=ClientScan, sites=SITES, client_name="macOS 客户端")
    client = secrets.token_hex(12)
    for line in inp:
        seq = None
        try:
            if len(line) > 16384:
                raise ValueError("请求过长")
            req = json.loads(line)
            seq, op = req["seq"], req["op"]
            if op == "quit":
                break
            if op not in OPS:
                raise ValueError("未知操作")
            args = dict(req.get("args", {}), client=client)
            if op != "state":
                app.dispatch(op, args)
            data = app.dispatch("state", {"client":client})
            if data["scan"]:
                for field in ("ticket", "ownsBrowser"):
                    data["scan"].pop(field, None)
                data["scan"]["client"] = data["scan"].pop("browser")
            reply = {"seq":seq, "state":data}
        except (KeyError, ValueError, TypeError) as exc:
            reply = {"seq":seq, "error":str(exc)}
        out.write(json.dumps(reply, separators=(",", ":"), ensure_ascii=True) + "\n")
        out.flush()
    app.latency.stop("local")
    app.latency.stop("remote")
    if app.active:
        app.active.finish_pending("已退出", cancel=True)


if __name__ == "__main__":
    if os.path.isfile("/etc/ssl/cert.pem"):
        os.environ.setdefault("SSL_CERT_FILE", "/etc/ssl/cert.pem")
    lib = Path(__file__).resolve().parents[2] / "Frameworks" / "NetScopeHTTP.dylib"
    serve(sys.stdin.buffer, sys.stdout, FoundationHTTP(lib).fetch)
