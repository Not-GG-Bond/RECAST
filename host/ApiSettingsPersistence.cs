using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PSAICanvas {
// Configuration is not a generation-channel selection. Never require the user
// to switch a model just to update this provider's address or credential.
public static class ApiSettingsPersistence {
    public static void Validate(IDictionary<string,object> current,Dictionary<string,object> next,bool keyChanged) {
        ApiClient.ValidateSettings(next);
        bool changed=keyChanged;
        foreach(string field in new[]{"baseUrl","imageModel","imageProtocol","editPath","chatPath","extra","geminiPath","geminiExtra","textModel","remember","refine","sendMask"})
            changed|=Json.Str(current,field)!=Json.Str(next,field);
        if(changed){var api=new Dictionary<string,object>(next);api["generationChannel"]="api";ApiClient.ValidateSettings(api);}
        foreach(string field in new[]{"extra","geminiExtra"}){
            string value=Json.Str(next,field,"{}");
            if(!string.IsNullOrWhiteSpace(value) && !(Json.Serializer().DeserializeObject(value) is Dictionary<string,object>))throw new Exception("附加参数需要是 JSON 对象。");
        }
    }
    public static string Save(string folder,IDictionary<string,object> current,Dictionary<string,object> next,string currentKey,string suppliedKey,bool keyChanged,Action<string> writeSettings,Action<string,byte[]> restoreCredential=null,Action<string> cleanup=null) {
        if(!keyChanged && !string.IsNullOrEmpty(currentKey) && Json.Str(current,"baseUrl").Trim()!=Json.Str(next,"baseUrl").Trim())
            throw new InvalidOperationException("API 地址已更改，请重新填写密钥。");
        string key=keyChanged?(suppliedKey??""):(currentKey??"");
        bool touch=keyChanged || Json.Bool(current,"remember")!=Json.Bool(next,"remember");
        string path=Path.Combine(folder,"credential.bin"),temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        byte[] before=touch&&File.Exists(path)?File.ReadAllBytes(path):null;
        bool credentialCommitted=false;
        Exception failure=null;
        next.Remove("apiKey");
        try {
            if(touch){
                if(Json.Bool(next,"remember") && key.Length>0){
                    File.WriteAllBytes(temp,ProtectedData.Protect(Encoding.UTF8.GetBytes(key),null,DataProtectionScope.CurrentUser));
                    Json.CommitFile(temp,path);
                }else if(File.Exists(path))File.Delete(path);
                credentialCommitted=true;
            }
            // Keep this migration hint consistent for ordinary API saves. It must never be
            // required as a prerequisite for generation, but writing it makes new and upgraded
            // installations behave identically. Other providers retain their own active channel.
            if(Json.Str(next,"generationChannel","api")=="api") next["apiRouting"]="direct-v1";
            writeSettings(Json.Encode(next));
            return key;
        }catch(Exception error){
            failure=error;
            // A failed settings write must not silently change the credential.
            // In-memory state is committed by the caller only on success.
            if(credentialCommitted){
                try{
                    if(restoreCredential!=null)restoreCredential(path,before);
                    else if(before==null){if(File.Exists(path))File.Delete(path);}
                    else {File.WriteAllBytes(temp,before);Json.CommitFile(temp,path);}
                }catch(Exception recovery){
                    failure=new IOException("设置保存失败，且旧密钥恢复失败；当前存储状态需要检查。原错误："+error.Message+"；恢复错误："+recovery.Message,new AggregateException(error,recovery));
                    throw failure;
                }
            }
            throw;
        }finally{
            try{if(cleanup!=null)cleanup(temp);else if(File.Exists(temp))File.Delete(temp);}
            catch(Exception cleanError){
                // Cleanup cannot turn a committed save into a reported failure,
                // or hide the real failure/rollback result from the caller.
                if(failure!=null)failure.Data["CredentialCleanupError"]=cleanError.Message;
                else System.Diagnostics.Trace.TraceWarning("Settings saved; temporary credential cleanup failed: "+cleanError.GetType().Name);
            }
        }
    }
}
}
