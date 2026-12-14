import contextlib
import io
import json
import socket
import ssl
import subprocess
import sys
import threading
import time
import unittest
import urllib.error
from pathlib import Path
from unittest.mock import MagicMock, Mock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))
import latency as lat
import netcheck


def fast_stop():
    return Mock(is_set=Mock(return_value=False), wait=Mock(return_value=False))


def completed(manager, mode, key):
    deadline = time.monotonic() + 2
    while time.monotonic() < deadline:
        job = manager.snapshot()[mode][key]
        if job["status"] != "working":
            return job
        time.sleep(0.005)
    raise AssertionError("unfinished latency job")


class LocalTests(unittest.TestCase):
    def test_platform_echo_and_responder(self):
        ip = "203.0.113.18"
        fixtures = [
            ("64 bytes from 203.0.113.18: icmp_seq=0 ttl=52 time=38.524 ms", 38.524, False),
            ("来自 203.0.113.18 的回复: 字节=32 时间<1ms TTL=52", 1, True),
            ("Reply from 203.0.113.18: bytes=32 time=18ms TTL=53", 18, False),
            ("Réponse de 203.0.113.18 : octets=32 temps=3,4 ms TTL=48", 3.4, False)]
        for line, ms, bound in fixtures:
            self.assertEqual(lat.ping_reply(line, ip), {"ms": ms, "lt": bound})
        v6 = "2001:db8::ae"
        self.assertEqual(lat.ping_reply("16 bytes from 2001:db8::ae, icmp_seq=0 hlim=54 time=17.4 ms", v6)["ms"], 17.4)
        self.assertEqual(lat.ping_reply("来自 2001:0db8:0:0:0:0:0:ae 的回复: 时间=21ms", v6)["ms"], 21)
        for text in ("rtt min/avg/max/mdev = 10/11/12/0 ms", "Reply from 203.0.113.19: time=4ms TTL=54",
                     "From 203.0.113.18 icmp_seq=1 Time to live exceeded", "来自 203.0.113.18 的回复: 无法访问目标主机。"):
            self.assertIsNone(lat.ping_reply(text, ip))

    def test_censored_and_empty(self):
        r = lat.sample_summary([{"ms": 1, "lt": True}, {"ms": 1, "lt": True}, {"ms": 25}], 3)
        self.assertEqual((r["median_ms"], r["upper_bound"]), (1, True))
        r = lat.sample_summary([{"ms": 38}, {"ms": 80}], 3)
        self.assertEqual((r["median_ms"], r["received"], r["attempts"]), (59, 2, 3))
        self.assertIsNone(lat.sample_summary([], 3)["median_ms"])

    def test_private_and_wrong_family_dns(self):
        fake = [(socket.AF_INET, socket.SOCK_STREAM, 6, ("198.18.1.14", 443))]
        city = lat.CITIES["shanghai"]
        response = {"Status":0,"Answer":[{"type":5,"data":"alias.example."},{"type":1,"data":"203.0.113.55"},
                                           {"type":1,"data":"8.8.4.4"}]}
        with patch.object(lat.p, "resolve", return_value=fake), patch.object(lat.p, "https_text", return_value=json.dumps(response)) as dns:
            self.assertEqual(lat.city_address(city, 4), ("8.8.4.4", "Google 公共 DNS（DoH）"))
            self.assertIn("type=A", dns.call_args.args[0])
            self.assertRaises(ValueError, lat.city_address, city, 6)
            self.assertEqual(lat.city_address(lat.CITIES["london"], 4)[0], lat.CITIES["london"]["ipv4"])

    def test_permission_missing_and_timeout(self):
        ip = "203.0.113.18"
        for exc in (FileNotFoundError(), PermissionError()):
            with patch.object(subprocess, "run", side_effect=exc):
                self.assertEqual(lat.local_ping(ip, fast_stop())["status"], "unavailable")
        reply = b"64 bytes from 203.0.113.18: icmp_seq=0 ttl=42 time=25.1 ms"
        proc = subprocess.CompletedProcess([], 0, reply)
        with patch.object(subprocess, "run", side_effect=[proc, subprocess.TimeoutExpired([], 2), proc]) as cmd:
            data = lat.local_ping(ip, fast_stop())
            self.assertEqual((data["median_ms"], data["received"], data["attempts"]), (25.1, 2, 3))
            self.assertEqual(cmd.call_args.args[0][-1], ip)

    def test_tcp_and_endpoint_certificate_separate(self):
        sock = MagicMock()
        conn = sock.return_value.__enter__.return_value
        context = MagicMock()
        tls = context.wrap_socket.return_value.__enter__.return_value
        tls.do_handshake.side_effect = [ssl.SSLCertVerificationError(), None, None]
        timestamps = [0, .010, 1, 2, 2.012, 3, 3.043, 4, 4.011, 5, 5.047]
        with patch.object(socket, "socket", sock), patch.object(ssl, "create_default_context", return_value=context), \
             patch.object(time, "perf_counter", side_effect=timestamps):
            data = lat.local_tcp("203.0.113.18", fast_stop(), "example.test")
            self.assertEqual(data["received"], 3)
            self.assertAlmostEqual(data["median_ms"], 11)
            self.assertEqual(data["tls"]["received"], 2)
            self.assertAlmostEqual(data["tls"]["median_ms"], 45)
            conn.connect.assert_called_with(("203.0.113.18", 443))
            context.wrap_socket.assert_called_with(conn, server_hostname="example.test", do_handshake_on_connect=False)
        conn.connect.side_effect = ConnectionRefusedError()
        with patch.object(socket, "socket", sock):
            data = lat.local_tcp("203.0.113.18", fast_stop(), "example.test")
            self.assertEqual((data["median_ms"], data["attempts"], data["received"]), (None, 3, 0))
            self.assertNotIn("tls", data)


class RemoteTests(unittest.TestCase):
    def test_batch_partial_probes_and_etag(self):
        target, mid = "8.8.4.4", "run123"
        probe = {"country":"US","city":"Washington","state":"DC","asn":64500,"network":"Test"}
        outcome = {"status":"finished","resolvedAddress":target,"stats":{"total":3,"rcv":2},
                   "timings":[{"rtt":20},{"rtt":None},{"rtt":24}]}
        result = {"probe":probe,"result":outcome}
        other = {"probe":dict(probe, state="WA"), "result":outcome}
        first = {"id":mid,"type":"ping","target":target,"status":"in-progress","results":[result, other]}
        last = dict(first, status="finished")
        with patch.object(lat, "api_json", side_effect=[({"id":mid}, None), (first, "tag"), (None, "tag"), (last, "tag")]) as api:
            records = {}
            lat.remote_measure(target, fast_stop(), lambda k, v: records.update({k: v}))
            payload = api.call_args_list[0].kwargs["payload"]
            self.assertEqual((len(payload["locations"]), payload["measurementOptions"]), (5, {"packets":3,"ipVersion":4}))
            self.assertEqual(api.call_args_list[2].kwargs["etag"], "tag")
            self.assertEqual(records["washington"]["icmp"]["median_ms"], 22)
            self.assertIn("DC", records["washington"]["probe"])
            self.assertEqual(records["washington"]["measurement_id"], mid)
            self.assertEqual(records["shanghai"]["icmp"]["status"], "unavailable")
            self.assertIsNone(lat.matching_city(dict(probe, city="Ashburn", state="VA")))
            self.assertIsNone(lat.matching_city(dict(probe, country="GB")))

    def test_zero_reply_and_mismatched_result(self):
        target = "2606:4700::1111"
        empty = {"status":"finished","stats":{"total":3,"rcv":0},"timings":[]}
        data = lat.remote_sample(empty, target)
        self.assertEqual((data["attempts"], data["received"], data["median_ms"]), (3, 0, None))
        for wrong in (dict(empty, resolvedAddress="8.8.8.8"), dict(empty, stats={"total":3,"rcv":1}),
                      dict(empty, timings=[{"rtt":0}])):
            self.assertEqual(lat.remote_sample(wrong, target)["status"], "unavailable")
        with patch.object(lat, "api_json", side_effect=[({"id":"id"},None),({"id":"id","type":"ping","target":"8.8.8.8"},None)]) as api:
            self.assertRaises(ValueError, lat.remote_measure, target, fast_stop(), Mock())
            self.assertEqual(api.call_args_list[0].kwargs["payload"]["measurementOptions"]["ipVersion"], 6)
        with patch.object(lat, "api_json") as api:
            self.assertRaises(ValueError, lat.remote_measure, "127.0.0.1", fast_stop(), Mock())
            api.assert_not_called()

    def test_limited_post_is_not_replayed(self):
        error = urllib.error.HTTPError(lat.API, 429, "limit", {}, None)
        with patch.object(lat, "api_json", side_effect=error) as api:
            m = lat.Measurements()
            m.start("remote", "8.8.4.4")
            job = completed(m, "remote", "8.8.4.4")
            self.assertTrue(all("限流" in r["icmp"]["note"] for r in job["rows"].values()))
            self.assertEqual(api.call_count, 1)


class LifecycleTests(unittest.TestCase):
    def test_independent_local_and_observed_remote(self):
        app = netcheck.App()
        with patch.object(lat, "city_address", side_effect=ValueError("测试地址不可用")):
            app.dispatch("city-ping", {"mode":"local","family":4})
            job = completed(app.latency, "local", "4")
            self.assertEqual(len(job["rows"]), 5)
            self.assertRaises(ValueError, app.dispatch, "city-ping", {"mode":"remote","ip":"8.8.4.4"})
        app.active = netcheck.Scan([], netcheck.Tickets())
        app.latency.new_scan(app.active.id)
        with patch.object(lat, "remote_measure", side_effect=TimeoutError()) as remote:
            for target in ("127.0.0.1", "8.8.8.8", None):
                self.assertRaises(ValueError, app.dispatch, "city-ping", {"mode":"remote","id":app.active.id,"ip":target})
            remote.assert_not_called()
            app.active.accept_browser("web-ipify", {"ip":"8.8.4.4"})
            app.dispatch("city-ping", {"mode":"remote","id":app.active.id,"ip":"8.8.4.4"})
            job = completed(app.latency, "remote", "8.8.4.4")
            self.assertTrue(all("超时" in row["icmp"]["note"] for row in job["rows"].values()))

    def test_cancel_retest_and_stale_results(self):
        entered, release = threading.Event(), threading.Event()
        m = lat.Measurements()
        m.new_scan("first")
        def slow(target, cancel, update):
            entered.set()
            release.wait(2)
            update("london", {"icmp":lat.sample_summary([{"ms":11}], 1)})
        with patch.object(lat, "remote_measure", side_effect=slow) as measure:
            m.start("remote", "8.8.4.4")
            self.assertTrue(entered.wait(1))
            m.start("remote", "8.8.4.4")
            self.assertEqual(measure.call_count, 1)
            self.assertRaises(ValueError, m.start, "remote", "1.1.1.1")
            m.stop("remote")
            self.assertEqual(m.snapshot()["remote"]["8.8.4.4"]["status"], "stopped")
            m.new_scan("new")
            release.set()
            self.assertEqual(m.snapshot()["remote"], {})
        with patch.object(lat, "remote_measure", side_effect=OSError()):
            m.start("remote", "8.8.4.4")
            self.assertEqual(completed(m, "remote", "8.8.4.4")["rows"]["london"]["icmp"]["status"], "unavailable")

    def test_terminal_real_entrypoint(self):
        with patch.object(sys, "argv", ["netcheck.py","--city-ping","--ipv6"]), \
             patch.object(lat, "city_address", side_effect=ValueError("IPv6 不可用")), \
             contextlib.redirect_stdout(io.StringIO()) as out:
            netcheck.main()
        text = out.getvalue()
        for city in lat.CITIES.values():
            self.assertIn(city["name"], text)
        self.assertIn("IPv6", text)
        self.assertNotIn("0 ms", text)


if __name__ == "__main__":
    unittest.main()
