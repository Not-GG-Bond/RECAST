"""One bounded production placement review; MCP owns/closes only fresh test docs."""
from pathlib import Path
import asyncio, hashlib, json, os, shutil, subprocess, sys, time
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

ROOT=Path(__file__).resolve().parents[1]
RELEASE=Path(sys.argv[1]).resolve()
OUT=Path(sys.argv[2]).resolve()
BASELINE='--baseline' in sys.argv[3:]
OUT.mkdir(parents=True,exist_ok=False)
shutil.copy2(RELEASE/'PSAIFill.exe',OUT/'PSAIFill.exe')
exe=OUT/'BatchBindingRetryLive.exe'
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll',str(OUT/'PSAIFill.exe')]
r=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe),*['/r:'+x for x in refs],str(ROOT/'tests/BatchBindingRetryLive.cs')],capture_output=True)
(OUT/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()

async def main():
    report={'started':time.time(),'baseline':BASELINE,'assemblySha256':hashlib.sha256((RELEASE/'PSAIFill.exe').read_bytes()).hexdigest(),'testInputs':{n:hashlib.sha256((ROOT/'tests'/n).read_bytes()).hexdigest() for n in ['BatchBindingRetryLive.cs','run_batch_binding_retry_live.py']},'calls':[]}
    def save():(OUT/'evidence.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),'utf8')
    params=StdioServerParameters(command=sys.executable,args=['D:/AI-Fill-tools/photoshop-mcp/server.py'],env={'PYTHONUTF8':'1','PS_MCP_DATA_DIR':str(OUT/'mcp-audit')})
    async with stdio_client(params) as (reader,writer):
      async with ClientSession(reader,writer,read_timeout_seconds=45) as session:
        await session.initialize()
        async def call(tool,**args):
            wire=(await session.call_tool(tool,args)).model_dump(mode='json',by_alias=True)
            data=wire.get('structuredContent')
            if data is None:data=json.loads(next(x['text'] for x in wire['content'] if x['type']=='text'))
            data=data.get('result',data);report['calls'].append({'tool':tool,'reply':data,'epoch':time.time()});save()
            if wire.get('isError') or not data.get('ok'):raise RuntimeError(str(data))
            return data['value']
        docs=(await call('ps_list_documents'))['documents']
        original=next((d for d in docs if d['active']),None)
        report['originalBefore']=[await call('ps_get_document_info',document_id=d['id'],expected_name=d['name']) for d in docs]
        owned=[]
        try:
            for label in ['A','B']:
                d=await call('ps_create_document',name='MCP batch retry '+label+' '+str(int(time.time())),width=96,height=80,resolution=72)
                owned.append({'document_id':d['id'],'expected_name':d['name']})
            report['owned']=owned;save()
            inputs=OUT/'inputs.json';inputs.write_text(json.dumps({'a':owned[0],'b':owned[1],'baseline':BASELINE}),'utf8')
            process=await asyncio.create_subprocess_exec(str(exe),str(inputs),stdout=asyncio.subprocess.PIPE,stderr=asyncio.subprocess.PIPE,env=dict(os.environ,PSAICANVAS_DATA_DIR=str(OUT/'isolated-profile'),PSAIFILL_STARTUP_MODE='bridge'))
            stdout,stderr=await process.communicate();(OUT/'production.log').write_bytes(stdout+stderr);report['helperExit']=process.returncode
        finally:
            for d in reversed(owned):await call('ps_close_test_document',**d)
            if original:await call('ps_activate_document',document_id=original['id'],expected_name=original['name'])
            report['originalAfter']=[await call('ps_get_document_info',document_id=d['id'],expected_name=d['name']) for d in docs]
            report['originalDocumentsUnchanged']=report['originalBefore']==report['originalAfter'];report['finished']=time.time();save()
    assert report['helperExit']==0,(OUT/'production.log').read_text('utf-8-sig')
    assert report['originalDocumentsUnchanged']
    print((OUT/'production.log').read_text('utf-8-sig'))
    print('PASS: original documents unchanged; only MCP-owned docs closed:',OUT)

asyncio.run(main())
