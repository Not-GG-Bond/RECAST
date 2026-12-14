using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace PSAICanvas {
// A pairing file contains only a revocable broker credential, never a Flowith
// access/refresh token. Import protects it with the receiving Windows user's DPAPI.
internal static class FlowithServiceCredentials {
    static readonly object Gate=new object();
    internal static string ValidateEndpoint(string value){
        Uri url;if(!Uri.TryCreate(value,UriKind.Absolute,out url)||url.UserInfo.Length>0||url.Query.Length>0||url.Fragment.Length>0||url.AbsolutePath!="/"||
            (url.Scheme!="https"&&!(url.Scheme=="http"&&url.IsLoopback)))throw new Exception("服务地址需要 HTTPS，或本机 http://127.0.0.1；不要填写 Flowith 网页或画布链接。");
        return url.GetLeftPart(UriPartial.Authority);
    }
    static void PrivateFile(string path,byte[] bytes){
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        var acl=new FileSecurity();acl.SetAccessRuleProtection(true,false);
        acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,FileSystemRights.FullControl,AccessControlType.Allow));
        acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),FileSystemRights.FullControl,AccessControlType.Allow));
        try{
            // Apply the ACL when creating the file. A write-only handle cannot
            // subsequently SetAccessControl (it has no WRITE_DAC permission).
            using(var f=new FileStream(temp,FileMode.CreateNew,FileSystemRights.Write,FileShare.None,4096,FileOptions.None,acl))f.Write(bytes,0,bytes.Length);
            Json.CommitFile(temp,path);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static string Hash(string token){using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(token)));}
    static List<Dictionary<string,object>> Entries(string profile){
        string file=Path.Combine(profile,"flowith-service-clients.json");
        return File.Exists(file)?Json.Array(Json.Object(File.ReadAllText(file)),"clients").OfType<Dictionary<string,object>>().ToList():new List<Dictionary<string,object>>();
    }
    static void SaveEntries(string profile,List<Dictionary<string,object>> entries){PrivateFile(Path.Combine(profile,"flowith-service-clients.json"),Encoding.UTF8.GetBytes(Json.Encode(new{clients=entries})));}
    static bool Same(string a,string b){byte[] x=Encoding.UTF8.GetBytes(a??""),y=Encoding.UTF8.GetBytes(b??"");int d=x.Length^y.Length;for(int i=0;i<x.Length&&i<y.Length;i++)d|=x[i]^y[i];return d==0;}
    internal static bool Authorized(string profile,string token){
        if(String.IsNullOrWhiteSpace(token)||token.Length>256)return false;
        try{lock(Gate){string hash=Hash(token);return Entries(profile).Any(e=>!Json.Bool(e,"revoked")&&Same(Json.Str(e,"hash"),hash));}}catch{return false;}
    }
    internal static object Issue(string profile,string label,string endpoint,string exportFile){
        endpoint=ValidateEndpoint(endpoint);if(String.IsNullOrWhiteSpace(label)||label.Length>80)throw new Exception("请填写 1–80 字的设备名称。");
        if(File.Exists(exportFile))throw new Exception("凭据导出文件已存在，请换一个文件名。");
        var service=Json.Object(File.ReadAllText(Path.Combine(profile,"flowith-service.json")));string account=Json.Str(service,"accountId");Guid accountId;if(!Guid.TryParse(account,out accountId))throw new Exception("本机账号服务尚未绑定账号。");
        string id=Guid.NewGuid().ToString("N");byte[] random=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(random);
        string token=id+"."+Convert.ToBase64String(random).TrimEnd('=').Replace('+','-').Replace('/','_');
        lock(Gate){var entries=Entries(profile);entries.Add(new Dictionary<string,object>{{"id",id},{"name",label},{"hash",Hash(token)},{"created",DateTime.UtcNow.ToString("o")},{"revoked",false}});SaveEntries(profile,entries);}
        try{PrivateFile(exportFile,Encoding.UTF8.GetBytes(Json.Encode(new{kind="recast-flowith-client-v1",clientId=id,accountId=account,endpoint=endpoint,token=token})));}
        catch{Revoke(profile,id);throw;}
        return new{clientId=id,name=label,endpoint=endpoint,exported=true};
    }
    internal static object Import(string profile,string pairingFile,string endpointOverride){
        var pair=Json.Object(File.ReadAllText(pairingFile));string id=Json.Str(pair,"clientId"),token=Json.Str(pair,"token"),account=Json.Str(pair,"accountId");Guid guid;
        if(Json.Str(pair,"kind")!="recast-flowith-client-v1"||!Guid.TryParseExact(id,"N",out guid)||!Guid.TryParse(account,out guid)||!token.StartsWith(id+".",StringComparison.Ordinal)||token.Length!=76||token.Skip(33).Any(c=>!(Char.IsLetterOrDigit(c)||c=='-'||c=='_')))throw new Exception("客户端凭据文件无效。");
        string endpoint=ValidateEndpoint(String.IsNullOrWhiteSpace(endpointOverride)?Json.Str(pair,"endpoint"):endpointOverride);
        string settingsFile=Path.Combine(profile,"settings.json");var settings=File.Exists(settingsFile)?Json.Object(File.ReadAllText(settingsFile)):new Dictionary<string,object>();
        string bound=Json.Str(settings,"flowithAccountId");if(bound.Length>0&&bound!=account)throw new Exception("此凭据与插件已绑定的 Flowith 账号不一致，未修改配置。");
        string secretName="flowith-client-"+id+".bin";
        PrivateFile(Path.Combine(profile,secretName),ProtectedData.Protect(Encoding.UTF8.GetBytes(token),null,DataProtectionScope.CurrentUser));
        PrivateFile(Path.Combine(profile,"flowith-service-client.json"),Encoding.UTF8.GetBytes(Json.Encode(new{endpoint=endpoint,accountId=account,clientId=id,credentialFile=secretName})));
        return new{clientId=id,endpoint=endpoint,accountBound=true,protectedForCurrentWindowsUser=true};
    }
    internal static object Revoke(string profile,string id){
        lock(Gate){var entries=Entries(profile);var entry=entries.SingleOrDefault(e=>Json.Str(e,"id")==id);if(entry==null)throw new Exception("未找到此客户端凭据。");entry["revoked"]=true;SaveEntries(profile,entries);}
        return new{clientId=id,revoked=true};
    }
    internal static string ClientKey(string profile,Dictionary<string,object> config){
        string id=Json.Str(config,"clientId");Guid guid;
        string name=Json.Str(config,"credentialFile");
        if(!Guid.TryParseExact(id,"N",out guid)||name!="flowith-client-"+id+".bin")throw new Exception("客户端凭据配置无效，请重新导入。");
        string token=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(profile,name)),null,DataProtectionScope.CurrentUser));
        if(!token.StartsWith(id+".",StringComparison.Ordinal))throw new Exception("客户端凭据不匹配。");return token;
    }
    internal static void Command(string requestFile,string resultFile){
        object result;try{var request=Json.Object(File.ReadAllText(requestFile));string profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RECAST");object value;
            switch(Json.Str(request,"action")){
                case "Create":value=Issue(profile,Json.Str(request,"name"),Json.Str(request,"endpoint"),Json.Str(request,"pairingFile"));break;
                case "Connect":value=Import(profile,Json.Str(request,"pairingFile"),Json.Str(request,"endpoint"));break;
                case "Revoke":value=Revoke(profile,Json.Str(request,"clientId"));break;
                default:throw new Exception("未知客户端配置操作。");
            }result=new{ok=true,value=value};
        }catch(Exception){result=new{ok=false,error="客户端配置未完成。请检查服务地址、设备名称、账号是否一致，以及凭据文件是否有效/已存在；未更改 Flowith 登录会话。"};}
        File.WriteAllText(resultFile,Json.Encode(result),Encoding.UTF8);
    }
}
}
