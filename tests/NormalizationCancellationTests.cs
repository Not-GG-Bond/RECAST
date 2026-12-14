using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;
// Only Post is substituted. No FillBar constructor, Main, PS, or WebView starts.
static class NormalizationPostBoundary { public static Action<object> Send; }
class NormalizationCancellationTests {
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static int checks;
 static void Check(bool ok,string text){if(!ok)throw new Exception("FAIL "+text);Console.WriteLine("PASS "+(++checks)+" "+text);}
 static void Set(object o,string n,object v){o.GetType().GetField(n,F).SetValue(o,v);}
 static Dictionary<string,TaskCompletionSource<ProcessedImages>> Tasks(FillBar b){return (Dictionary<string,TaskCompletionSource<ProcessedImages>>)b.GetType().GetField("normalizers",F).GetValue(b);}
 static Task<ProcessedImages> Start(FillBar b,CancellationToken t){return (Task<ProcessedImages>)b.GetType().GetMethod("ProcessImages",F).Invoke(b,new object[]{"compose",new[]{"synthetic"},"synthetic",new GenerationPlan{width=1,height=1},null,false,true,t,false});}
 static async Task<Exception> Error(Task<ProcessedImages> t){try{await t;return null;}catch(Exception e){return e;}}
 static void Main(string[] a){try{Run(a[0]).GetAwaiter().GetResult();Console.WriteLine("RESULT "+checks+" PASS / 0 FAIL");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
 static async Task Run(string root){
  SynchronizationContext.SetSynchronizationContext(null);
  var b=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));GC.SuppressFinalize(b);Directory.CreateDirectory(root);
  Set(b,"folder",root);Set(b,"normalizers",new Dictionary<string,TaskCompletionSource<ProcessedImages>>());
  var posts=new List<Dictionary<string,object>>();bool throwCancel=false;
  NormalizationPostBoundary.Send=o=>{var d=Json.Object(Json.Encode(o));posts.Add(d);if(throwCancel&&d.ContainsKey("cancelNormalizationId"))throw new IOException("synthetic dead bridge");};
  using(var stop=new CancellationTokenSource()){
   var task=Start(b,stop.Token);string id=Tasks(b).Keys.Single();stop.Cancel();var e=await Error(task);
   Check(e is OperationCanceledException&&Tasks(b).Count==0,"host Stop releases waiter and keeps original cancellation");
   Check(posts.Last().ContainsKey("cancelNormalizationId")&&Json.Str(posts.Last(),"cancelNormalizationId")==id,"host sends exact normalization ID to browser cancellation");
  }
  posts.Clear();using(var stop=new CancellationTokenSource()){
   var one=Start(b,stop.Token);string first=Tasks(b).Keys.Single();var two=Start(b,CancellationToken.None);string second=Tasks(b).Keys.Single(x=>x!=first);
   stop.Cancel();await Error(one);Check(Tasks(b).Count==1&&Tasks(b).ContainsKey(second),"cancelling one host waiter preserves concurrent sibling");
   var result=new ProcessedImages{Images=new[]{"kept"}};Tasks(b)[second].SetResult(result);Check(Object.ReferenceEquals(await two,result),"sibling keeps exact successful result");
  }
  posts.Clear();using(var stop=new CancellationTokenSource()){
   throwCancel=true;var t=Start(b,stop.Token);stop.Cancel();var e=await Error(t);throwCancel=false;
   Check(e is OperationCanceledException&&Tasks(b).Count==0,"failed cancel notification cannot mask original cancellation or leak waiter");
  }
  posts.Clear();var timeout=await Error(Start(b,CancellationToken.None));
  Check(timeout!=null&&timeout.Message.Contains("超时")&&posts.Last().ContainsKey("cancelNormalizationId"),"bounded timeout cancels browser work as well as host wait");
  posts.Clear();var success=Start(b,CancellationToken.None);Tasks(b).Values.Single().SetResult(new ProcessedImages());await success;
  Check(posts.Count==1&&!posts.Any(x=>x.ContainsKey("cancelNormalizationId")),"normal completion never sends cancellation");
  posts.Clear();using(var stop=new CancellationTokenSource()){stop.Cancel();Check(await Error(Start(b,stop.Token)) is OperationCanceledException&&posts.Count==0,"already cancelled work never posts to browser");}
 }
}
