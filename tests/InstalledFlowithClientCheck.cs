using System;using System.Collections.Generic;using System.IO;using System.Reflection;using System.Threading;using System.Web.Script.Serialization;
class InstalledFlowithClientCheck {
 static int Main(string[] args){try{
  var assembly=Assembly.LoadFrom(args[0]);var type=assembly.GetType("PSAICanvas.FlowithAccountService");
  var method=type.GetMethod("TryRemote",BindingFlags.NonPublic|BindingFlags.Static);
  var serializer=new JavaScriptSerializer();string profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PSAIFill");
  var config=serializer.Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(profile,"flowith-service-client.json")));
  string account=Convert.ToString(config["accountId"]);
  object[] call={new List<string>{"whoami","--json","--quiet","--bound-account",account},30000,CancellationToken.None,null};
  if(!(bool)method.Invoke(null,call))throw new Exception("Installed client did not use its configured broker");
  var who=serializer.Deserialize<Dictionary<string,object>>(Convert.ToString(call[3]));
  if(Convert.ToString(who["userId"])!=account)throw new Exception("Bound identity mismatch");
  call=new object[]{new List<string>{"credits","--json","--quiet","--bound-account",account},30000,CancellationToken.None,null};
  if(!(bool)method.Invoke(null,call))throw new Exception("Installed client did not use broker for credits");
  var credits=serializer.Deserialize<Dictionary<string,object>>(Convert.ToString(call[3]));
  Console.WriteLine(serializer.Serialize(new{passed=true,installedVersion=assembly.GetType("PSAICanvas.BuildInfo").GetField("Version").GetRawConstantValue(),identityMatched=true,clientCredentialLoadedByInstalledCode=true,credits=credits["credits"],imageSubmits=0}));return 0;
 }catch(Exception){Console.Error.WriteLine("Installed client readonly check failed; credentials not printed.");return 1;}}
}
