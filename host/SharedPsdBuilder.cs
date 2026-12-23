using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PSAICanvas {
public sealed class SharedVariantInput {
    public string CompName;
    public int VariantNumber;
    public string ImagePath;
    public double[] ImageBounds;
}

// Offline Photoshop PSD writer for plugin-owned multi-variant smart-object
// containers. Builds native 8-bit sRGB RGBA layers + Resource 1065 Layer Comps
// + per-layer shmd/cmls visibility without opening any temporary PS document.
public static class SharedPsdBuilder {
    static readonly byte[] CachedSrgbIcc = LoadSrgbIcc();

    static byte[] LoadSrgbIcc() {
        string sysColor = Path.Combine(Environment.SystemDirectory, "spool", "drivers", "color");
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles);
        string[] candidates = {
            Path.Combine(sysColor, "sRGB Color Space Profile.icm"),
            Path.Combine(sysColor, "sRGB_v4_ICC_preference.icc"),
            Path.Combine(programFiles, "Adobe", "Color", "Profiles", "Recommended", "sRGB Color Space Profile.icm"),
            Path.Combine(programFiles, "Adobe", "Color", "Profiles", "sRGB Color Space Profile.icm")
        };
        foreach (string path in candidates) {
            try {
                if (File.Exists(path)) {
                    byte[] bytes = File.ReadAllBytes(path);
                    if (bytes != null && bytes.Length >= 128) return bytes;
                }
            } catch { }
        }
        return null;
    }

    public static int CompIdFor(int variantNumber) {
        return 100000 + Math.Max(1, variantNumber);
    }

    public static void Build(string outputPath, int width, int height, double[] canvasBounds, IList<SharedVariantInput> variants, string activeCompName) {
        if (string.IsNullOrWhiteSpace(outputPath)) throw new ArgumentException("outputPath");
        if (width < 1 || height < 1 || width > 30000 || height > 30000) throw new ArgumentOutOfRangeException("width/height");
        if (variants == null || variants.Count == 0) throw new ArgumentException("variants");

        var prepared = new List<PreparedLayer>(variants.Count);
        int activeIndex = variants.Count - 1;
        for (int i = 0; i < variants.Count; i++) {
            var item = variants[i];
            if (item == null || string.IsNullOrWhiteSpace(item.CompName) || !File.Exists(item.ImagePath))
                throw new FileNotFoundException("方案图片不存在：" + (item == null ? "" : item.ImagePath));
            if (!string.IsNullOrEmpty(activeCompName) && string.Equals(item.CompName, activeCompName, StringComparison.Ordinal))
                activeIndex = i;
        }
        int activeCompId = CompIdFor(variants[activeIndex].VariantNumber);

        for (int i = 0; i < variants.Count; i++) {
            var item = variants[i];
            byte[] rgba = RenderLayerRgba(item.ImagePath, width, height, canvasBounds, item.ImageBounds);
            prepared.Add(new PreparedLayer {
                Name = item.CompName,
                Comment = "RECAST variation " + item.VariantNumber,
                CompId = CompIdFor(item.VariantNumber),
                LayerId = i + 2,
                Visible = i == activeIndex,
                Width = width,
                Height = height,
                Rgba = rgba
            });
        }

        string dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        using (var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None)) {
            WritePsd(fs, width, height, prepared, activeIndex, activeCompId);
        }
    }

    sealed class PreparedLayer {
        public string Name;
        public string Comment;
        public int CompId;
        public int LayerId;
        public bool Visible;
        public int Width;
        public int Height;
        public byte[] Rgba;
        public byte[][] ChannelPackets; // [0]=A(-1), [1]=R(0), [2]=G(1), [3]=B(2)
    }

    static byte[] RenderLayerRgba(string imagePath, int canvasW, int canvasH, double[] canvasBounds, double[] imageBounds) {
        using (var source = new Bitmap(imagePath)) {
            RectangleF dest = new RectangleF(0, 0, canvasW, canvasH);
            if (canvasBounds != null && canvasBounds.Length == 4 && imageBounds != null && imageBounds.Length == 4) {
                double cw = canvasBounds[2] - canvasBounds[0], ch = canvasBounds[3] - canvasBounds[1];
                if (cw > 0.001 && ch > 0.001) {
                    double sx = canvasW / cw, sy = canvasH / ch;
                    float x = (float)((imageBounds[0] - canvasBounds[0]) * sx);
                    float y = (float)((imageBounds[1] - canvasBounds[1]) * sy);
                    float w = (float)((imageBounds[2] - imageBounds[0]) * sx);
                    float h = (float)((imageBounds[3] - imageBounds[1]) * sy);
                    if (w > 0.5f && h > 0.5f) dest = new RectangleF(x, y, w, h);
                }
            }

            bool exactCopy = source.Width == canvasW && source.Height == canvasH &&
                Math.Abs(dest.X) < 0.01f && Math.Abs(dest.Y) < 0.01f &&
                Math.Abs(dest.Width - canvasW) < 0.01f && Math.Abs(dest.Height - canvasH) < 0.01f &&
                source.PixelFormat == PixelFormat.Format32bppArgb;

            Bitmap target = exactCopy ? source : new Bitmap(canvasW, canvasH, PixelFormat.Format32bppArgb);
            try {
                if (!exactCopy) {
                    using (var g = Graphics.FromImage(target)) {
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.Clear(Color.Transparent);
                        g.DrawImage(source, dest);
                    }
                }
                var rect = new Rectangle(0, 0, canvasW, canvasH);
                var data = target.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try {
                    int stride = data.Stride;
                    byte[] row = new byte[Math.Abs(stride)];
                    byte[] bgra = new byte[canvasW * canvasH * 4];
                    for (int y = 0; y < canvasH; y++) {
                        Marshal.Copy(IntPtr.Add(data.Scan0, y * stride), row, 0, canvasW * 4);
                        Buffer.BlockCopy(row, 0, bgra, y * canvasW * 4, canvasW * 4);
                    }
                    return bgra; // Layout in memory: B, G, R, A per pixel
                } finally {
                    target.UnlockBits(data);
                }
            } finally {
                if (!exactCopy) target.Dispose();
            }
        }
    }

    static void WritePsd(Stream s, int width, int height, List<PreparedLayer> layers, int activeIndex, int activeCompId) {
        // 1. File Header (26 bytes)
        WriteAscii(s, "8BPS");
        WriteUInt16(s, 1);           // Version 1 (PSD)
        WriteBytes(s, new byte[6]);  // Reserved
        WriteUInt16(s, 4);           // Channels: R, G, B, A
        WriteUInt32(s, (uint)height);
        WriteUInt32(s, (uint)width);
        WriteUInt16(s, 8);           // Depth: 8 bits
        WriteUInt16(s, 3);           // Color mode: RGB

        // 2. Color Mode Data Section (empty)
        WriteUInt32(s, 0);

        // 3. Image Resources Section (ICC Profile 1039 + Layer Comps 1065)
        byte[] resources = BuildImageResources(layers, activeCompId);
        WriteUInt32(s, (uint)resources.Length);
        WriteBytes(s, resources);

        // 4. Layer and Mask Information Section
        foreach (var layer in layers) {
            layer.ChannelPackets = new byte[4][];
            // Channel order in layer records: -1 (A), 0 (R), 1 (G), 2 (B)
            // BGRA memory offsets: A=3, R=2, G=1, B=0
            layer.ChannelPackets[0] = EncodeChannelRle(layer.Rgba, width, height, 3);
            layer.ChannelPackets[1] = EncodeChannelRle(layer.Rgba, width, height, 2);
            layer.ChannelPackets[2] = EncodeChannelRle(layer.Rgba, width, height, 1);
            layer.ChannelPackets[3] = EncodeChannelRle(layer.Rgba, width, height, 0);
        }
        byte[] layerInfo = BuildLayerInfo(layers);
        // Layer and Mask section = layerInfoLen(4) + layerInfo + globalMaskLen(4, value=0)
        uint layerMaskLen = (uint)(4 + layerInfo.Length + 4);
        WriteUInt32(s, layerMaskLen);
        WriteUInt32(s, (uint)layerInfo.Length);
        WriteBytes(s, layerInfo);
        WriteUInt32(s, 0); // Global layer mask info length

        // 5. Image Data Section (Composite RGBA of active layer, PackBits RLE)
        WriteCompositeImage(s, layers[activeIndex].Rgba, width, height);
    }

    static byte[] BuildImageResources(List<PreparedLayer> layers, int activeCompId) {
        using (var ms = new MemoryStream()) {
            if (CachedSrgbIcc != null && CachedSrgbIcc.Length > 0)
                WriteResourceBlock(ms, 1039, CachedSrgbIcc);
            byte[] compList = BuildCompListDescriptor(layers, activeCompId);
            WriteResourceBlock(ms, 1065, compList);
            return ms.ToArray();
        }
    }

    static void WriteResourceBlock(Stream ms, ushort id, byte[] data) {
        WriteAscii(ms, "8BIM");
        WriteUInt16(ms, id);
        WriteUInt16(ms, 0); // Empty Pascal name (1 byte len=0 + 1 pad byte)
        WriteUInt32(ms, (uint)data.Length);
        WriteBytes(ms, data);
        if ((data.Length & 1) != 0) ms.WriteByte(0);
    }

    static byte[] BuildCompListDescriptor(List<PreparedLayer> layers, int activeCompId) {
        using (var ms = new MemoryStream()) {
            WriteInt32(ms, 16); // Descriptor version
            WriteUnicodeString(ms, "");
            WriteClassId(ms, "CompList");
            WriteInt32(ms, 2); // 2 items: list, lastAppliedComp

            WriteStringKey(ms, "list");
            WriteAscii(ms, "VlLs");
            WriteInt32(ms, layers.Count);
            foreach (var layer in layers) {
                WriteAscii(ms, "Objc");
                WriteUnicodeString(ms, "");
                WriteStringKey(ms, "Comp");
                WriteInt32(ms, 4); // Nm  , comment, compID, capturedInfo

                WriteOstypeKey(ms, "Nm  ");
                WriteAscii(ms, "TEXT");
                WriteUnicodeString(ms, layer.Name);

                WriteStringKey(ms, "comment");
                WriteAscii(ms, "TEXT");
                WriteUnicodeString(ms, layer.Comment);

                WriteStringKey(ms, "compID");
                WriteAscii(ms, "long");
                WriteInt32(ms, layer.CompId);

                WriteStringKey(ms, "capturedInfo");
                WriteAscii(ms, "long");
                WriteInt32(ms, 1); // Visibility captured
            }

            WriteStringKey(ms, "lastAppliedComp");
            WriteAscii(ms, "long");
            WriteInt32(ms, activeCompId);
            return ms.ToArray();
        }
    }

    static byte[] BuildLayerInfo(List<PreparedLayer> layers) {
        using (var ms = new MemoryStream()) {
            // Negative layer count tells Photoshop the first alpha channel in the
            // merged composite image contains transparency data.
            WriteInt16(ms, (short)(-layers.Count));
            short[] channelIds = { -1, 0, 1, 2 };
            foreach (var layer in layers) {
                WriteInt32(ms, 0);            // top
                WriteInt32(ms, 0);            // left
                WriteInt32(ms, layer.Height); // bottom
                WriteInt32(ms, layer.Width);  // right
                WriteUInt16(ms, 4);           // 4 channels
                for (int c = 0; c < 4; c++) {
                    WriteInt16(ms, channelIds[c]);
                    WriteUInt32(ms, (uint)layer.ChannelPackets[c].Length);
                }
                WriteAscii(ms, "8BIM");
                WriteAscii(ms, "norm");
                ms.WriteByte(255); // Opacity
                ms.WriteByte(0);   // Clipping
                ms.WriteByte((byte)(layer.Visible ? 8 : 10)); // Flags: 8=visible, 10=hidden
                ms.WriteByte(0);   // Filler

                byte[] extra = BuildLayerExtra(layer, layers);
                WriteUInt32(ms, (uint)extra.Length);
                WriteBytes(ms, extra);
            }
            foreach (var layer in layers) {
                for (int c = 0; c < 4; c++) WriteBytes(ms, layer.ChannelPackets[c]);
            }
            if ((ms.Length & 1) != 0) ms.WriteByte(0);
            return ms.ToArray();
        }
    }

    static byte[] BuildLayerExtra(PreparedLayer layer, List<PreparedLayer> allLayers) {
        using (var ms = new MemoryStream()) {
            WriteUInt32(ms, 0); // Layer mask data length
            WriteUInt32(ms, 0); // Blending ranges length

            // Pascal layer name padded to multiple of 4 bytes
            byte[] asciiName = Encoding.ASCII.GetBytes(layer.Name.Length > 255 ? layer.Name.Substring(0, 255) : layer.Name);
            ms.WriteByte((byte)asciiName.Length);
            WriteBytes(ms, asciiName);
            int pad = (4 - ((1 + asciiName.Length) % 4)) % 4;
            for (int i = 0; i < pad; i++) ms.WriteByte(0);

            // Additional Layer Info: luni (Unicode name)
            using (var luni = new MemoryStream()) {
                WriteUnicodeStringNoNull(luni, layer.Name);
                WriteAdditionalLayerInfo(ms, "luni", luni.ToArray());
            }

            // Additional Layer Info: lyid (Layer ID)
            using (var lyid = new MemoryStream()) {
                WriteInt32(lyid, layer.LayerId);
                WriteAdditionalLayerInfo(ms, "lyid", lyid.ToArray());
            }

            // Additional Layer Info: shmd (Layer Comp metadata: cmls)
            byte[] shmd = BuildShmd(layer, allLayers);
            WriteAdditionalLayerInfo(ms, "shmd", shmd);
            return ms.ToArray();
        }
    }

    static byte[] BuildShmd(PreparedLayer layer, List<PreparedLayer> allLayers) {
        byte[] cmls;
        using (var d = new MemoryStream()) {
            WriteInt32(d, 16); // Descriptor version
            WriteUnicodeString(d, "");
            WriteClassId(d, "null");
            WriteInt32(d, 2); // LyrI, layerSettings

            WriteKey(d, "LyrI");
            WriteAscii(d, "long");
            WriteInt32(d, layer.LayerId);

            WriteKey(d, "layerSettings");
            WriteAscii(d, "VlLs");
            WriteInt32(d, allLayers.Count + 1);
            foreach (var comp in allLayers) {
                WriteAscii(d, "Objc");
                WriteUnicodeString(d, "");
                WriteClassId(d, "null");
                WriteInt32(d, 2); // enab, compList

                WriteKey(d, "enab");
                WriteAscii(d, "bool");
                d.WriteByte((byte)(comp.CompId == layer.CompId ? 1 : 0));

                WriteKey(d, "compList");
                WriteAscii(d, "VlLs");
                WriteInt32(d, 1);
                WriteAscii(d, "long");
                WriteInt32(d, comp.CompId);
            }
            // Default comp entry (compID = 0)
            WriteAscii(d, "Objc");
            WriteUnicodeString(d, "");
            WriteClassId(d, "null");
            WriteInt32(d, 1);
            WriteKey(d, "compList");
            WriteAscii(d, "VlLs");
            WriteInt32(d, 1);
            WriteAscii(d, "long");
            WriteInt32(d, 0);
            cmls = d.ToArray();
        }
        using (var ms = new MemoryStream()) {
            WriteInt32(ms, 1); // 1 metadata item
            WriteAscii(ms, "8BIM");
            WriteAscii(ms, "cmls");
            ms.WriteByte(0); // Copy on sheet duplication
            ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(0); // Padding
            WriteInt32(ms, cmls.Length);
            WriteBytes(ms, cmls);
            return ms.ToArray();
        }
    }

    static void WriteAdditionalLayerInfo(Stream ms, string key, byte[] data) {
        WriteAscii(ms, "8BIM");
        WriteAscii(ms, key);
        int padded = (data.Length + 1) & ~1;
        WriteUInt32(ms, (uint)padded);
        WriteBytes(ms, data);
        if ((data.Length & 1) != 0) ms.WriteByte(0);
    }

    static byte[] EncodeChannelRle(byte[] bgra, int width, int height, int channelOffset) {
        var rowBytes = new byte[width];
        var encodedRows = new byte[height][];
        int totalBody = 0;
        for (int y = 0; y < height; y++) {
            int rowStart = y * width * 4 + channelOffset;
            for (int x = 0; x < width; x++) rowBytes[x] = bgra[rowStart + x * 4];
            encodedRows[y] = PackBits(rowBytes);
            totalBody += encodedRows[y].Length;
        }
        using (var ms = new MemoryStream(2 + height * 2 + totalBody)) {
            WriteUInt16(ms, 1); // Compression = 1 (RLE PackBits)
            for (int y = 0; y < height; y++) WriteUInt16(ms, (ushort)encodedRows[y].Length);
            for (int y = 0; y < height; y++) WriteBytes(ms, encodedRows[y]);
            return ms.ToArray();
        }
    }

    static void WriteCompositeImage(Stream s, byte[] bgra, int width, int height) {
        // Merged image channels order: R(2), G(1), B(0), A(3)
        int[] offsets = { 2, 1, 0, 3 };
        var rowBytes = new byte[width];
        var allRows = new byte[4 * height][];
        for (int c = 0; c < 4; c++) {
            int off = offsets[c];
            for (int y = 0; y < height; y++) {
                int rowStart = y * width * 4 + off;
                for (int x = 0; x < width; x++) rowBytes[x] = bgra[rowStart + x * 4];
                allRows[c * height + y] = PackBits(rowBytes);
            }
        }
        WriteUInt16(s, 1); // Compression = 1 (RLE PackBits)
        for (int i = 0; i < allRows.Length; i++) WriteUInt16(s, (ushort)allRows[i].Length);
        for (int i = 0; i < allRows.Length; i++) WriteBytes(s, allRows[i]);
    }

    static byte[] PackBits(byte[] input) {
        int n = input.Length;
        var output = new MemoryStream(n + n / 64 + 8);
        int i = 0;
        while (i < n) {
            int run = 1;
            while (i + run < n && run < 128 && input[i + run] == input[i]) run++;
            if (run >= 3) {
                output.WriteByte(unchecked((byte)(257 - run)));
                output.WriteByte(input[i]);
                i += run;
            } else {
                int litStart = i;
                int litLen = 0;
                while (i < n && litLen < 128) {
                    int ahead = 1;
                    while (i + ahead < n && ahead < 3 && input[i + ahead] == input[i]) ahead++;
                    if (ahead >= 3) break;
                    i++; litLen++;
                }
                output.WriteByte((byte)(litLen - 1));
                output.Write(input, litStart, litLen);
            }
        }
        return output.ToArray();
    }

    static void WriteOstypeKey(Stream s, string key) { WriteInt32(s, 0); WriteAscii(s, key); }
    static void WriteStringKey(Stream s, string key) { WriteInt32(s, key.Length); WriteAscii(s, key); }
    static void WriteKey(Stream s, string key) {
        if (key.Length == 4) { WriteInt32(s, 0); WriteAscii(s, key); }
        else { WriteInt32(s, key.Length); WriteAscii(s, key); }
    }
    static void WriteClassId(Stream s, string id) {
        if (id.Length == 4) { WriteInt32(s, 0); WriteAscii(s, id); }
        else { WriteInt32(s, id.Length); WriteAscii(s, id); }
    }
    static void WriteUnicodeString(Stream s, string text) {
        text = text ?? "";
        WriteInt32(s, text.Length + 1);
        foreach (char c in text) WriteUInt16(s, c);
        WriteUInt16(s, 0);
    }
    static void WriteUnicodeStringNoNull(Stream s, string text) {
        text = text ?? "";
        WriteInt32(s, text.Length);
        foreach (char c in text) WriteUInt16(s, c);
    }
    static void WriteAscii(Stream s, string text) { var b = Encoding.ASCII.GetBytes(text); s.Write(b, 0, b.Length); }
    static void WriteBytes(Stream s, byte[] b) { s.Write(b, 0, b.Length); }
    static void WriteUInt16(Stream s, ushort v) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
    static void WriteInt16(Stream s, short v) { WriteUInt16(s, unchecked((ushort)v)); }
    static void WriteUInt32(Stream s, uint v) { s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
    static void WriteInt32(Stream s, int v) { WriteUInt32(s, unchecked((uint)v)); }
}
}
