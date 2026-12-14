using System;
using System.Collections.Generic;
using PSAICanvas;
class GenerationPlanTests {
    static void Check(bool v,string name){if(!v)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    static bool NativeFrame(GenerationPlan p,int width,int height) {
        if(p.width!=width || p.height!=height || p.paddedWidth!=width || p.paddedHeight!=height || p.left!=0 || p.top!=0)return false;
        // A native return at either tier must retain the entire frame, then map
        // its landmarks back to the same source pixels without a second crop.
        foreach(int scale in new[]{1,2}) {
            double returnedWidth=width*scale,returnedHeight=height*scale;
            double cropLeft=(double)p.left/p.paddedWidth*returnedWidth,cropTop=(double)p.top/p.paddedHeight*returnedHeight;
            double cropWidth=(double)p.width/p.paddedWidth*returnedWidth,cropHeight=(double)p.height/p.paddedHeight*returnedHeight;
            if(cropLeft!=0 || cropTop!=0 || cropWidth!=returnedWidth || cropHeight!=returnedHeight)return false;
            foreach(double fraction in new[]{0.0,.13,.5,.91,1.0}) {
                double x=width*fraction,y=height*(1-fraction);
                double apiX=(x+p.left)/p.paddedWidth*returnedWidth,apiY=(y+p.top)/p.paddedHeight*returnedHeight;
                if(Math.Abs((apiX-cropLeft)/cropWidth*p.width-x)>1e-8 || Math.Abs((apiY-cropTop)/cropHeight*p.height-y)>1e-8)return false;
            }
        }
        return true;
    }
    static string Aspect(string ratio){return "{\"generationConfig\":{\"imageConfig\":{\"aspectRatio\":\""+ratio+"\"}}}";}
    static void Main() {
        var s=new Dictionary<string,object>{{"imageProtocol","gemini"},{"imageModel","gemini-nano-banana-2.1"},{"geminiExtra","{\"generationConfig\":{\"temperature\":0.4}}"}};
        var p=GenerationPlan.Create(s,4000,3000);var config=Json.Object(Json.Str(s,"geminiExtra"));
        Check(p.label=="4K" && p.aspect=="4:3" && p.paddedWidth==4018 && p.paddedHeight==3000 && p.left==9 && p.top==0 && p.width==4000 && p.height==3000 && Json.Encode(config).Contains("0.4"),"large Gemini context pads to the native 2400:1792 frame while preserving 4K, source bounds and custom parameters");
        p=GenerationPlan.Create(s,1200,800);Check(p.label=="2K" && p.aspect=="4:3","existing explicit aspect is honored when reusing a prepared configuration");
        s["geminiExtra"]="{}";p=GenerationPlan.Create(s,1000,377);Check(p.paddedWidth>=1000 && p.paddedHeight>=377 && p.left>=0 && p.top>=0,"arbitrary context gets padding rather than distortion");
        s["geminiExtra"]="{}";p=GenerationPlan.Create(s,3000,2000);Check(p.label=="4K" && p.aspect=="3:2","3000x2000 automatically requests 4K without changing the target size");
        s["geminiExtra"]="{}";p=GenerationPlan.Create(s,2048,2048);Check(p.label=="2K","2048-pixel boundary uses 2K");
        s["geminiExtra"]="{}";p=GenerationPlan.Create(s,2049,2049);Check(p.label=="4K","more than 2048 pixels uses 4K");
        string[] ratios={"1:1","2:3","3:2","3:4","4:3","4:5","5:4","9:16","16:9","21:9"};
        int[,] sizes={{2048,2048},{1696,2528},{2528,1696},{1792,2400},{2400,1792},{1856,2304},{2304,1856},{1536,2752},{2752,1536},{3168,1344}};
        foreach(var model in ModelCatalog.Presets)if(ModelCatalog.HasLegacyBananaFrame(model.id))for(int i=0;i<ratios.Length;i++) {
            s["imageModel"]=model.id;
            foreach(int scale in new[]{1,2}) {
                int width=sizes[i,0]*scale,height=sizes[i,1]*scale;
                s["resolution"]="auto";s["geminiExtra"]="{}";p=GenerationPlan.Create(s,width,height);
                Check(p.label==(scale==1?"2K":"4K") && p.aspect==ratios[i] && NativeFrame(p,width,height),model.label+" native "+p.label+" "+width+"x"+height+" has no gray padding and retains identity return mapping");
                var request=(Dictionary<string,object>)((Dictionary<string,object>)Json.Object(Json.Str(s,"geminiExtra"))["generationConfig"])["imageConfig"];
                Check(Json.Str(request,"aspectRatio")==ratios[i],model.label+" native geometry keeps nominal API aspect "+ratios[i]);
                s["geminiExtra"]=Aspect(ratios[i]);p=GenerationPlan.Create(s,width,height);
                Check(p.aspect==ratios[i] && NativeFrame(p,width,height),model.label+" explicit "+ratios[i]+" preserves native "+width+"x"+height+" frame");
            }
            s.Remove("resolution");
            s["geminiExtra"]="{}";p=GenerationPlan.Create(s,sizes[i,0]+1,sizes[i,1]);Check(p.label=="4K",model.label+" upgrades when native 2K width is exceeded: "+ratios[i]);
            s["geminiExtra"]="{}";p=GenerationPlan.Create(s,sizes[i,0],sizes[i,1]+1);Check(p.label=="4K",model.label+" upgrades when native 2K height is exceeded: "+ratios[i]);
        }
        s["imageModel"]=ModelCatalog.DefaultModel;s["geminiExtra"]="{}";p=GenerationPlan.Create(s,2752,1536);
        Check(p.label=="2K" && NativeFrame(p,2752,1536),"reported 2752x1536 frame stays 2K with no 12-row padding, crop or return stretching");
        foreach(var dimensions in new[]{new[]{2101,1536},new[]{2103,1536},new[]{2112,1414}}){s["geminiExtra"]="{}";p=GenerationPlan.Create(s,dimensions[0],dimensions[1]);Check(p.label=="2K","observed context "+dimensions[0]+"x"+dimensions[1]+" fits Banana 2K");}
        s["resolution"]="4K";s["geminiExtra"]="{}";p=GenerationPlan.Create(s,2752,1536);Check(p.label=="4K" && NativeFrame(p,2752,1536),"explicit 4K remains honored when 2K would fit, without changing the native frame geometry");s.Remove("resolution");
        s["geminiExtra"]=Aspect("4:3");p=GenerationPlan.Create(s,1920,1080);Check(p.aspect=="4:3" && p.paddedWidth==1920 && p.paddedHeight==1434 && p.top==177 && p.width==1920 && p.height==1080,"explicit different aspect adds real padding using that aspect's native frame without resizing the source");
        s["geminiExtra"]=Aspect("16:9");p=GenerationPlan.Create(s,1920,1080);Check(p.paddedWidth==1935 && p.paddedHeight==1080 && p.left==7,"exact nominal 16:9 still receives the small real padding needed by the rounded native frame");
        s["geminiExtra"]=Aspect("7:5");p=GenerationPlan.Create(s,800,600);Check(p.aspect=="7:5" && p.label=="2K" && p.paddedWidth==840 && p.paddedHeight==600,"unknown manual aspect retains nominal compatibility geometry and resolution fallback");
        s["imageModel"]="custom-gemini";s["geminiExtra"]="{}";p=GenerationPlan.Create(s,2752,1536);Check(p.label=="4K" && p.paddedWidth==2752 && p.paddedHeight==1548,"unknown Gemini models keep the resolution and nominal geometry compatibility fallback instead of assuming Banana dimensions");s["imageModel"]=ModelCatalog.DefaultModel;
        s["geminiExtra"]="{\"generationConfig\":{\"imageConfig\":{\"aspectRatio\":\"1:1\"}}}";p=GenerationPlan.Create(s,1800,2000);Check(p.label=="2K","small padded context remains 2K");
        s["geminiExtra"]="{\"generationConfig\":{\"imageConfig\":{\"aspectRatio\":\"21:9\"}}}";p=GenerationPlan.Create(s,1800,2000);Check(p.label=="4K","aspect padding is included when choosing the resolution tier");
        s["resolution"]="default";s["geminiExtra"]="{}";p=GenerationPlan.Create(s,1000,700);Check(p.label=="平台默认" && !Json.Str(s,"geminiExtra").Contains("imageSize"),"provider-default mode does not force a resolution");
        s["geminiExtra"]=Aspect("16:9");p=GenerationPlan.Create(s,2752,1536);Check(p.label=="平台默认" && NativeFrame(p,2752,1536) && !Json.Str(s,"geminiExtra").Contains("imageSize"),"provider-default tier uses known native geometry without forcing an imageSize");
        s=new Dictionary<string,object>{{"imageModel","gpt-image-2.5-sunburst"},{"imageProtocol","openai"}};
        p=GenerationPlan.Create(s,4000,1200);Check(p.size=="1536x1024" && p.paddedHeight>1200,"GPT uses standard supported sizes with aspect padding");
        s["resolution"]="4K";s["extra"]="{\"size\":\"1024x1024\",\"quality\":\"high\"}";
        p=GenerationPlan.Create(s,1000,700);Check(p.label=="4K" && p.size=="4096x2736" && p.paddedWidth>=1000 && p.paddedHeight>=700,"explicit GPT 4K overrides stale lower size and uses the verified landscape request");
        p=GenerationPlan.Create(s,700,1000);Check(p.size=="2736x4096" && p.label=="4K","explicit GPT 4K preserves portrait orientation");
        p=GenerationPlan.Create(s,1000,1000);Check(p.size=="4096x4096" && p.paddedWidth==1000 && p.paddedHeight==1000,"explicit GPT square 4K retains the complete frame");
        s["resolution"]="2K";p=GenerationPlan.Create(s,1000,1000);Check(p.size=="2048x2048" && p.label=="2K","explicit GPT 2K requests real pixels instead of the 1024 default");
        Check(GenerationPlan.ResolutionWarning("4K",4096,4096)=="" && GenerationPlan.ResolutionWarning("4K",5504,3072)=="" && GenerationPlan.ResolutionWarning("4K",4096,2736)=="","native 4K square, tall and wide frames pass output verification");
        Check(GenerationPlan.ResolutionWarning("4K",1344,1800).Contains("1344×1800") && GenerationPlan.ResolutionWarning("4K",2048,2048).Contains("4K") && GenerationPlan.ResolutionWarning("2K",1254,1254).Contains("2K"),"small provider returns are explicitly reported instead of relabeled as the requested tier");
        Check(GenerationPlan.ResolutionWarning("2K",2752,1536)=="" && GenerationPlan.ResolutionWarning("平台默认",1024,1024)=="","native Banana 2K and provider default do not produce false 4K warnings");
        s=new Dictionary<string,object>{{"imageModel","seedream-5-pro"},{"imageProtocol","openai"},{"resolution","4K"}};
        p=GenerationPlan.Create(s,3000,1000);Check(p.size=="4K" && p.paddedWidth==3000 && p.paddedHeight==1000,"Seedream requests explicit 4K while preserving reference aspect");
    }
}
