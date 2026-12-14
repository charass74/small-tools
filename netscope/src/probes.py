"""Fixed public diagnostics. All network activity is initiated by a local test run."""
import errno
import ipaddress
import json
import queue
import re
import secrets
import socket
import ssl
import struct
import threading
import time
import urllib.error
import urllib.request
from urllib.parse import urljoin, urlsplit

MAGIC = 0x2112A442
VERSION = "1.4.0"
USER_AGENT = "NetScope/" + VERSION
SITES = [
    ("web-ipify", "ip", "ipify", "浏览器 HTTPS", "https://www.ipify.org/"),
    ("web-ipleak", "ip", "IPLeak", "浏览器 HTTPS", "https://ipleak.net/"),
    ("web-ifconfig", "ip", "ifconfig.co", "浏览器 HTTPS", "https://ifconfig.co/"),
    ("web-ipsb", "ip", "IP.SB · 双栈", "浏览器 HTTPS", "https://ip.sb/api/"),
    ("web-v6", "ip", "ipify · IPv6 专站", "浏览器 HTTPS", "https://www.ipify.org/"),
    ("app-cf", "ip", "Cloudflare Trace", "应用 HTTPS", "https://www.cloudflare.com/cdn-cgi/trace"),
    ("app-cn", "ip", "柠檬 IP 查询 · IPv4", "应用 HTTPS", "https://nipw.cn/"),
    ("app-ipify", "ip", "ipify · 双栈", "应用 HTTPS", "https://www.ipify.org/"),
    ("dns-browser", "dns", "bash.ws · 浏览器", "浏览器域名解析", "https://bash.ws/dnsleak"),
    ("dns-system", "dns", "bash.ws · 系统", "系统域名解析", "https://bash.ws/dnsleak"),
    ("dns-akamai", "dns", "Akamai Whoami", "系统域名解析", "https://www.akamai.com/blog/developers/introducing-new-whoami-tool-dns-resolver-information"),
    ("tcp-baidu", "tcp", "百度", "系统 TCP / TLS", "https://www.baidu.com/"),
    ("tcp-cloudflare", "tcp", "Cloudflare", "系统 TCP / TLS", "https://www.cloudflare.com/"),
    ("tcp-microsoft", "tcp", "Microsoft", "系统 TCP / TLS", "https://www.microsoft.com/"),
    ("udp-cf", "udp", "Cloudflare STUN", "系统 UDP", "https://developers.cloudflare.com/realtime/turn/"),
    ("udp-twilio", "udp", "Twilio STUN", "系统 UDP", "https://www.twilio.com/docs/stun-turn"),
    ("site-x", "platform", "X", "本机 HTTPS · 网页入口", "https://x.com/"),
    ("browser-x", "platform", "X", "当前浏览器 · 网页入口", "https://x.com/"),
    ("site-tiktok", "platform", "TikTok", "本机 HTTPS · 网页入口", "https://www.tiktok.com/"),
    ("browser-tiktok", "platform", "TikTok", "当前浏览器 · 网页入口", "https://www.tiktok.com/"),
]
BROWSER_KEYS = {item[0] for item in SITES if item[0].startswith("web-")}
APP_IP_URLS = {"app-cf":"https://www.cloudflare.com/cdn-cgi/trace", "app-cn":"https://4.wsmdn.top/",
               "app-ipify":"https://api64.ipify.org/"}
TCP_HOSTS = {"tcp-baidu": "www.baidu.com", "tcp-cloudflare": "www.cloudflare.com", "tcp-microsoft": "www.microsoft.com"}
UDP_HOSTS = {"udp-cf": "stun.cloudflare.com", "udp-twilio": "global.stun.twilio.com"}
PLATFORMS = {"site-x":("https://x.com/", {"x.com","www.x.com"}),
             "site-tiktok":("https://www.tiktok.com/", {"tiktok.com","www.tiktok.com"})}
BROWSER_PLATFORMS = {"browser-x","browser-tiktok"}
RESOLVER_LIMIT = threading.BoundedSemaphore(40)
HTTP_LIMIT = threading.BoundedSemaphore(12)


def result(status, value, detail="", addresses=(), **extra):
    return dict(status=status, value=value, detail=detail, addresses=list(addresses), **extra)


def public_ip(value):
    if not isinstance(value, str) or "%" in value:
        return None
    try:
        addr = ipaddress.ip_address(value.strip())
        if isinstance(addr, ipaddress.IPv6Address) and addr.ipv4_mapped:
            addr = addr.ipv4_mapped
        if addr.is_global and not addr.is_multicast and not addr.is_reserved and "%" not in str(addr):
            return str(addr)
    except (ValueError, TypeError):
        pass
    return None


def clean(value, length=110):
    return " ".join(str(value or "").split())[:length]


def timed(fn, seconds, limit=None):
    """System DNS and proxy discovery can block beyond socket timeouts."""
    if limit is not None and not limit.acquire(blocking=False):
        raise TimeoutError("worker busy")
    channel = queue.Queue(1)

    def execute():
        try:
            channel.put((True, fn()))
        except Exception as exc:
            channel.put((False, exc))
        finally:
            if limit is not None:
                limit.release()

    threading.Thread(target=execute, daemon=True).start()
    try:
        ok, value = channel.get(timeout=max(0.02, seconds))
    except queue.Empty:
        raise TimeoutError("deadline exceeded") from None
    if ok:
        return value
    raise value


def reason(exc):
    if isinstance(exc, urllib.error.HTTPError):
        return "检查站返回 HTTP %s" % exc.code
    if isinstance(exc, urllib.error.URLError):
        return reason(exc.reason)
    if isinstance(exc, ssl.SSLCertVerificationError):
        return "TLS 证书校验失败"
    if isinstance(exc, ssl.SSLError):
        return "TLS 握手失败"
    if isinstance(exc, (TimeoutError, socket.timeout)):
        return "等待响应超时"
    if isinstance(exc, socket.gaierror):
        return "域名解析失败"
    if isinstance(exc, ConnectionRefusedError):
        return "连接被拒绝"
    if isinstance(exc, PermissionError):
        return "本机未允许该网络操作"
    if isinstance(exc, ValueError):
        return "检查站返回了无法识别的数据"
    return "连接未完成"


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def https_bytes(url, seconds, limit):
    def get():
        req = urllib.request.Request(url, headers={"User-Agent": USER_AGENT, "Accept": "*/*", "Cache-Control": "no-cache", "Accept-Encoding":"identity"})
        with urllib.request.build_opener(NoRedirect()).open(req, timeout=seconds) as response:
            size = response.headers.get("Content-Length")
            if size is not None and int(size) > limit:
                raise ValueError("oversized")
            data = response.read(limit+1)
            if len(data) > limit or (size is not None and len(data) != int(size)):
                raise ValueError("incomplete or oversized")
            return data, response.headers
    return timed(get, seconds + 0.25, HTTP_LIMIT)


def https_text(url, seconds=5):
    data, _ = https_bytes(url, seconds, 65536)
    return data.decode("utf-8")


def platform_response(code, body, path):
    detail = "HTTP %d" % code
    special = {401:("login","需要登录","可打开官方入口确认登录流程。"),
               403:("denied","探测请求被拒绝","站点可能限制自动请求，可在浏览器复核。"),
               429:("limited","本次请求被限流","稍后重试并保留时间和状态码。"),
               451:("policy","入口返回法律限制","查看平台给出的地区或法律提示。")}
    if code in special:
        phase, title, tip = special[code]
        return result("partial",title,detail+" · "+tip,phase=phase,http=code)
    if 200 <= code < 300:
        text = body.decode("utf-8",errors="ignore")
        challenge = re.search(r"<title[^>]*>\s*(?:just a moment|access denied|security verification|verify to continue|captcha|attention required)",text,re.I)
        if challenge:
            return result("partial","入口要求验证",detail+" · 请在官方网页查看验证提示。",phase="challenge",http=code)
        login = re.search(r"/(?:i/flow/)?login(?:/|$)",path,re.I)
        return result("ok","已到达登录入口" if login else "网页入口有响应",detail+" · 可打开官方页面继续试用。",phase="login_page" if login else "page",http=code)
    if 300 <= code < 400:
        return result("partial","入口返回重定向",detail+" · 最终页面未确认。",phase="redirect",http=code)
    return result("partial","未取得可用页面",detail+" · 请结合官方网页的实际提示。",phase="other_http",http=code)


def platform_test(key):
    start, allowed = PLATFORMS[key]
    def inspect():
        url = start
        opener = urllib.request.build_opener(NoRedirect())
        for hop in range(3):
            req = urllib.request.Request(url, headers={"User-Agent":USER_AGENT, "Accept":"text/html", "Accept-Encoding":"identity"})
            try:
                response = opener.open(req, timeout=4)
            except urllib.error.HTTPError as exc:
                response = exc
            with response:
                code = response.getcode()
                if code in (301,302,303,307,308) and response.headers.get("Location") and hop < 2:
                    target = urljoin(url,response.headers["Location"])
                    parsed = urlsplit(target)
                    if parsed.scheme == "https" and parsed.hostname in allowed and parsed.port in (443,None) and parsed.username is None and parsed.password is None:
                        url = target
                        continue
                body = response.read(32768) if 200 <= code < 300 else b""
                return platform_response(code,body,urlsplit(url).path)
    try:
        return timed(inspect,7,HTTP_LIMIT)
    except Exception as exc:
        return result("unknown","未取得网络响应",reason(exc),phase="network")


def retryable_ip_error(exc):
    if isinstance(exc, urllib.error.HTTPError):
        return exc.code in (408,500,502,503,504)
    if isinstance(exc, urllib.error.URLError):
        return retryable_ip_error(exc.reason)
    if isinstance(exc,(TimeoutError,socket.timeout,socket.gaierror,ConnectionError)):
        return True
    return isinstance(exc,OSError) and exc.errno in (errno.ENETDOWN,errno.ENETUNREACH,errno.EHOSTUNREACH,10050,10051,10065)


def application_ip(key, stop=None):
    stop = stop if stop is not None else threading.Event()
    for attempt, timeout in enumerate((6,10),1):
        if stop.is_set():
            return result("skipped","已停止")
        try:
            body = https_text(APP_IP_URLS[key],timeout)
            break
        except (OSError, ValueError) as exc:
            if attempt == 1 and retryable_ip_error(exc):
                stop.wait(0.65)
                continue
            return result("unknown","未取得地址",reason(exc) + (" · 已重试一次" if attempt == 2 else ""),attempts=attempt)
    if key == "app-cf":
        fields = dict(line.split("=",1) for line in body.splitlines() if "=" in line)
        addr = public_ip(fields.get("ip"))
        meta = " · ".join(clean(fields.get(k),20) for k in ("loc","colo") if fields.get(k))
    else:
        addr = public_ip(body)
        meta = "IPv4 专站" if key == "app-cn" else "IPv4 / IPv6 双栈"
    if key == "app-cn" and addr and ":" in addr:
        addr = None
    if not addr:
        return result("unknown","未取得公网地址","响应未包含本站可验证的公网 IP。",attempts=attempt)
    detail = " · ".join(filter(None,[meta,"重试成功" if attempt == 2 else ""]))
    return result("ok",addr,detail,[addr],attempts=attempt)


def resolve(host, port, kind, family=socket.AF_UNSPEC, timeout=3.8):
    infos = timed(lambda: socket.getaddrinfo(host, port, family, kind), timeout, RESOLVER_LIMIT)
    found = {}
    for af, socktype, proto, _, peer in infos:
        if af in (socket.AF_INET, socket.AF_INET6):
            found[(af, peer)] = (af, socktype, proto, peer)
    return list(found.values())


def endpoint_order(infos):
    # Try the OS-preferred family first, then its alternative before another address.
    if not infos:
        return []
    family = infos[0][0]
    first = [item for item in infos if item[0] == family]
    second = [item for item in infos if item[0] != family]
    return [group[i] for i in range(max(len(first), len(second))) for group in (first, second) if i < len(group)]


def tcp_test(host):
    try:
        infos = resolve(host, 443, socket.SOCK_STREAM)
    except OSError as exc:
        return result("unknown", "未能测试 TCP", reason(exc), phase="dns")
    connected = False
    tcp_ms = None
    last_tls = ""
    last = "域名没有可用地址"
    deadline = time.monotonic() + 7
    context = ssl.create_default_context()
    for af, kind, proto, peer in endpoint_order(infos)[:4]:
        left = deadline - time.monotonic()
        if left <= 0.05:
            break
        try:
            with socket.socket(af, kind, proto) as sock:
                sock.settimeout(min(2.2, left))
                start = time.monotonic()
                sock.connect(peer)
                tcp_ms = round((time.monotonic() - start) * 1000)
                connected = True
                sock.settimeout(max(0.05, min(2.5, deadline - time.monotonic())))
                try:
                    with context.wrap_socket(sock, server_hostname=host) as tls:
                        ver = tls.version() or "TLS"
                        family = "IPv6" if af == socket.AF_INET6 else "IPv4"
                        return result("ok", "TCP 和 TLS 均通过", "%s:443 · %s · %s" % (host, family, ver), phase="tls_ok", ms=tcp_ms)
                except OSError as exc:
                    last_tls = reason(exc)
        except OSError as exc:
            last = reason(exc)
    if connected:
        return result("partial", "TCP 已连通", "%s:443 · %s" % (host, last_tls or "TLS 未完成"), phase="tls_failed", ms=tcp_ms)
    return result("fail", "TCP 未连通", "%s:443 · %s" % (host, last), phase="connect")


def stun_request(tx):
    return struct.pack("!HHI12s", 1, 0, MAGIC, tx)


def mapped_address(packet, tx):
    if len(packet) < 20:
        return None
    msg, size, cookie, echo = struct.unpack_from("!HHI12s", packet)
    if (msg, cookie, echo) != (0x0101, MAGIC, tx) or size % 4 or len(packet) != 20 + size:
        return None
    mask = struct.pack("!I", MAGIC) + tx
    offset = 20
    mapped = None
    while offset < len(packet):
        field, size = struct.unpack_from("!HH", packet, offset)
        start = offset + 4
        end = start + size
        offset = start + ((size + 3) & ~3)
        if offset > len(packet):
            return None
        if field not in (1, 0x20) or size not in (8, 20):
            continue
        data = packet[start:end]
        family = data[1]
        if (family, size) not in ((1, 8), (2, 20)) or data[0] != 0:
            continue
        port = int.from_bytes(data[2:4], "big")
        raw = data[4:]
        if field == 0x20:
            port ^= MAGIC >> 16
            raw = bytes(a ^ b for a, b in zip(raw, mask))
        if not port:
            continue
        if field == 0x20 or mapped is None:
            mapped = (str(ipaddress.ip_address(raw)), port)
    return mapped


def udp_test(host):
    try:
        infos = resolve(host, 3478, socket.SOCK_DGRAM)
    except OSError as exc:
        return result("unknown", "未能测试 UDP", reason(exc), phase="dns")
    deadline = time.monotonic() + 7
    last = "域名没有可用地址"
    for af, kind, proto, peer in endpoint_order(infos)[:3]:
        if time.monotonic() >= deadline:
            break
        try:
            with socket.socket(af, kind, proto) as sock:
                sock.connect(peer)
                tx = secrets.token_bytes(12)
                for wait in (0.8, 1.4):
                    start = time.monotonic()
                    until = min(deadline, start + wait)
                    if until <= start:
                        break
                    sock.send(stun_request(tx))
                    while time.monotonic() < until:
                        sock.settimeout(max(0.01, until - time.monotonic()))
                        try:
                            packet = sock.recv(4096)
                        except socket.timeout:
                            last = "等待 STUN 回包超时"
                            break
                        mapped = mapped_address(packet, tx)
                        if mapped:
                            ip, port = mapped
                            public = public_ip(ip)
                            detail = "%s:3478 · 映射端口 %d" % (host, port)
                            if not public:
                                detail += " · 回包携带非公网地址"
                            return result("ok", public or "收到 STUN 回包", detail, [public] if public else [], phase="binding", ms=round((time.monotonic()-start)*1000))
                        last = "未收到匹配本次请求的 STUN 回包"
        except OSError as exc:
            last = reason(exc)
    return result("fail", "未收到有效回包", "%s:3478 · %s" % (host, last), phase="reply")


def bash_records(payload):
    if not isinstance(payload, list):
        raise ValueError("unexpected report")
    seen = {}
    for row in payload:
        if isinstance(row, dict) and row.get("type") == "dns":
            ip = public_ip(row.get("ip"))
            if ip:
                seen[ip] = " · ".join(clean(row.get(k), 70) for k in ("country", "asn") if row.get(k))
    return seen


def sample(records, note):
    if not records:
        return result("unknown", "暂无可验证样本", note)
    return result("ok", "%d 个解析器出口" % len(records), note, records, records=records)


def akamai():
    infos = resolve("whoami.akamai.net", 0, socket.SOCK_STREAM, socket.AF_INET)
    records = {}
    for item in infos:
        addr = public_ip(item[3][0])
        if addr:
            records[addr] = ""
    if not records:
        return sample({}, "系统未返回公网地址。代理合成的地址无法用作解析器证据。")
    return sample(records, "whoami.akamai.net · 系统 A 记录，可能命中缓存。")


def policy_input(value):
    if not isinstance(value, str) or len(value) > 1800:
        raise ValueError("预期范围过长。")
    parts = [p for p in re.split(r"[\s,，;；]+", value.strip()) if p]
    if len(parts) > 48:
        raise ValueError("最多填写 48 个预期地址或网段。")
    nets = []
    for piece in parts:
        try:
            if "%" in piece:
                raise ValueError()
            net = ipaddress.ip_network(piece, strict=False)
        except ValueError:
            raise ValueError("无法识别地址或网段「%s」。" % clean(piece, 55)) from None
        if net not in nets:
            nets.append(net)
    return nets


def dns_verdict(rows, ranges):
    values = sorted({ip for row in rows for ip in row.get("addresses", []) if public_ip(ip)})
    outside = [ip for ip in values if ranges and not any(ipaddress.ip_address(ip) in net for net in ranges)]
    if not values:
        state = "empty"
    elif not ranges:
        state = "observed"
    elif outside:
        state = "outside"
    else:
        state = "inside"
    return {"state": state, "addresses": values, "outside": outside}
