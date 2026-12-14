using System;using PSAICanvas;
class ReferenceBudgetTests {
 static int count;
 static void Check(bool ok,string text){if(!ok)throw new Exception(text);count++;Console.WriteLine("PASS "+text);}
 static int Main(){try{
  var a=ReferenceBudget.Contexts(0,3,1,true,true);Check(a[0]&&!a[1],"three-image model retains source, scene and range without overflow");
  a=ReferenceBudget.Contexts(1,3,1,true,true);Check(!a[0]&&!a[1],"explicit user reference wins over internal context");
  a=ReferenceBudget.Contexts(0,2,1,true,true);Check(!a[0]&&!a[1],"two-image model still accepts local edit");
  a=ReferenceBudget.Contexts(0,4,1,true,true);Check(a[0]&&a[1],"larger model retains both contexts");
  a=ReferenceBudget.Contexts(1,3,1,false,true);Check(!a[0]&&!a[1],"user input and range take priority over optional expansion anchor");
  a=ReferenceBudget.Contexts(0,3,1,false,true);Check(!a[0]&&a[1],"expansion anchor retained when provider has room");
  a=ReferenceBudget.Contexts(0,null,1,true,true);Check(a[0]&&a[1],"unpublished capacity does not invent a numeric limit");
  a=ReferenceBudget.Contexts(2,3,0,false,false);Check(!a[0]&&!a[1],"full image has no unnecessary range reservation");
  bool blocked=false;try{ReferenceBudget.Contexts(2,3,1,true,true);}catch(Exception e){blocked=e.Message.Contains("尚未提交");}Check(blocked,"mandatory overflow rejected before submission rather than dropping user input");
  Console.WriteLine(count+" checks passed");return 0;
 }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}
