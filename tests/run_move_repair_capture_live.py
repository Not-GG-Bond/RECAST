"""Opt-in actual PS capture test. No account/model or installed-file changes."""
from pathlib import Path
import subprocess,datetime
from PIL import Image
root=Path(__file__).resolve().parents[1]
out=root/'test-results/move-repair-0162'/('live-'+datetime.datetime.now().strftime('%H%M%S'))
out.mkdir(parents=True)
w,h=256,192
def object_at(image,left,top):
    for y in range(44):
        for x in range(42):
            if x+y>11 and not(12<=x<30 and 12<=y<31):
                image.putpixel((left+x,top+y),(15+(x*29+y*47)%220,30+(x*17+y*23)%200,20+(x*41+y*13)%210,255))
before=Image.new('RGBA',(w,h))
for y in range(h):
    for x in range(w):before.putpixel((x,y),(190,120+y//3,90+x//3,255))
object_at(before,30,35);before.save(out/'fixture-before.png')
layer=Image.new('RGBA',(w,h));object_at(layer,150,95);layer.save(out/'fixture-layer-after.png')
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
refs += [str(root/'.deps/webview2/lib/net462'/n) for n in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']]
command=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:MoveRepairCaptureLiveTests','/out:'+str(out/'MoveRepairCaptureLiveTests.exe')]
r=subprocess.run(command+['/r:'+n for n in refs]+[str(p) for p in (root/'host').glob('*.cs')]+[str(root/'tests/MoveRepairCaptureLiveTests.cs')],capture_output=True)
(out/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
r=subprocess.run([str(out/'MoveRepairCaptureLiveTests.exe'),str(out)],capture_output=True,timeout=90)
(out/'tests.log').write_bytes(r.stdout+r.stderr)
print(out);print((r.stdout+r.stderr).decode('utf-8',errors='replace'));r.check_returncode()
