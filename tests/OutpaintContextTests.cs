using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using PSAICanvas;

class OutpaintContextTests {
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    static void Reject(Action action,string name){try{action();}catch(ArgumentOutOfRangeException){Check(true,name);return;}throw new Exception(name);}
    static void RejectOverlap(IDictionary<string,object> context,string name){try{OutpaintContext.OverlapFraction(context);}catch(InvalidOperationException error){Check(error.Message.Contains("重新读取画面") && error.Message.Contains("0%–18%"),name);return;}throw new Exception(name);}
    static void Main(){try{Run();}catch(Exception error){Console.WriteLine("FAIL: "+error.Message);Environment.ExitCode=1;}}
    static void Run(){
        RejectOverlap(null,"missing outpaint context cannot silently substitute a default overlap");
        RejectOverlap(new Dictionary<string,object>(),"an omitted overlapFraction is rejected before generation");
        foreach(object invalid in new object[]{double.NaN,double.PositiveInfinity,double.NegativeInfinity,-.01,.180001,.25,1,null,"0.08","0.15",true,false})RejectOverlap(new Dictionary<string,object>{{"overlapFraction",invalid}},"invalid overlap rejects "+(invalid==null?"null":invalid.GetType().Name+" "+invalid));
        foreach(object valid in new object[]{0,.08,.1,.12,.15,.18,0L,.08m,.12m,.15m,.18m}){
            double actual=OutpaintContext.OverlapFraction(new Dictionary<string,object>{{"overlapFraction",valid}});
            Check(actual==Convert.ToDouble(valid,CultureInfo.InvariantCulture),"validated overlap preserves serializer numeric value "+valid+" ("+valid.GetType().Name+")");
        }
        foreach(int count in new[]{0,1,5}){
            int number=count+2;string guide=OutpaintContext.AnchorInstruction(count);
            Check(guide.StartsWith("图片"+number+"是内部原始定位参考") && guide.Contains("全部用户参考图之后"),"untouched anchor follows the target and all "+count+" user references at image "+number);
            Check(guide.Contains("图片1在本次生成前、尚未裁掉细节的原始画面") && guide.Contains("不是用户参考图编号") && guide.Contains("不表示最终画面需要白边") && guide.Contains("画幅与坐标以图片1为准"),"anchor is original geometry evidence rather than another user reference or a final white border, refs="+count);
            Check(guide.Contains("主体的边缘、反射和结构") && guide.Contains("纯白或透明空白是待扩展区域") && guide.Contains("不是场景内容") && guide.Contains("真实白色内容仍需保留"),"full untouched source retains seam identity while artificial canvas blanks are distinguished from real white content, refs="+count);
            Check(guide.Contains("已挖空且蒙版允许编辑") && guide.Contains("灰色、米色、黑色或其他实色") && guide.Contains("不复制占位色块") && guide.Contains("未被挖空的真实纯色背景仍需保留"),"solid canvas placeholders follow the target and mask without erasing protected real solid backgrounds, refs="+count);
            string constrained=OutpaintContext.AppendInstruction("自然向外延伸","保留现有文字",number);
            Check(constrained.Contains("使用图片"+number+"的生成前原始定位参考") && constrained.Contains("最后一张蒙版") && constrained.Contains("向原图内侧开放的接缝重叠区域"),"outpaint constraints address the actual anchor and editable seam instead of treating the anchor as the mask, refs="+count);
        }
        string original="  自定义：左侧增加空间\r\n保留图1、图2的文字；不要重新打光。  ";
        string directions="重新打光仅限新增区域；添加用户要求的标牌，保持字样 XYZ。";
        string result=OutpaintContext.AppendInstruction(original,directions,7);
        Check(result.StartsWith(original+"\n\n") && result.Contains("本次补充要求：\n"+directions),"refined prompt whitespace, user reference labels and custom directions survive verbatim");
        Check(result.Contains("保留用户明确提出的修改要求") && result.Contains("只增加用户要求的内容") && result.Contains("不自行新增无关装饰"),"generic continuity rules retain explicit requested additions without inventing decorations");
        Check(result.Contains("主体身份、大小、位置、透视和原有光位") && result.Contains("画面坐标") && result.Contains("背景、材质纹理、反射、轮廓与结构") && result.Contains("蒙版保护区域保持原样"),"outpaint locks existing subject coordinates, lighting and protected content while extending general scene structure");
        string repeated="延伸背景。\n延伸背景。\n保留不同细节。";
        Check(OutpaintContext.AppendInstruction(repeated,"",2).StartsWith(repeated+"\n\n"),"repeated user sentences are never discarded by content deduplication");
        Check(OutpaintContext.AppendInstruction(null,null,2).StartsWith("扩图与边缘衔接约束：") && !OutpaintContext.AppendInstruction("","  ",2).Contains("本次补充要求"),"promptless generative fill gets constraints without a bogus custom-direction section");
        string fixedRules=OutpaintContext.AnchorInstruction(0)+OutpaintContext.AppendInstruction("","",2);
        foreach(string scene in new[]{"锅","烤鸡","食材","不锈钢","盘子","勺子","植物","珠宝","木桌","厨房"})Check(!fixedRules.Contains(scene),"generic expansion policy contains no product or scene special case: "+scene);
        var culture=Thread.CurrentThread.CurrentCulture;
        try{Thread.CurrentThread.CurrentCulture=new CultureInfo("ar-SA");Check(OutpaintContext.AnchorInstruction(5).StartsWith("图片7") && OutpaintContext.AppendInstruction("","",7).Contains("使用图片7"),"API image positions use stable numeric labels across locale settings");}finally{Thread.CurrentThread.CurrentCulture=culture;}
        Reject(()=>OutpaintContext.AnchorInstruction(-1),"negative user reference counts are rejected");
        Reject(()=>OutpaintContext.AnchorInstruction(int.MaxValue),"reference index overflow is rejected");
        Reject(()=>OutpaintContext.AppendInstruction("用户要求","",1),"image 1 cannot be mislabeled as the original anchor");
    }
}
