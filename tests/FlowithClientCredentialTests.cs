using System;using System.IO;using System.Linq;using System.Collections.Generic;using PSAICanvas;
class FlowithClientCredentialTests {
 static int checks;
 static void Check(bool yes,string text){if(!yes)throw new Exception(text);checks++;Console.WriteLine("PASS "+text);}
 static void Reject(Action action,string text){try{action();}catch{Check(true,text);return;}throw new Exception("Expected refusal: "+text);}
 static Dictionary<string,object> Read(string path){return Json.Object(File.ReadAllText(path));}
 static int Main(string[] args){try{
  string root=args[0],server=Path.Combine(root,"server"),client=Path.Combine(root,"client");Directory.CreateDirectory(server);Directory.CreateDirectory(client);
  string account=Guid.NewGuid().ToString();File.WriteAllText(Path.Combine(server,"flowith-service.json"),Json.Encode(new{accountId=account}));
  string pairing=Path.Combine(root,"pairing.json");var issued=Json.Object(Json.Encode(FlowithServiceCredentials.Issue(server,"test laptop","https://broker.example",pairing)));
  var pair=Read(pairing);string token=Json.Str(pair,"token"),id=Json.Str(pair,"clientId");
  Check(token.Length==76&&FlowithServiceCredentials.Authorized(server,token),"issued device credential is accepted");
  Check(!Json.Encode(issued).Contains(token),"command result never includes bearer secret");
  Check(!File.ReadAllText(Path.Combine(server,"flowith-service-clients.json")).Contains(token),"server registry stores only token hash");
  Check(new FileInfo(pairing).GetAccessControl().AreAccessRulesProtected,"pairing file does not inherit broad permissions");
  FlowithServiceCredentials.Import(client,pairing,null);var config=Read(Path.Combine(client,"flowith-service-client.json"));
  Check(FlowithServiceCredentials.ClientKey(client,config)==token,"receiving machine DPAPI roundtrip");
  Check(!File.ReadAllText(Path.Combine(client,"flowith-service-client.json")).Contains(token),"client config contains no bearer token");
  Check(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(client,Json.Str(config,"credentialFile")))).Contains(token),"client secret is encrypted at rest");
  Check(!File.Exists(Path.Combine(client,"flowith-service-key.bin")),"no server DPAPI/master key copied");
  Check(!pair.ContainsKey("accessToken")&&!pair.ContainsKey("refreshToken"),"no Flowith credentials in portable file");
  FlowithServiceCredentials.Revoke(server,id);Check(!FlowithServiceCredentials.Authorized(server,token),"revocation takes effect without restarting service");
  Check(!FlowithServiceCredentials.Authorized(server,token+"x"),"altered credential rejected");
  var saved=File.ReadAllText(Path.Combine(client,"flowith-service-client.json"));File.WriteAllText(Path.Combine(client,"settings.json"),Json.Encode(new{flowithAccountId=Guid.NewGuid().ToString()}));
  Reject(()=>FlowithServiceCredentials.Import(client,pairing,null),"bound account mismatch rejected");
  Check(saved==File.ReadAllText(Path.Combine(client,"flowith-service-client.json")),"wrong-account import does not alter client config");
  foreach(string address in new[]{"http://192.168.1.2:34869","https://u:p@broker.example","https://broker.example/path","https://broker.example/?token=x","https://broker.example/#secret"})Reject(()=>FlowithServiceCredentials.ValidateEndpoint(address),"unsafe endpoint rejected");
  Check(FlowithServiceCredentials.ValidateEndpoint("http://127.0.0.1:34869")=="http://127.0.0.1:34869","loopback endpoint allowed");
  config["credentialFile"]="../flowith-service-key.bin";Reject(()=>FlowithServiceCredentials.ClientKey(client,config),"credential path traversal rejected");
  Reject(()=>FlowithServiceCredentials.Issue(server,"another","https://broker.example",pairing),"existing export file cannot be overwritten");
  Console.WriteLine("TOTAL "+checks+" assertions; temporary fixture only, no account/network/Photoshop/clipboard");return 0;
 }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}
