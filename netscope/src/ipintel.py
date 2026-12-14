"""Evidence-based profiles for an observed public exit. No credentials are required."""
import contextlib
import ipaddress
import json
import os
import re
import sqlite3
import sys
import time
from concurrent.futures import ThreadPoolExecutor
from email.utils import parsedate_to_datetime
from pathlib import Path
from urllib.parse import quote

import probes as p

LINKS = {
    "IPQuery": "https://ipquery.io/developers/",
    "IPWhois": "https://ipwhois.io/documentation",
    "RIPEstat": "https://stat.ripe.net/docs/data-api/api-endpoints/network-info",
    "PeeringDB": "https://docs.peeringdb.com/blog/network_type_what_why_how/",
    "Spamhaus DROP": "https://www.spamhaus.org/blocklists/do-not-route-or-peer/",
    "blocklist.de": "https://www.blocklist.de/en/export.html",
}
DROP = "Spamhaus DROP"
BLOCK = "blocklist.de"


class DataIssue(ValueError):
    """A short, safe, user-facing explanation."""

class FamilyMissing(DataIssue):
    """The snapshot is valid, but its coverage for this family is unconfirmed."""


def asn_number(raw):
    if isinstance(raw, (str, int)) and not isinstance(raw, bool):
        m = re.fullmatch(r"(?:AS)?(\d{1,10})", str(raw).strip(), re.I)
        if m and 0 < int(m[1]) < 4294967295:
            return int(m[1])
    return None


def dictionary(raw):
    return raw if isinstance(raw, dict) else {}


def field(raw, length=110):
    return p.clean(raw, length) if isinstance(raw, str) else ""


def load_json(url):
    return dictionary(json.loads(p.https_text(url, 5)))


def geo_lookup(source, ip):
    if source == "IPQuery":
        data = load_json("https://api.ipquery.io/" + quote(ip, safe=":"))
        loc, net = dictionary(data.get("location")), dictionary(data.get("isp"))
        flags = {key: val for key,val in dictionary(data.get("risk")).items()
                 if key in ("is_datacenter","is_mobile","is_vpn","is_proxy","is_tor") and type(val) is bool}
        region = loc.get("state")
    else:
        data = load_json("https://ipwho.is/" + quote(ip, safe=":"))
        if data.get("success") is not True:
            raise DataIssue("查询服务未确认此地址。")
        loc, net, flags = data, dictionary(data.get("connection")), {}
        region = loc.get("region")
    if p.public_ip(data.get("ip")) != ip:
        raise DataIssue("回报地址与所选出口不一致。")
    code = field(loc.get("country_code"), 8).upper()
    return dict(country=field(loc.get("country")), code=code if re.fullmatch("[A-Z]{2}",code) and code not in ("ZZ","XX","EU","AP") else "",
                region=field(region), city=field(loc.get("city")), asn=asn_number(net.get("asn")),
                org=field(net.get("org")), isp=field(net.get("isp")), flags=flags)


def route_lookup(ip):
    data = load_json("https://stat.ripe.net/data/network-info/data.json?resource=" + quote(ip))
    info = dictionary(data.get("data"))
    prefix = ipaddress.ip_network(info.get("prefix", ""))
    raw = info.get("asns")
    nums = sorted({asn_number(v) for v in raw if asn_number(v)}) if isinstance(raw, list) else []
    if data.get("status") != "ok" or ipaddress.ip_address(ip) not in prefix or not nums:
        raise DataIssue("没有取得包含此 IP 的有效 BGP 宣告。")
    return {"asns":nums, "prefix":str(prefix)}


def peering_lookup(asn):
    data = load_json("https://www.peeringdb.com/api/net?asn=%d&depth=0" % asn)
    rows = data.get("data")
    if not isinstance(rows,list):
        raise DataIssue("没有取得运营商自报资料。")
    for row in rows:
        if not isinstance(row,dict) or asn_number(row.get("asn")) != asn:
            continue
        types = row.get("info_types")
        types = types if isinstance(types,list) else []
        if row.get("info_type"):
            types = types + [row["info_type"]]
        return {"asn":asn,"types":list(dict.fromkeys(field(v,60) for v in types if field(v,60) and v != "Not Disclosed"))}
    raise DataIssue("该 AS 没有公开登记网络类型。")


def cache_path():
    if sys.platform == "darwin":
        base = Path.home() / "Library" / "Caches"
    elif os.name == "nt":
        base = Path(os.getenv("LOCALAPPDATA") or Path.home() / "AppData" / "Local")
    else:
        base = Path(os.getenv("XDG_CACHE_HOME") or Path.home() / ".cache")
    return base / "NetScope" / "public-feeds.sqlite3"


def read_drop(body, ip):
    address = ipaddress.ip_address(ip)
    meta, match, count = None, "", 0
    for line in body.splitlines():
        if not line.strip():
            continue
        row = json.loads(line)
        if not isinstance(row,dict):
            raise ValueError()
        if meta is not None:
            raise DataIssue("名单末尾的发布信息顺序异常。")
        if "cidr" not in row and (row.get("type") == "metadata" or ("timestamp" in row and "copyright" in row)):
            meta = row
            continue
        net = ipaddress.ip_network(row["cidr"])
        if net.version != address.version:
            raise ValueError()
        count += 1
        if address in net:
            match = str(net)
    if not count or not meta or not meta.get("timestamp"):
        raise DataIssue("名单缺少完整的发布信息。")
    if isinstance(meta.get("records"),int) and meta["records"] != count:
        raise DataIssue("名单实际条数与发布信息不符。")
    return float(meta["timestamp"]), match, field(meta.get("copyright")) or "© The Spamhaus Project"


def read_block(body, ip):
    address = ipaddress.ip_address(ip)
    supported, match, count = False, "", 0
    if not body.endswith((b"\r",b"\n")):
        raise DataIssue("名单内容可能不完整。")
    for line in body.splitlines():
        line = line.strip()
        if not line or line.startswith(b"#"):
            continue
        entry = ipaddress.ip_address(line.decode("ascii"))
        count += 1
        if entry.version == address.version:
            supported = True
        if entry == address:
            match = str(entry)
    if not count:
        raise DataIssue("名单为空，覆盖范围未确认。")
    if not supported:
        raise FamilyMissing("此快照没有所选地址族的记录，覆盖范围未确认。")
    return match


def inspect_feed(name, ip, body, modified, now):
    if name == DROP:
        published, match, credit = read_drop(body,ip)
        max_age = 36 * 3600
    else:
        try:
            published = parsedate_to_datetime(modified).timestamp()
        except (TypeError, ValueError, OverflowError):
            raise DataIssue("名单没有可验证的更新时间。") from None
        credit, max_age = "blocklist.de", 4 * 3600
    if not -300 <= now - published <= max_age:
        raise DataIssue("名单快照已过期或时间异常，本轮不参与评分。")
    if name == BLOCK:
        match = read_block(body,ip)
    return {"state":"hit" if match else "clear", "match":match,
            "scope":"地址段" if name == DROP else "单个地址", "published":published, "credit":credit}


class Feeds:
    """Reserve fetches across processes. The database contains only public source files."""
    def __init__(self, path=None):
        self.path = path or cache_path()

    def lookup(self, name, ip):
        v = ipaddress.ip_address(ip).version
        if name == DROP:
            key, ttl, gap = "drop-v%d" % v, 6 * 3600, 3600
            url = "https://www.spamhaus.org/drop/drop_v%d.json" % v
        else:
            key, ttl, gap = "blocklist-de", 1800, 300
            url = "https://lists.blocklist.de/lists/all.txt"
        now = time.time()
        try:
            self.path.parent.mkdir(parents=True,exist_ok=True)
            connection = sqlite3.connect(str(self.path), timeout=3)
        except (OSError,sqlite3.Error):
            raise DataIssue("无法访问本机的公共名单缓存。") from None
        with contextlib.closing(connection) as db:
            db.execute("CREATE TABLE IF NOT EXISTS feeds (id TEXT PRIMARY KEY, attempt REAL DEFAULT 0, fetched REAL DEFAULT 0, body BLOB, modified TEXT DEFAULT '')")
            with db:
                db.execute("BEGIN IMMEDIATE")
                db.execute("INSERT OR IGNORE INTO feeds(id) VALUES (?)",(key,))
                attempt, fetched, body, modified = db.execute("SELECT attempt,fetched,body,modified FROM feeds WHERE id=?",(key,)).fetchone()
                refresh = now >= attempt + gap and (not body or now >= fetched + ttl)
                if refresh:
                    db.execute("UPDATE feeds SET attempt=? WHERE id=?",(now,key))
            def assess(raw, header, received):
                found = inspect_feed(name, ip, raw, header, now)
                return dict(found, fetched=received)
            if not refresh:
                if body:
                    return assess(body,modified,fetched)
                raise DataIssue("名单暂时不可用，等待下一次允许的刷新。")
            try:
                raw, headers = p.https_bytes(url, 7, 8 * 1024 * 1024)
                header = headers.get("Last-Modified","")
                coverage_error = None
                try:
                    result = assess(raw, header, now)
                except FamilyMissing as exc:
                    coverage_error = exc
                with db:
                    db.execute("UPDATE feeds SET body=?,modified=?,fetched=? WHERE id=?",(raw,header,now,key))
                if coverage_error:
                    raise coverage_error
                return result
            except FamilyMissing:
                raise
            except Exception:
                if body:
                    return assess(body,modified,fetched)
                raise


def evidence(name, function, *args):
    try:
        return dict(function(*args), ok=True, source=name, url=LINKS[name])
    except Exception as exc:
        message = str(exc) if isinstance(exc,DataIssue) else p.reason(exc)
        return dict(ok=False, error=message, source=name, url=LINKS[name], state="unknown")


def classify(geo, peering):
    flags = geo.get("flags",{})
    types = peering.get("types",[])
    access = any(t.lower() == "cable/dsl/isp" for t in types)
    dc, mobile = flags.get("is_datacenter"), flags.get("is_mobile")
    if dc is True and mobile is True:
        kind, why = "类型信号冲突", "IPQuery 同时标记了移动接入和机房，请与服务商核对。"
    elif dc is True:
        kind, why = "数据中心 / 托管", "IPQuery 在 IP 级别标记了托管网络。"
    elif mobile is True:
        kind, why = "移动接入", "IPQuery 的移动网络标记为真。"
    elif access and dc is False:
        if geo.get("asn") and geo["asn"] == peering.get("asn"):
            kind, why = "可能为住宅宽带", "IPQuery 未标记机房，同一个 AS 在 PeeringDB 自报经营宽带接入。企业线路也可能共用这个 AS。"
        else:
            kind, why = "宽带运营商 · 线路待确认", "AS 自报有宽带业务，两项类型线索的 AS 归属尚未对齐。"
    elif access:
        kind, why = "宽带运营商 · 线路待确认", "所属 AS 自报经营宽带接入，尚缺该 IP 的接入类型证据。"
    else:
        kind, why = "线路类型未确认", "当前资料不足以区分住宅、企业接入和托管线路。"
    tags = [label for key,label in (("is_vpn","VPN"),("is_proxy","代理"),("is_tor","Tor")) if flags.get(key) is True]
    return {"label":kind,"detail":why,"tags":tags}


def assemble(ip, sources):
    geo = [sources["IPQuery"],sources["IPWhois"]]
    route = sources["RIPEstat"]
    parts = []
    hits = []
    for name, weight in ((DROP,45),(BLOCK,25)):
        feed = sources[name]
        state = feed.get("state")
        scope = "地址段" if name == DROP else "具体 IP"
        if state == "hit":
            hits.append(name)
            points, detail = 0, scope + "命中 " + feed["match"]
        elif state == "clear":
            points, detail = weight, "有效快照中未命中" + scope
        else:
            points, detail = None, feed.get("error","没有取得有效快照。")
        parts.append(dict(label=name,maximum=weight,points=points,detail=detail))
    geo_asns = [item["asn"] for item in geo if item.get("asn")]
    routed = route.get("asns",[])
    points = None
    detail = "需要 BGP 宣告和至少一家地址数据库提供 AS 编号。"
    if routed and geo_asns:
        matching = sum(a in routed for a in geo_asns)
        points = 20 if matching == len(geo_asns) else 10 if matching else 0
        detail = "RIPEstat 与 %d/%d 家有 ASN 的地址库相符。" % (matching,len(geo_asns))
    parts.append(dict(label="AS 归属交叉验证",maximum=20,points=points,detail=detail))
    codes = [g["code"] for g in geo if g.get("code")]
    points = (10 if codes[0] == codes[1] else 0) if len(codes) == 2 else None
    detail = " / ".join(codes) if points is not None else "需要两家地址库都返回国家或地区代码。"
    parts.append(dict(label="国家或地区一致性",maximum=10,points=points,detail=detail))
    low = sum(item["points"] or 0 for item in parts)
    missing = sum(item["maximum"] for item in parts if item["points"] is None)
    score = {"low":low,"high":low+missing,"known":100-missing,"value":None if missing else low,"parts":parts}
    net = classify(geo[0],sources["PeeringDB"])
    advice = []
    if len(hits) == 2:
        advice.append("两个独立名单均有记录。把下方命中范围和发布时间交给网络服务商，分别核查地址段与这个 IP 的近期记录。")
    elif hits:
        advice.append("请核对 %s 的命中范围和发布时间。共享出口可能涉及同一网络上的其他使用者。" % hits[0])
    elif all(sources[k].get("state") == "clear" for k in (DROP,BLOCK)):
        advice.append("本次两份公开名单都未命中。若某个 App 仍提示受限，可先核对下方平台响应、账号地区和官方提示。")
    else:
        advice.append("公开名单覆盖不完整。可以稍后重新检测，并到来源页面复核。")
    if len(set(codes)) > 1:
        advice.append("两家库给出的国家或地区不同。若服务显示的地区异常，可附两条来源记录向地址库或网络服务商申请更正。")
    elif len({g["city"].casefold() for g in geo if g.get("city")}) > 1:
        advice.append("两家库的城市名称不同，面板保留各自的估算。请按地区级别解读。")
    if routed and any(a not in routed for a in geo_asns):
        advice.append("地址库的 AS 编号与当前 BGP 宣告存在差异。请优先核对宣告前缀与运营商资料。")
    if net["tags"]:
        advice.append("IPQuery 标记了 " + "、".join(net["tags"]) + "。这是网络用途线索，与公开滥用名单分别展示。")
    return dict(status="done",ip=ip,checked=time.time(),sources=sources,score=score,network=net,hits=hits,advice=advice)


def profile(ip, feeds=None):
    if not ip or p.public_ip(ip) != ip:
        raise ValueError("需要本轮观察到的公网出口。")
    feeds = feeds or Feeds()
    jobs = {"IPQuery":(geo_lookup,"IPQuery",ip),"IPWhois":(geo_lookup,"IPWhois",ip),
            "RIPEstat":(route_lookup,ip), DROP:(feeds.lookup,DROP,ip), BLOCK:(feeds.lookup,BLOCK,ip)}
    with ThreadPoolExecutor(max_workers=len(jobs)) as pool:
        futures = {key:pool.submit(evidence,key,*args) for key,args in jobs.items()}
        sources = {name:job.result() for name,job in futures.items()}
    routed = sources["RIPEstat"].get("asns",[])
    guesses = {sources[k]["asn"] for k in ("IPWhois","IPQuery") if sources[k].get("asn")}
    chosen = routed[0] if len(routed) == 1 else next(iter(guesses)) if len(guesses) == 1 and (not routed or guesses.issubset(routed)) else None
    if chosen:
        sources["PeeringDB"] = evidence("PeeringDB",peering_lookup,chosen)
    else:
        sources["PeeringDB"] = dict(ok=False,error="无法确定用于查询网络类型的单个 AS。",source="PeeringDB",url=LINKS["PeeringDB"])
    return assemble(ip,sources)
