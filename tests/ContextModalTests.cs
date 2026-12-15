using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;
using PSAICanvas;
internal static class ContextModalTests {
    static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    public static async Task Run(){
        using(var form=new Form{Width=430,Height=220,ShowInTaskbar=false,Text="RECAST private controls"}){
            var commit=new Button{Text="提交变换 (Enter)",Left=16,Top=12,Width=160};
            var flip=new Button{Text="水平翻转",Left=16,Top=55,Width=160};
            var copy=new Button{Text="水平翻转",Left=16,Top=100,Width=160};
            int clicks=0;flip.Click+=(s,e)=>clicks++;form.Controls.AddRange(new Control[]{commit,flip,copy});form.Show();
            int pid=Process.GetCurrentProcess().Id;IntPtr handle=form.Handle;
            Func<string,Task<bool>> invoke=command=>Task.Run(()=>ContextModal.TryInvoke(handle,pid,"transform",command,()=>true));
            Check(!await invoke("flipX"),"ambiguous buttons rejected");
            copy.Visible=false;commit.Enabled=false;
            Check(!await invoke("flipX"),"missing transform confirmation rejected");
            commit.Enabled=true;int checks=0;
            Check(!await Task.Run(()=>ContextModal.TryInvoke(handle,pid,"transform","flipX",()=>++checks==1)),"late context change rejected");
            Check(!await invoke("unknown") && clicks==0,"no click on invalid commands");
            Check(await invoke("flipX"),"one unique enabled control was invoked");await Task.Delay(150);
            Check(clicks==1,"one click delivered in the private desktop");
            commit.Text="点按可提交对文字图层所做的编辑";flip.Text="点按可取消对文字图层所做的编辑";
            Check(await Task.Run(()=>ContextModal.TryInvoke(handle,pid,"text","cancelEdit",()=>true)),"type cancellation targets the actual cancel control");await Task.Delay(150);
            Check(clicks==2,"one type cancellation delivered");
        }
    }
}
