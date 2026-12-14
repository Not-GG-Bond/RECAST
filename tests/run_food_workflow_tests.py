"""Pure portable food policy tests; no Photoshop or provider calls."""
print('SKIP: the food-retouch skill was removed; its historical policy fixtures are retained for reference only.')
raise SystemExit(0)

from pathlib import Path
import hashlib
import json
import shutil
import subprocess
import uuid

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'test-results' / ('food-policy-' + uuid.uuid4().hex[:8])
OUT.mkdir()
food = ROOT / 'presets/food'
definition = json.loads((food / 'workflow.json').read_text('utf-8'))
assert hashlib.sha256((food / 'SKILL.md').read_bytes()).hexdigest() == definition['sourceSha256']
shutil.copytree(food, OUT / 'presets/food')
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Net.Http.dll', 'System.Web.Extensions.dll']
exe = OUT / 'FoodWorkflowTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe', '/nologo', '/platform:x64', '/out:' + str(exe)] + ['/r:' + value for value in refs] + [str(ROOT / 'host' / name) for name in ('ApiClient.cs', 'ModelCatalog.cs', 'GenerationPlan.cs', 'FoodWorkflow.cs')] + [str(ROOT / 'tests/FoodWorkflowTests.cs')], check=True)
subprocess.run([str(exe)], check=True, timeout=20)
print('Artifacts: ' + str(OUT))
