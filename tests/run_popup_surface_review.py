"""Targeted popup viewport/scroll checks on the existing private desktop fixture.

No Photoshop, clipboard, provider submission or foreground input is used.
"""
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'test-results/acceptance-20261201-163926'))
import followup_catalogue as common

fixture = common.fixture
fixture.OUT = ROOT / 'test-results/popup-surfaces-127'

def bridge(source):
    source = common.bridge(source)
    source = source.replace('using System.IO;', 'using System.IO;\nusing System.Drawing.Drawing2D;\nusing System.Runtime.InteropServices;')
    source = source.replace('readonly string root;', '''
    [DllImport("gdi32.dll")]static extern IntPtr CreateRectRgn(int l,int t,int r,int b);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr r);
    [DllImport("gdi32.dll")]static extern bool PtInRegion(IntPtr r,int x,int y);
    [DllImport("user32.dll")]static extern int GetWindowRgn(IntPtr w,IntPtr r);
    System.Collections.Generic.Dictionary<string,object> reportedSurfaces;
    readonly string root;''')
    source = source.replace('if(command=="ui-taskbar")', '''
        if(command=="popup-surfaces"){reportedSurfaces=Json.Dict(msg,"data");return;}
        if(command=="model-menu-viewport"){
            bool open=Json.Bool(Json.Dict(msg,"data"),"open");
            ClientSize=new Size(ClientSize.Width,open?530:170);
            web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{optionsViewportExpanded=open,optionsContentHeight=170,optionsContentTop=open?360:0,modelMenuViewportOpen=open}));
        }
        if(command=="ui-taskbar")'''.replace('Json.Dict(msg,"data")','(System.Collections.Generic.Dictionary<string,object>)msg["data"]'))
    # Production close is acknowledged after the native viewport shrinks. The
    # older fixture only resized the form and never sent this required ACK.
    source = source.replace('optionsOpen=Json.Bool(data,"optionsOpen");ResizeHost();}', 'optionsOpen=Json.Bool(data,"optionsOpen");ClientSize=new Size(ClientSize.Width,optionsOpen?530:170);web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{optionsViewportExpanded=optionsOpen,optionsContentHeight=170,optionsContentTop=optionsOpen?360:0,modelMenuViewportOpen=false,optionsMenuViewportOpen=optionsOpen}));}')
    native = (ROOT / 'host/TaskbarCorners.cs').read_text('utf-8-sig')
    source += '\n' + '\n'.join(line for line in native.splitlines() if not line.startswith('using '))
    return source

fixture.AUDIT = r'''
        reviewChannel="flowith";reviewFlow="gemini-3.1-flash-image";
        ClientSize=new Size(1269,170);await Navigate("index.html");
        await Until("window.aiFillFlowith?.connectionState().phase!=='loading' && !document.getElementById('channel-model-trigger').disabled");
        await Eval("document.getElementById('prompt').value='保持原提示词'");
        foreach(int width in new[]{1269,460}){
          ClientSize=new Size(width,170);await Task.Delay(60);
          await Mouse("#channel-model-trigger",true);await Until("innerHeight===530 && !document.getElementById('channel-model-menu').hidden");await Task.Delay(160);
          await Assert(@"(()=>{const list=document.querySelector('#channel-model-list').getBoundingClientRect();return [...document.querySelectorAll('.channel-group-heading')].every(e=>{const b=e.getBoundingClientRect();return b.top>=list.top-.5&&b.bottom<=list.bottom+.5})})()","Initial model opening preserves all channel headings at width "+width);
          await Key("End","End",35);
          await Assert(@"(()=>{const e=document.querySelector('.channel-model-option.is-highlighted'),r=e.getBoundingClientRect();for(let p=e.parentElement;p&&p!==document.body&&p!==document.documentElement;p=p.parentElement){if(/auto|scroll|hidden|clip/.test(getComputedStyle(p).overflowY)){const b=p.getBoundingClientRect();if(r.top<b.top-1||r.bottom>b.bottom+1)return false;}}return r.top>=0&&r.bottom<=innerHeight})()","Keyboard End model remains visible");
          await Until("!!document.querySelector('#channel-model-menu')");
          Check(reportedSurfaces!=null,"Page reports actual popup surfaces");
          var boxes=new System.Collections.Generic.List<RectangleF>();var radii=new System.Collections.Generic.List<float>();
          foreach(var item in Json.Array(reportedSurfaces,"surfaces")){
            var d=(System.Collections.Generic.Dictionary<string,object>)item;
            boxes.Add(new RectangleF(Convert.ToSingle(d["x"]),Convert.ToSingle(d["y"]),Convert.ToSingle(d["width"]),Convert.ToSingle(d["height"])));radii.Add(Convert.ToSingle(d["radius"]));
          }
          TaskbarCorners.ApplySurfaces(this,web,boxes.ToArray(),radii.ToArray());
          foreach(Control control in new Control[]{this,web}){
            var region=CreateRectRgn(0,0,1,1);
            try{
              Check(GetWindowRgn(control.Handle,region)==3,"Actual "+control.GetType().Name+" HWND has a surface union");
              Check(!PtInRegion(region,width-14,50)&&PtInRegion(region,width/2,450),"Empty extension excluded; original composer kept on "+control.GetType().Name);
              foreach(var box in boxes)Check(PtInRegion(region,(int)(box.X+box.Width/2),(int)(box.Y+box.Height/2)),"Visible surface remains in the HWND region");
            }finally{DeleteObject(region);}
          }
          await Capture("model-surfaces-"+width);await Key("Escape","Escape",27);
          TaskbarCorners.Apply(this,web,true,1);
          await Assert("innerHeight===170 && document.getElementById('prompt').value==='保持原提示词'","Close restores the 170px viewport and draft");
        }
        ClientSize=new Size(1269,170);await Eval("document.getElementById('composer-quantity').click()");await Until("!document.getElementById('taskbar-quantity-panel').hidden");
        ClientSize=new Size(1269,530);web.CoreWebView2.PostWebMessageAsJson("{\"optionsViewportExpanded\":true,\"optionsContentHeight\":170,\"optionsContentTop\":360}");await Task.Delay(80);
        // Use the real ratio select; only its options are fixture data.
        await Eval("(()=>{const s=document.getElementById('composer-aspect');s.disabled=false;s.replaceChildren(...Array.from({length:15},(_,i)=>new Option('画幅 '+i,''+i)));})()");
        await Eval("(()=>{const s=document.getElementById('composer-aspect');s.disabled=false;s.focus();s.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}))})()");Console.WriteLine("RATIO-OPEN "+await Eval("JSON.stringify({exists:!!document.getElementById('composer-aspect'),disabled:document.getElementById('composer-aspect')?.disabled,active:document.activeElement?.id,open:window.aiFillSelects?.isOpen(),parentHidden:document.getElementById('taskbar-quantity-panel')?.hidden})"));await Until("window.aiFillSelects.isOpen()");
        await Key("End","End",35);await Task.Delay(100);
        await Assert("(()=>{const m=document.getElementById('liquid-select-menu'),r=m.lastElementChild.getBoundingClientRect(),b=m.getBoundingClientRect();return r.top>=b.top&&r.bottom<=b.bottom&&m.scrollTop>0})()","End scrolls to the final ratio and remains there after relayout");
        await Key("Home","Home",36);await Task.Delay(60);
        await Eval("document.getElementById('liquid-select-menu').scrollTop=180");await Task.Delay(100);
        await Assert("document.getElementById('liquid-select-menu').scrollTop>=175","Manual scroll is not reset by the scroll-triggered layout");
        await Eval("(()=>{const m=document.getElementById('liquid-select-menu');window.scrollbarPrevented=!m.dispatchEvent(new PointerEvent('pointerdown',{bubbles:true,cancelable:true,button:0}));})()");
        await Assert("!scrollbarPrevented && window.aiFillSelects.isOpen() && !document.getElementById('taskbar-quantity-panel').hidden","Scrollbar pointerdown preserves native default and parent popup");
        await Capture("ratio-scrolled");await Key("Escape","Escape",27);
        await Assert("!window.aiFillSelects.isOpen() && !document.getElementById('taskbar-quantity-panel').hidden","First Escape closes child only");await Key("Escape","Escape",27);
        await Until("document.getElementById('taskbar-quantity-panel').hidden");
        await Assert("document.getElementById('taskbar-quantity-panel').hidden && document.getElementById('prompt').value==='保持原提示词' && uiErrors.length===0","Second Escape closes parent, with draft and scripts intact");
        await Eval("document.getElementById('composer-quantity').click()");await Until("!document.getElementById('taskbar-quantity-panel').hidden");
        await Eval("(()=>{const s=document.getElementById('composer-aspect');s.disabled=false;s.focus();s.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}))})()");Console.WriteLine("RATIO-OPEN-2 "+await Eval("JSON.stringify({exists:!!document.getElementById('composer-aspect'),disabled:document.getElementById('composer-aspect')?.disabled,active:document.activeElement?.id,open:window.aiFillSelects?.isOpen(),parentHidden:document.getElementById('taskbar-quantity-panel')?.hidden})"));await Until("window.aiFillSelects.isOpen()");
        await Eval("(()=>{const m=document.getElementById('liquid-select-menu'),r=m.getBoundingClientRect();m.dispatchEvent(new PointerEvent('pointerdown',{bubbles:true,cancelable:true,button:0,clientX:r.right-2,clientY:r.top+20}));})()");await Task.Delay(40);
        await Assert("window.aiFillSelects.pointerActive()","Scrollbar pointerdown synchronously activates the local focus guard");
        // Native focus loss may arrive before the asynchronous pointer-state ACK.
        web.CoreWebView2.PostWebMessageAsJson("{\"taskbarFocused\":false,\"popupInteractionProtected\":false}");await Task.Delay(80);
        await Assert("window.aiFillSelects.isOpen() && !document.getElementById('taskbar-quantity-panel').hidden","A native focus-loss message cannot close a menu during its local pointer gesture");
        await Eval("window.dispatchEvent(new Event('blur'));document.dispatchEvent(new Event('taskbar-resting-change'))");await Task.Delay(40);
        await Assert("window.aiFillSelects.isOpen() && !document.getElementById('taskbar-quantity-panel').hidden","Blur and auto-rest events respect an active scrollbar gesture");
        await Eval("document.dispatchEvent(new PointerEvent('pointerup',{bubbles:true,button:0}))");await Task.Delay(40);
        web.CoreWebView2.PostWebMessageAsJson("{\"taskbarFocused\":false,\"popupInteractionProtected\":false}");await Task.Delay(80);
        await Until("document.getElementById('taskbar-quantity-panel').hidden");
        await Assert("!window.aiFillSelects.isOpen() && document.getElementById('taskbar-quantity-panel').hidden","Unprotected application focus loss closes child and parent after the native viewport acknowledgment");
        await Eval("document.getElementById('composer-quantity').click()");await Until("!document.getElementById('taskbar-quantity-panel').hidden");
        await Eval("(()=>{const s=document.getElementById('composer-aspect');s.disabled=false;s.focus();s.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}))})()");await Until("window.aiFillSelects.isOpen()");
        await Eval("document.getElementById('liquid-select-menu').dispatchEvent(new PointerEvent('pointerdown',{bubbles:true,button:0}));window.aiFillSelects.close()");
        await Assert("!window.aiFillSelects.pointerActive() && !window.aiFillSelects.isOpen()","Closing the menu clears any outstanding pointer guard");
        await Key("Escape","Escape",27);
    }
}
'''

if __name__ == '__main__':
    fixture.run(sys.argv[2] if len(sys.argv)>2 else 'candidate',Path(sys.argv[1]).resolve(),bridge)
