"""Exercise one-shot expansion using actual packaged WebView code and a local mock.

No paid generation, Photoshop scripting, clipboard writes or user desktop input.
"""
from pathlib import Path
import subprocess
import run_prompt_corner_review as fixture

ROOT = Path(__file__).resolve().parents[1]
fixture.OUT = ROOT/'test-results/0397-smart-outpaint'
fixture.OUT.mkdir(parents=True,exist_ok=True)
fixture.AUDIT = r'''
        restoredPrompt="增加鸡蛋 @参考图999 （参考图已移除）";
        string image;using(var bitmap=new Bitmap(8,8))using(var stream=new MemoryStream()){bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);image="data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());}
        restoredReferences=new object[]{new{name="Keep reference",dataUrl=image,role="auto",note="keep note",mentionId=1,source="upload",width=8,height=8,bytes=100}};
        await Navigate("index.html");await Until("window.aiFillSmartOutpaint && !window.aiFillSmartOutpaint.blocked() && document.querySelectorAll('.reference-card').length===1");
        restFullSize=new Size(820,264);ClientSize=new Size(500,40);web.CoreWebView2.PostWebMessageAsJson("{\"taskbarResting\":true}");await Until("window.aiFillResting.active()");
        await Assert("document.getElementById('resting-chat').title==='智能扩图' && document.getElementById('resting-chat').getAttribute('aria-label')==='智能扩图' && document.getElementById('resting-chat').dataset.symbol==='expand' && !document.getElementById('resting-chat').hasAttribute('aria-pressed')","Compact shortcut has expansion icon, accessible label and no chat toggle semantics");
        await Eval("document.getElementById('count').value='1';document.getElementById('count').dataset.countExplicit='true';window.draftBefore=JSON.stringify({...aiFillUpdateSnapshot(),busy:false});document.getElementById('resting-chat').click();document.getElementById('resting-chat').click();document.getElementById('generate').click();");
        await Until("!window.aiFillSmartOutpaint.blocked()");
        Check(smartRequests==1 && skillRequest!=null && Json.Str(skillRequest,"prompt").StartsWith("智能扩图：") && !Json.Str(skillRequest,"prompt").Contains("草稿") && Json.Str(skillRequest,"mode")=="expand" && Json.Str(skillRequest,"promptMode")=="direct" && Json.Bool(skillRequest,"smartOutpaint") && Json.Bool(skillRequest,"countExplicit") && Convert.ToInt32(skillRequest["count"])==3 && !skillRequest.ContainsKey("workflow") && ((System.Collections.IList)skillRequest["references"]).Count==1,"Smart expansion uses its isolated prompt and always requests three images even when the ordinary draft explicitly says one");
        Check(lastNormalized!=null && !lastNormalized.ContainsKey("error") && Json.Bool((System.Collections.Generic.Dictionary<string,object>)lastNormalized["context"],"isEdgeFill") && Json.Bool((System.Collections.Generic.Dictionary<string,object>)lastNormalized["context"],"smartOutpaint") && Convert.ToDouble(((System.Collections.Generic.Dictionary<string,object>)lastNormalized["context"])["overlapFraction"])==0,"Smart expansion uses alpha-protected source and zero inward overlap");
        var protectedMask=Convert.FromBase64String(Json.Str(lastNormalized,"mask").Substring(Json.Str(lastNormalized,"mask").IndexOf(',')+1));
        using(var maskStream=new MemoryStream(protectedMask))using(var bitmap=new Bitmap(maskStream))Check(bitmap.GetPixel(19,40).A==0 && bitmap.GetPixel(20,40).A==255 && bitmap.GetPixel(99,40).A==255,"Shared mask protects every nontransparent source pixel and exposes only actual transparency");
        await Assert("JSON.stringify({...aiFillUpdateSnapshot(),busy:false})===draftBefore","Success preserves draft, reference order, settings, count and mode");
        await Assert("!document.getElementById('generate').hidden && document.getElementById('cancel').hidden && !document.getElementById('indicator').classList.contains('busy') && !document.getElementById('model').disabled && !document.getElementById('resolution').disabled && !document.getElementById('mode').disabled","Success ACK after the terminal host status restores generate, hides stop and unlocks controls");
        await Capture("compact-smart-outpaint");
        await Eval("document.getElementById('prompt').value='';window.draftBefore=JSON.stringify({...aiFillUpdateSnapshot(),busy:false});document.getElementById('resting-chat').click();");await Until("!window.aiFillSmartOutpaint.blocked()");
        Check(smartRequests==2 && Json.Str(skillRequest,"prompt").StartsWith("智能扩图：") && Convert.ToInt32(skillRequest["count"])==3,"Empty draft also expands with the private prompt and three results");
        await Assert("JSON.stringify({...aiFillUpdateSnapshot(),busy:false})===draftBefore","Empty draft remains empty");
        foreach(string target in new[]{"opaque","interior","full-image"}){
          targetKind=target;await Eval("document.getElementById('prompt').value='保留这条草稿';window.draftBefore=JSON.stringify({...aiFillUpdateSnapshot(),busy:false});document.getElementById('resting-chat').click();");await Until("!window.aiFillSmartOutpaint.blocked()");
          Check(lastNormalized.ContainsKey("error") && Json.Str(lastNormalized,"error").Contains("未找到可扩图"),target+" is rejected before the mock paid boundary");
          await Assert("document.getElementById('status').textContent.includes('未找到可扩图') && JSON.stringify({...aiFillUpdateSnapshot(),busy:false})===draftBefore","Invalid target explains the problem and retains draft/settings");
        }
        targetKind="edge-selection";await Eval("document.getElementById('resting-chat').click();");await Until("!window.aiFillSmartOutpaint.blocked()");
        Check(!lastNormalized.ContainsKey("error"),"Opaque selected full-edge strip remains a valid expansion target");
        targetKind="transparent";failNext=true;await Eval("window.draftBefore=JSON.stringify({...aiFillUpdateSnapshot(),busy:false});document.getElementById('resting-chat').click();");await Until("!window.aiFillSmartOutpaint.blocked()");
        await Assert("document.getElementById('status').textContent.includes('模拟 API 失败') && JSON.stringify({...aiFillUpdateSnapshot(),busy:false})===draftBefore","API failure unlocks shortcut and preserves original draft");
        await Assert("!document.getElementById('generate').hidden && document.getElementById('cancel').hidden && !document.getElementById('indicator').classList.contains('busy') && !document.getElementById('model').disabled && !document.getElementById('resolution').disabled && !document.getElementById('mode').disabled","Failure ACK after the terminal host status restores task controls");
        holdNext=true;await Eval("document.getElementById('resting-chat').click();");await Until("!document.getElementById('cancel').hidden");await Task.Delay(180);
        int beforeCancel=smartRequests;await Eval("document.getElementById('resting-chat').click();document.getElementById('generate').click();");await Task.Delay(50);
        Check(smartRequests==beforeCancel,"In-flight guard blocks rapid duplicate and normal generation even after transient idle status");
        await Capture("compact-smart-outpaint-busy");
        await Eval("document.getElementById('cancel').click();");await Until("!window.aiFillSmartOutpaint.blocked()");
        await Assert("document.getElementById('status').textContent.includes('已停止') && JSON.stringify({...aiFillUpdateSnapshot(),busy:false})===draftBefore && !document.getElementById('resting-chat').disabled","Stop cancels the pending shortcut and preserves draft; retry is available");
        await Assert("!document.getElementById('generate').hidden && document.getElementById('cancel').hidden && !document.getElementById('indicator').classList.contains('busy') && !document.getElementById('model').disabled && !document.getElementById('resolution').disabled && !document.getElementById('mode').disabled","Cancel ACK after the terminal host status restores task controls");
        int blockedCount=smartRequests;web.CoreWebView2.PostWebMessageAsJson("{\"status\":\"普通任务生成中\",\"busy\":true}");await Until("document.getElementById('resting-chat').disabled");await Eval("document.getElementById('resting-chat').click();");await Task.Delay(50);Check(smartRequests==blockedCount,"Existing ordinary generation disables expansion");web.CoreWebView2.PostWebMessageAsJson("{\"status\":\"就绪\",\"busy\":false}");await Until("!window.aiFillSmartOutpaint.blocked()");
        ClientSize=new Size(820,264);web.CoreWebView2.PostWebMessageAsJson("{\"taskbarResting\":false}");await Until("!window.aiFillResting.active()");
        await Eval("document.getElementById('promptMode').value='codex';document.getElementById('promptMode').dispatchEvent(new Event('change',{bubbles:true}));document.getElementById('generate').click();");await Until("!window.aiFillSmartOutpaint.blocked()");
        Check(Json.Str(skillRequest,"prompt")=="保留这条草稿" && Json.Str(skillRequest,"promptMode")=="codex" && Json.Str(skillRequest,"mode")=="auto","Ordinary generation still uses its own draft and selected intelligent mode");
        int chatBefore=chatOpenRequests;await Eval("document.getElementById('chat-open').click();");await Task.Delay(150);Check(chatOpenRequests==chatBefore+1,"Expanded chat entry still opens the original chat");
        await Assert("getComputedStyle(document.querySelector('.composer-editor')).borderRadius==='14px' && uiErrors.length===0","14px corner patch is retained, with no page errors");

        await Assert("!window.aiFillSmartOutpaint.blocked()","Recovered compose starts without an in-flight shortcut lock");
        string recoveredSource,recoveredMask,recoveredRaw;
        using(var bitmap=new Bitmap(100,80))using(var g=Graphics.FromImage(bitmap))using(var stream=new MemoryStream()){
          g.FillRectangle(Brushes.SteelBlue,20,0,80,80);bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);recoveredSource="data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());
        }
        using(var bitmap=new Bitmap(100,80))using(var g=Graphics.FromImage(bitmap))using(var stream=new MemoryStream()){
          g.FillRectangle(Brushes.White,20,0,80,80);bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);recoveredMask="data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());
        }
        using(var bitmap=new Bitmap(200,160))using(var g=Graphics.FromImage(bitmap))using(var stream=new MemoryStream()){
          g.Clear(Color.SteelBlue);bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);recoveredRaw="data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());
        }
        normalizedReady=new TaskCompletionSource<System.Collections.Generic.Dictionary<string,object>>();
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{normalizeId="restarted-compose",operation="compose",images=new[]{recoveredRaw},mask=recoveredMask,reference=recoveredSource,width=100,height=80,autoExpand=true,fullImage=false,plan=new{width=100,height=80,paddedWidth=100,paddedHeight=80,left=0,top=0,outpaintOverlap=0,smartOutpaint=true}}));
        var recoveredCompose=await normalizedReady.Task;
        Check(!recoveredCompose.ContainsKey("error"),"Restart recovery compose accepts the persisted plan.smartOutpaint without a local task flag");
        var recoveredImages=(System.Collections.IList)recoveredCompose["images"];var recoveredCorrection=(System.Collections.Generic.Dictionary<string,object>)((System.Collections.IList)recoveredCompose["corrections"])[0];
        var recoveredBleed=(System.Collections.Generic.Dictionary<string,object>)recoveredCorrection["bleed"];int bx=Convert.ToInt32(recoveredBleed["nativeX"]),by=Convert.ToInt32(recoveredBleed["nativeY"]);
        string composedData=Convert.ToString(recoveredImages[0]);using(var bytes=new MemoryStream(Convert.FromBase64String(composedData.Substring(composedData.IndexOf(',')+1))))using(var bitmap=new Bitmap(bytes)){
          Check(bitmap.Width==100+2*bx && bitmap.Height==80+2*by,"Restarted smart expansion uses document-pixel grid, not 200px model metadata");
          using(var final=new Bitmap(100,80))using(var g=Graphics.FromImage(final))using(var originalBytes=new MemoryStream(Convert.FromBase64String(recoveredSource.Substring(recoveredSource.IndexOf(',')+1))))using(var original=new Bitmap(originalBytes)){
            g.DrawImageUnscaled(original,0,0);g.DrawImageUnscaled(bitmap,-bx,-by);
            bool exact=true;for(int y=0;y<80;y++)for(int x=0;x<100;x++){var pixel=final.GetPixel(x,y);if(pixel.A!=255 || x>=20 && pixel.ToArgb()!=original.GetPixel(x,y).ToArgb())exact=false;}
            final.Save(Path.Combine(root,"test-results","ios-preview","recovered-composite.png"),System.Drawing.Imaging.ImageFormat.Png);
            Check(exact,"Restarted compose over the original preserves every opaque pixel and fills the transparent side without cracks");
          }
        }

        await Capture("expanded-chat-retained");
        Console.WriteLine("RESULT: targeted smart expansion checks passed; all generation/API work mocked.");
    }
}
'''

MOCK = r'''
        if(command=="normalized"){
          var normalized=(System.Collections.Generic.Dictionary<string,object>)msg["data"];lastNormalized=normalized;
          web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(msg,"id"),ok=true,value=true}));
          normalizedReady.TrySetResult(normalized);return;
        }
        if(command=="cancel" && heldReady!=null){cancelled=true;heldReady.TrySetResult(true);}
        if(command=="generate" && Json.Str((System.Collections.Generic.Dictionary<string,object>)msg["data"],"mode")=="expand"){
          smartRequests++;skillRequest=(System.Collections.Generic.Dictionary<string,object>)msg["data"];
          normalizedReady=new TaskCompletionSource<System.Collections.Generic.Dictionary<string,object>>();
          bool hold=holdNext,fail=failNext;holdNext=false;failNext=false;cancelled=false;heldReady=hold?new TaskCompletionSource<bool>():null;
          string source,mask;using(var bitmap=new Bitmap(100,80))using(var g=Graphics.FromImage(bitmap))using(var stream=new MemoryStream()){
            if(targetKind=="transparent")g.FillRectangle(Brushes.SteelBlue,20,0,80,80);else g.Clear(Color.SteelBlue);
            bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);source="data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());
          }
          using(var bitmap=new Bitmap(100,80))using(var g=Graphics.FromImage(bitmap))using(var stream=new MemoryStream()){
            g.Clear(Color.White);g.CompositingMode=System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            if(targetKind=="transparent" || targetKind=="edge-selection")g.FillRectangle(Brushes.Transparent,0,0,20,80);
            if(targetKind=="interior")g.FillRectangle(Brushes.Transparent,30,25,30,30);
            bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);mask="data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());
          }
          web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{status="准备扩图",busy=true,stage="capture"}));
          web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{normalizeId="smart-"+smartRequests,operation="prepare",images=new[]{source},mask=mask,width=100,height=80,autoExpand=targetKind=="transparent",fullImage=targetKind=="full-image",smartOutpaint=Json.Bool(skillRequest,"smartOutpaint"),plan=new{paddedWidth=100,paddedHeight=80,left=0,top=0,outpaintOverlap=targetKind=="transparent"?.1:0,canvasEdges=new[]{"left","right","top","bottom"}}}));
          var result=await normalizedReady.Task;
          // A transient host idle status must not unlock the pending request.
          web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{status="生成中",busy=false}));
          if(hold)await heldReady.Task;else await Task.Delay(60);
          string error=result.ContainsKey("error")?Json.Str(result,"error"):cancelled?"已停止":fail?"模拟 API 失败":null;
          heldReady=null;
          web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{status=error??"已完成",busy=false}));
          web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(msg,"id"),ok=error==null,value=true,error=error}));return;
        }
'''


def transform(source):
    source=source.replace('    async void Message(', '    int smartRequests;string targetKind="transparent";bool holdNext,failNext,cancelled;System.Threading.Tasks.TaskCompletionSource<bool> heldReady;System.Threading.Tasks.TaskCompletionSource<System.Collections.Generic.Dictionary<string,object>> normalizedReady;System.Collections.Generic.Dictionary<string,object> lastNormalized;\n    async void Message(')
    needle='        if(command=="cancel")stopRequests++;'
    assert source.count(needle)==1
    return source.replace(needle,MOCK+'\n'+needle)


if __name__=='__main__':
    subprocess.run(['node',str(ROOT/'tests/test_smart_outpaint_compose.js')],check=True,cwd=ROOT)
    fixture.run('smart-outpaint',Path(__import__('sys').argv[1]).resolve() if len(__import__('sys').argv)>1 else ROOT/'dist/AI-Fill',transform)
