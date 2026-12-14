"""Check test-document ownership without starting or calling Photoshop."""
import importlib.util
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch


SOURCE = Path(sys.argv.pop(1)) if len(sys.argv) > 1 and sys.argv[1].endswith(".py") else Path(__file__).with_name("server.py")
spec = importlib.util.spec_from_file_location("photoshop_mcp_ownership_review", SOURCE)
server = importlib.util.module_from_spec(spec)
spec.loader.exec_module(server)


class FakePhotoshop:
    def __init__(self):
        self.scripts = []
        self.reply = {"ok": True, "value": {"id": 4, "name": "MCP Test"}}

    def DoJavaScript(self, script):
        self.scripts.append(script)
        return json.dumps(self.reply)


class OwnershipTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.app = FakePhotoshop()
        server.OWNED.clear()
        for binding in (
            patch.object(server, "STATE", Path(self.temporary.name)),
            patch.object(server.win32com.client, "GetActiveObject", return_value=self.app),
            patch.object(server.pythoncom, "CoInitialize"),
            patch.object(server.pythoncom, "CoUninitialize"),
        ):
            binding.start()
            self.addCleanup(binding.stop)
        self.identity = patch.object(server, "photoshop_session", return_value=(100, 111111), create=True).start()
        self.addCleanup(patch.stopall)

    def create(self):
        result = server.ps_create_document()
        self.assertTrue(result["ok"], result)
        self.assertEqual(1, len(self.app.scripts))

    def test_same_session_can_close_owned_document(self):
        self.create()
        self.app.reply = {"ok": True, "value": {"closedDocumentId": 4}}
        result = server.ps_close_test_document(4, "MCP Test")
        self.assertTrue(result["ok"], result)
        self.assertEqual(2, len(self.app.scripts))
        with self.assertRaises(ValueError):
            server.ps_close_test_document(4, "MCP Test")

    def test_restarted_ps_cannot_close_reused_document_id_and_name(self):
        self.create()
        self.identity.return_value = (200, 222222)
        result = server.ps_close_test_document(4, "MCP Test")
        self.assertFalse(result["ok"], result)
        self.assertEqual("not-started", result["executionState"])
        self.assertEqual(1, len(self.app.scripts), "No close script may run in another PS session")

    def test_reused_process_id_still_cannot_close_new_session(self):
        self.create()
        self.identity.return_value = (100, 333333)
        result = server.ps_close_test_document(4, "MCP Test")
        self.assertFalse(result["ok"], result)
        self.assertEqual(1, len(self.app.scripts))

    def test_unknown_process_identity_prevents_creation(self):
        self.identity.side_effect = RuntimeError("Photoshop process identity is unavailable")
        result = server.ps_create_document()
        self.assertFalse(result["ok"], result)
        self.assertEqual("not-started", result["executionState"])
        self.assertEqual([], self.app.scripts)
        self.assertEqual({}, server.OWNED)

    def test_session_change_while_connecting_prevents_creation(self):
        self.identity.side_effect = [(100, 111111), (200, 222222)]
        result = server.ps_create_document()
        self.assertFalse(result["ok"], result)
        self.assertEqual([], self.app.scripts)
        self.assertEqual({}, server.OWNED)

    def test_unknown_process_identity_prevents_owned_close(self):
        self.create()
        self.identity.side_effect = RuntimeError("Multiple Photoshop sessions; ownership cannot be verified")
        result = server.ps_close_test_document(4, "MCP Test")
        self.assertFalse(result["ok"], result)
        self.assertEqual(1, len(self.app.scripts))

    def test_wrong_name_cannot_close(self):
        self.create()
        with self.assertRaises(ValueError):
            server.ps_close_test_document(4, "User work")
        self.assertEqual(1, len(self.app.scripts))


if __name__ == "__main__":
    unittest.main(verbosity=2)
