using System;
using System.Windows.Forms;

namespace PSAICanvas {
// Keep the UI message loop independent of the embedded HWND. The default
// Application.Run(Form) ends the whole process when that HWND is destroyed,
// even when no FormClosing event was raised and a generation is still pending.
internal sealed class PanelApplicationContext:ApplicationContext {
    readonly Form panel;
    internal PanelApplicationContext(Form panel){this.panel=panel;panel.FormClosed+=PanelClosed;Application.Idle+=ShowPanel;}
    void ShowPanel(object sender,EventArgs args){Application.Idle-=ShowPanel;panel.Show();}
    void PanelClosed(object sender,FormClosedEventArgs args){ExitThread();}
    protected override void Dispose(bool disposing){if(disposing){Application.Idle-=ShowPanel;panel.FormClosed-=PanelClosed;panel.Dispose();}base.Dispose(disposing);}
}
}
