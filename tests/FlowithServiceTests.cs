using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Threading;using PSAICanvas;
class FlowithServiceTests {
 static int checks,sends;const string account="1323a42a-e02a-4fef-b91b-d75da3a86c80";
 static void Check(bool ok,string text){if(!ok)throw new Exception(text);checks++;Console.WriteLine("PASS "+text);}
 static void Reject(Action a,string text){try{a();}catch{Check(true,text);return;}throw new Exception("Expected refusal: "+text);}
 static object Call(params string[] a){return FlowithAccountService.Execute(a.ToList(),new string[0],account);}
 static string Arg(IList<string>a,string k){int n=a.IndexOf(k);return n<0?"":a[n+1];}
 static int Main(){try{
  FlowithCowork.Runner=(a,t)=>{sends++;Check(Arg(a,"--bound-account")==account,"broker injects fixed account into every official command");return "{}";};
  Call("whoami","--json");Check(sends==1,"readonly command reaches official adapter");
  Reject(()=>Call("logout"),"broker refuses logout/shared-session changes");
  Reject(()=>Call("login"),"broker never opens authentication UI");
  Reject(()=>Call("whoami","--bound-account",Guid.NewGuid().ToString()),"mismatched client account fails closed");
  Reject(()=>Call("unlimited-precheck","--user-id",Guid.NewGuid().ToString()),"precheck cannot change bound identity");
  Reject(()=>Call("image","test","--n","1","--no-wait"),"broker rejects non-unlimited image before official command");
  Reject(()=>Call("image","test","--unlimited","--n","3","--no-wait"),"broker enforces one remote send per journal item");
  Reject(()=>Call("save","id","--out","C:\\Windows"),"client cannot supply server filesystem paths");
  Reject(()=>Call("image","test","--dry-run","--ref","C:\\Windows"),"arbitrary server file reads are refused");
  Reject(()=>Call("whoami","--url","https://example.com"),"unrecognized network/CLI options are refused");
  Check(sends==1,"all refusals occurred before official CLI/network");
  Console.WriteLine("TOTAL "+checks+" broker assertions; no actual account, HTTP, image, Photoshop or clipboard used");return 0;
 }catch(Exception e){Console.Error.WriteLine(e);return 1;}finally{FlowithCowork.Runner=null;}}
}
