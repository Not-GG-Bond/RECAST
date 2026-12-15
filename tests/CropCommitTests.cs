using System;
using PSAICanvas;
class CropCommitTests {
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    static void Main(){
        Check(CropCommit.IsPreview("Product.jpg @ 27.8% (裁剪预览, RGB/8#)","Product.jpg"),"Preview without a dirty star is visible to the taskbar");
        Check(!CropCommit.CanUseToolProof(true,true,true,"01","Product.jpg","Product.jpg",(long)(DateTime.UtcNow-DateTime.MinValue).TotalMilliseconds),"Preview indicator cannot authorize a later transform");
        Check(CropCommit.IsPreview("Example.psd @ 66.7% (裁剪预览, RGB/8) *","Example.psd"),"Chinese Photoshop native crop preview recognized");
        Check(CropCommit.IsPreview("Photo @ 100% (Crop Preview, RGB/16#) *","Photo"),"English Photoshop native crop preview recognized");
        Check(!CropCommit.IsPreview("Other.psd @ 66.7% (裁剪预览, RGB/8) *","Example.psd"),"another document cannot be committed");
        Check(!CropCommit.IsPreview("Example.psd @ 66.7% (Layer 1, RGB/8) *","Example.psd")&&!CropCommit.IsPreview("Example.psd @ 66.7% (裁剪预览 copy, RGB/8) *","Example.psd"),"ordinary layer and transform titles are not treated as crop previews");
        Check(!CropCommit.IsPreview("Example.psd @ 66.7% (裁剪预览, RGB/8) *","")&&!CropCommit.IsPreview("Photoshop","Example.psd"),"missing original document identity cannot confirm a crop");
        foreach(string suffix in new[]{"", " ","*"," *","  *  "})
            Check(CropCommit.IsPreview("A @ B.psd @ 33.3% (裁剪预览, RGB/8#)"+suffix,"A @ B.psd"),"saved and unsaved native crop titles: ["+suffix+"]");
        Check(CropCommit.IsPreview("A @ 66,7% (Crop Preview,RGB/8)","A"),"localized zoom and comma spacing");
        Check(CropCommit.IsPreview("A @ 50% （裁切預覽，RGB/16）","A"),"localized crop title");
        Check(!CropCommit.IsPreview("A @ 100% (裁剪预览, RGB/8) - dialog","A")&&!CropCommit.IsPreview(null,"A"),"dialog suffix and missing title rejected");
        Check(CropCommit.CanUseToolProof(true,true,true,"01","test","test",200),"explicit recent crop with unchanged window and rejected COM");
        Check(!CropCommit.CanUseToolProof(true,true,true,"00","test","test",200) && !CropCommit.CanUseToolProof(true,true,true,"01","test","other",200) && !CropCommit.CanUseToolProof(true,true,false,"01","test","test",200),"wrong tool, document and window blocked");
        Check(!CropCommit.CanUseToolProof(true,true,true,"01","test","test",61000) && !CropCommit.CanUseToolProof(false,true,true,"01","test","test",200) && !CropCommit.CanUseToolProof(true,false,true,"01","test","test",200),"stale, implicit and accepted COM calls cannot confirm");
        Check(CropCommit.CanDispatch(true,true,true,true,100),"Explicit crop can confirm on the original canvas");
        Check(!CropCommit.CanDispatch(false,true,true,true,100) && !CropCommit.CanDispatch(true,false,true,true,100),"No Return for regular generation or a different window");
        Check(!CropCommit.CanDispatch(true,true,false,true,100) && !CropCommit.CanDispatch(true,true,true,false,100) && !CropCommit.CanDispatch(true,true,true,true,3000),"Editing, interrupted and expired requests cannot confirm");
        Check(!CropCommit.TryCommit(IntPtr.Zero,"Example.psd",()=>true),"missing Photoshop window cannot dispatch Return");
    }
}
