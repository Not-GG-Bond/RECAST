using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
class FakeStartupHost {
    static void Main(string[] args){
        using(var gate=new Mutex(false,"Local\\PSAIFillStartupFixture-"+Environment.UserName)){
            gate.WaitOne();try{File.AppendAllText(Environment.GetEnvironmentVariable("PSAIFILL_STARTUP_TEST_LOG"),new JavaScriptSerializer().Serialize(args)+Environment.NewLine,new UTF8Encoding(false));}finally{gate.ReleaseMutex();}
        }
    }
}
