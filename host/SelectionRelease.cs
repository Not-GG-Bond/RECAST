using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PSAICanvas {
// This lifecycle owns only deselection of an already saved capture. It must
// never call capture again, activate a document or retry after a stale proof.
public static class SelectionRelease {
    static string State(IDictionary<string,object> meta){object value;return meta.TryGetValue("selectionReleaseState",out value)?Convert.ToString(value):"";}
    static string Set(IDictionary<string,object> meta,string state){meta["selectionReleaseState"]=state;return state;}
    static bool Retryable(string state){return state.Length==0 || state=="pending" || state=="busy" || state=="input-held";}
    public static string TryOnce(IDictionary<string,object> meta,Func<string> release){
        if(!meta.ContainsKey("captureHistoryId"))return "not-captured";
        string state=State(meta);
        if(!Retryable(state))return state;
        try{return Set(meta,release());}
        catch(PhotoshopBusyException){return Set(meta,"busy");}
        catch(OperationCanceledException){throw;}
        // The capture is valid even if deselection fails. Do not let an error
        // escape into CaptureWaiter's rejected-call/recapture path.
        catch(Exception error){meta["selectionReleaseError"]=error.GetType().Name;return Set(meta,"failed");}
    }
    public static async Task<string> Complete(IDictionary<string,object> meta,Func<string> currentSession,Func<string> release,CancellationToken token,int attempts=10,int delayMilliseconds=150){
        if(attempts<1 || delayMilliseconds<0)throw new ArgumentOutOfRangeException();
        if(!meta.ContainsKey("captureHistoryId"))return "not-captured";
        for(int i=0;i<attempts;i++){
            token.ThrowIfCancellationRequested();
            string state=State(meta);
            if(!Retryable(state))return state;
            object session;
            // Old frozen captures without a process identity are safe inputs,
            // but cannot authorize changing today's visible selection.
            if(!meta.TryGetValue("photoshopSession",out session) || string.IsNullOrEmpty(Convert.ToString(session)) || Convert.ToString(session)!=currentSession())return Set(meta,"changed-session");
            state=TryOnce(meta,release);
            if((state!="busy" && state!="input-held") || i==attempts-1)return state;
            await Task.Delay(delayMilliseconds,token);
        }
        return State(meta);
    }
}
}
