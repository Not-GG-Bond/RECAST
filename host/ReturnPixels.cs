using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Threading.Tasks;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace PSAICanvas {
// Place only the display copy in a reserved transparent layer. Never downsample
// the saved result or use these bytes as the source of the final smart object.
internal static class ReturnPixels {
    public static Map Render(string file,Map meta){
        var b=Json.Array(meta,meta.ContainsKey("placementBounds")?"placementBounds":"bounds").Select(v=>Convert.ToDouble(v)).ToArray();
        int dw=Convert.ToInt32(meta["docWidth"]),dh=Convert.ToInt32(meta["docHeight"]);
        if(b.Length!=4 || b.Any(x=>Double.IsNaN(x)||Double.IsInfinity(x)||Math.Abs(x)>600000) || b[0]>=b[2] || b[1]>=b[3])return null;
        int x0=Math.Max(0,(int)Math.Floor(b[0])),y0=Math.Max(0,(int)Math.Floor(b[1]));
        int w=Math.Min(dw,(int)Math.Ceiling(b[2]))-x0,h=Math.Min(dh,(int)Math.Ceiling(b[3]))-y0;
        if(w<=0 || h<=0 || (long)w*h>16777216)return null;
        using(var src=new Bitmap(file))using(var dst=new Bitmap(w,h,PixelFormat.Format32bppArgb)){
            using(var g=Graphics.FromImage(dst))using(var opt=new ImageAttributes()){
                g.CompositingMode=CompositingMode.SourceCopy;
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.Half;
                opt.SetWrapMode(WrapMode.TileFlipXY);
                float x=(float)(b[0]-x0),y=(float)(b[1]-y0),r=(float)(b[2]-x0),d=(float)(b[3]-y0);
                g.DrawImage(src,new[]{new PointF(x,y),new PointF(r,y),new PointF(x,d)},new RectangleF(0,0,src.Width,src.Height),GraphicsUnit.Pixel,opt);
            }
            var bytes=new byte[w*h*4];var data=dst.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try{for(int row=0;row<h;row++)Marshal.Copy(IntPtr.Add(data.Scan0,row*data.Stride),bytes,row*w*4,w*4);}finally{dst.UnlockBits(data);}
            bool visible=false;for(int i=0;i<bytes.Length;i+=4){byte blue=bytes[i];bytes[i]=bytes[i+2];bytes[i+2]=blue;visible|=bytes[i+3]!=0;}
            if(!visible)return null;
            return new Map{{"left",x0},{"top",y0},{"width",w},{"height",h},{"rgba",Convert.ToBase64String(bytes)}};
        }
    }
}
public static partial class Photoshop {
    static string QuoteRequest(object data){return Json.Encode(data).Replace("\u2028","\\u2028").Replace("\u2029","\\u2029");}
    // Reserve only at explicit capture, never by activating an inactive target.
    internal static Map ReserveSlot(Map meta,bool fixtureOnly){
        var request=new {fixture=fixtureOnly,doc=meta["docId"],layer=meta["sourceLayerId"],name=meta["docName"],marker="RECAST · "+Guid.NewGuid().ToString("N")};
        return (Map)Run("var req="+QuoteRequest(request)+";"+@"
if(!app.documents.length)return null;
if(app.documents.length<2 || (req.fixture && (app.documents.length!==2 || req.name!=='RECAST fixture B 115')))return null;
var doc=app.activeDocument,src=doc.activeLayer,s=stringIDToTypeID;
if(req.fixture)for(var i=0;i<2;i++){
 var test=app.documents[i];if(test.name!==(test.id===req.doc?'RECAST fixture B 115':'RECAST fixture A 115')||test.width.as('px')>512||test.height.as('px')>512)return null;
 var saved=false;try{saved=!!test.fullName;}catch(unsaved){}if(saved)return null;
}
if(doc.id!==req.doc||doc.name!==req.name||src.id!==req.layer||doc.mode!==DocumentMode.RGB||doc.bitsPerChannel!==BitsPerChannelType.EIGHT||src.parent.typename!=='Document'||src.grouped||doc.activeChannels.length!==3)return null;
try{if(doc.selection.bounds)return null;}catch(noSelection){}
var r=new ActionReference();r.putProperty(s('property'),s('targetLayersIDs'));r.putEnumerated(s('document'),s('ordinal'),s('targetEnum'));
if(executeActionGet(r).getList(s('targetLayersIDs')).count!==1)return null;
var layer=null;
function reserve(){layer=doc.artLayers.add();layer.name=req.marker;doc.activeLayer=src;}
try{doc.suspendHistory('RECAST · 准备回填','reserve()');
 var hr=new ActionReference();hr.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));
 return {layer:layer.id,history:executeActionGet(hr).getInteger(s('ID')),marker:req.marker,doc:doc.id,name:doc.name};
}catch(e){if(layer)try{layer.remove();}catch(ignore){}return null;}");
    }
    internal static string RetireSlot(Map slot){
        var spec=new {name=slot["name"],doc=slot["doc"],layer=slot["layer"],history=slot["history"],marker=slot["marker"]};
        return Convert.ToString(Run("var req="+QuoteRequest(spec)+";"+@"
if(!app.documents.length||app.activeDocument.id!==req.doc)return 'wait';
var doc=app.activeDocument,s=stringIDToTypeID,layer=null;
for(var i=0;i<doc.artLayers.length;i++)if(doc.artLayers[i].id===req.layer){layer=doc.artLayers[i];break;}
if(!layer)return 'absent';
if(doc.activeLayer.id===req.layer||layer.name!==req.marker||layer.kind!==LayerKind.NORMAL||layer.allLocked)return 'changed';
var hr=new ActionReference();hr.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));
if(doc.name!==req.name||executeActionGet(hr).getInteger(s('ID'))!==req.history)return 'changed';
var b=layer.bounds;if(b[2].as('px')>b[0].as('px')&&b[3].as('px')>b[1].as('px'))return 'changed';
layer.remove();return 'removed';"));
    }
}
}
