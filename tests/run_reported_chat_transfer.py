"""Replay the reported stored reply with private copies; never save production chat or call Codex/AI APIs."""
from pathlib import Path
import json
import os
import shutil
import subprocess
import uuid

root=Path(__file__).resolve().parents[1]
profile=Path(os.environ['LOCALAPPDATA'])/'PSAIFill'
out=root/'test-results'/('reported-chat-'+uuid.uuid4().hex[:8])
out.mkdir()
snapshot=json.loads((profile/'chat.json').read_text('utf-8-sig'))
reported=json.loads((root/'test-results/0365-reported-chat.json').read_text('utf-8'))
message_id=reported[-1]['id']
index=next(i for i,m in enumerate(snapshot['messages']) if m['id']==message_id)
source=next(m for m in reversed(snapshot['messages'][:index]) if m['role']=='user' and m.get('imageFiles'))
assert len(source['imageFiles'])==4
fixture=out/'profile'
(fixture/'chat-attachments').mkdir(parents=True)
(fixture/'chat.json').write_text(json.dumps(snapshot,ensure_ascii=False),encoding='utf-8')
for name in source['imageFiles'][:3]:
    assert Path(name).name==name and ':' not in name
    shutil.copy2(profile/'chat-attachments'/name,fixture/'chat-attachments'/name)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll','Microsoft.CSharp.dll']
for name in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll'):
    shutil.copy2(root/'.deps/webview2/lib/net462'/name,out/name)
    refs.append(str(out/name))
exe=out/'ReportedChatTransferTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:ReportedChatTransferTests','/out:'+str(exe)]+['/r:'+ref for ref in refs]+[str(p) for p in (root/'host').glob('*.cs')]+[str(root/'tests/ReportedChatTransferTests.cs')],check=True)
subprocess.run([str(exe),str(fixture),message_id],check=True,timeout=15)
print('Artifacts:',out)
