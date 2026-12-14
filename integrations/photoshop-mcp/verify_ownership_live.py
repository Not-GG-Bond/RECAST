"""One MCP-owned create/close check; preserve every pre-existing PS document."""
import asyncio
import hashlib
import json
import os
from pathlib import Path
import sys
import time

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client


async def main():
    output = Path(sys.argv[1])
    output.mkdir(parents=True, exist_ok=True)
    server = Path(__file__).with_name("server.py")
    report = {"startedEpoch": time.time(), "serverSha256": hashlib.sha256(server.read_bytes()).hexdigest(), "checks": []}
    params = StdioServerParameters(command=sys.executable, args=[str(server)], env={**os.environ, "PS_MCP_DATA_DIR": str(output / "audit")})
    try:
        async with stdio_client(params) as streams:
            async with ClientSession(*streams, read_timeout_seconds=30) as client:
                hello = await client.initialize()
                report["serverInfo"] = hello.model_dump(mode="json", by_alias=True)["serverInfo"]

                async def call(tool_name, **args):
                    result = await client.call_tool(tool_name, args)
                    wire = result.model_dump(mode="json", by_alias=True)
                    data = wire.get("structuredContent")
                    if data is None:
                        data = json.loads(next(c["text"] for c in wire["content"] if c["type"] == "text"))
                    data = data.get("result", data)
                    if wire.get("isError") or not data.get("ok"):
                        raise RuntimeError({"tool": tool_name, "reply": data})
                    return data["value"]

                def check(name, valid):
                    report["checks"].append({"name": name, "passed": bool(valid)})
                    assert valid, name

                check("installed MCP 1.0.1 loaded", report["serverInfo"]["version"] == "1.0.1")
                before = await call("ps_list_documents")
                report["before"] = before
                original = next((d for d in before["documents"] if d["active"]), None)
                report["beforeInfo"] = [await call("ps_get_document_info", document_id=d["id"], expected_name=d["name"]) for d in before["documents"]]
                created = None
                try:
                    created = await call("ps_create_document", name="MCP ownership 1.0.1 " + str(int(time.time())), width=16, height=16)
                    report["created"] = created
                    check("ownership-sensitive create accepted in live PS session", created["width"] == 16 and created["height"] == 16)
                    closed = await call("ps_close_test_document", document_id=created["id"], expected_name=created["name"])
                    report["closed"] = closed
                    check("same live session closes only its owned test document", closed["closedDocumentId"] == created["id"])
                    created = None
                finally:
                    if created is not None:
                        report["cleanup"] = await call("ps_close_test_document", document_id=created["id"], expected_name=created["name"])
                    if original:
                        await call("ps_activate_document", document_id=original["id"], expected_name=original["name"])
                report["after"] = await call("ps_list_documents")
                report["afterInfo"] = [await call("ps_get_document_info", document_id=d["id"], expected_name=d["name"]) for d in before["documents"]]
                check("pre-existing documents and active identity unchanged", report["before"] == report["after"])
                check("pre-existing layer, selection, history and saved states unchanged", report["beforeInfo"] == report["afterInfo"])
                report["passed"] = True
    except Exception as error:
        report["passed"] = False
        report["error"] = repr(error)
        raise
    finally:
        report["endedEpoch"] = time.time()
        (output / "live-ownership.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
        print(json.dumps({k: report[k] for k in ("passed", "checks")}, ensure_ascii=True))


if __name__ == "__main__":
    asyncio.run(main())
