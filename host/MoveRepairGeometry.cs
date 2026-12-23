using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;

namespace PSAICanvas {
// Vision supplies semantic search areas, not a pixel mask. Actual masks come
// from the captured layer alpha + matching its pixels in the BEFORE composite.
// A newly created cutout layer is allowed. Ambiguous/repeated objects or changed
// scale/rotation are rejected rather than assigning guessed source coordinates.
public static class MoveRepairGeometry {
    sealed class Sample {internal int X,Y;}
    sealed class Hit {internal int X,Y;internal double Error;}
    static Rectangle Box(Dictionary<string,object> visual,string name,int width,int height){
        var a=Json.Array(visual,name);if(a.Length!=4)throw new Exception("移动分析未提供完整的 A/B 定位依据。");
        double[] v=a.Select(Convert.ToDouble).ToArray();if(v.Any(x=>double.IsNaN(x)||double.IsInfinity(x)||x<0||x>1) || v[2]<=v[0] || v[3]<=v[1])throw new Exception("移动分析的区域坐标无效。");
        return Rectangle.FromLTRB((int)Math.Floor(v[0]*width),(int)Math.Floor(v[1]*height),(int)Math.Ceiling(v[2]*width),(int)Math.Ceiling(v[3]*height));
    }
    public static MoveRepairAnalysis Build(byte[] beforePng,byte[] afterPng,byte[] layerPng,string response,CancellationToken token){
        token.ThrowIfCancellationRequested();var visual=Json.Object(response);
        if(!Json.Bool(visual,"matched") || Json.Str(visual,"objectCount")!="1" || Json.Bool(visual,"ambiguous",true) || !Json.Bool(visual,"translationOnly") || Json.Bool(visual,"protectedSubjectsIncluded",true))throw new Exception("无法安全确认一个产品的源 A 与目标 B，或包含须保护的手部/食物，未自动生成。");
        var before=new MoveRepairPixels(beforePng);var after=new MoveRepairPixels(afterPng);
        if(layerPng==null)throw new Exception("未读取移动后产品的图层形状，未猜测矩形选区。");
        var layer=new MoveRepairPixels(layerPng);int width=before.Width,height=before.Height;
        if(after.Width!=width || after.Height!=height || layer.Width!=width || layer.Height!=height)throw new Exception("移动前后画布网格不一致。");
        Rectangle sourceGuide=Box(visual,"sourceBox",width,height),destGuide=Box(visual,"destinationBox",width,height);
        int left=width,top=height,right=0,bottom=0;long alphaCount=0;
        for(int y=0;y<height;y++){token.ThrowIfCancellationRequested();for(int x=0;x<width;x++)if(layer.Bytes[(y*width+x)*4+3]>8){left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x+1);bottom=Math.Max(bottom,y+1);alphaCount++;}}
        if(alphaCount<24 || alphaCount>width*(long)height*.7)throw new Exception("当前图层不是可明确定位的单个抠图对象，未生成。");
        var bounds=Rectangle.FromLTRB(left,top,right,bottom);var overlap=Rectangle.Intersect(bounds,destGuide);
        if(overlap.Width*(long)overlap.Height<bounds.Width*(long)bounds.Height*.75)throw new Exception("分析的新位置与实际产品图层不一致。");
        int step=Math.Max(1,(int)Math.Ceiling(Math.Sqrt(bounds.Width*(double)bounds.Height/192)));
        var samples=new List<Sample>();
        for(int y=top;y<bottom;y+=step)for(int x=left;x<right;x+=step)if(layer.Bytes[(y*width+x)*4+3]>=248)samples.Add(new Sample{X=x,Y=y});
        if(samples.Count<16)throw new Exception("产品透明度过高，无法可靠匹配原位置。");
        // Constant red does not imply a textureless product. Use the same
        // three channels as matching, with an independent mean per channel.
        double texture=0;
        for(int c=0;c<3;c++){
            double mean=samples.Average(p=>(double)layer.Bytes[(p.Y*width+p.X)*4+c]);
            texture+=samples.Average(p=>Math.Pow(layer.Bytes[(p.Y*width+p.X)*4+c]-mean,2));
        }
        if(texture/3<24)throw new Exception("产品纹理不足，原位置匹配不可靠，未猜测 A。");
        int minX=Math.Max(0,sourceGuide.Left-bounds.Width/3),maxX=Math.Min(width-bounds.Width,sourceGuide.Right-bounds.Width*2/3);
        int minY=Math.Max(0,sourceGuide.Top-bounds.Height/3),maxY=Math.Min(height-bounds.Height,sourceGuide.Bottom-bounds.Height*2/3);
        if(maxX<minX || maxY<minY)throw new Exception("原位置定位超出画布。");
        int searchStep=Math.Max(1,(int)Math.Ceiling(Math.Sqrt((maxX-minX+1)*(double)(maxY-minY+1)/20000)));
        Func<int,int,double> score=(x,y)=>{
            double sum=0;foreach(var p in samples){int a=(p.Y*width+p.X)*4,b=((y+p.Y-top)*width+x+p.X-left)*4;for(int c=0;c<3;c++)sum+=Math.Abs(layer.Bytes[a+c]-before.Bytes[b+c]);}return sum/(samples.Count*3);
        };
        var hits=new List<Hit>();
        for(int y=minY;y<=maxY;y+=searchStep){token.ThrowIfCancellationRequested();for(int x=minX;x<=maxX;x+=searchStep)hits.Add(new Hit{X=x,Y=y,Error=score(x,y)});}
        var coarse=hits.OrderBy(h=>h.Error).Take(6).ToArray();
        foreach(var h in coarse)for(int y=Math.Max(minY,h.Y-searchStep);y<=Math.Min(maxY,h.Y+searchStep);y++){token.ThrowIfCancellationRequested();for(int x=Math.Max(minX,h.X-searchStep);x<=Math.Min(maxX,h.X+searchStep);x++)hits.Add(new Hit{X=x,Y=y,Error=score(x,y)});}
        var best=hits.OrderBy(h=>h.Error).First();
        double rival=hits.Where(h=>Math.Abs(h.X-best.X)>Math.Max(3,bounds.Width/3) || Math.Abs(h.Y-best.Y)>Math.Max(3,bounds.Height/3)).Select(h=>h.Error).DefaultIfEmpty(255).Min();
        if(best.Error>12 || rival-best.Error<Math.Max(2,best.Error*.3) || Math.Abs(best.X-left)+Math.Abs(best.Y-top)<2)throw new Exception("原位置不唯一或产品已缩放/变形，未猜测 A/B。");
        // The model's search box is only a hint. An identical source outside
        // that box must not be silently ignored. Cheap RGB anchors prune the
        // global scan; survivors use the full template score. Runs off the UI.
        var anchors=Enumerable.Range(0,6).Select(i=>samples[i*(samples.Count-1)/5]).ToArray();
        double ambiguity=Math.Max(2,best.Error*.3),anchorTolerance=12+best.Error*3;
        for(int y=0;y<=height-bounds.Height;y++){token.ThrowIfCancellationRequested();for(int x=0;x<=width-bounds.Width;x++){
            if(Math.Abs(x-best.X)<=Math.Max(3,bounds.Width/3) && Math.Abs(y-best.Y)<=Math.Max(3,bounds.Height/3))continue;
            bool possible=true;foreach(var p in anchors){int a=(p.Y*width+p.X)*4,b=((y+p.Y-top)*width+x+p.X-left)*4;
                if(Math.Abs(layer.Bytes[a]-before.Bytes[b])>anchorTolerance || Math.Abs(layer.Bytes[a+1]-before.Bytes[b+1])>anchorTolerance || Math.Abs(layer.Bytes[a+2]-before.Bytes[b+2])>anchorTolerance){possible=false;break;}}
            if(possible && score(x,y)-best.Error<ambiguity)throw new Exception("原画面有多个相同产品，无法独立确认源 A，未自动生成。");
        }}
        byte[] source=new byte[width*height*4],dest=new byte[source.Length];
        for(int i=3;i<source.Length;i+=4){source[i]=255;dest[i]=255;}
        // Include actual antialiased cutout pixels plus separate outer cleanup rims:
        // source A needs wider expansion to remove residual contact shadows and
        // fringe halos; destination B stays tighter to blend edges without
        // disturbing surrounding pixels. The LLM search box never becomes a mask.
        int minSide=Math.Min(bounds.Width,bounds.Height);
        int sourceRim=Math.Max(4,Math.Min(20,(int)Math.Ceiling(minSide*.04)));
        int destRim=Math.Max(2,Math.Min(8,(int)Math.Ceiling(minSide*.02)));
        for(int y=top;y<bottom;y++){token.ThrowIfCancellationRequested();for(int x=left;x<right;x++){
            if(layer.Bytes[(y*width+x)*4+3]<=8)continue;
            Set(dest,width,height,x,y);Set(source,width,height,x-left+best.X,y-top+best.Y);
        }}
        source=Dilate(source,width,height,sourceRim,token);dest=Dilate(dest,width,height,destRim,token);
        // Cleanup belongs outside the object. Even a 1px enclosed transparent
        // hole is protected; plain dilation would otherwise close it.
        var holes=InteriorHoles(layer.Bytes,width,bounds,token);
        for(int y=0;y<bounds.Height;y++){token.ThrowIfCancellationRequested();for(int x=0;x<bounds.Width;x++)if(holes[y*bounds.Width+x]==0){
            Clear(source,width,best.X+x,best.Y+y);Clear(dest,width,left+x,top+y);
        }}
        // Changes outside the two verified object shapes indicate another edit
        // or multiple moving subjects. Do not silently repair a guessed pair.
        int outsideChanged=0;for(int y=0;y<height;y++){token.ThrowIfCancellationRequested();for(int x=0;x<width;x++){
            int i=(y*width+x)*4;if(source[i]>0 || dest[i]>0)continue;
            if(Math.Abs(before.Bytes[i]-after.Bytes[i])>12 || Math.Abs(before.Bytes[i+1]-after.Bytes[i+1])>12 || Math.Abs(before.Bytes[i+2]-after.Bytes[i+2])>12)outsideChanged++;
        }}
        if(outsideChanged>Math.Max(8,alphaCount/200))throw new Exception("A/B 之外还有明显修改，无法安全归属本次移动。");
        return new MoveRepairAnalysis{matched=true,source=Json.Str(visual,"source"),destination=Json.Str(visual,"destination"),instruction=Json.Str(visual,"instruction"),sourceMask=MoveRepairPixels.Png(source,width,height),destinationMask=MoveRepairPixels.Png(dest,width,height)};
    }
    static void Set(byte[] bytes,int width,int height,int x,int y){if(x<0 || y<0 || x>=width || y>=height)return;int i=(y*width+x)*4;bytes[i]=bytes[i+1]=bytes[i+2]=255;}
    static void Clear(byte[] bytes,int width,int x,int y){int i=(y*width+x)*4;bytes[i]=bytes[i+1]=bytes[i+2]=0;}
    static byte[] InteriorHoles(byte[] layer,int width,Rectangle bounds,CancellationToken token){
        int w=bounds.Width,h=bounds.Height;var cells=new byte[w*h];var seeds=new Stack<int>();
        for(int y=0;y<h;y++){token.ThrowIfCancellationRequested();for(int x=0;x<w;x++)if(layer[((bounds.Top+y)*width+bounds.Left+x)*4+3]>8)cells[y*w+x]=2;}
        for(int x=0;x<w;x++){seeds.Push(x);seeds.Push((h-1)*w+x);}for(int y=1;y<h-1;y++){seeds.Push(y*w);seeds.Push(y*w+w-1);}
        while(seeds.Count>0){token.ThrowIfCancellationRequested();int p=seeds.Pop();if(cells[p]!=0)continue;
            int y=p/w,x=p%w,left=x,right=x;while(left>0&&cells[y*w+left-1]==0)left--;while(right<w-1&&cells[y*w+right+1]==0)right++;
            for(int k=left;k<=right;k++)cells[y*w+k]=1;
            for(int dy=-1;dy<=1;dy+=2){int row=y+dy;if(row<0||row>=h)continue;bool inRun=false;
                for(int k=left;k<=right;k++){bool open=cells[row*w+k]==0;if(open&&!inRun)seeds.Push(row*w+k);inRun=open;}}
        }
        return cells;
    }
    static byte[] Dilate(byte[] mask,int width,int height,int radius,CancellationToken token){
        byte[] rows=new byte[width*height],output=new byte[mask.Length];
        for(int y=0;y<height;y++){token.ThrowIfCancellationRequested();int sum=0;
            for(int x=-radius;x<width;x++){if(x+radius<width && mask[(y*width+x+radius)*4]>0)sum++;if(x-radius-1>=0 && mask[(y*width+x-radius-1)*4]>0)sum--;if(x>=0)rows[y*width+x]=(byte)(sum>0?1:0);}}
        for(int x=0;x<width;x++){token.ThrowIfCancellationRequested();int sum=0;
            for(int y=-radius;y<height;y++){if(y+radius<height)sum+=rows[(y+radius)*width+x];if(y-radius-1>=0)sum-=rows[(y-radius-1)*width+x];if(y>=0){int i=(y*width+x)*4;output[i]=output[i+1]=output[i+2]=(byte)(sum>0?255:0);output[i+3]=255;}}}
        return output;
    }
}
}
