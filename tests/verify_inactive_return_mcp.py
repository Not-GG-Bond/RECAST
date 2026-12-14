"""Dedicated test docs only: stdio MCP identity checks and production return.

No provider, credentials, user-document writes or Photoshop restart.
"""
import asyncio
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import time

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client


async def main():
    folder = Path(sys.argv[1]).resolve()
    folder.mkdir(parents=True, exist_ok=False)
    assembly = Path(sys.argv[2]).resolve()
    report = {"startedEpoch": time.time(), "assembly": str(assembly),
              "assemblySha256": hashlib.sha256(assembly.read_bytes()).hexdigest(), "calls": []}
    parameters = StdioServerParameters(
        command=sys.executable, args=[r"D:\AI-Fill-tools\photoshop-mcp\server.py"],
        env={"PYTHONUTF8": "1", "PS_MCP_DATA_DIR": str(folder / "mcp-audit")})
    async with stdio_client(parameters) as (reader, writer):
        async with ClientSession(reader, writer, read_timeout_seconds=40) as session:
            await session.initialize()

            async def call(tool, **arguments):
                wire = (await session.call_tool(tool, arguments)).model_dump(mode="json", by_alias=True)
                if wire.get("isError"):
                    raise RuntimeError(str(wire.get("content")))
                data = wire.get("structuredContent")
                if data is None:
                    data = json.loads(next(x["text"] for x in wire["content"] if x["type"] == "text"))
                data = data.get("result", data)
                report["calls"].append({"tool": tool, "reply": data, "epoch": time.time()})
                (folder / "evidence.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), "utf8")
                if not data.get("ok"):
                    raise RuntimeError(str(data))
                return data["value"]

            before = await call("ps_list_documents")
            originals = [(d["id"], d["name"]) for d in before["documents"]]
            original = next((d for d in before["documents"] if d["active"]), None)
            report["originalBefore"] = [await call("ps_get_document_info", document_id=i, expected_name=n) for i, n in originals]
            owned = []
            try:
                for label in ("target A", "working B"):
                    d = await call("ps_create_document", name="AI Fill return MCP " + label + " " + str(int(time.time())), width=96, height=64)
                    owned.append({"document_id": d["id"], "expected_name": d["name"]})
                a, b = owned
                report["fixtures"] = {"a": a, "b": b}
                report["inactiveReads"] = await call("ps_execute_script", **a, script="""
var out={active:app.activeDocument.id,target:doc.id};
try{out.layer=doc.activeLayer.id;}catch(e){out.layerError=String(e);}
try{out.channels=doc.activeChannels.length;}catch(e){out.channelsError=String(e);}
try{out.width=doc.width.as('px');out.height=doc.height.as('px');}catch(e){out.sizeError=String(e);}
return out;
""")
                if len(sys.argv) > 3:
                    # Already-compiled helper invokes the exact frozen production
                    # methods, never Main/FillBar or a substitute script boundary.
                    inputs = folder / "inputs.json"
                    inputs.write_text(json.dumps({"a": a, "b": b, "folder": str(folder)}), "utf8")
                    run = await asyncio.create_subprocess_exec(sys.argv[3], str(inputs), stdout=asyncio.subprocess.PIPE, stderr=asyncio.subprocess.PIPE,
                        env=dict(os.environ, PSAICANVAS_DATA_DIR=str(folder / "isolated-profile")))
                    stdout, stderr = await run.communicate()
                    (folder / "production.log").write_bytes(stdout + stderr)
                    report["helperExit"] = run.returncode
                report["fixtureAfter"] = [await call("ps_get_document_info", **x) for x in owned]
            finally:
                for d in reversed(owned):
                    await call("ps_close_test_document", **d)
                if original:
                    await call("ps_activate_document", document_id=original["id"], expected_name=original["name"])
                report["originalAfter"] = [await call("ps_get_document_info", document_id=i, expected_name=n) for i, n in originals]
                report["originalDocumentsUnchanged"] = report["originalBefore"] == report["originalAfter"]
                report["finishedEpoch"] = time.time()
                (folder / "evidence.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), "utf8")
    print(json.dumps({"folder": str(folder), "inactiveReads": report.get("inactiveReads"), "originalDocumentsUnchanged": report.get("originalDocumentsUnchanged"), "helperExit": report.get("helperExit")}, ensure_ascii=False))


if __name__ == "__main__":
    asyncio.run(main())
