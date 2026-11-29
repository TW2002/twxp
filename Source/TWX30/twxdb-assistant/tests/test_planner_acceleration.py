from __future__ import annotations

import json
import os
import tempfile
import unittest
import urllib.request
from contextlib import contextmanager
from pathlib import Path
from unittest.mock import patch

from twxdb_assistant import mcp_server, planner
from twxdb_assistant.executor import PlanError


class PlannerAccelerationTests(unittest.TestCase):
    def test_accelerator_failure_retries_cpu_once(self) -> None:
        calls = []

        @contextmanager
        def start(model, executable, compute, timeout):
            calls.append((executable, compute))
            if compute == "auto":
                raise PlanError("simulated GPU initialization failure")
            yield "cpu-endpoint"

        with patch.object(planner, "_start_server", start):
            with planner.local_server(Path("model.gguf"), Path("cpu"), gpu_executable=Path("gpu")) as endpoint:
                self.assertEqual(endpoint, "cpu-endpoint")
            self.assertEqual(calls, [(Path("gpu"), "auto"), (Path("cpu"), "cpu")])
            calls.clear()
            with planner.local_server(Path("model.gguf"), Path("cpu"), compute="cpu", gpu_executable=Path("gpu")):
                pass
            self.assertEqual(calls, [(Path("cpu"), "cpu")])

    def test_shared_helper_reuses_and_switches_one_model(self) -> None:
        lifecycle = []

        @contextmanager
        def local(model, executable, *, compute, gpu_executable):
            lifecycle.append(("enter", compute))
            try:
                yield compute + "-endpoint"
            finally:
                lifecycle.append(("exit", compute))

        with tempfile.TemporaryDirectory() as root, patch.dict(os.environ, {
            "TWX30_PROGRAMDIR": root, "TWXDB_MODEL": str(Path(root) / "fixture.gguf"),
            "TWXDB_LLAMA_SERVER": "llama-server", "TWXDB_COMPUTE": "", "TWXDB_PLANNER_URL": "",
        }), patch.object(mcp_server, "local_server", local):
            Path(os.environ["TWXDB_MODEL"]).touch()
            backend = mcp_server.PlannerBackend()
            try:
                self.assertEqual(backend._get_endpoint(), "auto-endpoint")
                self.assertEqual(backend._get_endpoint(), "auto-endpoint")
                (Path(root) / "mtc-assistant.xml").write_text("<GameAgent><Compute>cpu</Compute></GameAgent>")
                self.assertEqual(backend._get_endpoint(), "cpu-endpoint")
                self.assertEqual(backend._get_endpoint(), "cpu-endpoint")
            finally:
                backend.close()
        self.assertEqual(lifecycle, [("enter", "auto"), ("exit", "auto"), ("enter", "cpu"), ("exit", "cpu")])

    @unittest.skipUnless(os.environ.get("TWXDB_TEST_PACKAGED_LLAMA"), "requires a native bundled runtime")
    def test_real_bundled_model_generates_in_auto_and_cpu_modes(self) -> None:
        payload = Path(os.environ["TWXDB_TEST_PACKAGED_LLAMA"]).resolve()
        model = payload / "model" / "twxdb-assistant-q4_k_m.gguf"
        server = payload / "runtime" / "llama" / ("llama-server.exe" if os.name == "nt" else "llama-server")
        for compute in ("auto", "cpu"):
            with self.subTest(compute=compute), planner.local_server(model, server, compute=compute) as endpoint:
                request = urllib.request.Request(endpoint, headers={"Content-Type": "application/json"}, data=json.dumps({
                    "messages": [{"role": "user", "content": "Return one word: ready."}],
                    "max_tokens": 16,
                    "temperature": 0,
                }).encode("utf-8"))
                with urllib.request.urlopen(request, timeout=15) as response:
                    result = json.load(response)
                self.assertGreater(result["usage"]["completion_tokens"], 0)
