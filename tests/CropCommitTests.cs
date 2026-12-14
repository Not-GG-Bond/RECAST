using System;
using PSAICanvas;
class CropCommitTests {
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    static void Main(){
        Check(CropCommit.IsPreview("Example.psd @ 66.7% (裁剪预览, RGB/8) *","Example.psd"),"Chinese Photoshop native crop preview recognized");
        Check(CropCommit.IsPreview("Photo @ 100% (Crop Preview, RGB/16#) *","Photo"),"English Photoshop native crop preview recognized");
        Check(!CropCommit.IsPreview("Other.psd @ 66.7% (裁剪预览, RGB/8) *","Example.psd"),"another document cannot be committed");
        Check(!CropCommit.IsPreview("Example.psd @ 66.7% (Layer 1, RGB/8) *","Example.psd")&&!CropCommit.IsPreview("Example.psd @ 66.7% (裁剪预览 copy, RGB/8) *","Example.psd"),"ordinary layer and transform titles are not treated as crop previews");
        Check(!CropCommit.IsPreview("Example.psd @ 66.7% (裁剪预览, RGB/8) *","")&&!CropCommit.IsPreview("Photoshop","Example.psd"),"missing original document identity cannot confirm a crop");
        Check(!CropCommit.TryCommit(IntPtr.Zero,"Example.psd",()=>true),"missing Photoshop window cannot dispatch Return");
    }
}
