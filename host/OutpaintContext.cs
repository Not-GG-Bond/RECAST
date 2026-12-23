using System;
using System.Collections.Generic;
using System.Globalization;

namespace PSAICanvas {
// Added only after prompt refinement, and only for edge-fill/outpaint requests.
// Image 1 is the target frame; user references follow it; the untouched original
// anchor follows those references. This index is not a user-facing reference ID.
public static class OutpaintContext {
    public const double DefaultOverlap=.1;
    static string ImageNumber(int number){return number.ToString(CultureInfo.InvariantCulture);}
    public static double OverlapFraction(IDictionary<string,object> context){
        const string invalid="扩图衔接范围缺失或无效，请重新读取画面后再生成。重叠比例应在 0%–18% 之间。";
        object value;
        if(context==null || !context.TryGetValue("overlapFraction",out value) || !(value is byte || value is sbyte || value is short || value is ushort || value is int || value is uint || value is long || value is ulong || value is float || value is double || value is decimal))throw new InvalidOperationException(invalid);
        double fraction=Convert.ToDouble(value,CultureInfo.InvariantCulture);
        // Zero is valid for irregular transparent holes without an edge band.
        if(double.IsNaN(fraction) || double.IsInfinity(fraction) || fraction<0 || fraction>.18)throw new InvalidOperationException(invalid);
        return fraction;
    }
    public static string AnchorInstruction(int userReferenceCount){
        if(userReferenceCount<0 || userReferenceCount>int.MaxValue-2)throw new ArgumentOutOfRangeException("userReferenceCount");
        return "图片"+ImageNumber(userReferenceCount+2)+"是内部原始定位参考，位于全部用户参考图之后。它是图片1在本次生成前、尚未裁掉细节的原始画面，保留了接缝重叠带内原有主体的边缘、反射和结构，用于核对身份与位置。这个图片序号不是用户参考图编号，不替代用户参考图，也不表示最终画面需要白边或背景补边。外围为扩画布留下的纯白或透明空白是待扩展区域，不是场景内容，不要照抄成最终白边；原有画面中的真实白色内容仍需保留。同样，图片1中已挖空且蒙版允许编辑的外围区域，即使在此原始参考中呈灰色、米色、黑色或其他实色，也只是扩图占位，应依据相邻真实画面延续背景、光照、纹理与反射，不复制占位色块；未被挖空的真实纯色背景仍需保留。最终输出画幅与坐标以图片1为准。";
    }
    public static string AppendInstruction(string prompt,string directions,int anchorImageNumber){
        if(anchorImageNumber<2)throw new ArgumentOutOfRangeException("anchorImageNumber");
        // Keep refined/custom prompts verbatim, including whitespace and repeats.
        // Do not rerun a generic rewrite after adding these geometry constraints.
        string result=prompt??"";
        if(!string.IsNullOrWhiteSpace(directions))result+=(result.Length==0?"":"\n\n")+"本次补充要求：\n"+directions;
        return result+(result.Length==0?"":"\n\n")+
            "扩图与边缘衔接约束：\n"+
            "图片1是扩展后的完整目标画幅，空白区域也属于该画幅。输出保持与图片1一致的画面坐标；保留主体身份、大小、位置、透视和原有光位，不自行放大主体、缩放原图、移动镜头、裁切或重新构图。\n"+
            "先观察与空白相交的可见边线、背景材质、景深虚化程度和光影渐变，顺着原有透视与消失点自然延展到新画幅。若接缝处是简洁的棚拍墙面、柔焦背景或柔和渐变光影，必须严格延续同样的细腻度、虚化程度、暗部明度与色温，不得凭空增强纹理对比度、不得加粗石纹/条纹或制造水平分割线；只有原图边界明确存在窗框、栏杆、地板缝等结构时才自然延续。利用向原图内侧开放的接缝重叠区域完成无痕衔接，绝不在原图边界留下一条明暗跳变线或硬接缝。保留用户明确提出的修改要求，不自行新增无关装饰。\n"+
            "填充范围以图片1的待补透明区域及最后一张蒙版标明的可编辑区域为准，包含接缝重叠带；蒙版保护区域保持原样，不把受保护的原图整体重绘。\n"+
            "使用图片"+ImageNumber(anchorImageNumber)+"的生成前原始定位参考核对重叠带内被遮住的主体边缘、反射和原有细节；它不是用户参考图编号，也不是最终白边背景要求。参考中的外围纯白或透明扩展空白需要自然补全，不要照抄为场景或白边。完整输出画幅始终由图片1确定。";
    }
}
}
