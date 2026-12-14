"""Reproduce completed-card composition in a hidden WebView on a private desktop."""
from pathlib import Path
import base64,json,os,shutil,sys
import run_prompt_corner_review as fixture
ROOT=Path(__file__).resolve().parents[1]
fixture.OUT=ROOT/'test-results/flowith-hidden-compose'
fixture.OUT.mkdir(parents=True,exist_ok=True)
APP=fixture.OUT/'app';APP.mkdir(exist_ok=True)
shutil.copytree(ROOT/'dist/AI-Fill/web',APP/'web',dirs_exist_ok=True)
shutil.copy2(ROOT/'dist/AI-Fill/PSAIFill.exe',APP/'PSAIFill.exe')
profile=Path(os.environ['LOCALAPPDATA'])/'PSAIFill'
job=json.loads((profile/'flowith-jobs/d52be4ecc228474d90ad49684ec43ded/job.json').read_text('utf-8-sig'))
delivery=job['delivery']
raw=ROOT/'test-results/flowith-service-03103-recovery-check/roundtrip/original-card.jpeg'
payload={'image':'data:image/jpeg;base64,'+base64.b64encode(raw.read_bytes()).decode('ascii'),'reference':delivery['reference'],'plan':json.loads(delivery['plan'])}
(APP/'web/flowith-compose-fixture.json').write_text(json.dumps(payload),encoding='utf-8')
message={'normalizeId':'recover-fixture','operation':'compose','images':[payload['image']],'reference':payload['reference'],'mask':delivery['mask'],'plan':payload['plan'],'width':payload['plan']['width'],'height':payload['plan']['height'],'autoExpand':delivery['expanding'],'fullImage':delivery['fullImage']}
(APP/'web/flowith-compose-message.json').write_text(json.dumps(message),encoding='utf-8')
fixture.AUDIT=r'''
        await Navigate("index.html");await Until("window.aiFillChannelBridge");
        await Eval("window.composeFixture="+File.ReadAllText(Path.Combine(root,"web","flowith-compose-fixture.json"))+";");
        Hide();await Task.Delay(300);
        await Eval(@"window.hiddenCompose={};(async()=>{try{
          const f=window.composeFixture;
          hiddenCompose.phase='load-start';
          const load=src=>new Promise((resolve,reject)=>{const i=new Image();i.onload=()=>resolve(i);i.onerror=()=>reject(Error('image onload failed'));i.src=src;});
          const image=await load(f.image),reference=await load(f.reference);hiddenCompose.phase='source-loaded';
          const decodeProbe=new Image();decodeProbe.src='user-color-v1.png';decodeProbe.decode().then(()=>hiddenCompose.decodeDone=true).catch(e=>hiddenCompose.decodeError=String(e));
          const presetProbe=await load('user-color-v1.png');hiddenCompose.presetOnload=presetProbe.naturalWidth===4096;
          hiddenCompose.phase='compose-start';
          const result=await composePatch(image,null,reference,f.plan,{fullImage:true,autoExpand:false});
          hiddenCompose.width=result.width;hiddenCompose.height=result.height;hiddenCompose.png=result.image?.startsWith('data:image/png;base64,');hiddenCompose.phase='complete';
        }catch(e){hiddenCompose.error=String(e);}})();");
        await Task.Delay(5000);
        string first=await Eval("JSON.stringify(hiddenCompose)");Console.WriteLine("HIDDEN "+first);
        File.WriteAllText(Path.Combine(root,"test-results","hidden-state.json"),first);
        if(await Eval("hiddenCompose.phase==='complete'")!="true"){
          Show();await Task.Delay(400);
          for(int i=0;i<80&&await Eval("hiddenCompose.phase==='complete'")!="true";i++)await Task.Delay(100);
          Console.WriteLine("AFTER PRIVATE-DESKTOP SHOW "+await Eval("JSON.stringify(hiddenCompose)"));
          Check(false,"Hidden background composition must complete without showing its window");
        }
        Check(await Eval("hiddenCompose.width===1024&&hiddenCompose.height===1024&&hiddenCompose.png===true")=="true","Downloaded original JPEG becomes PNG through hidden full-image production compose");
        Check(await Eval("uiErrors.length===0")=="true","No hidden composition script errors");
        web.CoreWebView2.PostWebMessageAsJson(File.ReadAllText(Path.Combine(root,"web","flowith-compose-message.json")));
        for(int i=0;i<100&&!normalizedDone;i++)await Task.Delay(100);
        Check(normalizedDone&&normalizedError=="","Production normalize message ACK completes while hidden: "+normalizedError);
    }
}
'''
def transform(source):
    source=source.replace('    async void Message(', '    bool normalizedDone;string normalizedError="";\n    async void Message(')
    source=source.replace('        if(command=="cancel")stopRequests++;','        if(command=="normalized"){var d=(System.Collections.Generic.Dictionary<string,object>)msg["data"];normalizedDone=true;normalizedError=Json.Str(d,"error");}\n        if(command=="cancel")stopRequests++;')
    return source
if __name__=='__main__':fixture.run('flowith-hidden-compose',APP,transform)
