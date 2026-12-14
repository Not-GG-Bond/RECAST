"""Exercise actual MCP stdio -> COM -> Photoshop on one disposable test only."""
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
    report = {"startedEpoch": time.time(), "checks": [], "serverSourceSha256": hashlib.sha256(Path(__file__).with_name("server.py").read_bytes()).hexdigest()}
    parameters = StdioServerParameters(command=sys.executable, args=[str(Path(__file__).with_name("server.py"))], env={"PYTHONUTF8": "1", "PS_MCP_DATA_DIR": str(output / "audit")})
    try:
        async with stdio_client(parameters) as (read_stream, write_stream):
            async with ClientSession(read_stream, write_stream, read_timeout_seconds=30) as session:
                hello = await session.initialize()
                report["serverInfo"] = hello.model_dump(mode="json", by_alias=True)["serverInfo"]
                tools = await session.list_tools()
                report["tools"] = [t.name for t in tools.tools]

                def check(name, value):
                    report["checks"].append({"name": name, "passed": bool(value)})
                    assert value, name

                async def call(tool_name, **arguments):
                    result = await session.call_tool(tool_name, arguments)
                    wire = result.model_dump(mode="json", by_alias=True)
                    if wire.get("isError"):
                        raise RuntimeError(str(wire["content"]))
                    if wire.get("structuredContent") is not None:
                        data = wire["structuredContent"]
                    else:
                        data = json.loads(next(c["text"] for c in wire["content"] if c["type"] == "text"))
                    if "result" in data and isinstance(data["result"], dict):
                        data = data["result"]
                    return data

                report["status"] = await call("ps_status")
                check("MCP connected to existing Photoshop", report["status"]["ok"])
                before = await call("ps_list_documents")
                check("document list readable", before["ok"])
                report["before"] = before["value"]
                original = next((d for d in before["value"]["documents"] if d["active"]), None)
                identities = [(d["id"], d["name"]) for d in before["value"]["documents"]]
                report["beforeDocumentInfo"] = []
                for doc_id, doc_name in identities:
                    report["beforeDocumentInfo"].append(await call("ps_get_document_info", document_id=doc_id, expected_name=doc_name))
                created = None
                try:
                    created = await call("ps_create_document", name="MCP 专用测试 " + str(int(time.time())), width=64, height=48, resolution=72)
                    check("test document created", created["ok"])
                    doc_id, doc_name = created["value"]["id"], created["value"]["name"]
                    args = {"document_id": doc_id, "expected_name": doc_name}
                    layer = await call("ps_create_layer", **args, name="MCP red patch")
                    check("pixel layer created", layer["ok"])
                    check("zero-feather selection", (await call("ps_select_rectangle", **args, left=8, top=10, right=24, bottom=22, feather=0))["ok"])
                    check("exact layer fill", (await call("ps_fill_selection", **args, layer_id=layer["value"]["layerId"], color="#E62846"))["ok"])
                    check("selection cancelled", (await call("ps_deselect", **args))["ok"])
                    check("layer metadata", (await call("ps_set_layer", **args, layer_id=layer["value"]["layerId"], name="MCP verified patch", opacity=100, visible=True))["ok"])
                    export = await call("ps_export_png", **args, output_path=str(output / "test-full-size.png"))
                    report["export"] = export
                    check("full-size PNG exported", export["ok"] and Path(export["value"]["path"]).is_file())
                    wrong = await call("ps_create_layer", document_id=doc_id, expected_name=doc_name + " wrong", name="MUST NOT EXIST")
                    check("wrong document identity rejected", not wrong["ok"])
                    script = await call("ps_execute_script", **args, script="return {id:doc.id,name:doc.name,layers:doc.layers.length};")
                    check("script tool targets verified document", script["ok"] and script["value"]["id"] == doc_id and script["value"]["layers"] == 2)
                    if original:
                        restored = await call("ps_activate_document", document_id=original["id"], expected_name=original["name"])
                        check("original active document restored", restored["ok"])
                        inactive = await call("ps_get_document_info", **args)
                        check("inactive test document readable", inactive["ok"] and not inactive["value"]["active"])
                finally:
                    if created and created.get("ok"):
                        report["close"] = await call("ps_close_test_document", document_id=created["value"]["id"], expected_name=created["value"]["name"])
                        check("only owned test document closed", report["close"]["ok"])
                    if original:
                        await call("ps_activate_document", document_id=original["id"], expected_name=original["name"])
                after = await call("ps_list_documents")
                report["after"] = after["value"]
                check("all pre-existing documents retained", before["value"] == after["value"])
                info_after = []
                for doc_id, doc_name in identities:
                    info_after.append(await call("ps_get_document_info", document_id=doc_id, expected_name=doc_name))
                report["afterDocumentInfo"] = info_after
                check("pre-existing layer/selection/history/saved states unchanged", [d.get("value") for d in report["beforeDocumentInfo"]] == [d.get("value") for d in info_after])
                report["passed"] = True
    except Exception as error:
        report["passed"] = False
        report["error"] = repr(error)
        raise
    finally:
        report["finishedEpoch"] = time.time()
        (output / "live-mcp-report.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
        print(json.dumps({"passed": report.get("passed"), "checks": report["checks"], "error": report.get("error"), "report": str(output / "live-mcp-report.json")}, ensure_ascii=True))


if __name__ == "__main__":
    asyncio.run(main())
