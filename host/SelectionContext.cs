namespace PSAICanvas {
public static class SelectionContext {
    public static string AppendInstruction(string prompt,int imageNumber) {
        return AppendInstruction(prompt,0,imageNumber);
    }
    public static string AppendInstruction(string prompt,int fullSceneImageNumber,int detailImageNumber) {
        if(fullSceneImageNumber<0 || detailImageNumber<0 || (fullSceneImageNumber<2 && detailImageNumber<2))throw new System.ArgumentOutOfRangeException("imageNumber");
        if(fullSceneImageNumber>0 && fullSceneImageNumber<2)throw new System.ArgumentOutOfRangeException("fullSceneImageNumber");
        if(detailImageNumber>0 && detailImageNumber<2)throw new System.ArgumentOutOfRangeException("detailImageNumber");
        if(fullSceneImageNumber>0 && detailImageNumber>0 && fullSceneImageNumber==detailImageNumber)throw new System.ArgumentException("内部上下文图编号必须不同。");
        string prefix=prompt??"";
        return prefix+(prefix.Length==0?"":"\n\n")+
            "局部选区的场景上下文说明："+
            (fullSceneImageNumber>0?"图片"+fullSceneImageNumber+"是本次 Photoshop 整张画布的低分辨率场景定位图，用来判断选区中物体的身份、所在位置、空间关系及周围环境；它是内部上下文，不是用户参考图，也不能作为输出画幅。":"")+
            (detailImageNumber>0?"图片"+detailImageNumber+"是从图片1选区附近截取并放大的原始局部图，没有任何彩色标记，只用于辨认细节与邻接纹理；它不是输出底图。":"")+
            "先结合完整场景和选区外四周的真实内容推断选区在画面中的作用，再决定生成什么。选区内的空白、白块、纯色占位、缺失内容以及需要替换的现有内容都属于待处理目标；除非用户明确要求保留，不能照搬选区原图、只做轻微调色或把原内容原样返回。必须在蒙版允许的区域生成有实质变化且连贯的新内容，不得原样保留空白或原图内容。准确编辑范围只由本次蒙版定义：蒙版白色可编辑、黑色保护；蒙版外原图保持原样。匹配相邻物体、材质、纹理、透视、光照与色彩，不沿选区边界描边，不新增无关主体。图片1仍是唯一输出画幅、位置和坐标基准。";
    }
}
}
