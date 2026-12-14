using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace PSAICanvas {
// Optional candidate connection to the EXISTING local dispatcher. It neither
// starts the host nor creates its own Photoshop transaction/result catalogue.
public sealed class NativePropertiesConnection : IDisposable {
    readonly HttpClient http;
    bool compatible;
    public NativePropertiesConnection(int port=PropertiesBridge.DefaultPort) {
        if(port<1 || port>65535)throw new ArgumentOutOfRangeException("port");
        http=new HttpClient(new HttpClientHandler{UseProxy=false});
        http.BaseAddress=new Uri("http://127.0.0.1:"+port+"/");http.Timeout=TimeSpan.FromSeconds(8);
    }
    public async Task<object> Health() {
        using(var response=await http.GetAsync("v1/health")) {
            response.EnsureSuccessStatusCode();var result=Json.Object(await response.Content.ReadAsStringAsync());
            if(!Json.Bool(result,"ok") || Json.Str(result,"product")!="RECAST")throw new Exception("RECAST 暂未就绪");return result;
        }
    }
    public async Task<object> Request(string path,Dictionary<string,object> data) {
        if(path!="/v1/context" && path!="/v1/view" && path!="/v1/select" && path!="/v1/preview")throw new Exception("不支持的属性操作");
        if(!compatible) {
            var state=await Health() as Dictionary<string,object>;
            if(state==null || Json.Str(state,"nativePropertiesProtocol")!="1")throw new Exception("当前宿主尚未接入此属性窗候选；请在测试环境使用匹配候选宿主。");
            compatible=true;
        }
        var payload=new Dictionary<string,object>(data);payload["panelRevision"]="native-window-candidate-20261211";
        using(var request=new HttpRequestMessage(HttpMethod.Post,path.TrimStart('/'))) {
            request.Headers.Add("X-RECAST-Panel","1");request.Content=new StringContent(Json.Encode(payload),Encoding.UTF8,"application/json");
            using(var response=await http.SendAsync(request)) {
                response.EnsureSuccessStatusCode();var result=Json.Object(await response.Content.ReadAsStringAsync());
                if(!Json.Bool(result,"ok") || Json.Str(result,"product")!="RECAST")throw new Exception(Json.Str(result,"error","属性操作失败"));
                object value;return result.TryGetValue("value",out value)?value:null;
            }
        }
    }
    public void Dispose(){http.Dispose();}
}
}
