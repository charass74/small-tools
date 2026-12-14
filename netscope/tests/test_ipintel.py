import io
import ipaddress
import json
import sys
import tempfile
import threading
import time
import unittest
from email.utils import formatdate
from pathlib import Path
from unittest.mock import Mock, patch
from urllib.error import HTTPError

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"src"))
import ipintel as intel
import probes as p
import netcheck


def source(name, **values):
    return dict(source=name,url=intel.LINKS[name],ok=True,**values)


def inputs(address="9.9.9.9"):
    return {
        "IPQuery":source("IPQuery",code="JP",country="Japan",city="Tokyo",asn=2497,isp="Example",flags={"is_datacenter":False}),
        "IPWhois":source("IPWhois",code="JP",country="Japan",city="Tokyo",asn=2497),
        "RIPEstat":source("RIPEstat",asns=[2497],prefix=str(ipaddress.ip_network(address,strict=False))),
        "PeeringDB":source("PeeringDB",types=["NSP","Cable/DSL/ISP"],asn=2497),
        intel.DROP:source(intel.DROP,state="clear",match="",scope="地址段"),
        intel.BLOCK:source(intel.BLOCK,state="clear",match="",scope="单个地址"),
    }


class ScoringTests(unittest.TestCase):
    def test_complete_and_distinct_list_scopes(self):
        s=inputs()
        profile=intel.assemble("9.9.9.9",s)
        self.assertEqual(profile["score"]["value"],100)
        self.assertIn("可能为住宅宽带",profile["network"]["label"])
        s[intel.DROP].update(state="hit",match="9.9.9.0/24")
        self.assertEqual(intel.assemble("9.9.9.9",s)["score"]["value"],55)
        s[intel.BLOCK].update(state="hit",match="9.9.9.9")
        out=intel.assemble("9.9.9.9",s)
        self.assertEqual((out["score"]["value"],out["hits"]),(30,[intel.DROP,intel.BLOCK]))
        self.assertIn("两个独立名单",out["advice"][0])

    def test_unknown_conflicts_and_no_penalty_for_hosting(self):
        s=inputs()
        s["IPQuery"]["flags"]={"is_datacenter":True,"is_proxy":True}
        out=intel.assemble("9.9.9.9",s)
        self.assertIn("数据中心",out["network"]["label"])
        self.assertEqual(out["network"]["tags"],["代理"])
        self.assertEqual(out["score"]["value"],100)
        s["IPWhois"].update(code="US",asn=15169)
        self.assertEqual(intel.assemble("9.9.9.9",s)["score"]["value"],80)
        s[intel.DROP]={"ok":False,"error":"名单过期","state":"unknown"}
        sc=intel.assemble("9.9.9.9",s)["score"]
        self.assertEqual((sc["value"],sc["low"],sc["high"],sc["known"]),(None,35,80,55))
        all_unknown={k:{"ok":False,"state":"unknown"} for k in s}
        sc=intel.assemble("9.9.9.9",all_unknown)["score"]
        self.assertEqual((sc["value"],sc["low"],sc["high"],sc["known"]),(None,0,100,0))

    def test_only_broadband_evidence_and_multiple_origins(self):
        s=inputs()
        self.assertNotIn("住宅",intel.classify({},s["PeeringDB"])["label"])
        self.assertNotIn("住宅",intel.classify(s["IPQuery"],{"types":["NSP"]})["label"])
        self.assertIn("冲突",intel.classify({"flags":{"is_datacenter":True,"is_mobile":True}}, {})["label"])
        s["RIPEstat"]["asns"]=[2497,15169]
        s["IPWhois"]["asn"]=15169
        self.assertEqual(intel.assemble("9.9.9.9",s)["score"]["value"],100)

    def test_provider_payload_validation(self):
        with patch.object(intel,"load_json",return_value={"ip":"8.8.8.8","risk":{"is_datacenter":False}}):
            self.assertRaises(intel.DataIssue,intel.geo_lookup,"IPQuery","9.9.9.9")
        with patch.object(intel,"load_json",return_value={"ip":"9.9.9.9","risk":{"is_datacenter":"false"},"location":{"country_code":"ZZ"}}):
            result=intel.geo_lookup("IPQuery","9.9.9.9")
            self.assertEqual((result["flags"],result["code"]),({},""))
        with patch.object(intel,"load_json",return_value={"status":"ok","data":{"prefix":"8.8.8.0/24","asns":["15169"]}}):
            self.assertRaises(intel.DataIssue,intel.route_lookup,"9.9.9.9")
        self.assertRaises(ValueError,intel.profile,"127.0.0.1")
        with patch.object(intel,"load_json",return_value={"data":[{"asn":2497,"info_types":["Cable/DSL/ISP","NSP"],"info_type":"NSP"}]}):
            self.assertEqual(intel.peering_lookup(2497)["types"],["Cable/DSL/ISP","NSP"])

    def test_profile_integration_does_not_mix_ips(self):
        ip="2606:4700:4700::1111"
        def lookup(url, seconds=5):
            if "api.ipquery" in url: return json.dumps({"ip":ip,"isp":{"asn":"AS13335","org":"Example"},"risk":{"is_datacenter":True},"location":{"country_code":"AU"}})
            if "ipwho.is" in url: return json.dumps({"success":True,"ip":ip,"connection":{"asn":13335},"country_code":"AU"})
            if "stat.ripe" in url: return '{"status":"ok","data":{"asns":["13335"],"prefix":"2606:4700::/32"}}'
            return '{"data":[{"asn":13335,"info_type":"NSP"}]}'
        f=Mock()
        f.lookup.side_effect=lambda key, addr: {"state":"clear","match":""} if addr==ip else self.fail("wrong IP")
        with patch.object(p,"https_text",side_effect=lookup):
            profile=intel.profile(ip,f)
        self.assertEqual((profile["score"]["value"],profile["ip"]),(100,ip))
        self.assertIn("数据中心",profile["network"]["label"])
        self.assertEqual(f.lookup.call_count,2)

    def test_stopped_inflight_lookup_cannot_replace_retry(self):
        scan=netcheck.Scan([],netcheck.Tickets())
        scan.accept_browser("web-ipify",{"ip":"9.9.9.9"})
        entered,release=threading.Event(),threading.Event()
        def first(ip):
            entered.set()
            release.wait(2)
            return {"ip":ip,"status":"done","sample":"first"}
        with patch.object(intel,"profile",side_effect=first):
            scan.request_profile("9.9.9.9")
            self.assertTrue(entered.wait(1))
            scan.finish_pending("stop",cancel=True)
            release.set()
            self.assertTrue(scan.profile_idle.wait(2))
            self.assertEqual(scan.profiles["9.9.9.9"]["status"],"stopped")
        with patch.object(intel,"profile",side_effect=lambda ip:{"ip":ip,"status":"done","sample":"second"}):
            scan.request_profile("9.9.9.9")
            self.assertTrue(scan.profile_idle.wait(2))
            self.assertEqual(scan.profiles["9.9.9.9"]["sample"],"second")


class FeedTests(unittest.TestCase):
    @staticmethod
    def drop(cidr,now):
        return (json.dumps({"cidr":cidr,"sblid":"SBL-test"})+"\n"+json.dumps({"type":"metadata","timestamp":now,"copyright":"The Spamhaus Project"})+"\n").encode()

    def test_match_expiry_truncation_and_v6(self):
        now=time.time()
        data=self.drop("2606:4700::/32",now)
        hit=intel.inspect_feed(intel.DROP,"2606:4700:4700::1111",data,"",now)
        self.assertEqual((hit["state"],hit["match"]),("hit","2606:4700::/32"))
        self.assertRaises(intel.DataIssue,intel.inspect_feed,intel.DROP,"2606:4700::1",data,"",now+200000)
        self.assertRaises(ValueError,intel.inspect_feed,intel.DROP,"1.1.1.1",data,"",now)
        self.assertRaises(ValueError,intel.read_drop,b'{"cidr":"9.9.9.0/24"}\n',"9.9.9.9")
        date=formatdate(now,usegmt=True)
        text=b"9.9.9.9\n2606:4700::1\n"
        self.assertEqual(intel.inspect_feed(intel.BLOCK,"9.9.9.8",text,date,now)["state"],"clear")
        self.assertEqual(intel.inspect_feed(intel.BLOCK,"9.9.9.9",text,date,now)["state"],"hit")
        self.assertRaises(intel.DataIssue,intel.inspect_feed,intel.BLOCK,"9.9.9.9",text,"",now)
        self.assertRaises(intel.DataIssue,intel.inspect_feed,intel.BLOCK,"9.9.9.9",text,date,now+15000)
        self.assertRaises(intel.DataIssue,intel.read_block,b"9.9.9.9","9.9.9.9")
        self.assertRaises(intel.DataIssue,intel.read_block,b"9.9.9.9\n","2606:4700::1")
        self.assertRaises(ValueError,intel.read_block,b"9.9.9.9\n<truncated>\n","9.9.9.9")

    def test_cross_run_cache_and_failed_fetch(self):
        with tempfile.TemporaryDirectory() as tmp:
            path=Path(tmp)/"cache.sqlite3"
            a,b=intel.Feeds(path),intel.Feeds(path)
            with patch.object(p,"https_bytes",return_value=(self.drop("9.9.9.0/24",time.time()),{})) as get:
                self.assertEqual(a.lookup(intel.DROP,"9.9.9.9")["state"],"hit")
                self.assertEqual(b.lookup(intel.DROP,"1.1.1.1")["state"],"clear")
                self.assertEqual(get.call_count,1)
            with patch.object(p,"https_bytes",side_effect=TimeoutError()) as get:
                self.assertRaises(TimeoutError,a.lookup,intel.BLOCK,"9.9.9.9")
                self.assertRaises(intel.DataIssue,b.lookup,intel.BLOCK,"1.1.1.1")
                self.assertEqual(get.call_count,1)

    def test_missing_family_keeps_valid_cache_for_covered_family(self):
        with tempfile.TemporaryDirectory() as tmp:
            feeds=intel.Feeds(Path(tmp)/"feed.db")
            with patch.object(p,"https_bytes",return_value=(b"9.9.9.9\n",{"Last-Modified":formatdate(time.time(),usegmt=True)})) as get:
                self.assertRaises(intel.FamilyMissing,feeds.lookup,intel.BLOCK,"2606:4700::1")
                self.assertEqual(feeds.lookup(intel.BLOCK,"9.9.9.9")["state"],"hit")
                self.assertEqual(get.call_count,1)


class PlatformTests(unittest.TestCase):
    def test_platform_meanings(self):
        for code,phase in ((401,"login"),(403,"denied"),(429,"limited"),(451,"policy"),(502,"other_http")):
            result=p.platform_response(code,b"","/")
            self.assertEqual((result["phase"],result["http"]),(phase,code))
            self.assertNotIn("拉黑",result["value"])
        self.assertEqual(p.platform_response(200,b"<title>Just a moment...</title>","/")["phase"],"challenge")
        self.assertEqual(p.platform_response(200,b"","/i/flow/login")["phase"],"login_page")
        self.assertEqual(p.platform_response(200,b"","/")["phase"],"page")
        scan=netcheck.Scan([],netcheck.Tickets())
        scan.accept_browser("browser-x",{"reach":"response"})
        self.assertEqual(scan.rows["browser-x"]["phase"],"opaque")
        self.assertEqual(scan.exits(),[])

    def test_redirect_host_allowlist(self):
        url="https://x.com/"
        for target in ["https://unrelated.test/","https://x.com@unrelated.test/","http://x.com/","https://x.com:444/"]:
            opener=Mock()
            opener.open.side_effect=HTTPError(url,302,"found",{"Location":target},io.BytesIO(b""))
            with patch.object(p.urllib.request,"build_opener",return_value=opener):
                self.assertEqual(p.platform_test("site-x")["phase"],"redirect")
            self.assertEqual(opener.open.call_count,1)


if __name__=="__main__":
    unittest.main()
