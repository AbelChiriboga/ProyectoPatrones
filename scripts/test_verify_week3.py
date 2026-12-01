"""Regression tests for the isolated verifier. All credentials and subprocesses are doubles."""
import importlib.util
from pathlib import Path
import socket
import subprocess
import unittest
from unittest.mock import Mock, patch

spec = importlib.util.spec_from_file_location("week3_verifier", Path(__file__).with_name("verify-week3.py"))
verifier = importlib.util.module_from_spec(spec)
spec.loader.exec_module(verifier)


class VerifierTests(unittest.TestCase):
    def test_kestrel_override_and_journal_are_only_applied_to_child(self):
        inherited = {"KESTREL__ENDPOINTS__HTTP__URL": "http://localhost:5038", "Jwt__Key": "fixture"}
        child = verifier.child_environment(inherited, {"kestrel:endpoints:http:url": inherited["KESTREL__ENDPOINTS__HTTP__URL"],
                                                      "sales:journalpath": "existing-journal"}, "http://127.0.0.1:5049")
        self.assertEqual("http://localhost:5038", inherited["KESTREL__ENDPOINTS__HTTP__URL"])
        self.assertNotIn("KESTREL__ENDPOINTS__HTTP__URL", child)
        self.assertEqual("http://127.0.0.1:5049", child["Kestrel__Endpoints__Http__Url"])
        self.assertEqual("existing-journal", child["Sales__JournalPath"])
        self.assertEqual("fixture", child["Jwt__Key"])

    def test_additional_kestrel_endpoint_is_rejected_before_start(self):
        with self.assertRaisesRegex(RuntimeError, "endpoint adicional"):
            verifier.child_environment({}, {"kestrel:endpoints:lan:url": "http://192.168.1.7:5038"}, "http://127.0.0.1:5049")

    def test_occupied_alternate_port_is_rejected(self):
        with socket.socket() as listener:
            listener.bind(("127.0.0.1", 0))
            port = listener.getsockname()[1]
            if not 49152 <= port <= 65535:
                with patch.object(verifier.socket, "socket") as factory:
                    factory.return_value.__enter__.return_value.bind.side_effect = OSError
                    with self.assertRaisesRegex(RuntimeError, "ocupado"):
                        verifier.port_url(55000)
            else:
                listener.listen()
                with self.assertRaisesRegex(RuntimeError, "ocupado"):
                    verifier.port_url(port)

    def test_build_restores_and_test_reuses_temporary_artifacts_and_effective_odoo(self):
        with patch.object(verifier.subprocess, "run") as run:
            verifier.build_and_test(Path("temporary"), {"Odoo__ApiKey": "stale", "Unrelated": "keep"},
                                    {"odoo:apikey": "effective", "odoo:database": "pos_db"})
        compile_call, test_call = run.call_args_list
        self.assertIn("--artifacts-path", compile_call.args[0])
        self.assertNotIn("--no-restore", compile_call.args[0])
        self.assertIn("--no-build", test_call.args[0])
        self.assertEqual("effective", test_call.kwargs["env"]["Odoo__ApiKey"])
        self.assertEqual("pos_db", test_call.kwargs["env"]["Odoo__Database"])

    def test_api_releases_its_process_when_a_check_raises(self):
        process = Mock()
        process.poll.return_value = None
        with patch.object(verifier.subprocess, "Popen", return_value=process), patch.object(
                verifier, "request", return_value=(401, None)) as probe:
            with self.assertRaisesRegex(RuntimeError, "check failed"):
                with verifier.temporary_api("fixture.dll", {}, "http://127.0.0.1:55000"):
                    raise RuntimeError("check failed")
        probe.assert_called_once_with("http://127.0.0.1:55000", "/api/v1/discounts", timeout=1)
        process.terminate.assert_called_once()
        process.wait.assert_called_once_with(timeout=10)

    def test_main_defaults_to_read_only(self):
        from contextlib import nullcontext
        with patch("sys.argv", ["verify-week3.py"]), patch.object(verifier, "port_url", return_value="http://127.0.0.1:5049"), patch.object(
                verifier, "configuration", return_value=({}, {})), patch.object(verifier, "build_and_test"), patch.object(
                verifier, "temporary_api", return_value=nullcontext()), patch.object(
                verifier, "verify_quote", return_value=("fixture", {}, {})) as quote, patch.object(verifier, "verify_write") as write:
            self.assertEqual(0, verifier.main())
        quote.assert_called_once()
        write.assert_not_called()


if __name__ == "__main__":
    unittest.main()
