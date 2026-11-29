from __future__ import annotations

import json
import os
import tempfile
import threading
import time
import unittest
import urllib.request
from pathlib import Path
from unittest.mock import patch

from twxdb_assistant.mcp_server import IdleMcpServer, TOOLS, call_tool, handle_message


class McpServerTests(unittest.TestCase):
    def test_http_health_checks_do_not_extend_model_session(self):
        with IdleMcpServer(("127.0.0.1", 0), idle_seconds=0.5) as server:
            def serve():
                try:
                    server.run_until_idle()
                finally:
                    server.server_close()

            worker = threading.Thread(target=serve, daemon=True)
            worker.start()
            url = f"http://127.0.0.1:{server.server_port}"
            warmup = urllib.request.Request(url + "/mcp",
                data=b'{"jsonrpc":"2.0","id":1,"method":"twxdb/warmup"}',
                headers={"Content-Type": "application/json"})
            with patch("twxdb_assistant.mcp_server.PLANNER._get_endpoint") as load:
                with urllib.request.urlopen(warmup, timeout=2) as response:
                    self.assertTrue(json.load(response)["result"]["ready"])
                load.assert_called_once()
            deadline = time.monotonic() + 3
            while worker.is_alive() and time.monotonic() < deadline:
                try:
                    with urllib.request.urlopen(url + "/health", timeout=0.3) as response:
                        self.assertEqual(response.status, 200)
                except OSError:
                    break
                time.sleep(0.03)
            worker.join(timeout=1)
            self.assertFalse(worker.is_alive())

    def test_initialize_adopts_client_protocol_version(self):
        response = handle_message({
            "jsonrpc": "2.0",
            "id": 1,
            "method": "initialize",
            "params": {"protocolVersion": "2025-06-18"},
        })
        self.assertEqual(response["result"]["protocolVersion"], "2025-06-18")
        self.assertTrue(response["result"]["capabilities"]["tools"])

    def test_lists_natural_language_query_tool(self):
        response = handle_message({"jsonrpc": "2.0", "id": 2, "method": "tools/list"})
        self.assertEqual(response["result"]["tools"], TOOLS)
        self.assertIn("query_twxdb", {tool["name"] for tool in TOOLS})

    def test_speculative_routing_uses_the_external_parser_and_never_writes_or_calls_a_model(self):
        def try_query(question):
            return handle_message({
                "jsonrpc": "2.0", "id": 1, "method": "twxdb/tryQuery",
                "params": {"game": "v20", "question": question},
            })["result"]["structuredContent"]

        fixtures = Path(__file__).parent / "Fixtures" / "Xdb"
        with (patch("twxdb_assistant.executor.GAMES_DIR", fixtures),
              patch("twxdb_assistant.mcp_server.PLANNER.plan") as planner,
              patch("twxdb_assistant.mcp_server._write_output_list") as write):
            below_threshold = try_query("Tell me the number of sectors in my grid with at least five planets.")
            self.assertEqual(below_threshold["answer"]["result"], 0)
            self.assertEqual(below_threshold["answer_format"], "display")
            self.assertEqual(below_threshold["answer_text"], "The saved database shows no figged sectors with at least 5 planets.")
            self.assertEqual(try_query("Colonize the current planet."), {"handled": False})
            self.assertEqual(try_query("How many known ports are there and save to file.list"), {"handled": False})
            planner.assert_not_called()
            write.assert_not_called()

    def test_executes_supplied_plan(self):
        plan = {"v": 1, "op": "path", "game": "abandoned_stardock_b", "from": 1, "to": "stardock"}
        result = call_tool("execute_twxdb_plan", {"plan": plan})
        self.assertFalse(result["isError"])
        self.assertTrue(result["structuredContent"]["answer"]["found"])

    def test_upgraded_port_questions_use_saved_capacity_evidence(self):
        def port(amount, pct, **overrides):
            return {"port": {"class": 1, "dead": False, "build": 0,
                             "amount": [amount, 100, 100], "pct": [pct, 100, 100],
                             "buy": [True, False, False],
                             **overrides}}

        sectors = dict(enumerate([
            port(5_000, 50), port(12_000, 0), port(0, 0), port(100, 100),
            port(12_000, 100, dead=True), port(12_000, 100, build=1),
            port(12_000, 100, **{"class": 9}),
        ], 1))
        fixtures = Path(__file__).parent / "Fixtures" / "Xdb"
        with (patch("twxdb_assistant.executor.GAMES_DIR", fixtures),
              patch("twxdb_assistant.executor._load_helper") as load_helper):
            load_helper.return_value.load_xdb.return_value = {
                "sectors": sectors, "mtime_iso": "2026-11-22T00:00:00"
            }
            for question in ("are there any upgraded ports in this game?",
                             "Does this game have any upgraded ports?",
                             "How many upgraded ports are there?",
                             "how many upgraded ports do I have in this game?"):
                with self.subTest(question=question):
                    response = handle_message({
                        "jsonrpc": "2.0", "id": 1, "method": "twxdb/tryQuery",
                        "params": {"game": "v20", "question": question},
                    })["result"]["structuredContent"]
                    self.assertEqual(response["answer"]["result"], 2)
                    self.assertEqual(response["answer"]["unknown_count"], 1)
                    self.assertIn("2 active trading ports", response["answer_text"])
            result = call_tool("query_twxdb", {
                "game": "v20",
                "question": "how many upgraded ore buyers are there in v20 (more than 25,000 product) and can you give me the list?",
            })["structuredContent"]
            self.assertEqual(result["answer"]["result"], [])
            self.assertEqual(result["answer"]["capacity_threshold"], 25001)
            self.assertEqual(result["answer"]["unknown_count"], 2)

    def test_gameplay_chat_database_question_routing(self):
        fixtures = Path(__file__).parent / "Fixtures" / "Xdb"
        questions = [
            ("how many sectors in v20 are marked figsec=1 and how many are not?", "query"),
            ("how many sectors with my corp planets in them total?", "planet_sectors"),
            ("how many sectors do i now have planets in?", "planet_sectors"),
            ("how many sectors in v20 with just 1 fighter?", "query"),
            ("what sectors do I have over 500 fighters in?", "query"),
            ("how many sectors with 1, 275000, or 375000 fighters do we now have that also have a planet in them?", "query"),
            ("how many upgraded equ buyers do I have in v20?", "upgraded_ports"),
            ("how many upgraded ore buyers are there in v20 (more than 25,000 product) and can you give me the list?", "upgraded_ports"),
        ]
        with (patch("twxdb_assistant.executor.GAMES_DIR", fixtures),
              patch("twxdb_assistant.mcp_server.PLANNER._get_endpoint") as endpoint):
            for question, operation in questions:
                with self.subTest(question=question):
                    args = {"game": "v20", "question": question}
                    result = call_tool("query_twxdb", args)
                    self.assertFalse(result["isError"], result)
                    local = handle_message({"jsonrpc": "2.0", "id": 1,
                                            "method": "twxdb/tryQuery", "params": args})["result"]
                    self.assertEqual(result["structuredContent"], local["structuredContent"])
                    self.assertEqual(result["structuredContent"]["answer"]["op"], operation)
                    self.assertEqual(result["structuredContent"]["answer"]["game"], args["game"])
            endpoint.assert_not_called()

    @patch("twxdb_assistant.mcp_server.PLANNER.plan")
    def test_plans_and_executes_natural_language_question(self, plan):
        plan.return_value = {
            "v": 1,
            "op": "query",
            "game": "abandoned_stardock_b",
            "entity": "sectors",
            "where": [{"field": "sector", "op": "=", "value": 1}],
            "select": ["sector"],
        }
        result = call_tool("query_twxdb", {"game": "abandoned_stardock_b", "question": "show sector 1"})
        self.assertFalse(result["isError"])
        self.assertEqual(result["structuredContent"]["answer"]["result"], [{"sector": 1}])

    @patch("twxdb_assistant.mcp_server.PLANNER.plan")
    def test_saves_sector_list_from_question_suffix(self, plan):
        plan.return_value = {
            "v": 1,
            "op": "query",
            "game": "abandoned_stardock_b",
            "entity": "sectors",
            "where": [{"field": "sector", "op": "in", "value": [1, 2]}],
            "select": ["sector"],
            "sort": ["sector"],
        }
        with tempfile.TemporaryDirectory() as temporary:
            with patch.dict(os.environ, {"TWX_LIST_DIR": temporary}, clear=False):
                result = call_tool(
                    "query_twxdb",
                    {
                        "game": "abandoned_stardock_b",
                        "question": "show sectors 1 and 2 and save the output to mygrid.list",
                    },
                )
            output = Path(temporary) / "mygrid.list"
            self.assertFalse(result["isError"])
            self.assertEqual(plan.call_args.args[1], "show sectors 1 and 2")
            self.assertEqual(output.read_text(encoding="ascii"), "1\n2\n")
            self.assertEqual(result["structuredContent"]["saved_file"]["count"], 2)

    @patch("twxdb_assistant.mcp_server.PLANNER.plan")
    def test_rejects_output_outside_program_directory(self, plan):
        plan.return_value = {"v": 1, "op": "query", "game": "abandoned_stardock_b", "entity": "sectors"}
        with tempfile.TemporaryDirectory() as temporary:
            with patch.dict(os.environ, {"TWX_LIST_DIR": temporary}, clear=False):
                result = call_tool(
                    "query_twxdb",
                    {
                        "game": "abandoned_stardock_b",
                        "question": "show sectors",
                        "output_file": "../outside.list",
                    },
                )
        self.assertTrue(result["isError"])
        self.assertIn("configured TWX directory", result["content"][0]["text"])

    def test_recognizes_equivalent_output_directives(self):
        from twxdb_assistant.mcp_server import _split_output_directive

        for suffix in (
            "write the data to mygrid.list",
            "output to mygrid.list",
            "export the results as mygrid.list",
            "store the list in mygrid.list",
            "put the output in mygrid.list",
        ):
            with self.subTest(suffix=suffix):
                question, filename = _split_output_directive(f"show my sectors and {suffix}", None)
                self.assertEqual(question, "show my sectors")
                self.assertEqual(filename, "mygrid.list")

        question, filename = _split_output_directive(
            "show my sectors and output to ignored.list",
            "explicit.list",
        )
        self.assertEqual(question, "show my sectors")
        self.assertEqual(filename, "explicit.list")


if __name__ == "__main__":
    unittest.main()
