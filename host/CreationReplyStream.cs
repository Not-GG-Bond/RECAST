using System;
using System.Globalization;
using System.Text;

namespace PSAICanvas {
// Incremental JSON string decoding. Never expose a JSON envelope, prompt,
// reasoning or a dangling escape/surrogate as conversational body.
internal static class CreationReplyStream {
    static bool String(string s,ref int i,out string value){
        var b=new StringBuilder();value="";
        if(i>=s.Length || s[i++]!='"')return false;
        while(i<s.Length){
            char c=s[i++];
            if(c=='"'){value=b.ToString();return true;}
            if(c<' '){value="";return false;}
            if(c=='\\'){
                if(i>=s.Length)break;c=s[i++];
                if(c=='u'){
                    if(i+4>s.Length)break;ushort code;
                    if(!ushort.TryParse(s.Substring(i,4),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out code))return false;
                    i+=4;c=(char)code;
                }else switch(c){case '"':case '\\':case '/':break;case 'n':c='\n';break;case 'r':c='\r';break;case 't':c='\t';break;case 'b':c='\b';break;case 'f':c='\f';break;default:return false;}
            }
            b.Append(c);
        }
        value=b.ToString();
        if(value.Length>0 && char.IsHighSurrogate(value[value.Length-1]))value=value.Substring(0,value.Length-1);
        return false;
    }
    public static string Read(string raw){
        if(string.IsNullOrEmpty(raw))return "";
        int i=raw.IndexOf('{');if(i<0)return "";i++;
        while(i<raw.Length){
            while(i<raw.Length && char.IsWhiteSpace(raw[i]))i++;
            string key;if(!String(raw,ref i,out key))return "";
            while(i<raw.Length && char.IsWhiteSpace(raw[i]))i++;
            if(i>=raw.Length || raw[i++]!=':')return "";
            while(i<raw.Length && char.IsWhiteSpace(raw[i]))i++;
            if(key=="reply"){
                if(i>=raw.Length || raw[i]!='"')return "";
                string value;String(raw,ref i,out value);return value;
            }
            // Skip entire other values, including nested objects/arrays.
            int depth=0;bool found=false;
            while(i<raw.Length){
                char c=raw[i];
                if(c=='"'){string ignored;if(!String(raw,ref i,out ignored))return "";continue;}
                if(c=='{' || c=='[')depth++;
                else if(c=='}' || c==']'){if(depth==0)return "";depth--;}
                else if(c==',' && depth==0){i++;found=true;break;}
                i++;
            }
            if(!found)return "";
        }
        return "";
    }
}
}
