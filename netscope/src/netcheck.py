"""NetScope local dashboard. Launch with a double click, or python3 netcheck.py."""
import argparse
import hmac
import http.server
import json
import sys
import time
import webbrowser
from pathlib import Path

import probes as p
import ipintel
from engine import App, Scan, Tickets, SOURCES, background
import latency

UI = Path(__file__).resolve().parent / "ui"
ASSETS = {"/": ("index.html", "text/html; charset=utf-8"), "/app.js": ("app.js", "application/javascript; charset=utf-8"),
          "/profile.js": ("profile.js", "application/javascript; charset=utf-8"),
          "/latency.js": ("latency.js", "application/javascript; charset=utf-8"),
          "/motion.js": ("motion.js", "application/javascript; charset=utf-8"),
          "/style.css": ("style.css", "text/css; charset=utf-8"), "/mark.svg": ("mark.svg", "image/svg+xml"),
          "/grain.svg": ("grain.svg", "image/svg+xml")}
CSP = ("default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; "
       "connect-src 'self' https://api.ipify.org https://api6.ipify.org https://ipv4.ipleak.net "
       "https://ifconfig.co https://api.ip.sb https://*.bash.ws https://bash.ws https://x.com https://www.x.com "
       "https://www.tiktok.com https://tiktok.com; base-uri 'none'; form-action 'none'; frame-ancestors 'none'")


class Server(http.server.ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = False
    def __init__(self):
        self.app = App()
        super().__init__(("127.0.0.1", 0), Handler)
        self.host = "127.0.0.1:%d" % self.server_address[1]
        self.origin = "http://" + self.host


class Handler(http.server.BaseHTTPRequestHandler):
    server_version = "NetScope"
    sys_version = ""

    def log_message(self, *args):
        pass

    def reply(self, code, body=b"", mime="text/plain; charset=utf-8"):
        self.send_response(code)
        self.send_header("Content-Type", mime)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Referrer-Policy", "no-referrer")
        self.send_header("Content-Security-Policy", CSP)
        self.end_headers()
        try:
            self.wfile.write(body)
        except OSError:
            pass

    def do_GET(self):
        if self.headers.get("Host") != self.server.host:
            return self.reply(403)
        asset = ASSETS.get(self.path)
        if not asset:
            return self.reply(404)
        name, mime = asset
        self.reply(200, (UI / name).read_bytes(), mime)

    def do_POST(self):
        if (self.headers.get("Host") != self.server.host or
                self.headers.get("Origin", self.server.origin) != self.server.origin or
                not hmac.compare_digest(self.headers.get("X-NetScope", "").encode(), self.server.app.secret.encode())):
            return self.reply(403)
        if not self.path.startswith("/api/"):
            return self.reply(404)
        try:
            size = int(self.headers.get("Content-Length", "0"))
            if not 0 < size <= 8192:
                return self.reply(413)
            data = json.loads(self.rfile.read(size))
            if not isinstance(data, dict):
                raise ValueError("请求内容无效。")
            op = self.path[5:]
            if op == "quit":
                self.reply(200, b"{}", "application/json")
                background(self.server.shutdown)
                return
            response = self.server.app.dispatch(op, data)
            self.reply(200, json.dumps(response, ensure_ascii=False).encode(), "application/json; charset=utf-8")
        except (TypeError, ValueError, UnicodeError) as exc:
            self.reply(400, json.dumps({"error": str(exc)}, ensure_ascii=False).encode(), "application/json; charset=utf-8")


def launch_browser(url):
    if sys.platform == "darwin":
        import subprocess
        try:
            subprocess.run(["/usr/bin/open", url], check=True, timeout=8)
            return
        except (OSError, subprocess.SubprocessError):
            pass
    webbrowser.open(url, new=2)


def main():
    parser = argparse.ArgumentParser(description="NetScope 网络体检")
    parser.add_argument("--no-browser", action="store_true", help="仅打印本地面板地址")
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--terminal", action="store_true", help="直接在终端检测系统路径，无需本机面板")
    modes.add_argument("--city-ping", action="store_true", help="在当前主机上实测到五座城市的 ICMP 与 TCP 延迟")
    parser.add_argument("--ipv6", action="store_true", help="以 IPv6 运行 --city-ping，默认使用 IPv4")
    args = parser.parse_args()
    if args.ipv6 and not args.city_ping:
        parser.error("--ipv6 与 --city-ping 搭配使用")
    if args.city_ping:
        version = 6 if args.ipv6 else 4
        print("本机 → 城市测点 · IPv%d · ICMP / TCP 443 · 每项 3 次" % version, flush=True)
        measurements = latency.Measurements()
        measurements.start("local", version)
        printed = set()
        try:
            while len(printed) < len(latency.CITIES):
                rows = measurements.snapshot()["local"][str(version)]["rows"]
                for key, row in rows.items():
                    if key in printed or any(row[k]["status"] == "working" for k in ("icmp", "tcp")):
                        continue
                    parts = [latency.CITIES[key]["name"], row.get("address", latency.CITIES[key]["host"])]
                    for proto in ("icmp", "tcp"):
                        data = row[proto]
                        ms = data.get("median_ms")
                        value = ("%s%s ms" % ("<" if data["upper_bound"] else "", latency.format_ms(ms))) if ms is not None else data["note"]
                        counts = " (%d/%d)" % (data["received"], data["attempts"]) if "attempts" in data else ""
                        parts.append(proto.upper() + " " + value + counts)
                    print(" · ".join(parts), flush=True)
                    printed.add(key)
                if len(printed) < len(rows):
                    time.sleep(0.15)
        except KeyboardInterrupt:
            measurements.stop("local")
        return
    if args.terminal:
        scan = Scan([], Tickets())
        scan.start(terminal=True)
        scan.stop.wait(41)
        print("NetScope · 系统网络检测")
        for key, row in scan.snapshot()["rows"].items():
            if key in p.BROWSER_KEYS or key in p.BROWSER_PLATFORMS or key == "dns-browser":
                continue
            evidence = "、".join(row["addresses"]) if key.startswith("dns-") else ""
            duration = "%s ms" % row["ms"] if row.get("ms") is not None else ""
            print(" · ".join(filter(None, [SOURCES[key][2], row["value"], row["detail"], evidence, duration])))
        scan.profile_idle.wait(21)
        for data in scan.snapshot()["profiles"].values():
            if data["status"] != "done":
                print(data["ip"], "评分资料未就绪")
                continue
            score = data["score"]
            grade = str(score["value"]) if score["value"] is not None else "%d–%d" % (score["low"],score["high"]) if score["known"] else "资料不足"
            print(data["ip"], "出口参考分", grade, "/ 100", data["network"]["label"])
            for key in ("IPQuery","IPWhois"):
                src = data["sources"][key]
                print(" · ".join(str(x) for x in (key,src.get("country"),src.get("region"),src.get("city"),"AS%d"%src["asn"] if src.get("asn") else "",src.get("org"),src.get("error")) if x))
            for part in score["parts"]:
                print(part["label"], part["detail"])
            for tip in data["advice"]:
                print(tip)
        print("浏览器出口和浏览器 DNS 可在图形面板中检测。")
        return
    with Server() as server:
        url = server.origin + "/#" + server.app.secret
        if sys.stdout:
            print(url, flush=True)
        if not args.no_browser:
            background(launch_browser, url)

        def idle_exit():
            while True:
                time.sleep(15)
                if time.monotonic() - server.app.last_seen > 300:
                    server.shutdown()
                    return
        background(idle_exit)
        try:
            server.serve_forever(poll_interval=0.25)
        except KeyboardInterrupt:
            pass


if __name__ == "__main__":
    main()
