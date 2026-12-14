using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

class ChatComposerLayoutTests : Form {
    readonly string root, output;
    readonly WebView2 web = new WebView2 { Dock = DockStyle.Fill };
    int passed, unexpectedCommands;
    string appearance = "ios", theme = "dark", modelLabel = "GPT-6.1-Sol";
    bool busy;
    protected override bool ShowWithoutActivation { get { return true; } }
    [STAThread] static void Main(string[] args) {
        Application.EnableVisualStyles();
        Application.Run(new ChatComposerLayoutTests(args[0], args[1]));
    }
    ChatComposerLayoutTests(string source, string artifacts) {
        root = Path.GetFullPath(source); output = Path.GetFullPath(artifacts);
        StartPosition = FormStartPosition.Manual; Location = new Point(-32000, -32000);
        ShowInTaskbar = false; ClientSize = new Size(480, 700); Controls.Add(web);
        Load += async delegate {
            try { await Run(); }
            catch (Exception ex) { Console.WriteLine("FAIL: " + ex); Environment.ExitCode = 1; }
            finally { Close(); }
        };
    }
    object State() {
        return new {
            connected = true, busy = busy, status = busy ? "正在回复" : "已连接 · 就绪",
            model = "gpt-6.1-sol", effort = "max", draft = "请保持产品结构，优化光影。",
            models = new[] { new {
                model = "gpt-6.1-sol", displayName = modelLabel, defaultReasoningEffort = "medium",
                supportedReasoningEfforts = new[] {
                    new { reasoningEffort = "low" }, new { reasoningEffort = "medium" },
                    new { reasoningEffort = "high" }, new { reasoningEffort = "max" },
                    new { reasoningEffort = "ultra" }
                }
            } },
            messages = new[] { new { id = "sample", role = "assistant", text = "保留产品结构与标识，优化表面光影和细节。" } },
            skills = new[] { new { name = "metal", label = "不锈钢质感优化", description = "保持结构，优化金属反射", path = "fixture/metal" } },
            selectedSkill = "fixture/metal"
        };
    }
    void Message(object sender, CoreWebView2WebMessageReceivedEventArgs e) {
        var message = Json.Object(e.WebMessageAsJson);
        string command = Json.Str(message, "command"); object value = true;
        if (command == "chat-init") value = State();
        else if (command == "ui-init") value = new { appearance = appearance, theme = theme };
        else if (command != "chat-draft" && command != "chat-options" && command != "chat-skill") unexpectedCommands++;
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new { id = Json.Str(message, "id"), ok = true, value = value }));
    }
    async Task<string> Eval(string code) { return await web.CoreWebView2.ExecuteScriptAsync(code); }
    async Task Check(string code, string label) {
        string value = await Eval("Boolean(" + code + ")");
        if (value != "true") throw new Exception(label + "\nGeometry: " + await Eval("layoutGeometry()"));
        passed++; Console.WriteLine("PASS: " + label);
    }
    async Task Until(string code) {
        for (int i = 0; i < 250; i++) { if (await Eval("Boolean(" + code + ")") == "true") return; await Task.Delay(20); }
        throw new Exception("Readiness timeout: " + code);
    }
    async Task SavePreview(string name) {
        using (var stream = File.Create(Path.Combine(output, name + ".png")))
            await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
    }
    async Task Mouse(string selector) {
        var point = Json.Object(await Eval("(()=>{const r=document.querySelector(" + Json.Encode(selector) + ").getBoundingClientRect();return{x:r.x+r.width/2,y:r.y+r.height/2}})()"));
        double x = Convert.ToDouble(point["x"]), y = Convert.ToDouble(point["y"]);
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", Json.Encode(new { type = "mousePressed", x = x, y = y, button = "left", clickCount = 1 }));
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", Json.Encode(new { type = "mouseReleased", x = x, y = y, button = "left", clickCount = 1 }));
        await Task.Delay(180);
    }
    async Task Geometry(string label, int width) {
        await Check(@"(()=>{
            const c=document.querySelector('#composer').getBoundingClientRect(),
              controls=document.querySelector('.controls'), r=controls.getBoundingClientRect(),
              input=document.querySelector('#input').getBoundingClientRect(),
              hint=document.querySelector('.composer-hint').getBoundingClientRect(),
              footer=document.querySelector('footer').getBoundingClientRect(),
              actions=['attach','capture-current','copy-current','skill-toggle','effort-toggle','send','stop']
                .map(id=>document.getElementById(id)).filter(e=>!e.hidden);
            if(controls.scrollWidth>controls.clientWidth+1 || document.documentElement.scrollWidth>innerWidth ||
              footer.bottom>innerHeight+1 || hint.top<c.bottom || input.bottom>r.top-5 || r.bottom>c.bottom-8) return false;
            for(const e of actions){const b=e.getBoundingClientRect();
              if(b.width<28 || b.height<28 || b.left<c.left+8 || b.right>c.right-8 || b.top<r.top-.5 || b.bottom>r.bottom+.5) return false;
              const hit=document.elementFromPoint(b.x+b.width/2,b.y+b.height/2);
              if(!hit || !(e===hit || e.contains(hit))) return false;
            }
            for(let i=0;i<actions.length;i++)for(let j=i+1;j<actions.length;j++){
              const a=actions[i].getBoundingClientRect(), b=actions[j].getBoundingClientRect();
              if(Math.min(a.right,b.right)-Math.max(a.left,b.left)>.5 && Math.min(a.bottom,b.bottom)-Math.max(a.top,b.top)>.5)return false;
            }
            const button=document.querySelector('#send').hidden?document.querySelector('#stop'):document.querySelector('#send'),
              s=button.getBoundingClientRect(), css=getComputedStyle(button);
            return Math.abs(s.width-s.height)<.5 && s.width===34 && css.paddingLeft==='0px' && css.paddingRight==='0px';
        })()", label + " keeps every control inside the composer with reachable, non-overlapping 34px send/stop");
        await Check(@"(()=>{const a=document.getElementById('attach').getBoundingClientRect(),s=document.getElementById('send').hidden?document.getElementById('stop').getBoundingClientRect():document.getElementById('send').getBoundingClientRect();return Math.abs(s.top-a.top)<=3 && !document.querySelector('.controls > #model');})()", label + " uses one action row without a duplicate model selector");
        if (!busy) await Check(@"(()=>{const b=document.querySelector('#send').getBoundingClientRect(),s=document.querySelector('#send svg').getBoundingClientRect();return Math.abs((b.left+b.right-s.left-s.right)/2)<.5 && Math.abs((b.top+b.bottom-s.top-s.bottom)/2)<.5;})()", label + " centers the send arrow in its circle");
    }
    async Task Run() {
        var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(output, "profile"));
        await web.EnsureCoreWebView2Async(env);
        await web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("window.uiErrors=[];window.addEventListener('error',e=>uiErrors.push(e.message));window.addEventListener('unhandledrejection',e=>uiErrors.push(String(e.reason)));");
        web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local", Path.Combine(root, "web"), CoreWebView2HostResourceAccessKind.DenyCors);
        web.CoreWebView2.WebMessageReceived += Message;
        web.Source = new Uri("https://ps-ai-canvas.local/chat.html");
        await Until("document.getElementById('effort-toggle')?.textContent.includes('最高') && window.aiFillSelects");
        await Check("document.querySelector('#effort-toggle .effort-model-name').textContent==='6.1 Sol' && document.querySelector('#effort-toggle .effort-strength-name').textContent==='最高' && !document.getElementById('effort-toggle').textContent.includes('⌄') && !document.getElementById('skill-toggle').textContent.includes('⌄')","One compact model-strength pill and the skill action omit the extra dropdown arrows");
        await Eval(@"window.layoutGeometry=()=>({innerWidth,innerHeight,ui:document.documentElement.dataset.ui,theme:document.documentElement.dataset.theme,errors:uiErrors,rects:Object.fromEntries(['composer','input','attach','capture-current','copy-current','skill-toggle','model','effort-toggle','send','stop'].map(id=>{const e=document.getElementById(id),r=e.getBoundingClientRect();return[id,{left:r.left,right:r.right,top:r.top,bottom:r.bottom,width:r.width,height:r.height,hidden:e.hidden,padding:getComputedStyle(e).padding}]}))});");
        await Check("(()=>{const composer=getComputedStyle(document.getElementById('composer')).backgroundColor,page=getComputedStyle(document.body).backgroundColor;return composer!==page&&composer!=='rgba(0, 0, 0, 0)'})()", "Chat composer uses a subtly distinct field surface from the conversation background");
        foreach (string ui in new[] { "ios", "classic" }) foreach (string color in new[] { "dark", "light" }) {
            appearance = ui; theme = color;
            web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new { uiAppearance = ui, uiTheme = color }));
            foreach (int width in new[] { 480, 520, 550, 560, 561, 620, 900 }) {
                ClientSize = new Size(width, 700); await Task.Delay(70);
                await Geometry(ui + " " + color + " " + width, width);
                if (width == 480 || width == 900) await SavePreview(ui + "-" + color + "-" + width);
            }
        }
        appearance = "ios"; theme = "dark"; modelLabel = "GPT-6.1 Sol Very Long Model Name for Advanced Product Image Reasoning";
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new { uiAppearance = appearance, uiTheme = theme, chat = State() }));
        ClientSize = new Size(480, 540); await Task.Delay(70);
        string reference;
        using (var bitmap = new Bitmap(80, 67)) using (var graphics = Graphics.FromImage(bitmap)) using (var stream = new MemoryStream()) {
            graphics.Clear(Color.SteelBlue); graphics.FillEllipse(Brushes.LightSteelBlue, 18, 11, 44, 44);
            bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            reference = "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
        }
        await Eval("window.localReference=" + Json.Encode(reference) + ";");
        await Eval(@"document.querySelector('#input').value='优化产品表面质感。\n保持结构和商标。\n自然柔光。\n保留场景不变。';document.querySelector('#input').dispatchEvent(new Event('input',{bubbles:true}));const a=document.getElementById('attachments');for(let i=0;i<8;i++){const card=document.createElement('div');card.className='attachment';const image=document.createElement('img');image.src=window.localReference;image.alt='图'+(i+1);card.append(image);a.append(card);}");
        await Until("Array.from(document.querySelectorAll('#attachments img')).every(e=>e.complete&&e.naturalWidth>0)");
        await Geometry("480px multiline draft, selected skill, eight attachment cards and long model", 480);
        await Check("document.querySelector('#attachments').scrollWidth>document.querySelector('#attachments').clientWidth && document.querySelector('#selected-skill').getBoundingClientRect().bottom<=document.querySelector('#input').getBoundingClientRect().top", "Attachments scroll locally and the selected skill stays above multiline input");
        await SavePreview("ios-dark-480-multiline");
        await Mouse("#effort-toggle");
        await Check("(()=>{const e=document.querySelector('#effort-panel'),r=e.getBoundingClientRect();return !e.hidden&&r.left>=0&&r.right<=innerWidth&&r.top>=0&&r.bottom<=document.querySelector('.controls').getBoundingClientRect().top;})()", "Reasoning popup stays above both action rows and within the viewport");
        await SavePreview("ios-dark-480-effort");
        await Check("(()=>{const p=document.querySelector('#effort-panel').getBoundingClientRect(),m=document.querySelector('#model').getBoundingClientRect();return m.width<=180 && m.left>=p.left && m.right<=p.right && m.top>=p.top && m.bottom<=p.bottom;})()", "Long model name remains bounded inside the compact reasoning popover");
        await Mouse("#skill-toggle");
        await Check("(()=>{const e=document.querySelector('#skills-panel'),r=e.getBoundingClientRect();return !e.hidden&&r.left>=0&&r.right<=innerWidth&&r.top>=0&&r.bottom<=document.querySelector('.controls').getBoundingClientRect().top;})()", "Skills popup stays above both action rows and within the viewport");
        await Mouse("#effort-toggle");await Mouse("#model");
        await Check("(()=>{const r=document.querySelector('#liquid-select-menu').getBoundingClientRect();return window.aiFillSelects.isOpen()&&r.left>=0&&r.right<=innerWidth&&r.top>=0&&r.bottom<=innerHeight;})()", "Trusted pointer opens the long model menu inside the viewport");
        await Eval("window.aiFillSelects.close();");
        busy = true; web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new { chat = State() })); await Task.Delay(70);
        await Geometry("480px busy reply", 480);
        await Check("document.querySelector('#send').hidden && !document.querySelector('#stop').hidden", "Busy replies replace send with stop in the same grid cell");
        await Check("uiErrors.length===0", "All layouts and popup interactions complete without JavaScript errors");
        if (unexpectedCommands != 0) throw new Exception("Unexpected external bridge command count: " + unexpectedCommands);
        Console.WriteLine("PASS: " + passed + " chat layout assertions; no API, Photoshop, Codex or clipboard commands");
    }
}
