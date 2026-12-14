"""Reproduce completed-card composition in a hidden WebView on a private desktop."""
from pathlib import Path
import base64,json,os,shutil,sys
import run_prompt_corner_review as fixture
ROOT=Path(__file__).resolve().parents[1]
fixture.OUT=ROOT/'test-results/flowith-minimized-compose'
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
        var parent=new Form{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-32000,-32000),Size=new Size(1800,900)};
        parent.Show();
        var hostType=typeof(PSAICanvas.FillBar).Assembly.GetType("PSAICanvas.PhotoshopPanelHost");
        var attach=hostType.GetMethod("Attach",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
        Check((bool)attach.Invoke(null,new object[]{Handle,parent.Handle}),"Fixture uses the actual production child-window attachment");
        parent.WindowState=FormWindowState.Minimized;Hide();await Task.Delay(300);
        await Eval("window.decodeProbeState={};const probe=new Image();probe.onload=()=>decodeProbeState.loaded=true;probe.src='user-color-v1.png';probe.decode().then(()=>decodeProbeState.decoded=true).catch(e=>decodeProbeState.error=String(e));");
        web.CoreWebView2.PostWebMessageAsJson(File.ReadAllText(Path.Combine(root,"web","flowith-compose-message.json")));
        for(int i=0;i<100&&!normalizedDone;i++)await Task.Delay(100);
        Console.WriteLine("MINIMIZED PARENT "+await Eval("JSON.stringify(decodeProbeState)"));
        Console.WriteLine("COMPOSE ACK "+normalizedDone+" "+normalizedError);
        parent.Close();
        Check(normalizedDone&&normalizedError=="","Cold production normalize ACK completes with a minimized native parent");
    }
}
'''

def transform(source):
    source=source.replace('    async void Message(', '    bool normalizedDone;string normalizedError="";\n    async void Message(')
    source=source.replace('        if(command=="cancel")stopRequests++;','        if(command=="normalized"){var d=(System.Collections.Generic.Dictionary<string,object>)msg["data"];normalizedDone=true;normalizedError=Json.Str(d,"error");}\n        if(command=="cancel")stopRequests++;')
    return source
if __name__=='__main__':fixture.run('flowith-minimized-compose',APP,transform)
