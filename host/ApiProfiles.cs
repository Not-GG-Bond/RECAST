using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
namespace PSAICanvas {
public static class ApiProfiles {
    public static string Credential(string command,Dictionary<string,object> data){
        var address=ApiClient.ValidateUrl(Json.Str(data,"baseUrl"));
        if(address.Query.Length!=0 || address.Fragment.Length!=0)throw new Exception("基础地址不能包含查询参数或片段。");
        byte[] scope=Encoding.UTF8.GetBytes("RECAST/API/1/"+address.AbsoluteUri);
        if(command=="api-profile-lock"){
            var secret=Json.Str(data,"apiKey");
            return secret.Length==0?"":Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret),scope,DataProtectionScope.CurrentUser));
        } else {
            try {return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(Json.Str(data,"sealedKey")),scope,DataProtectionScope.CurrentUser));}
            catch(Exception){throw new Exception("无法读取此平台密钥，请重新填写。");}
        }
    }
    // A directory read never submits a generation or follows redirects with credentials.
    public static async Task<string> Test(Dictionary<string,object> data){
        string key=Json.Str(data,"apiKey").Trim();
        if(key.Length==0 || key.Contains("\n") || key.Contains("\r"))return "请检查密钥格式。";
        bool gemini=Json.Str(data,"imageProtocol")=="gemini";
        string root=Json.Str(data,"baseUrl").TrimEnd('/');
        if(gemini && root.EndsWith("/v1",StringComparison.OrdinalIgnoreCase))root=root.Substring(0,root.Length-3);
        var route=new Dictionary<string,object>{{"baseUrl",root}};
        var url=ApiClient.Endpoint(route,"path",gemini&&!root.EndsWith("/v1beta",StringComparison.OrdinalIgnoreCase)?"/v1beta/models":"/models");
        try {
            using(var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}))
            using(var req=new HttpRequestMessage(HttpMethod.Get,url)){
                client.Timeout=TimeSpan.FromSeconds(8);client.MaxResponseContentBufferSize=4194304;
                if(gemini)req.Headers.Add("x-goog-api-key",key);else req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
                using(var response=await client.SendAsync(req)){
                    int code=(int)response.StatusCode;
                    if(code==401||code==403)return "密钥无效或无权读取目录，请检查密钥和权限。";
                    if(!response.IsSuccessStatusCode)return "无法读取模型目录（HTTP "+code+"），请核对地址和接口格式。";
                    var result=Json.Object(await response.Content.ReadAsStringAsync());
                    if(result!=null && (Json.Array(result,"data").Length>0||Json.Array(result,"models").Length>0))return "模型目录可读取，尚未验证生成权限。";
                    return "目录为空或格式不支持，无法确认连接。";
                }
            }
        }catch(TaskCanceledException){return "连接超时，请重试。";}
        catch(Exception){return "无法读取模型目录，请检查网络、地址和接口格式。";}
    }
}
}
