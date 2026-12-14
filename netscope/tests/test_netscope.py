import http.client
import ipaddress
import json
import socket
import ssl
import struct
import subprocess
import sys
import tempfile
import threading
import time
import types
import unittest
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'src'))
import netcheck as app
import probes as p


def reply(tx, ip="9.9.9.9", port=12345, xor=True):
    address = ipaddress.ip_address(ip)
    mask = struct.pack("!I", p.MAGIC) + tx
    raw = bytes(a ^ b for a,b in zip(address.packed,mask)) if xor else address.packed
    value = struct.pack("!BBH",0,1 if address.version == 4 else 2,port ^ (p.MAGIC >> 16) if xor else port) + raw
    body = struct.pack("!HH",0x20 if xor else 1,len(value)) + value
    return struct.pack("!HHI12s",0x0101,len(body),p.MAGIC,tx) + body


class Connected:
    def __init__(self, sock): self.sock = sock
    def connect(self, peer): pass
    def __getattr__(self, key): return getattr(self.sock, key)
    def __enter__(self): return self
    def __exit__(self, *args): self.sock.close()


class ProtocolTests(unittest.TestCase):
    def test_stun_ipv4_ipv6_and_fallback(self):
        tx = bytes(range(12))
        self.assertEqual(p.stun_request(tx), bytes.fromhex("000100002112a442") + tx)
        for ip in ["9.9.9.9","2606:4700:4700::1111"]:
            for xor in [True,False]:
                self.assertEqual(p.mapped_address(reply(tx,ip,xor=xor),tx),(ip,12345))
        error = b"\x01\x11" + reply(tx)[2:]
        malformed = (b"",reply(tx)[:-1],reply(tx)+b"\x00",error,reply(bytes(12)),
                     reply(tx)[:4]+b"aaaa"+reply(tx)[8:],reply(tx)[:22]+b"\xff\xff"+reply(tx)[24:])
        for packet in malformed: self.assertIsNone(p.mapped_address(packet,tx))

    def test_real_datagram_transaction(self):
        local, peer = socket.socketpair(type=socket.SOCK_DGRAM)
        def serve():
            with peer:
                data = peer.recv(512)
                peer.send(reply(b"X"*12))
                peer.send(reply(data[8:20], "8.8.4.4", 49876))
        worker = threading.Thread(target=serve,daemon=True)
        worker.start()
        with patch.object(p,"resolve",return_value=[(socket.AF_INET,socket.SOCK_DGRAM,0,("127.0.0.1",3478))]), \
             patch.object(socket,"socket",return_value=Connected(local)):
            row = p.udp_test("local.test")
        worker.join(2)
        self.assertEqual((row["status"],row["addresses"]),("ok",["8.8.4.4"]))
        self.assertIn("49876",row["detail"])

    def test_transport_dns_failure_and_connection_refused(self):
        with patch.object(p,"resolve",side_effect=socket.gaierror()):
            self.assertEqual(p.udp_test("local.test")["phase"],"dns")
            self.assertEqual(p.tcp_test("local.test")["phase"],"dns")
        with patch.object(p,"resolve",return_value=[(socket.AF_INET,socket.SOCK_STREAM,0,("127.0.0.1",443))]), \
             patch.object(socket,"socket",side_effect=ConnectionRefusedError()):
            self.assertEqual(p.tcp_test("local.test")["phase"],"connect")
            self.assertEqual(p.udp_test("local.test")["phase"],"reply")

    def test_real_tls_handshake_and_bad_certificate(self):
        with tempfile.TemporaryDirectory() as tmp:
            cert = str(Path(tmp)/"cert.pem")
            key = str(Path(tmp)/"key.pem")
            config = Path(tmp)/"cert.cnf"
            config.write_text("[req]\ndistinguished_name=dn\nx509_extensions=ex\nprompt=no\n[dn]\nCN=local.test\n[ex]\nsubjectAltName=DNS:local.test\nbasicConstraints=critical,CA:TRUE\n")
            subprocess.run(["openssl","req","-x509","-newkey","rsa:2048","-nodes","-config",str(config),"-days","1","-keyout",key,"-out",cert],
                           stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,check=True)
            server_ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
            server_ctx.load_cert_chain(cert,key)
            for trusted in [True,False]:
                client, peer = socket.socketpair()
                ctx = ssl.create_default_context(cafile=cert) if trusted else ssl.create_default_context()
                def serve():
                    try:
                        with server_ctx.wrap_socket(peer,server_side=True): pass
                    except OSError: pass
                worker = threading.Thread(target=serve,daemon=True)
                worker.start()
                with patch.object(p,"resolve",return_value=[(socket.AF_INET,socket.SOCK_STREAM,0,("127.0.0.1",443))]), \
                     patch.object(socket,"socket",return_value=Connected(client)), patch.object(ssl,"create_default_context",return_value=ctx):
                    row = p.tcp_test("local.test")
                worker.join(2)
                self.assertFalse(worker.is_alive())
                self.assertEqual(row["phase"],"tls_ok" if trusted else "tls_failed")
                if not trusted: self.assertIn("证书",row["detail"])


class IpRecoveryTests(unittest.TestCase):
    def test_native_temporarily_unavailable_ipv6_and_rate_limit(self):
        stop=threading.Event()
        with patch.object(stop,"wait",return_value=False), patch.object(p,"https_text",side_effect=[socket.timeout(), "  2606:4700:4700::1111\n"]) as lookup:
            row=p.application_ip("app-ipify",stop)
            self.assertEqual(row["addresses"],["2606:4700:4700::1111"])
            self.assertEqual(row["attempts"],2)
            self.assertEqual([c.args[1] for c in lookup.call_args_list],[6,10])
        limited=p.urllib.error.HTTPError(p.APP_IP_URLS["app-cn"],429,"limited",{},None)
        with patch.object(p,"https_text",side_effect=limited) as lookup:
            row=p.application_ip("app-cn",stop)
            self.assertEqual(row["status"],"unknown")
            self.assertIn("429",row["detail"])
            self.assertEqual(lookup.call_count,1)
        with patch.object(p,"https_text",return_value="198.18.0.1"):
            self.assertEqual(p.application_ip("app-ipify")["addresses"],[])

    def test_exit_priority_matches_path_and_browser_votes(self):
        scan=app.Scan([],app.Tickets())
        scan.put("udp-cf",p.result("ok","",addresses=["9.9.9.9"]))
        scan.put("app-ipify",p.result("ok","",addresses=["2606:4700:4700::1111"]))
        self.assertEqual(scan.exits()[0]["ip"],"2606:4700:4700::1111")
        scan.accept_browser("web-ipify",{"ip":"8.8.8.8"})
        for key in ("web-ipsb","web-ifconfig"):
            scan.accept_browser(key,{"ip":"1.1.1.1"})
        self.assertEqual(scan.exits()[0]["ip"],"1.1.1.1")
        scan.put("dns-system",p.result("ok","",addresses=["1.0.0.1"]))
        self.assertNotIn("1.0.0.1",[item["ip"] for item in scan.exits()])

    def test_primary_browser_score_can_finish_before_dns(self):
        scan=app.Scan([],app.Tickets())
        with patch.object(app.ipintel,"profile",side_effect=lambda ip:{"ip":ip,"status":"done"}) as evaluate:
            for key in p.BROWSER_KEYS:
                scan.accept_browser(key,{"ip":"2606:4700:4700::1111" if key=="web-v6" else "1.1.1.1"})
            self.assertTrue(scan.profile_idle.wait(2))
            self.assertEqual(scan.profiles["1.1.1.1"]["status"],"done")
            self.assertEqual(scan.rows["dns-system"]["status"],"working")
            self.assertIsNone(scan.ended)
            evaluate.assert_called_once_with("1.1.1.1")

    def test_retry_preserves_other_probes_and_discards_old_completions(self):
        scan=app.Scan([],app.Tickets(),"owner")
        appstate=app.App()
        appstate.active=scan
        scan.put("app-cf",p.result("ok","8.8.8.8",addresses=["8.8.8.8"]))
        scan.put("tcp-baidu",p.result("ok","ok",phase="tls_ok"))
        with patch("engine.background") as launch:
            scan.finish_pending("timed out")
            prev=scan.snapshot("owner")
            with self.assertRaises(ValueError): appstate.dispatch("retry-ip",{"client":"viewer","id":scan.id})
            retry=appstate.dispatch("retry-ip",{"client":"owner","id":scan.id})["scan"]
            self.assertIsNone(retry["ended"])
            self.assertEqual(retry["ip_round"],1)
            self.assertEqual(retry["rows"]["app-cf"],prev["rows"]["app-cf"])
            self.assertEqual(retry["rows"]["tcp-baidu"],prev["rows"]["tcp-baidu"])
            self.assertIsNone(retry["ticket"])
            self.assertEqual(retry["rows"]["web-ipsb"]["status"],"working")
            with self.assertRaises(ValueError): scan.retry_ips("owner")
            scan.accept_browser("web-ipsb",{"ip":"9.9.9.9","ip_round":0})
            scan.put("app-ipify",p.result("ok","9.9.9.9",addresses=["9.9.9.9"]),0)
            self.assertEqual(scan.rows["app-ipify"]["status"],"working")
            self.assertEqual(scan.rows["web-ipsb"]["status"],"working")
            for key in p.BROWSER_KEYS:
                scan.accept_browser(key,{"ip":"1.1.1.1","ip_round":1})
            for key in ("app-ipify","app-cn"):
                scan.put(key,p.result("ok","1.1.1.1",addresses=["1.1.1.1"]),1)
            self.assertTrue(scan.ended)
            self.assertEqual(scan.exits()[0]["ip"],"1.1.1.1")
            self.assertEqual([c.args[1] for c in launch.call_args_list if c.args[0]==scan.worker],["app-cn","app-ipify"])
            self.assertEqual(scan.rows["tcp-baidu"],prev["rows"]["tcp-baidu"])


class DnsTests(unittest.TestCase):
    def test_filter_and_policy(self):
        records = p.bash_records([{"type":"ip","ip":"1.1.1.1"},{"type":"conclusion","ip":"8.8.8.8"},
                                  {"type":"dns","ip":"198.18.0.4"},{"type":"dns","ip":"9.9.9.9","asn":" test "},
                                  {"type":"dns","ip":"2606:4700:4700::1111"}])
        self.assertEqual(set(records),{"9.9.9.9","2606:4700:4700::1111"})
        rows = [p.sample(records,"ok")]
        self.assertEqual(p.dns_verdict(rows,[])["state"],"observed")
        self.assertEqual(p.dns_verdict([],p.policy_input("8.8.8.0/24"))["state"],"empty")
        networks = p.policy_input("9.9.9.1/24，2606:4700::/32\n9.9.9.0/24")
        self.assertEqual(len(networks),2)
        self.assertEqual(p.dns_verdict(rows,networks)["state"],"inside")
        self.assertEqual(p.dns_verdict(rows,p.policy_input("9.9.9.9"))["outside"],["2606:4700:4700::1111"])
        self.assertRaises(ValueError,p.policy_input,"1.1.1.x")
        for ip in ["198.18.1.2","192.168.1.1","::1","ff02::1","::ffff:127.0.0.1","100.66.1.1",None,"1.2.3.4%lo"]:
            self.assertIsNone(p.public_ip(ip))
        self.assertEqual(p.public_ip("::ffff:1.1.1.1"),"1.1.1.1")

    def test_no_match_and_fake_dns(self):
        with patch.object(p,"resolve",return_value=[(2,1,0,("198.18.0.2",0))]):
            self.assertEqual(p.akamai()["status"],"unknown")
        scan = app.Scan([],app.Tickets())
        scan.accept_browser("web-v6",{"ip":"1.1.1.1"})
        self.assertEqual(scan.snapshot()["rows"]["web-v6"]["status"],"unknown")
        scan.accept_browser("web-ipleak",{"ip":"1.1.1.1"})
        scan.finish_pending("stopped",cancel=True)
        scan.accept_browser("web-ipify",{"ip":"8.8.8.8"})
        self.assertEqual(scan.snapshot()["rows"]["web-ipify"]["status"],"skipped")

    def test_overslow_resolver_is_bounded(self):
        gate=threading.Event()
        try:
            start=time.monotonic()
            with self.assertRaises(TimeoutError): p.timed(gate.wait,.04)
            self.assertLess(time.monotonic()-start,.8)
        finally: gate.set()


def exchange(server, method, path, payload=None, *, token=None, host=None, origin=None):
    # Exercise the HTTP handler and response framing over a connected kernel stream.
    client, peer = socket.socketpair()
    default = {"Host":host or server.host}
    if origin: default["Origin"] = origin
    if token: default["X-NetScope"] = token
    data = b"" if payload is None else json.dumps(payload).encode()
    if payload is not None: default["Content-Length"]=str(len(data))
    wire = method+" "+path+" HTTP/1.0\r\n"+"".join(k+": "+v+"\r\n" for k,v in default.items())+"\r\n"
    def handle():
        with peer: app.Handler(peer,("127.0.0.1",0),server)
    worker=threading.Thread(target=handle,daemon=True)
    worker.start()
    with client:
        client.settimeout(4)
        client.sendall(wire.encode()+data)
        response=http.client.HTTPResponse(client)
        response.begin()
        body=response.read()
        status=response.status
    worker.join(1)
    return status,body


class AppTests(unittest.TestCase):
    def test_start_to_report_over_http(self):
        srv=types.SimpleNamespace(app=app.App(),host="127.0.0.1:9000",origin="http://127.0.0.1:9000")
        def call(op,fields={}):
            status,body=exchange(srv,"POST","/api/"+op,{"client":"a"*24,**fields},token=srv.app.secret,origin=srv.origin)
            return status,json.loads(body)
        self.assertEqual(exchange(srv,"GET","/")[0],200)
        self.assertEqual(exchange(srv,"GET","/app.js",host="untrusted.invalid")[0],403)
        self.assertEqual(exchange(srv,"POST","/api/start",{},token=srv.app.secret,origin="https://untrusted.invalid")[0],403)
        self.assertEqual(exchange(srv,"POST","/api/start",{})[0],403)
        self.assertEqual(call("policy",{"policy":"abc"})[0],400)
        counter = iter(["aa001","bb002"])
        looked_up = []
        report_ids = []
        def http(url, seconds=5):
            if url.endswith("/id"): return next(counter)
            if "/dnsleak/test/" in url:
                report_ids.append(url.split("/")[-1].split("?")[0])
                return '[{"type":"ip","ip":"8.8.8.8"},{"type":"dns","ip":"9.9.9.9","asn":"test"}]'
            if "/cdn-cgi/trace" in url: return "ip=1.1.1.1\nloc=AU"
            return "1.0.0.1"
        def resolve(host,*args,**kwargs):
            looked_up.append(host)
            return [(2,1,0,("8.8.4.4",0))]
        with patch.object(p,"https_text",side_effect=http),patch.object(p,"resolve",side_effect=resolve), \
             patch.object(app.ipintel,"profile",side_effect=lambda ip: {"ip":ip,"status":"done"}) as profiler, \
             patch.object(p,"platform_test",return_value=p.result("ok","网页入口有响应",phase="page",http=200)), \
             patch.object(p,"tcp_test",return_value=p.result("ok","ok",phase="tls_ok")), \
             patch.object(p,"udp_test",return_value=p.result("ok","1.1.1.1","",["1.1.1.1"],phase="binding")):
            status,data=call("start",{"policy":"9.9.9.0/24"})
            self.assertEqual(status,200)
            run=data["scan"]["id"]
            self.assertEqual(call("start")[0],400)
            self.assertFalse(call("state",{"client":"b"*24})[1]["scan"]["ownsBrowser"])
            self.assertEqual(call("browser",{"id":run,"client":"b"*24,"key":"web-ipify","ip":"8.8.8.8"})[0],400)
            self.assertEqual(call("browser",{"id":"wrong","key":"web-ipify","ip":"1.1.1.1"})[0],400)
            for key in p.BROWSER_KEYS:
                call("browser",{"id":run,"key":key,"ip":"2606:4700:4700::1111" if key=="web-v6" else "1.1.1.1"})
            for key in p.BROWSER_PLATFORMS:
                call("browser",{"id":run,"key":key,"reach":"response"})
            snap=None; ticket=None
            deadline=time.monotonic()+4
            while time.monotonic()<deadline:
                snap=call("state")[1]["scan"]
                if snap["ticket"]:
                    ticket=snap["ticket"]
                    call("dns-fired",{"id":run,"ticket":ticket})
                if snap["ended"]: break
                time.sleep(.025)
            self.assertTrue(snap["ended"])
            self.assertEqual(len(snap["rows"]),20)
            self.assertTrue(all(row["status"]=="ok" for key,row in snap["rows"].items() if key not in p.BROWSER_PLATFORMS))
            self.assertTrue(srv.app.active.profile_idle.wait(2))
            self.assertEqual(call("state")[1]["scan"]["exits"][0]["ip"],"1.1.1.1")
            self.assertEqual(call("profile",{"id":run,"ip":"8.8.4.4"})[0],400)
            self.assertEqual(call("profile",{"id":run,"ip":"2606:4700:4700::1111"})[0],200)
            self.assertTrue(srv.app.active.profile_idle.wait(2))
            self.assertEqual(set(call("state")[1]["scan"]["profiles"]),{"1.1.1.1","2606:4700:4700::1111"})
            self.assertEqual(profiler.call_count,2)
            self.assertEqual(snap["dns"]["outside"],["8.8.4.4"])
            self.assertEqual(len(set(report_ids)),2)
            self.assertFalse(any("."+ticket+"." in host for host in looked_up))
            self.assertEqual(sum(host.endswith(".bash.ws") for host in looked_up),4)
            self.assertEqual(call("policy",{"id":run,"policy":"8.8.4.4,9.9.9.9"})[1]["scan"]["dns"]["state"],"inside")
            self.assertEqual(call("policy",{"id":run,"policy":""})[1]["scan"]["dns"]["state"],"observed")

    def test_session_collision(self):
        tickets=app.Tickets()
        with patch.object(p,"https_text",side_effect=["a","a","b"]):
            stop=threading.Event()
            self.assertEqual(tickets.issue(stop),"a")
            self.assertEqual(tickets.issue(stop),"b")
        with patch.object(p,"https_text",return_value="x.evil.example"):
            self.assertRaises(ValueError,tickets.issue,stop)


if __name__=="__main__":
    unittest.main()
