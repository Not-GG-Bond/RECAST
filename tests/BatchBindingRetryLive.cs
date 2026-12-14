// Uses the frozen host's real shared-PSD placement in MCP-owned documents only.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using PSAICanvas;

class BatchBindingRetryLive {
    static Dictionary<string,object> a,b,report=new Dictionary<string,object>();
    static string folder;
    static object Ps(string script) { try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{script});}catch(TargetInvocationException e){throw e.InnerException??e;} }
    static string Target(Dictionary<string,object> t) {return "var d=null;for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+t["document_id"]+" && app.documents[i].name==="+Json.Encode(t["expected_name"])+")d=app.documents[i];if(!d)throw Error('Owned test document missing');";}
    static object At(Dictionary<string,object> t,string script){return Ps(Target(t)+"app.activeDocument=d;"+script);}
    static string Working(){return Json.Encode(Ps(Target(b)+"if(app.activeDocument.id!==d.id)throw Error('B not restored');var r=new ActionReference();r.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));return {id:d.id,layer:d.activeLayer.id,history:executeActionGet(r).getInteger(stringIDToTypeID('ID')),layers:d.layers.length};"));}
    static Dictionary<string,object> State(){return (Dictionary<string,object>)Ps(Target(a)+@"var prior=app.activeDocument;try{app.activeDocument=d;var items=[];function scan(p){for(var i=0;i<p.layers.length;i++){var l=p.layers[i];if(l.typename==='LayerSet'){scan(l);continue;}if(l.kind!==LayerKind.SMARTOBJECT)continue;var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),l.id);var q=executeActionGet(r),m=q.getObjectValue(stringIDToTypeID('smartObjectMore')),t=m.getList(stringIDToTypeID('transform')),v=[];for(var j=0;j<t.count;j++)v.push(t.getDouble(j));items.push({id:l.id,name:l.name,opacity:l.opacity,mask:q.getBoolean(stringIDToTypeID('hasUserMask')),transform:v,comp:m.getInteger(stringIDToTypeID('comp')),reference:q.getObjectValue(stringIDToTypeID('smartObject')).getString(stringIDToTypeID('fileReference'))});}}scan(d);return {count:items.length,items:items};}finally{app.activeDocument=prior;}");}
    static void Check(bool value,string name){Console.WriteLine((value?"PASS: ":"FAIL: ")+name);if(!value)throw new Exception(name);}
    static int Apply(string image,Dictionary<string,object> meta,int id){At(b,"return true;");return BatchLayer.Apply(image,meta,id,new[]{Json.Str(meta,"containerFile")},true);}
    [STAThread]static void Main(string[] args){
        folder=Path.GetDirectoryName(Path.GetFullPath(args[0]));
        try{Run(Json.Object(File.ReadAllText(args[0])));}catch(Exception e){report["error"]=e.ToString();Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}
        finally{File.WriteAllText(Path.Combine(folder,"production-report.json"),Json.Encode(report));}
    }
    static void Run(Dictionary<string,object> input){
        a=(Dictionary<string,object>)input["a"];b=(Dictionary<string,object>)input["b"];
        report["version"]=BuildInfo.Version;report["assembly"]=typeof(BatchLayer).Assembly.Location;
        string image=Path.Combine(folder,"red.png");
        using(var bitmap=new Bitmap(96,80)){using(var g=Graphics.FromImage(bitmap))g.Clear(Color.FromArgb(230,40,70));bitmap.Save(image,ImageFormat.Png);}
        int anchor=Convert.ToInt32(At(a,"return d.activeLayer.id;"));
        var meta=new Dictionary<string,object>{{"docId",a["document_id"]},{"docName",a["expected_name"]},{"docWidth",96},{"docHeight",80},{"sourceLayerId",anchor},{"bounds",new[]{0,0,96,80}},{"batchId",Guid.NewGuid().ToString("N")},{"variant",1},{"variantCount",2}};
        BatchLayer.SetCanvas(meta,image);At(b,"return true;");string working=Working();
        int first=Apply(image,meta,0);Check(Working()==working,"initial placement restores B");report["firstId"]=first;report["beforeRetry"]=State();
        // Explicitly simulate a missing saved layer binding. This does not
        // claim to have injected a real COM response loss or disk failure.
        int retry=Apply(image,meta,0);Check(Working()==working,"retry restores B");report["retryId"]=retry;report["afterRetry"]=State();
        bool one=first==retry && Convert.ToInt32(((Dictionary<string,object>)report["afterRetry"])["count"])==1;
        report["sameLayerAfterMissingBinding"]=one;
        if(Json.Bool(input,"baseline")){Check(!one,"baseline reproduces duplicate outer layers after lost binding");return;}
        Check(one,"lost-binding retry reuses the one batch smart object");
        At(a,"var l=d.artLayers.getByName('AI Fill · 生成方案');d.activeLayer=l;l.name='User renamed result';l.opacity=61;l.resize(83,117,AnchorPosition.MIDDLECENTER);l.rotate(13,AnchorPosition.MIDDLECENTER);l.translate(3,-2);d.selection.select([[12,10],[78,10],[78,68],[12,68]],SelectionType.REPLACE,0,false);var p=new ActionDescriptor();p.putClass(charIDToTypeID('Nw  '),charIDToTypeID('Chnl'));var r=new ActionReference();r.putEnumerated(charIDToTypeID('Chnl'),charIDToTypeID('Chnl'),charIDToTypeID('Msk '));p.putReference(charIDToTypeID('At  '),r);p.putEnumerated(charIDToTypeID('Usng'),charIDToTypeID('UsrM'),charIDToTypeID('RvlS'));executeAction(charIDToTypeID('Mk  '),p,DialogModes.NO);d.selection.deselect();d.activeChannels=d.componentChannels;return true;");
        string before=Json.Encode(State());
        Check(Apply(image,meta,0)==first,"renamed result is recovered by batch file identity");Check(Json.Encode(State())==before,"recovery preserves transform, mask, opacity and comp");
        bool missing=false;try{Apply(image,meta,first+100000);}catch(Exception e){missing=e.Message.Contains("已删除");}
        Check(missing && Json.Encode(State())==before,"explicit missing layer never falls back to another layer");
        At(a,"var l=d.artLayers.getByName('User renamed result');l.duplicate().name='User copy';return true;");
        string copied=Json.Encode(State());bool ambiguous=false;
        try{Apply(image,meta,0);}catch(Exception e){ambiguous=e.Message.Contains("多个");}
        Check(ambiguous && Json.Encode(State())==copied,"two matching copies are refused without creating or overwriting a layer");
        Check(Apply(image,meta,first)==first,"explicit binding still selects its own layer when copies exist");
        At(a,"d.artLayers.getByName('User copy').remove();var group=d.layerSets.add();group.name='User group';d.artLayers.getByName('User renamed result').move(group,ElementPlacement.INSIDE);return true;");
        Check(Apply(image,meta,0)==first,"a unique grouped result is recovered recursively");
        var second=new Dictionary<string,object>(meta);second["variant"]=2;BatchLayer.SetCanvas(second,image,meta);
        Check(Apply(image,second,0)==first,"an arriving second comp with missing binding reuses the same outer layer");
        Check(Convert.ToInt32(State()["count"])==1 && Convert.ToInt32(second["containerCompId"])!=Convert.ToInt32(meta["containerCompId"]),"both comps retain distinct identities in one layer");
        Check(Working()==working,"all placement operations preserve B document, layer and history");
        report["finalState"]=State();report["meta"]=meta;
    }
}
