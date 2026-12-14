using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PSAICanvas {
// Parse only explicit reference declarations. Merely discussing an image does
// not make it a generation reference or remove other attached images.
internal static class ChatGenerationContent {
    const string Number=@"[0-9０-９]{1,4}(?![0-9０-９])";
    const string Image=@"[@＠]?(?:参考图|图片|图)\s*"+Number;
    const string List=Image+@"(?:\s*(?:以及|和|与|及|[、,，+＋/&])\s*(?:"+Image+"|"+Number+@"))*";
    static readonly Regex Mention=new Regex(@"(?<prefix>[@＠]?(?:参考图|图片|图)\s*)(?<number>"+Number+")");
    static readonly Regex Declaration=new Regex(@"(?:生图参考(?:图)?|生成参考(?:图)?|本次(?:选择|使用|垫入|垫图)|(?:只|仅)(?:选择|使用|用|垫入|垫图|垫))\s*[:：]?\s*(?<list>"+List+")");
    static readonly Regex NamedDeclaration=new Regex(@"(?:^|\n)\s*(?:垫图|参考图选择)\s*[:：]\s*(?<list>"+List+")");
    static readonly Regex FixedBefore=new Regex(@"固定(?:垫图|参考(?:图)?|产品卡)?\s*[:：为是]?\s*(?<list>"+List+")");
    static readonly Regex FixedAfter=new Regex(@"(?<list>"+List+@")[^。；;\r\n，,]{0,36}(?:固定不变|固定垫图|固定参考|固定产品卡|产品卡[（(]固定)");
    static readonly Regex UnfixedBefore=new Regex(@"(?:取消|解除|不再|不要)\s*固定\s*(?<list>"+List+")");
    static readonly Regex UnfixedAfter=new Regex(@"(?<list>"+List+@")\s*(?:不再固定|取消固定|解除固定)");
    static readonly Regex UnfixedAll=new Regex(@"(?:取消|解除)\s*(?:所有|全部)\s*固定(?:参考)?图?");
    internal sealed class PinDirective {public int Number;public bool Pinned;public int Index;}
    internal static IEnumerable<PinDirective> PinDirectives(string text){
        text=Plain(text);var result=new List<PinDirective>();
        foreach(var match in FixedBefore.Matches(text).Cast<Match>().Concat(FixedAfter.Matches(text).Cast<Match>())){
            string prefix=text.Substring(Math.Max(0,match.Index-6),Math.Min(6,match.Index));
            if(Regex.IsMatch(prefix,@"(?:取消|解除|不再|不要|不能|别|不)(?:把|将)?\s*$") || Regex.IsMatch(match.Value,@"不是|并非|(?:不再|取消|解除)固定"))continue;
            foreach(int number in Numbers(match.Groups["list"].Value))result.Add(new PinDirective{Number=number,Pinned=true,Index=match.Index});
        }
        foreach(var match in UnfixedBefore.Matches(text).Cast<Match>().Concat(UnfixedAfter.Matches(text).Cast<Match>()))foreach(int number in Numbers(match.Groups["list"].Value))result.Add(new PinDirective{Number=number,Pinned=false,Index=match.Index});
        foreach(Match match in UnfixedAll.Matches(text))result.Add(new PinDirective{Number=0,Pinned=false,Index=match.Index});
        return result.OrderBy(d=>d.Index);
    }
    static readonly Regex ExcludedBefore=new Regex(@"(?:分析参考(?:图)?|仅(?:用于)?分析|(?:不(?:再)?|不要|别)(?:垫入|垫图|垫|使用|发送))\s*[:：]?\s*(?<list>"+List+")");
    static readonly Regex ExcludedAfter=new Regex(@"(?<list>"+List+@")\s*(?:本身)?\s*(?:(?:仅|只)(?:用作|用于|作|做|供)?(?:分析|理解)|不(?:再)?(?:垫入|垫图|垫|使用|发送|参与生图|用于生图))");
    static readonly Regex NoReferences=new Regex(@"(?:不(?:再)?(?:垫入|使用|发送)(?:任何|全部|所有)?参考图(?!\s*[0-9０-９])|不垫(?:任何|全部|所有)?图(?!\s*[0-9０-９])|无需垫图|生图参考(?:图)?\s*[:：]\s*(?:无|不使用))");
    static int ParseNumber(string value){return int.Parse(new string(value.Select(c=>c>='０' && c<='９'?(char)('0'+c-'０'):c).ToArray()));}
    static IEnumerable<int> Numbers(string list){return Regex.Matches(list,Number).Cast<Match>().Select(m=>ParseNumber(m.Value));}
    static string Plain(string value){return (value??"").Replace("**","").Replace("__","").Replace("`","");}
    static void Validate(IEnumerable<int> numbers,int count,int[] available=null){if(numbers.Any(n=>n<1 || n>count || available!=null && !available.Contains(n)))throw new Exception("生图参考图编号超出这段对话的附图范围，请检查图号后重试。");}
    static void Apply(string text,bool[] included,int[] pinned=null,int[] available=null){
        text=Plain(text);var declarations=Declaration.Matches(text).Cast<Match>().Concat(NamedDeclaration.Matches(text).Cast<Match>()).OrderBy(m=>m.Index).ToArray();
        if(NoReferences.IsMatch(text))Array.Clear(included,0,included.Length);
        foreach(var declaration in declarations){var chosen=Numbers(declaration.Groups["list"].Value).ToArray();Validate(chosen,included.Length,available);Array.Clear(included,0,included.Length);foreach(int number in chosen.Concat(pinned??new int[0]))included[number-1]=true;}
        foreach(var match in FixedBefore.Matches(text).Cast<Match>().Concat(FixedAfter.Matches(text).Cast<Match>())){var numbers=Numbers(match.Groups["list"].Value).ToArray();Validate(numbers,included.Length,available);foreach(int number in numbers)included[number-1]=true;}
        foreach(var match in ExcludedBefore.Matches(text).Cast<Match>().Concat(ExcludedAfter.Matches(text).Cast<Match>())){var numbers=Numbers(match.Groups["list"].Value).ToArray();Validate(numbers,included.Length,available);foreach(int number in numbers)included[number-1]=false;}
    }
    public static int[] References(int count,string reply,IEnumerable<string> userInstructions,string selectedText,int[] pinned=null,int[] available=null){
        var included=Enumerable.Range(1,count).Select(n=>available==null || available.Contains(n)).ToArray();
        Apply(reply,included,null,available);
        foreach(int number in pinned??new int[0])included[number-1]=true;
        // The user's explicit instructions take precedence over assistant prose.
        foreach(string instruction in userInstructions)Apply(instruction,included,pinned,available);
        if(!string.IsNullOrWhiteSpace(selectedText))Apply(selectedText,included,pinned,available);
        return Enumerable.Range(1,count).Where(n=>included[n-1]).ToArray();
    }
    public static string Remap(string prompt,int[] numbers,int count){
        var mapping=numbers.Select((number,index)=>new{number,index}).ToDictionary(x=>x.number,x=>x.index+1);
        return Mention.Replace(prompt,match=>{
            int old=ParseNumber(match.Groups["number"].Value),next;
            if(old<1 || old>count || !mapping.TryGetValue(old,out next))throw new Exception("提示词仍引用未参与生图的图"+old+"，请修改提示词或将该图加入垫图后重试。");
            return match.Groups["prefix"].Value+next;
        });
    }
    public static string Prompt(string reply,string selectedText){
        if(!string.IsNullOrWhiteSpace(selectedText)){
            if(selectedText.Length>32000)throw new Exception("生图提示词最多 32000 字符。");
            return selectedText.Trim();
        }
        string normalized=reply.Replace("\r\n","\n");
        var blocks=Regex.Matches(normalized,@"(?m)^\s*(?<fence>`{3,}|~{3,})\s*(?<language>[^\n]*)\n(?<body>[\s\S]*?)^\s*\k<fence>\s*$").Cast<Match>()
            .Where(m=>Regex.IsMatch(m.Groups["language"].Value.Trim(),@"\A(?:text|plaintext|plain|prompt)?\z",RegexOptions.IgnoreCase) && !string.IsNullOrWhiteSpace(m.Groups["body"].Value)).ToArray();
        if(blocks.Length>1)throw new Exception("这条回复有多段提示词，请先选中要生成的那一段再点生图。");
        if(blocks.Length==1)return Limited(blocks[0].Groups["body"].Value.Trim());
        var heading=Regex.Match(normalized,@"(?m)^\s*(?:#{1,6}\s*)?(?:\*\*)?(?:可直接(?:复制|使用)的(?:画面|生图)?提示词|(?:完整|最终|正式|生图|画面)提示词)(?:\*\*)?\s*[:：]\s*(?:\*\*)?");
        return Limited((heading.Success?normalized.Substring(heading.Index+heading.Length):normalized).Trim());
    }
    static string Limited(string prompt){if(prompt.Length==0)throw new Exception("没有可用的生图提示词。");if(prompt.Length>32000)throw new Exception("生图提示词最多 32000 字符。");return prompt;}
}
}
