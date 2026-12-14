"""Real MCP-owned fixtures and actual frozen FillBar.TryPlace. No provider."""
from pathlib import Path
import json
import shutil
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
release = Path(sys.argv[1]).resolve()
out = Path(sys.argv[2]).resolve()
out.mkdir(parents=True, exist_ok=False)
for name in ("PSAIFill.exe", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll"):
    shutil.copy2(release / name, out / name)
refs = ["System.dll", "System.Core.dll", "System.Drawing.dll", "System.Windows.Forms.dll", "System.Web.Extensions.dll", str(out / "PSAIFill.exe")]
command = ["C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe", "/nologo", "/platform:x64", "/out:" + str(out / "PendingQueueLive.exe")]
result = subprocess.run(command + ["/r:" + name for name in refs] + [str(ROOT / "tests/PendingQueueLive.cs")], capture_output=True)
(out / "compile.log").write_bytes(result.stdout + result.stderr)
result.check_returncode()
python = Path("D:/AI-Fill-tools/photoshop-mcp/.venv/Scripts/python.exe")
result = subprocess.run([str(python), str(ROOT / "tests/verify_inactive_return_mcp.py"), str(out / "live"), str(release / "PSAIFill.exe"), str(out / "PendingQueueLive.exe")], capture_output=True, timeout=70)
(out / "mcp.log").write_bytes(result.stdout + result.stderr)
result.check_returncode()
evidence = json.loads((out / "live/evidence.json").read_text("utf8"))
production = json.loads((out / "live/production-report.json").read_text("utf8"))
assert evidence["originalDocumentsUnchanged"] and production["workingUnchanged"]
assert not production["hasWindowHandle"]
if "--baseline" in sys.argv:
    assert evidence["helperExit"] == 1 and not production["validLoaded"]
    assert len(production["polls"]) == 3
    print("CONFIRMED: frozen baseline starves valid image across three automatic host polls.")
else:
    assert evidence["helperExit"] == 0 and production["validLoaded"] and production["brokenRemainsPending"]
    assert len(production["polls"]) == 2
    print("PASS: actual automatic host queue loads second result; missing result retained; original documents unchanged.")
print("ARTIFACTS:", out)
