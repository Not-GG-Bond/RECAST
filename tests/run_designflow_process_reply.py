"""Real subprocess reply parsing, with one optional official read-only call. No UI or generation."""
from pathlib import Path
import hashlib,json,shutil,subprocess,sys

ROOT=Path(__file__).resolve().parents[1]
release=Path(sys.argv[1]).resolve()
out=Path(sys.argv[2]).resolve()
out.mkdir(parents=True,exist_ok=False)
for name in ['PSAIFill.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']:
    shutil.copy2(release/name,out/name)
fixture=out/'OfficialReplyFixture.cs'
fixture.write_text(r'''using System;
class OfficialReplyFixture {
 static string Success="{\"ok\":true,\"schemaVersion\":\"1\",\"data\":{\"value\":\"expected\"}}";
 static string Error(string code,string version="1"){return "{\"ok\":false,\"schemaVersion\":\""+version+"\",\"error\":{\"code\":\""+code+"\",\"message\":\"DesignFlow 桌面端未运行，请先打开 DesignFlow。\"}}";}
 static int Main(string[] args){Console.OutputEncoding=System.Text.Encoding.UTF8;
  switch(args[0]){
   case "success":Console.Write(Success);return 0;
   case "stderr-error":Console.Error.Write(Error("DESKTOP_OFFLINE"));return 10;
   case "failed-success":Console.Write(Success);return 10;
   case "stderr-success":Console.Error.Write(Success);return 10;
   case "both-errors":Console.Write(Error("PRIMARY"));Console.Error.Write(Error("SECONDARY"));return 10;
   case "malformed":Console.Error.Write("PRIVATE_DIAGNOSTIC");return 10;
   case "wrong-version":Console.Error.Write(Error("BAD","2"));return 10;
   case "stderr-zero":Console.Error.Write(Error("ZERO"));return 0;
   case "success-noise":Console.Write(Success);Console.Error.Write("PRIVATE_DIAGNOSTIC");return 0;
   default:return 0;
  }
 }
}''',encoding='utf8')
csc='C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
fixture_exe=out/'designflow.exe'
subprocess.run([csc,'/nologo','/platform:x64','/out:'+str(fixture_exe),str(fixture)],check=True)
exe=out/'DesignFlowProcessReplyTests.exe'
refs=['System.dll','System.Core.dll','System.Web.Extensions.dll',str(out/'PSAIFill.exe')]
subprocess.run([csc,'/nologo','/platform:x64','/out:'+str(exe),*['/r:'+r for r in refs],str(ROOT/'tests/DesignFlowProcessReplyTests.cs')],check=True)
result=subprocess.run([str(exe),str(fixture_exe),*sys.argv[3:]],capture_output=True)
(out/'process-reply.log').write_bytes(result.stdout+result.stderr)
inputs=[ROOT/'host/DesignFlow.cs',ROOT/'tests/DesignFlowProcessReplyTests.cs',Path(__file__),release/'PSAIFill.exe']
(out/'inputs.json').write_text(json.dumps({str(p):hashlib.sha256(p.read_bytes()).hexdigest() for p in inputs},indent=2),encoding='utf8')
print((result.stdout+result.stderr).decode('utf8',errors='replace'))
raise SystemExit(result.returncode)
