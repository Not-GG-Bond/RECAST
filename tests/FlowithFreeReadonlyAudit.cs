using System;using System.Collections;using System.Collections.Generic;using System.IO;using System.Reflection;using System.Threading;using System.Web.Script.Serialization;
// Calls only installed account broker read operations. Never image/place/save.
class FlowithFreeReadonlyAudit {
 static int Main(string[] args){
  var json=new JavaScriptSerializer{MaxJsonLength=32000000};
  var rows=new List<object>();
  try{
   var assembly=Assembly.LoadFrom(args[0]);
   var method=assembly.GetType("PSAICanvas.FlowithAccountService").GetMethod("TryRemote",BindingFlags.NonPublic|BindingFlags.Static);
   var profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PSAIFill");
   var config=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(profile,"flowith-service-client.json")));
   string account=Convert.ToString(config["accountId"]);
   var models=json.Deserialize<List<Dictionary<string,object>>>(File.ReadAllText(args[1]));
   foreach(var model in models){
    string id=Convert.ToString(model["id"]);bool passed=false;
    foreach(int count in new[]{1,3}){
     if(count==3&&!passed)break;
     try{
      object[] call={new List<string>{"unlimited-precheck","--model",id,"--channel","channel1","--n",count.ToString(),"--user-id",account,"--json","--quiet","--bound-account",account},45000,CancellationToken.None,null};
      if(!(bool)method.Invoke(null,call))throw new Exception();
      var result=json.Deserialize<Dictionary<string,object>>(Convert.ToString(call[3]));
      passed=result.ContainsKey("eligible")&&Convert.ToBoolean(result["eligible"])&&Convert.ToString(result["precheck"])=="passed"&&Convert.ToString(result["model"])==id&&Convert.ToString(result["channel"])=="channel1"&&Convert.ToInt32(result["count"])==count;
      rows.Add(new{model=id,count=count,status=passed?"approved":"unconfirmed",basis="installed independent account broker unlimited-precheck",checkedAt=DateTime.UtcNow.ToString("o")});
     }catch(Exception){rows.Add(new{model=id,count=count,status="unconfirmed",basis="broker did not approve; service masks exact reason, not proof of paid-only",checkedAt=DateTime.UtcNow.ToString("o")});passed=false;}
     File.WriteAllText(args[2],json.Serialize(new{imageSubmits=0,accountIdPrinted=false,rows=rows}));
     Console.WriteLine(id+" count="+count+" "+(passed?"approved":"unconfirmed"));
    }
   }
   return 0;
  }catch(Exception){Console.Error.WriteLine("Readonly probe failed; no credentials printed.");return 1;}
 }
}
