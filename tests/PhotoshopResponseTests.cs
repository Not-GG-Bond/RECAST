using System;
using System.Collections.Generic;
using PSAICanvas;

// Pure response decoding tests: no COM, Photoshop process, windows, or API.
class PhotoshopResponseTests {
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS: "+message);}
    static void Invalid(string input,string label){
        Exception failure=null;try{Photoshop.DecodeResponse(input);}catch(Exception error){failure=error;}
        Check(failure is PhotoshopOutcomeUnknownException && !(failure is NullReferenceException) && !(failure is PhotoshopBusyException),label+" fails safely without a retry classification");
        Check(failure.Message=="Photoshop 未返回有效的执行结果，本次执行状态无法确认，请检查画面后再操作。" && failure.InnerException==null && !failure.ToString().Contains("PRIVATE_SCRIPT_RESPONSE"),label+" exposes no raw response or parser exception");
    }
    static void Main(){try{
        Check((string)Photoshop.DecodeResponse("{\"ok\":true,\"value\":\"已完成\"}")=="已完成","a valid scalar result is decoded");
        var data=(Dictionary<string,object>)Photoshop.DecodeResponse("{\"ok\":true,\"value\":{\"docId\":17,\"selected\":true}}");
        Check(Convert.ToInt32(data["docId"])==17 && (bool)data["selected"],"a valid metadata result retains its values");
        Check(Photoshop.DecodeResponse("{\"ok\":true,\"value\":null}")==null,"a valid null value remains distinct from a missing response");
        Check(!(bool)Photoshop.DecodeResponse("{\"ok\":true,\"value\":false}"),"a successful false value remains a valid result");
        Check(Photoshop.PlacementId(17)==17,"positive PS ID accepted");
        foreach(object invalid in new object[]{null,0,-1,true,"17",1.5}){
            try{Photoshop.PlacementId(invalid);throw new Exception("invalid write ID accepted");}
            catch(PhotoshopOutcomeUnknownException){Check(true,"invalid write ID must not trigger another placement");}
        }
        const string scriptError="Error: 导出图像：磁盘空间不足";Exception original=null;
        try{Photoshop.DecodeResponse(Json.Encode(new{ok=false,error=scriptError}));}catch(Exception error){original=error;}
        Check(original!=null && original.Message==scriptError,"an actual Photoshop script error keeps its original stage and message");
        Invalid(null,"a null COM result");Invalid("","an empty COM result");Invalid(" \r\n\t","whitespace");Invalid("null","JSON null");
        Invalid("{PRIVATE_SCRIPT_RESPONSE","malformed JSON");Invalid("[\"PRIVATE_SCRIPT_RESPONSE\"]","an array response");Invalid("\"PRIVATE_SCRIPT_RESPONSE\"","a scalar response");
        Invalid("true","a boolean response");Invalid("17","a numeric response");
        Invalid("{}","a missing envelope");Invalid("{\"value\":1}","a missing success flag");Invalid("{\"ok\":true}","a missing success value");
        Invalid("{\"ok\":\"true\",\"value\":1}","a string success flag");Invalid("{\"ok\":false}","a missing script error");
        Invalid("{\"ok\":false,\"error\":null}","a null script error");Invalid("{\"ok\":false,\"error\":7}","a non-text script error");
        Invalid("{\"ok\":false,\"error\":\" \"}","an empty script error");
    }catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}}
}
