"""Existing native replay on an unswitched desktop, using final published CSS order.

No live Photoshop, clipboard, provider request, installation or personal profile.
PrintWindow is diagnostic evidence, not proof of Photoshop/DWM presentation.
"""
from pathlib import Path
import json
import shutil
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
LABEL = sys.argv[1]
OUT = ROOT / 'test-results/taskbar-paint-0144' / LABEL
OUT.mkdir(parents=True, exist_ok=False)
CSC = Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'System.Net.Http.dll', 'System.Web.Extensions.dll', 'System.Security.dll',
        'Microsoft.CSharp.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll']
refs += [str(ROOT / '.deps/webview2/lib/net462' / name) for name in
         ['Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll']]
host = OUT / 'PSAIFill.exe'
result = subprocess.run([str(CSC), '/nologo', '/target:winexe', '/platform:x64', '/out:' + str(host)]
                        + ['/reference:' + r for r in refs] + [str(p) for p in sorted((ROOT / 'host').glob('*.cs'))],
                        capture_output=True)
(OUT / 'compile.log').write_bytes(result.stdout + result.stderr)
result.check_returncode()

source = (ROOT / 'test-results/taskbar-flash-136/NativeReplay.cs').read_text('utf-8-sig')
source = source.replace('web=(WebView2)Field(bar,"web");', 'web=(WebView2)Field(bar,"web");')
source = source.replace('await Task.Delay(900);', '''
  new PaintProbe(bar,web);
  await Task.Delay(900);''')
source = source.replace('for(int i=0;i<4;i++){', '''
  for(int i=0;i<3;i++){
   Console.WriteLine("QUANTITY TO MODEL "+clock.ElapsedMilliseconds);
   await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('composer-quantity').click()");await Task.Delay(160);
   await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('channel-model-trigger').click()");await Task.Delay(200);
   await AssertPage("quantity to model leaves one visible menu", "document.getElementById('taskbar-quantity-panel').hidden&&!document.getElementById('channel-model-menu').hidden");
   await web.CoreWebView2.ExecuteScriptAsync("window.aiFillChannelPicker.close()");await Task.Delay(120);
  }
  for(int i=0;i<4;i++){''')
source = source.replace('if(command=="taskbar-rest-ready")Call(bar,"CommitTaskbarResting",(bool)Field(bar,"pendingResting"));', '''
  if(command=="taskbar-rest-ready"){
   Console.WriteLine("REST READY "+clock.ElapsedMilliseconds);
   if(typeof(FillBar).GetMethod("CompleteTaskbarRest",B)!=null){
    var completion=typeof(FillBar).GetMethod("CompleteTaskbarRest",B).Invoke(bar,new object[]{Convert.ToInt32(data["serial"])});
    if(completion is Task)await (Task)completion;
   }else Call(bar,"CommitTaskbarResting",(bool)Field(bar,"pendingResting"));
  }''')
source = source.replace('void Message(object sender,CoreWebView2WebMessageReceivedEventArgs e){', 'async void Message(object sender,CoreWebView2WebMessageReceivedEventArgs e){')
popup_start=source.index('  if(command=="popup-surfaces"){')
popup_end=source.index('  web.CoreWebView2.PostWebMessageAsJson',popup_start)
legacy_popup=source[popup_start:popup_end]
source=source[:popup_start]+'''  if(command=="popup-surfaces" && typeof(FillBar).GetMethod("PublishPopupSurfaces",B)!=null){
   var completion=typeof(FillBar).GetMethod("PublishPopupSurfaces",B).Invoke(bar,new object[]{data});
   if(completion is Task)await (Task)completion;return;
  }
'''+legacy_popup+source[popup_end:]
source = source.replace('void Snapshot(){', 'void Snapshot(){ PaintProbe.Sampling=true;')
source = source.replace('Console.WriteLine("FRAME "+clock.ElapsedMilliseconds+" "+bar.Bounds+" web="+web.Bounds);', 'PaintProbe.Sampling=false;Console.WriteLine("FRAME "+clock.ElapsedMilliseconds+" "+bar.Bounds+" web="+web.Bounds);')
source = source.replace('recording=false;Console.WriteLine("DONE', '''
  recording=false;
  int stablePositions=PaintProbe.Positions;
  for(int n=0;n<12;n++)Call(bar,"ResizeTaskbar");
  if(PaintProbe.Positions!=stablePositions)throw new Exception("Unchanged geometry caused native window changes");
  Console.WriteLine("CHECK repeated unchanged resize produces no native position changes: true");
  for(int w=0;w<3;w++){
    int width=new[]{414,560,1269}[w];Field(bar,"composerWidth",width);Call(bar,"ResizeTaskbar");
    await Task.Delay(120);
    await AssertPage("horizontal utility buttons "+width,@"(()=>{const a=document.getElementById('draft-clear'),b=document.getElementById('editor-expand'),x=a.getBoundingClientRect(),y=b.getBoundingClientRect();return x.width>=24&&y.width>=24&&x.height>=24&&y.height>=24&&Math.abs(x.y-y.y)<1&&x.right<=y.left+1&&getComputedStyle(a.parentElement).flexDirection==='row'})()");
    foreach(string theme in new[]{"dark","light"}){
      await web.CoreWebView2.ExecuteScriptAsync("document.documentElement.dataset.theme='"+theme+"'");await Task.Delay(80);
      Console.WriteLine("UTILITY RECTS "+width+" "+theme+" "+await web.CoreWebView2.ExecuteScriptAsync(@"JSON.stringify(Object.fromEntries(['draft-clear','editor-expand','prompt','canvas-copy','pin'].map(id=>[id,document.getElementById(id).getBoundingClientRect().toJSON()])))"));
      using(var image=File.Create(Path.Combine(output,"utilities-"+width+"-"+theme+".png")))await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,image);
      await AssertPage("prompt and top controls do not overlap utilities "+width+" "+theme,@"(()=>{const r=id=>document.getElementById(id).getBoundingClientRect(),a=r('draft-clear'),b=r('editor-expand'),p=r('prompt'),c=r('canvas-copy'),n=r('pin');const overlap=(x,y)=>x.left<y.right&&x.right>y.left&&x.top<y.bottom&&x.bottom>y.top;return !overlap(a,p)&&!overlap(b,p)&&!overlap(a,c)&&!overlap(b,c)&&!overlap(a,n)&&!overlap(b,n)})()");
    }
  }
  Console.WriteLine("PAINT COUNTS "+PaintProbe.Counts());
  Console.WriteLine("DONE''')
source += '''
class PaintProbe : NativeWindow {
 readonly Control owner,web;static int erase,paint,position;static PaintProbe keep;
 public static bool Sampling;
 public static int Positions {get{return position;}}
 public PaintProbe(Control o,Control w){owner=o;web=w;AssignHandle(o.Handle);keep=this;}
 public static string Counts(){return "erase="+erase+" paint="+paint+" position="+position;}
 protected override void WndProc(ref Message m){
  if(m.Msg==0x14&&!Sampling){erase++;Console.WriteLine("ERASE "+owner.Bounds+" web="+web.Bounds);}
  if(m.Msg==0xF&&!Sampling)paint++;
  if(m.Msg==0x47){position++;Console.WriteLine("POSITION "+owner.Bounds+" web="+web.Bounds);}
  base.WndProc(ref m);
 }
}
'''
source_path = OUT / 'NativeReplay.cs'
source_path.write_text(source, 'utf-8')

# Reuse the established private-desktop launcher, including its kill-on-close job.
launcher = (ROOT / 'tests/_native136.py').read_text('utf-8')
launcher = launcher.replace("OUT = ROOT / 'test-results/taskbar-flash-136' / ('production-' + sys.argv[1])", 'OUT = Path(' + repr(str(OUT)) + ')')
launcher = launcher.replace("HOST = ROOT / 'dist/AI-Fill/PSAIFill.exe'", 'HOST = Path(' + repr(str(host)) + ')')
launcher = launcher.replace("sources = [ROOT/'test-results/taskbar-flash-136/NativeReplay.cs']", 'sources = [Path(' + repr(str(source_path)) + ')]')
launcher = launcher.replace("shutil.copy2(HOST, OUT/'PSAIFill.exe')", '')
launcher = launcher.replace("if sys.argv[1]=='after':", 'if True:')
launcher = launcher.replace("    shutil.copy2(ROOT/'web/taskbar-layout.js', OUT/'web/taskbar-layout.js')", '''    shutil.copytree(ROOT/'web', OUT/'web', dirs_exist_ok=True)
    for name in ('interface.css','interface.js','channel-picker.css','channel-picker.js','taskbar.css'):
        shutil.copy2(ROOT/'design/ios27'/name, OUT/'web'/name)
    for name in ('index.html','chat.html'):
        page=OUT/'web'/name
        html=page.read_text('utf-8-sig').replace('</head>','<link rel="stylesheet" href="interface.css"><link rel="stylesheet" href="channel-picker.css">'+('<link rel="stylesheet" href="taskbar.css">' if name=='index.html' else '')+'</head>')
        html=html.replace('</body>','<script src="interface.js"></script><script src="channel-picker.js"></script></body>').replace('<script src="canvas-glass.js"></script>','')
        page.write_text(html,'utf-8')''')
launcher_path = OUT / 'launcher.py'
# This launcher normally derives root from tests/. Keep the original workspace.
launcher = launcher.replace('ROOT = Path(__file__).resolve().parents[1]', 'ROOT = Path(' + repr(str(ROOT)) + ')')
launcher_path.write_text(launcher, 'utf-8')
result = subprocess.run([sys.executable, '-X', 'utf8', str(launcher_path), LABEL], capture_output=True, timeout=100)
(OUT / 'run.log').write_bytes(result.stdout + result.stderr)
print('\n'.join(line for line in result.stdout.decode('utf-8', errors='replace').splitlines()
                if any(marker in line for marker in ('CHECK ', 'PAINT COUNTS ', 'FAIL ', 'DONE ', 'INFO:'))))
print(result.stderr.decode('utf-8', errors='replace'))
print('Evidence:', OUT)
sys.exit(result.returncode)
