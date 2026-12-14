"""Use frozen production methods + packaged Canvas and MCP-owned test docs only."""
from pathlib import Path
import asyncio
import hashlib
import json
import os
import shutil
import subprocess
import sys
import time
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

ROOT=Path(__file__).resolve().parents[1]
RELEASE=Path(sys.argv[1]).resolve()
OUT=Path(sys.argv[2]).resolve()
PROFILE=sys.argv[3] if len(sys.argv)>3 else 'srgb'
if PROFILE not in ('srgb','adobe-rgb','untagged'): raise ValueError('Unknown profile')
SELECTION=sys.argv[4] if len(sys.argv)>4 else 'rectangle'
if SELECTION not in ('rectangle','stepped-hole'): raise ValueError('Unknown selection fixture')
PIXEL_PYTHON=shutil.which('python')
subprocess.run([PIXEL_PYTHON,'-c','import PIL,numpy'],check=True)
OUT.mkdir(parents=True,exist_ok=False)
for name in ['PSAIFill.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll']:
    shutil.copy2(RELEASE/name,OUT/name)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll',*[str(OUT/n) for n in ['PSAIFill.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']]]
exe=OUT/'ReturnPixelChainLive.exe'
compiled=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe),*['/r:'+r for r in refs],str(ROOT/'tests/ReturnPixelChainLive.cs')],capture_output=True)
(OUT/'compile.log').write_bytes(compiled.stdout+compiled.stderr)
compiled.check_returncode()

async def main():
    report={'started':time.time(),'profile':PROFILE,'selection':SELECTION,'release':str(RELEASE),'assemblySha256':hashlib.sha256((RELEASE/'PSAIFill.exe').read_bytes()).hexdigest(),'testInputs':{n:hashlib.sha256((ROOT/'tests'/n).read_bytes()).hexdigest() for n in ['ReturnPixelChainLive.cs','run_return_pixel_chain_live.py','check_return_pixel_chain.py']},'calls':[]}
    def record(): (OUT/'evidence.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),'utf8')
    parameters=StdioServerParameters(command=sys.executable,args=['D:/AI-Fill-tools/photoshop-mcp/server.py'],env={'PYTHONUTF8':'1','PS_MCP_DATA_DIR':str(OUT/'mcp-audit')})
    async with stdio_client(parameters) as (reader,writer):
      async with ClientSession(reader,writer,read_timeout_seconds=45) as session:
        await session.initialize()
        async def call(tool,**args):
            wire=(await session.call_tool(tool,args)).model_dump(mode='json',by_alias=True)
            data=wire.get('structuredContent')
            if data is None: data=json.loads(next(x['text'] for x in wire['content'] if x['type']=='text'))
            data=data.get('result',data)
            report['calls'].append({'tool':tool,'reply':data,'epoch':time.time()});record()
            if wire.get('isError') or not data.get('ok'): raise RuntimeError(str(data))
            return data['value']
        docs=(await call('ps_list_documents'))['documents']
        original=next((d for d in docs if d['active']),None)
        report['originalBefore']=[await call('ps_get_document_info',document_id=d['id'],expected_name=d['name']) for d in docs]
        owned=[]
        try:
            for suffix in ['target A','working B']:
                d=await call('ps_create_document',name='MCP pixel chain '+suffix+' '+str(int(time.time())),width=512,height=384,resolution=300)
                owned.append({'document_id':d['id'],'expected_name':d['name']})
            report['owned']=owned;record()
            inputs=OUT/'inputs.json';inputs.write_text(json.dumps({'a':owned[0],'b':owned[1],'folder':str(OUT),'profile':PROFILE,'selection':SELECTION}),'utf8')
            process=await asyncio.create_subprocess_exec(str(exe),str(inputs),str(RELEASE),stdout=asyncio.subprocess.PIPE,stderr=asyncio.subprocess.PIPE,env=dict(os.environ,PSAICANVAS_DATA_DIR=str(OUT/'isolated-profile'),PSAIFILL_STARTUP_MODE='bridge'))
            # A timeout is not retried or force-killed during an uncertain COM write.
            stdout,stderr=await process.communicate()
            (OUT/'production.log').write_bytes(stdout+stderr)
            report['helperExit']=process.returncode
            report['fixtureAfter']=[await call('ps_get_document_info',**d) for d in owned]
        finally:
            for d in reversed(owned): await call('ps_close_test_document',**d)
            if original: await call('ps_activate_document',document_id=original['id'],expected_name=original['name'])
            report['originalAfter']=[await call('ps_get_document_info',document_id=d['id'],expected_name=d['name']) for d in docs]
            report['originalDocumentsUnchanged']=report['originalBefore']==report['originalAfter'];report['finished']=time.time();record()
    assert report['helperExit']==0, (OUT/'production.log').read_text('utf8')
    assert report['originalDocumentsUnchanged']
    pixels=subprocess.run([PIXEL_PYTHON,str(ROOT/'tests/check_return_pixel_chain.py'),str(OUT)],capture_output=True)
    (OUT/'pixel-check.log').write_bytes(pixels.stdout+pixels.stderr)
    pixels.check_returncode()
    print('PASS: actual capture/Canvas/shared-PSD return; original documents unchanged. Artifacts:',OUT)

asyncio.run(main())
