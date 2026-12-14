import io
import json
import socket
import sys
import threading
import time
import unittest
from pathlib import Path
from unittest.mock import Mock, patch

root = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(root/"mac"), str(root/"src")]
import engine
import native_engine as native
import probes as p


class NativeTests(unittest.TestCase):
    def test_native_sample_families_and_retry(self):
        stop = Mock(is_set=Mock(return_value=False), wait=Mock(return_value=False))
        good = (200, b'{"ip":"8.8.4.4"}', "/", False)
        fetch = Mock(side_effect=[native.ClientError(-1001), good])
        row = native.client_ip("web-ipify", fetch, stop)
        self.assertEqual((row["addresses"], row["attempts"]), (["8.8.4.4"], 2))
        for key, result in [("web-v6", good), ("web-ipify", (200,b'{"ip":"127.0.0.1"}',"/",False)),
                            ("web-ipify",(200,b'{"ip":"8.8.4.4"}',"/",True)),
                            ("web-ipify",(403,b"","/",False))]:
            self.assertEqual(native.client_ip(key,Mock(return_value=result),stop)["status"], "unknown")

    def test_client_https_platform_and_ephemeral_dns(self):
        class TestScan(native.NativeScan):
            fetch = staticmethod(Mock(return_value=(403,b"", "/",False)))
        scan = TestScan([], engine.Tickets())
        scan.worker("browser-x", 0, scan.stop)
        self.assertEqual((scan.rows["browser-x"]["phase"],scan.rows["browser-x"]["http"]), ("denied",403))
        scan.fetch.reset_mock()
        self.assertTrue(scan.client_dns("fixture-123", threading.Event()))
        self.assertEqual({call.args[0] for call in scan.fetch.call_args_list},
                         {"https://%d.fixture-123.bash.ws/" % n for n in range(1,5)})

    def test_pipe_scan_without_an_http_server(self):
        output = io.StringIO()
        messages = []
        def request(seq, op, **args):
            return json.dumps({"seq":seq,"op":op,"args":args}).encode() + b"\n"
        def last():
            return json.loads(output.getvalue().splitlines()[-1])
        def inputs():
            yield request(1, "state")
            self.assertIsNone(last()["state"]["scan"])
            self.assertEqual(len(last()["state"]["cities"]), 5)
            self.assertNotIn("浏览器", str(last()["state"]["sites"]))
            yield request(2, "start")
            run = last()["state"]["scan"]["id"]
            for seq in range(3,160):
                yield request(seq,"state")
                scan = last()["state"]["scan"]
                if scan["ended"] and scan["profiles"].get("8.8.4.4",{}).get("status") == "done":
                    break
                time.sleep(0.015)
            self.assertTrue(scan["ended"])
            self.assertEqual(scan["client"], "macOS 客户端")
            self.assertEqual(len(scan["rows"]), 20)
            self.assertNotIn("ticket",scan)
            self.assertEqual(scan["exits"][0]["ip"], "8.8.4.4")
            self.assertEqual(scan["rows"]["browser-tiktok"]["http"], 200)
            self.assertEqual(scan["dns"]["addresses"], ["9.9.9.9"])
            yield request(168, "city-ping", id=run, mode="remote", ip="8.8.8.8")
            self.assertIn("实际观察", last()["error"])
            yield request(169, "policy", id=run, policy="8.8.8.8")
            self.assertEqual(last()["state"]["scan"]["dns"]["state"], "outside")
            yield request(170, "quit")
        def fetch(url, seconds, limit):
            messages.append(url)
            if url in native.CLIENT_IP.values():
                ip = "2606:4700:4700::1111" if "api6." in url else "8.8.4.4"
                return 200, json.dumps({"ip":ip}).encode(), "/", False
            return 200, b"OK", "/", False
        sample = p.sample({"9.9.9.9":"fixture"},"fixture")
        with patch.object(socket.socket,"bind",side_effect=AssertionError("native engine tried to bind")), \
             patch.object(engine.Tickets,"issue",side_effect=["ticket-one","ticket-two"]), \
             patch.object(p,"resolve",return_value=[]), patch.object(p,"application_ip",return_value=p.result("ok","8.8.4.4",addresses=["8.8.4.4"])), \
             patch.object(p,"https_text",return_value='[{"type":"dns","ip":"9.9.9.9"}]'), patch.object(p,"akamai",return_value=sample), \
             patch.object(p,"tcp_test",return_value=p.result("ok","ok",phase="tls_ok")), \
             patch.object(p,"udp_test",return_value=p.result("ok","ok",phase="binding")), \
             patch.object(p,"platform_test",return_value=p.platform_response(200,b"", "/")), \
             patch.object(engine.ipintel,"profile",side_effect=lambda ip: {"status":"done","ip":ip}):
            native.serve(inputs(),output,fetch)
        self.assertTrue(set(native.CLIENT_IP.values()).issubset(messages))

    def test_pipe_rejects_unknown_operations_and_keeps_serving(self):
        out = io.StringIO()
        native.serve(io.BytesIO(b'{"seq":1,"op":"browser"}\n{"seq":2,"op":"state"}\n'),out,Mock())
        a, b = [json.loads(line) for line in out.getvalue().splitlines()]
        self.assertIn("error",a)
        self.assertIsNone(b["state"]["scan"])


if __name__ == "__main__":
    unittest.main()
