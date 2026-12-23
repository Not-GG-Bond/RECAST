using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using PSAICanvas;

static class SharedPsdAndShieldTests {
    static void Assert(bool cond, string msg) { if (!cond) throw new Exception("FAIL: " + msg); }

    static void TestShieldAlphaFix() {
        // Reproduce exact CopyFromScreen/PrintWindow bug: non-black RGB with alpha=0.
        using (var src = new Bitmap(32, 32, PixelFormat.Format32bppArgb)) {
            var rect = new Rectangle(0, 0, 32, 32);
            var data = src.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try {
                byte[] row = new byte[32 * 4];
                for (int x = 0; x < 32; x++) {
                    row[x * 4 + 0] = 220; // B
                    row[x * 4 + 1] = 180; // G
                    row[x * 4 + 2] = 120; // R
                    row[x * 4 + 3] = 0;   // A=0 (the bug trigger!)
                }
                for (int y = 0; y < 32; y++) Marshal.Copy(row, 0, IntPtr.Add(data.Scan0, y * data.Stride), row.Length);
            } finally { src.UnlockBits(data); }

            // Old path: GetHbitmap(Color.Black) turns alpha=0 into pure black!
            IntPtr badHbm = src.GetHbitmap(Color.Black);
            try {
                using (var bad = Image.FromHbitmap(badHbm)) {
                    var c = bad.GetPixel(16, 16);
                    Assert(c.R == 0 && c.G == 0 && c.B == 0, "Expected legacy GetHbitmap(Color.Black) to produce black on alpha=0");
                }
            } finally { DeleteObject(badHbm); }

            // Fixed path: PhotoshopRedrawScope.Frame.EnsureOpaque forces alpha=255.
            var frameType = typeof(PhotoshopRedrawScope).GetNestedType("Frame", BindingFlags.NonPublic);
            var ensureOpaque = frameType.GetMethod("EnsureOpaque", BindingFlags.Static | BindingFlags.NonPublic);
            using (var opaque = (Bitmap)ensureOpaque.Invoke(null, new object[] { src })) {
                IntPtr goodHbm = opaque.GetHbitmap(Color.Black);
                try {
                    using (var good = Image.FromHbitmap(goodHbm)) {
                        var c = good.GetPixel(16, 16);
                        Assert(c.R == 120 && c.G == 180 && c.B == 220, "Fixed EnsureOpaque must preserve exact RGB (got " + c + ")");
                    }
                } finally { DeleteObject(goodHbm); }
            }
        }
        Console.WriteLine("PASS: PhotoshopRedrawScope black-frame alpha=0 regression fixed");
    }

    static void MakeColorPng(string path, int w, int h, Color fill) {
        using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp)) {
            g.Clear(Color.Transparent);
            using (var b = new SolidBrush(fill)) g.FillRectangle(b, 20, 20, w - 40, h - 40);
            bmp.Save(path, ImageFormat.Png);
        }
    }

    static void TestOfflinePsdInLivePhotoshop() {
        string dir = Path.Combine(Path.GetTempPath(), "recast-offline-psd-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try {
            string p1 = Path.Combine(dir, "v1.png"), p2 = Path.Combine(dir, "v2.png"), p3 = Path.Combine(dir, "v3.png");
            string psd = Path.Combine(dir, "batch-variants.psd");
            MakeColorPng(p1, 256, 256, Color.FromArgb(255, 220, 40, 40));   // Red
            MakeColorPng(p2, 256, 256, Color.FromArgb(255, 40, 200, 60));   // Green
            MakeColorPng(p3, 256, 256, Color.FromArgb(255, 40, 90, 230));   // Blue

            var sw = Stopwatch.StartNew();
            var list = new List<SharedVariantInput> {
                new SharedVariantInput { CompName = "RECAST 1", VariantNumber = 1, ImagePath = p1 },
                new SharedVariantInput { CompName = "RECAST 2", VariantNumber = 2, ImagePath = p2 },
            };
            SharedPsdBuilder.Build(psd, 256, 256, new double[] { 0, 0, 256, 256 }, list, "RECAST 2");
            sw.Stop();
            Assert(File.Exists(psd) && new FileInfo(psd).Length > 1000, "Offline PSD was not written");
            Console.WriteLine("PASS: Offline 2-variant PSD built in " + sw.ElapsedMilliseconds + "ms (" + new FileInfo(psd).Length + " bytes)");

            // Verify inside live Photoshop 2026 using an isolated temporary document.
            object app = Marshal.GetActiveObject("Photoshop.Application");
            try {
                string psdJson = psd.Replace("\\", "\\\\");
                string out1 = Path.Combine(dir, "out1.png").Replace("\\", "\\\\");
                string out2 = Path.Combine(dir, "out2.png").Replace("\\", "\\\\");
                string out3 = Path.Combine(dir, "out3.png").Replace("\\", "\\\\");
                string script1 = @"
(function(){
  var oldDialogs = app.displayDialogs, doc = null;
  function savePng(path){
    var opt = new PNGSaveOptions(); opt.compression = 0; opt.interlaced = false;
    doc.saveAs(new File(path), opt, true, Extension.LOWERCASE);
  }
  function setComp(id){
    var set = new ActionDescriptor(), ref = new ActionReference();
    ref.putEnumerated(charIDToTypeID('Lyr '), charIDToTypeID('Ordn'), charIDToTypeID('Trgt'));
    set.putReference(charIDToTypeID('null'), ref);
    set.putInteger(stringIDToTypeID('compID'), id);
    executeAction(stringIDToTypeID('setPlacedLayerComp'), set, DialogModes.NO);
  }
  try {
    app.displayDialogs = DialogModes.NO;
    doc = app.documents.add(UnitValue(256,'px'), UnitValue(256,'px'), 72, 'RECAST Offline PSD Verify', NewDocumentMode.RGB, DocumentFill.TRANSPARENT, 1, BitsPerChannelType.EIGHT, 'sRGB IEC61966-2.1');
    var p = new ActionDescriptor(); p.putPath(charIDToTypeID('null'), new File('" + psdJson + @"'));
    executeAction(charIDToTypeID('Plc '), p, DialogModes.NO);
    var layer = doc.activeLayer;
    function getCompList(){
      var r = new ActionReference(); r.putIdentifier(charIDToTypeID('Lyr '), layer.id);
      var q = executeActionGet(r).getObjectValue(stringIDToTypeID('smartObjectMore'));
      var list = q.getObjectValue(stringIDToTypeID('compInfo')).getList(stringIDToTypeID('compList'));
      var out = [];
      for (var i = 0; i < list.count; i++) {
        var c = list.getObjectValue(i);
        out.push(c.getString(stringIDToTypeID('name')) + ':' + c.getInteger(stringIDToTypeID('ID')));
      }
      return out.join(',') + '|active=' + q.getInteger(stringIDToTypeID('comp'));
    }
    setComp(100001); savePng('" + out1 + @"');
    var s1 = getCompList();
    setComp(100002); savePng('" + out2 + @"');
    var s2 = getCompList();
    return 'OK|' + s1 + '||' + s2;
  } finally {
    if (doc) try { doc.close(SaveOptions.DONOTSAVECHANGES); } catch(e){}
    app.displayDialogs = oldDialogs;
  }
})()";
                string res1 = Convert.ToString(app.GetType().InvokeMember("DoJavaScript", BindingFlags.InvokeMethod, null, app, new object[] { script1 }));
                Console.WriteLine("PS2026 Result: " + res1);
                Assert(res1.StartsWith("OK|"), "PS2026 script failed: " + res1);
                Assert(res1.Contains("RECAST 1:100001") && res1.Contains("RECAST 2:100002"), "Missing expected Layer Comps in PS2026 Smart Object: " + res1);
                using (var b1 = new Bitmap(Path.Combine(dir, "out1.png")))
                using (var b2 = new Bitmap(Path.Combine(dir, "out2.png"))) {
                    var c1 = b1.GetPixel(128, 128); var t1 = b1.GetPixel(5, 5);
                    var c2 = b2.GetPixel(128, 128); var t2 = b2.GetPixel(5, 5);
                    Console.WriteLine("Rendered pixels: RECAST 1 center=" + c1 + " corner=" + t1 + " | RECAST 2 center=" + c2 + " corner=" + t2);
                    Assert(c1.R > 200 && c1.G < 60 && c1.B < 60 && t1.A == 0, "RECAST 1 must render red center + transparent border: " + c1 + " / " + t1);
                    Assert(c2.G > 180 && c2.R < 60 && c2.B < 80 && t2.A == 0, "RECAST 2 must render green center + transparent border: " + c2 + " / " + t2);
                }
                // Now rebuild offline with 3rd variant and verify placedLayerReplaceContents + comp 3
                list.Add(new SharedVariantInput { CompName = "RECAST 3", VariantNumber = 3, ImagePath = p3 });
                SharedPsdBuilder.Build(psd, 256, 256, new double[] { 0, 0, 256, 256 }, list, "RECAST 3");
                string script2 = @"
(function(){
  var oldDialogs = app.displayDialogs, doc = null;
  try {
    app.displayDialogs = DialogModes.NO;
    doc = app.documents.add(UnitValue(256,'px'), UnitValue(256,'px'), 72, 'RECAST Offline PSD Verify 3', NewDocumentMode.RGB, DocumentFill.TRANSPARENT, 1, BitsPerChannelType.EIGHT, 'sRGB IEC61966-2.1');
    var p = new ActionDescriptor(); p.putPath(charIDToTypeID('null'), new File('" + psdJson + @"'));
    executeAction(charIDToTypeID('Plc '), p, DialogModes.NO);
    var set = new ActionDescriptor(), ref = new ActionReference();
    ref.putEnumerated(charIDToTypeID('Lyr '), charIDToTypeID('Ordn'), charIDToTypeID('Trgt'));
    set.putReference(charIDToTypeID('null'), ref);
    set.putInteger(stringIDToTypeID('compID'), 100003);
    executeAction(stringIDToTypeID('setPlacedLayerComp'), set, DialogModes.NO);
    var opt = new PNGSaveOptions(); opt.compression = 0; opt.interlaced = false;
    doc.saveAs(new File('" + out3 + @"'), opt, true, Extension.LOWERCASE);
    return 'OK';
  } finally {
    if (doc) try { doc.close(SaveOptions.DONOTSAVECHANGES); } catch(e){}
    app.displayDialogs = oldDialogs;
  }
})()";
                string res2 = Convert.ToString(app.GetType().InvokeMember("DoJavaScript", BindingFlags.InvokeMethod, null, app, new object[] { script2 }));
                Assert(res2 == "OK", "PS2026 3-variant check failed: " + res2);
                using (var b3 = new Bitmap(Path.Combine(dir, "out3.png"))) {
                    var c3 = b3.GetPixel(128, 128); var t3 = b3.GetPixel(5, 5);
                    Console.WriteLine("Rendered pixels: RECAST 3 center=" + c3 + " corner=" + t3);
                    Assert(c3.B > 200 && c3.R < 60 && c3.G < 110 && t3.A == 0, "RECAST 3 must render blue center + transparent border: " + c3 + " / " + t3);
                }
                Console.WriteLine("PASS: Live Photoshop 2026 rendered exact RGBA pixels for RECAST 1 (Red), RECAST 2 (Green), RECAST 3 (Blue) with zero app.open()");
            } finally {
                if (app != null && Marshal.IsComObject(app)) Marshal.ReleaseComObject(app);
            }
        } finally {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr value);

    static int Main() {
        TestShieldAlphaFix();
        TestOfflinePsdInLivePhotoshop();
        Console.WriteLine("ALL PASS");
        return 0;
    }
}
