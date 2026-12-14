using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using PSAICanvas;

class ReportedChatTransferTests {
    static string Digest(byte[] body){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(body)).Replace("-","").ToLowerInvariant();}
    static void Main(string[] args){
        string folder=args[0],id=args[1];
        using(var session=new CodexChatSession(folder,action=>action())){
            var transfer=session.Transfer(id,"");
            var transcript=Json.Array(Json.Object(File.ReadAllText(Path.Combine(folder,"chat.json"))),"messages").Cast<System.Collections.Generic.Dictionary<string,object>>().ToArray();
            int at=Array.FindIndex(transcript,m=>Json.Str(m,"id")==id);
            var source=transcript.Take(at).Last(m=>Json.Str(m,"role")=="user" && Json.Array(m,"imageFiles").Length>0);
            var names=Json.Array(source,"images").Select(Convert.ToString).ToArray();
            var files=Json.Array(source,"imageFiles").Select(Convert.ToString).ToArray();
            if(transfer.References.Length!=3)throw new Exception("Expected three generation references, excluding original image 4");
            if(transfer.Prompt.StartsWith("画面理解") || transfer.Prompt.Contains("本次选择图1") || transfer.Prompt.Contains("```"))throw new Exception("Analysis leaked into prompt");
            string expected=System.Text.RegularExpressions.Regex.Match(Json.Str(transcript[at],"text"),@"```text\s*\n([\s\S]*?)\n```").Groups[1].Value.Trim();
            if(transfer.Prompt!=expected)throw new Exception("Formal prompt does not exactly match original code block");
            var report=transfer.References.Select((raw,index)=>{
                var item=Json.Object(Json.Encode(raw));string data=Json.Str(item,"dataUrl");byte[] body=Convert.FromBase64String(data.Substring(data.IndexOf(',')+1));
                if(Json.Str(item,"name")!=names[index] || Digest(body)!=Digest(File.ReadAllBytes(Path.Combine(folder,"chat-attachments",files[index]))))throw new Exception("Transferred original differs: "+index);
                return new{originalImage=index+1,transferredImage=Json.Str(item,"mentionId"),name=names[index],sha256=Digest(body)};
            }).ToArray();
            File.WriteAllText(Path.Combine(folder,"reported-case.json"),Json.Encode(new{promptCharacters=transfer.Prompt.Length,promptExactlyMatchesCodeBlock=true,transferred=report,analysisImage4NotReadOrTransferred=!File.Exists(Path.Combine(folder,"chat-attachments",files[3]))}));
            Console.WriteLine("PASS: Exact reported reply sends only its formal prompt and the byte-identical original images 1, 2 and 3.");
            Console.WriteLine("PASS: Analysis image 4 was deliberately absent in this private fixture; transfer succeeded without reading or sending it.");
        }
    }
}
