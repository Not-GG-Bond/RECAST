using System;
using System.Collections.Generic;

namespace PSAICanvas {
// A lost WebView reply is not a failed disk write. Retrying the same save only
// retrieves its receipt; never applies the old settings/credential a second time.
// Receipts contain no settings or credentials and live for this host's lifetime.
public sealed class SettingsSaveReceipts {
    sealed class Receipt { public bool Complete; public Exception Error; }
    readonly Dictionary<string,Receipt> receipts=new Dictionary<string,Receipt>();
    public void Run(string operationId,Action save) {
        if(string.IsNullOrEmpty(operationId)){save();return;} // older pages
        Guid parsed;if(!Guid.TryParse(operationId,out parsed))throw new ArgumentException("保存请求标识无效。");
        Receipt receipt;
        if(receipts.TryGetValue(operationId,out receipt)){
            if(!receipt.Complete)throw new InvalidOperationException("上次保存仍在处理，请稍后确认结果。");
            if(receipt.Error!=null)throw receipt.Error;
            return;
        }
        receipt=new Receipt();receipts.Add(operationId,receipt);
        try{save();}catch(Exception error){receipt.Error=error;throw;}
        finally{receipt.Complete=true;}
    }
}
}
