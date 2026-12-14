using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.IO;
using System.Collections.Generic;
using System.Threading.Tasks;
using PSAICanvas;
class ApiProfileTests {
 static void Check(bool pass,string name){if(!pass)throw new Exception(name);Console.WriteLine("PASS "+name);}
 static void Main(){
  var settings=new Dictionary<string,object>{{"baseUrl","https://example.invalid/v1"}};
  var directory=Json.Object(@"{'apiModels':[{'kind':'image','channel':'api','payloadAdapter':'banana','upstreamModelId':'test','pricing':{'creditsPerImage':3,'apiKey':'bad-secret','byResolution':{'4K':{'creditsPerImage':7,'secret':'bad-secret'}}}}]}".Replace('\'','"'));
  var imported=Json.Encode(ModelCatalog.ImportDirect(settings,directory,"https://example.invalid/v1"));
  Check(imported.Contains("\"creditsPerImage\":3")&&imported.Contains("\"creditsPerImage\":7")&&!imported.Contains("bad-secret"),"tiered price without unrelated metadata");
  var local=new TcpListener(IPAddress.Loopback,0);local.Start();
  try{
   var data=new Dictionary<string,object>{{"baseUrl","http://127.0.0.1:"+((IPEndPoint)local.LocalEndpoint).Port+"/v1"},{"apiKey","test-only"}};
   data["sealedKey"]=ApiProfiles.Credential("api-profile-lock",data);
   var other=new Dictionary<string,object>(data);other["baseUrl"]=data["baseUrl"]+"/other";
   bool blocked=false;try{ApiProfiles.Credential("api-profile-unlock",other);}catch{blocked=true;}Check(blocked,"different endpoint key blocked");
   foreach(int code in new[]{200,201,401,302}){
    bool gemini=code==201;data["imageProtocol"]=gemini?"gemini":"openai";
    var task=ApiProfiles.Test(data);var incoming=local.AcceptTcpClientAsync();Check(incoming.Wait(3500),"local request");
    using(var conn=incoming.Result)using(var stream=conn.GetStream()){
     var reader=new StreamReader(stream);var first=reader.ReadLine();Check(first.StartsWith(gemini?"GET /v1beta/models ":"GET /v1/models "),"directory only");
     string line;bool auth=false;while(!string.IsNullOrEmpty(line=reader.ReadLine()))auth|=line.Equals(gemini?"x-goog-api-key: test-only":"Authorization: Bearer test-only",StringComparison.OrdinalIgnoreCase);Check(auth,"expected protocol");
     string body=gemini?"{\"models\":[{}]}":"{\"data\":[{}]}";
     var bytes=Encoding.ASCII.GetBytes("HTTP/1.1 "+code+" Response\r\nLocation: /redirect\r\nConnection: close\r\nContent-Length: "+body.Length+"\r\n\r\n"+body);stream.Write(bytes,0,bytes.Length);
    }
    Check(task.Result.Contains(code==401?"密钥":code==302?"302":"可读取")&&!local.Pending(),"response "+code);
   }
  }finally{local.Stop();}
 }
}
