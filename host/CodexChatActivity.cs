using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;

namespace PSAICanvas {
public sealed class ChatActivityEntry {
    public string id {get;set;}
    public string kind {get;set;}
    public string text {get;set;}
}
public sealed class ChatTurnActivity {
    public string startedAt {get;set;}
    public long clickedMs,preparedMs,acceptedMs,receivedMs,paintedMs,endedMs;
    public long durationMs {get;set;}
    public string state {get;set;}
    public string phase {get;set;}
    public string detail {get;set;}
    public List<ChatActivityEntry> entries {get;set;}
}
public sealed partial class CodexChatSession {
    readonly Stopwatch activityClock=new Stopwatch();
    ChatTurnActivity activeActivity;
    internal event Action FirstBody;
    static long NowMs(){return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();}
    internal void MarkPaint(string id,long time){
        var message=messages.Find(m=>m.id==id && m.activity!=null);
        if(message==null || message.activity.receivedMs==0 || message.activity.paintedMs!=0 || time<message.activity.receivedMs || time>NowMs()+1000)return;
        message.activity.paintedMs=time;
        if(!busy)Save();
    }
    void FirstText(string text){
        if(activeActivity==null || activeActivity.receivedMs!=0 || string.IsNullOrEmpty(text))return;
        activeActivity.receivedMs=NowMs();var handler=FirstBody;if(handler!=null)handler();
    }
    void StartActivity(ChatMessage message) {
        activeActivity=new ChatTurnActivity{startedAt=DateTime.UtcNow.ToString("o"),state="running",phase="waiting",detail="等待模型响应",entries=new List<ChatActivityEntry>()};
        message.activity=activeActivity;activityClock.Restart();
    }
    void ActivityPhase(string phase,string detail) {
        if(activeActivity==null)return;
        activeActivity.phase=phase;activeActivity.detail=detail;
    }
    void ActivityEntry(string id,string kind,string value,bool append=false) {
        if(activeActivity==null || string.IsNullOrEmpty(value))return;
        var entry=activeActivity.entries.FirstOrDefault(e=>e.id==id);
        if(entry==null){if(activeActivity.entries.Count>=256)return;entry=new ChatActivityEntry{id=id,kind=kind,text=""};activeActivity.entries.Add(entry);}
        string next=append?entry.text+value:value;entry.text=next.Length>64000?next.Substring(0,64000):next;
    }
    void ActivitySummary(Dictionary<string,object> item) {
        if(activeActivity==null || item==null || Json.Str(item,"type")!="reasoning")return;
        string prefix=Json.Str(item,"id")+":";var values=Json.Array(item,"summary");
        for(int i=0;i<values.Length;i++)ActivityEntry(prefix+i,"summary",values[i] as string);
        if(values.Length>0)activeActivity.entries.RemoveAll(e=>e.kind=="summary" && e.id.StartsWith(prefix,StringComparison.Ordinal) && !Enumerable.Range(0,values.Length).Any(i=>e.id==prefix+i));
    }
    void FinishActivity(string state) {
        if(activeActivity==null)return;
        activeActivity.endedMs=NowMs();activeActivity.durationMs=Math.Max(0,activityClock.ElapsedMilliseconds);activeActivity.state=state;
        activityClock.Stop();activeActivity=null;
    }
    static string ReadableRetry(string value) {
        return Regex.Replace(value??"",@"Reconnecting\s*(?:\.{3}|…)?\s*(\d+)\s*/\s*(\d+)","连接中断，正在重试（$1/$2）",RegexOptions.IgnoreCase);
    }
    static long ClockValue(Dictionary<string,object> data,string name){long value;return long.TryParse(Json.Str(data,name),out value)?value:0;}
    static ChatTurnActivity ReadActivity(Dictionary<string,object> message) {
        var data=CodexRpc.GetObject(message,"activity");if(data==null)return null;
        long elapsed;long.TryParse(Json.Str(data,"durationMs"),out elapsed);
        string state=Json.Str(data,"state");if(state=="running")state="interrupted";
        return new ChatTurnActivity{clickedMs=ClockValue(data,"clickedMs"),preparedMs=ClockValue(data,"preparedMs"),acceptedMs=ClockValue(data,"acceptedMs"),receivedMs=ClockValue(data,"receivedMs"),paintedMs=ClockValue(data,"paintedMs"),endedMs=ClockValue(data,"endedMs"),startedAt=Json.Str(data,"startedAt"),durationMs=Math.Max(0,elapsed),state=state,phase=Json.Str(data,"phase"),detail=Json.Str(data,"detail"),entries=Json.Array(data,"entries").OfType<Dictionary<string,object>>().Take(256).Select(e=>new ChatActivityEntry{id=Json.Str(e,"id"),kind=Json.Str(e,"kind"),text=Json.Str(e,"text")}).ToList()};
    }
}
}
