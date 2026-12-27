using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace PSAICanvas
{
    // This file is also compiled into the standalone updater. Keep it independent
    // of the host assembly and of the host's settings, JSON and UI helpers.
    public static class UpdateJson
    {
        public static string Serialize(object value)
        {
            return new JavaScriptSerializer { MaxJsonLength = 4194304, RecursionLimit = 64 }.Serialize(value);
        }

        public static T Deserialize<T>(string value)
        {
            new JsonKeyReader(value).Validate();
            return new JavaScriptSerializer { MaxJsonLength = 4194304, RecursionLimit = 64 }.Deserialize<T>(value);
        }

        public static Dictionary<string, object> Object(string value)
        {
            var result = Deserialize<Dictionary<string, object>>(value);
            if (result == null) throw new InvalidDataException("更新 JSON 内容为空。");
            return new Dictionary<string, object>(result, StringComparer.OrdinalIgnoreCase);
        }

        public static string String(IDictionary<string, object> obj, string key, string fallback)
        {
            object value;
            return obj.TryGetValue(key, out value) && value != null ? Convert.ToString(value, CultureInfo.InvariantCulture) : fallback;
        }

        // JavaScriptSerializer silently keeps the last exact duplicate JSON key.
        // Reject duplicates before deserialization, including escaped keys and
        // Windows case collisions, so a signed manifest has one interpretation.
        sealed class JsonKeyReader
        {
            readonly string source;
            int position;
            public JsonKeyReader(string value) { source = value ?? ""; }
            void Space() { while (position < source.Length && Char.IsWhiteSpace(source[position])) position++; }
            public void Validate()
            {
                if (source.Length > 4194304) throw new InvalidDataException("更新 JSON 过大。");
                Value(0); Space();
                if (position != source.Length) throw new InvalidDataException("更新 JSON 存在多余内容。");
            }
            string Text()
            {
                int start = position++;
                while (position < source.Length)
                {
                    char c = source[position++];
                    if (c == '\\') { position++; continue; }
                    if (c == '"')
                        return new JavaScriptSerializer().Deserialize<string>(source.Substring(start, position - start));
                }
                throw new InvalidDataException("更新 JSON 字符串未结束。");
            }
            void Value(int depth)
            {
                if (depth > 64) throw new InvalidDataException("更新 JSON 嵌套过深。");
                Space(); if (position >= source.Length) throw new InvalidDataException("更新 JSON 内容不完整。");
                char kind = source[position];
                if (kind == '"') { Text(); return; }
                if (kind == '{')
                {
                    position++; Space(); var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (position < source.Length && source[position] == '}') { position++; return; }
                    while (true)
                    {
                        Space(); if (position >= source.Length || source[position] != '"') throw new InvalidDataException("更新 JSON 对象键无效。");
                        string key = Text();
                        if (!keys.Add(key)) throw new InvalidDataException("更新 JSON 包含重复键：" + key);
                        Space(); if (position >= source.Length || source[position++] != ':') throw new InvalidDataException("更新 JSON 缺少冒号。");
                        Value(depth + 1); Space();
                        if (position >= source.Length) throw new InvalidDataException("更新 JSON 对象未结束。");
                        char next = source[position++]; if (next == '}') return;
                        if (next != ',') throw new InvalidDataException("更新 JSON 对象分隔符无效。");
                    }
                }
                if (kind == '[')
                {
                    position++; Space(); if (position < source.Length && source[position] == ']') { position++; return; }
                    while (true)
                    {
                        Value(depth + 1); Space(); if (position >= source.Length) throw new InvalidDataException("更新 JSON 数组未结束。");
                        char next = source[position++]; if (next == ']') return;
                        if (next != ',') throw new InvalidDataException("更新 JSON 数组分隔符无效。");
                    }
                }
                int token = position;
                while (position < source.Length && !Char.IsWhiteSpace(source[position]) && ",]}".IndexOf(source[position]) < 0) position++;
                if (position == token) throw new InvalidDataException("更新 JSON 值无效。");
            }
        }
    }

    public sealed class UpdateManifest
    {
        public int Schema;
        public string Version;
        public string Platform;
        public string PackageUrl;
        public string Sha256;
        public long Size;
        public string Notes;
        public string NativeSha256;
        public string PanelSha256;
        public Dictionary<string, string> Files;
    }

    public static class UpdatePackage
    {
        public const long MaximumPackageBytes = 1073741824L;
        public const long MaximumExpandedBytes = 2147483648L;
        public const int MaximumFiles = 10000;
        static readonly Regex HashPattern = new Regex("^[a-fA-F0-9]{64}$", RegexOptions.CultureInvariant);
        static readonly Regex VersionPattern = new Regex("^[vV]?[0-9]+(?:\\.[0-9]+){1,3}(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?$", RegexOptions.CultureInvariant);

        public static UpdateManifest VerifyManifest(byte[] manifestBytes, byte[] signatureBytes, string publicKeyXml)
        {
            if (manifestBytes == null || manifestBytes.Length == 0 || manifestBytes.Length > 4194304)
                throw new InvalidDataException("更新清单长度无效。");
            if (signatureBytes == null || signatureBytes.Length == 0 || String.IsNullOrWhiteSpace(publicKeyXml))
                throw new InvalidDataException("更新签名或公钥缺失。");
            byte[] signature;
            try
            {
                // Release signatures are base64 text; the overload also accepts
                // raw RSA signatures for callers which already decoded them.
                string text = Encoding.ASCII.GetString(signatureBytes).Trim();
                bool base64 = text.Length > 0 && text.Length % 4 == 0 && Regex.IsMatch(text, "^[A-Za-z0-9+/=\\r\\n]+$");
                signature = base64 ? Convert.FromBase64String(text) : signatureBytes;
                using (var rsa = new RSACryptoServiceProvider())
                {
                    rsa.PersistKeyInCsp = false;
                    rsa.FromXmlString(publicKeyXml);
                    if (rsa.PublicOnly == false || rsa.KeySize < 2048)
                        throw new InvalidDataException("更新公钥必须为至少 2048 位的 RSA 公钥。");
                    if (!rsa.VerifyData(manifestBytes, CryptoConfig.MapNameToOID("SHA256"), signature))
                        throw new InvalidDataException("更新清单签名校验失败。");
                }
            }
            catch (InvalidDataException) { throw; }
            catch (Exception ex) { throw new InvalidDataException("无法验证更新清单签名。", ex); }

            string json;
            try { json = new UTF8Encoding(false, true).GetString(manifestBytes).TrimStart('\uFEFF'); }
            catch (Exception ex) { throw new InvalidDataException("更新清单不是有效的 UTF-8。", ex); }
            return ParseManifest(json);
        }

        static UpdateManifest ParseManifest(string json)
        {
            var obj = UpdateJson.Object(json);
            var manifest = new UpdateManifest();
            long schema, size;
            if (!Int64.TryParse(UpdateJson.String(obj, "schema", ""), out schema) || schema != 1)
                throw new InvalidDataException("不支持的更新清单版本。");
            manifest.Schema = 1;
            manifest.Version = UpdateJson.String(obj, "version", "");
            CompareVersions(manifest.Version, manifest.Version);
            manifest.Platform = UpdateJson.String(obj, "platform", "");
            if (manifest.Platform != "windows-x64") throw new InvalidDataException("此更新不适用于 Windows x64。");
            manifest.PackageUrl = UpdateJson.String(obj, "packageUrl", "");
            ValidateReleaseUrl(manifest.PackageUrl, null);
            manifest.Sha256 = RequireHash(UpdateJson.String(obj, "sha256", ""));
            if (!Int64.TryParse(UpdateJson.String(obj, "size", ""), out size) || size <= 0 || size > MaximumPackageBytes)
                throw new InvalidDataException("更新包大小无效。");
            manifest.Size = size;
            manifest.Notes = UpdateJson.String(obj, "notes", "");
            manifest.NativeSha256 = RequireHash(UpdateJson.String(obj, "nativeSha256", ""));
            manifest.PanelSha256 = RequireHash(UpdateJson.String(obj, "panelSha256", ""));
            object filesValue;
            var source = obj.TryGetValue("files", out filesValue) ? filesValue as IDictionary<string, object> : null;
            if (source == null || source.Count == 0 || source.Count > MaximumFiles)
                throw new InvalidDataException("更新文件清单无效。");
            manifest.Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in source)
            {
                string name = NormalizeRelativePath(pair.Key);
                RequireReleasePath(name);
                if (manifest.Files.ContainsKey(name)) throw new InvalidDataException("更新清单包含重复文件路径。");
                manifest.Files.Add(name, RequireHash(Convert.ToString(pair.Value, CultureInfo.InvariantCulture)));
            }
            string native, panel;
            bool hasPanel = manifest.Files.TryGetValue("properties/native.html", out panel) || manifest.Files.TryGetValue("RECAST-Properties.ccx", out panel);
            bool hasHost = manifest.Files.ContainsKey("DesignFlowLink.exe") || manifest.Files.ContainsKey("RECAST.exe");
            bool hasNative = manifest.Files.TryGetValue("DesignFlowLink.8li", out native) || manifest.Files.TryGetValue("RECAST.8li", out native);
            if (!hasHost ||
                !hasNative || !HashEquals(native, manifest.NativeSha256) ||
                !hasPanel || !HashEquals(panel, manifest.PanelSha256))
                throw new InvalidDataException("更新包必须包含宿主、原生插件和属性组件，且组件哈希必须一致。");
            foreach (string name in manifest.Files.Keys)
            {
                string prefix = name;
                while (prefix.LastIndexOf('/') >= 0)
                {
                    prefix = prefix.Substring(0, prefix.LastIndexOf('/'));
                    if (manifest.Files.ContainsKey(prefix)) throw new InvalidDataException("更新路径同时作为文件和目录使用。");
                }
            }
            return manifest;
        }

        public static string NormalizeRepository(string repository)
        {
            if (String.IsNullOrWhiteSpace(repository)) throw new InvalidDataException("尚未配置 GitHub 更新仓库。");
            string value = repository.Trim().TrimEnd('/');
            if (value.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) value = value.Substring(19);
            if (!Regex.IsMatch(value, "^[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9_.-]+$", RegexOptions.CultureInvariant) || value.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新仓库必须为固定的 GitHub owner/repo。");
            return value;
        }

        public static void ValidateReleaseUrl(string url, string repositoryUrl)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps ||
                !String.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) || !uri.IsDefaultPort ||
                uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                throw new InvalidDataException("更新包必须来自指定 GitHub 仓库的 HTTPS Release。");
            // Reject encoded path separators/dot segments as well as raw traversal.
            string raw = uri.GetComponents(UriComponents.Path, UriFormat.UriEscaped);
            string decoded = Uri.UnescapeDataString(raw);
            if (raw.IndexOf("%2f", StringComparison.OrdinalIgnoreCase) >= 0 || raw.IndexOf("%5c", StringComparison.OrdinalIgnoreCase) >= 0 ||
                decoded.IndexOf('\\') >= 0 || decoded.Split('/').Any(p => p == "." || p == "..") ||
                url.IndexOf("/../", StringComparison.Ordinal) >= 0 || url.IndexOf("/./", StringComparison.Ordinal) >= 0)
                throw new InvalidDataException("更新下载路径无效。");
            string[] parts = decoded.Trim('/').Split('/');
            if (parts.Length != 6 || parts[2] != "releases" || parts[3] != "download" || parts[4].Length == 0 || parts[5].Length == 0)
                throw new InvalidDataException("更新包地址必须为 GitHub Releases 下载链接。");
            string actual = NormalizeRepository(parts[0] + "/" + parts[1]);
            if (!String.IsNullOrWhiteSpace(repositoryUrl) && !String.Equals(actual, NormalizeRepository(repositoryUrl), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新包与已固定的 GitHub 仓库不一致。");
        }

        public static int CompareVersions(string left, string right)
        {
            if (left == null || right == null || !VersionPattern.IsMatch(left) || !VersionPattern.IsMatch(right))
                throw new InvalidDataException("更新版本号无效。");
            string[] a = left.TrimStart('v', 'V').Split(new char[] { '-' }, 2);
            string[] b = right.TrimStart('v', 'V').Split(new char[] { '-' }, 2);
            string[] an = a[0].Split('.'), bn = b[0].Split('.');
            for (int i = 0; i < Math.Max(an.Length, bn.Length); i++)
            {
                int av, bv;
                if (!Int32.TryParse(i < an.Length ? an[i] : "0", out av) || !Int32.TryParse(i < bn.Length ? bn[i] : "0", out bv))
                    throw new InvalidDataException("更新版本号超出范围。");
                int comparison = av.CompareTo(bv); if (comparison != 0) return comparison;
            }
            if (a.Length == 1 && b.Length == 1) return 0;
            if (a.Length == 1) return 1;
            if (b.Length == 1) return -1;
            string[] ap = a[1].Split('.'), bp = b[1].Split('.');
            for (int i = 0; i < Math.Min(ap.Length, bp.Length); i++)
            {
                long av, bv;
                bool ai = Int64.TryParse(ap[i], out av), bi = Int64.TryParse(bp[i], out bv);
                int comparison = ai && bi ? av.CompareTo(bv) : ai != bi ? (ai ? -1 : 1) : String.CompareOrdinal(ap[i], bp[i]);
                if (comparison != 0) return comparison;
            }
            return ap.Length.CompareTo(bp.Length);
        }

        public static string RequireHash(string hash)
        {
            if (hash == null || !HashPattern.IsMatch(hash)) throw new InvalidDataException("SHA-256 哈希无效。");
            return hash.ToLowerInvariant();
        }

        public static bool HashEquals(string left, string right)
        { return String.Equals(left, right, StringComparison.OrdinalIgnoreCase); }

        public static string FileHash(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        public static string LockName(string target)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(FullPath(target).ToLowerInvariant());
            using (var sha = SHA256.Create())
                return "Local\\RECASTUpdate-" + BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        public static string NormalizeRelativePath(string path)
        {
            if (String.IsNullOrEmpty(path) || path.Length > 220 || Path.IsPathRooted(path)) throw new InvalidDataException("更新相对路径无效。");
            string normalized = path.Replace('\\', '/');
            string[] parts = normalized.Split('/');
            foreach (string part in parts)
            {
                if (part.Length == 0 || part == "." || part == ".." || part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal) ||
                    part.Any(c => c < 32 || "<>:\"|?*".IndexOf(c) >= 0)) throw new InvalidDataException("更新路径包含不安全字符。");
                string device = part.Split('.')[0].TrimEnd(' ', '.').ToUpperInvariant();
                if (device == "CON" || device == "PRN" || device == "AUX" || device == "NUL" || device == "CLOCK$" || device == "CONIN$" || device == "CONOUT$" ||
                    Regex.IsMatch(device, "^(COM|LPT)[0-9¹²³]$")) throw new InvalidDataException("更新路径包含 Windows 保留名称。");
            }
            return normalized;
        }

        public static void RequireReleasePath(string normalized)
        {
            string first = normalized.Split('/')[0];
            if (new string[] { "profile", "profiles", "results", "result", "output", "outputs", "logs", "cache", "userdata", ".recast-originals", ".ai-fill-originals" }
                .Any(s => String.Equals(s, first, StringComparison.OrdinalIgnoreCase)) ||
                normalized.StartsWith("updates/backups", StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith("updates/staging", StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith("updates/runner", StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith("updates/last-install", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新清单不能覆盖个人资料、缓存或生成结果。");
        }

        public static string FullPath(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) throw new InvalidDataException("更新操作需要绝对路径。");
            string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (full.Length < 4 || full.StartsWith("\\\\", StringComparison.Ordinal) || full.IndexOf(':', 2) >= 0)
                throw new InvalidDataException("更新路径必须是本地磁盘的普通目录或文件。");
            RejectReparsePoints(full);
            return full;
        }

        public static string ChildPath(string root, string relative)
        {
            string name = NormalizeRelativePath(relative);
            string parent = FullPath(root);
            string full = Path.GetFullPath(Path.Combine(parent, name.Replace('/', Path.DirectorySeparatorChar)));
            if (!IsWithin(full, parent)) throw new InvalidDataException("更新文件越出目标目录。");
            RejectReparsePoints(full);
            return full;
        }

        public static bool IsWithin(string path, string root)
        { return path.StartsWith(root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase); }

        public static void RejectReparsePoints(string path)
        {
            string current = Path.GetFullPath(path);
            while (!String.IsNullOrEmpty(current))
            {
                try
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException("更新路径不能经过符号链接或目录联接。");
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
                string parent = Path.GetDirectoryName(current);
                if (String.Equals(parent, current, StringComparison.OrdinalIgnoreCase)) break;
                current = parent;
            }
        }

        public static void ValidateArchive(string zipPath, UpdateManifest manifest)
        { ProcessArchive(zipPath, manifest, null); }

        public static UpdateManifest VerifyAndExtract(string zipPath, string manifestPath, string signaturePath, string publicKeyXml, string stageFolder)
        {
            string manifestFile = FullPath(manifestPath), signatureFile = FullPath(signaturePath);
            if (new FileInfo(manifestFile).Length > 4194304 || new FileInfo(signatureFile).Length > 16384)
                throw new InvalidDataException("更新清单或签名过大。");
            UpdateManifest manifest = VerifyManifest(File.ReadAllBytes(manifestFile), File.ReadAllBytes(signatureFile), publicKeyXml);
            ProcessArchive(zipPath, manifest, FullPath(stageFolder));
            return manifest;
        }

        static void ProcessArchive(string zipPath, UpdateManifest manifest, string destination)
        {
            string archive = FullPath(zipPath);
            var info = new FileInfo(archive);
            if (!info.Exists || info.Length != manifest.Size || !HashEquals(FileHash(archive), manifest.Sha256))
                throw new InvalidDataException("更新包大小或 SHA-256 校验失败。");
            var created = new List<string>();
            var directories = new List<string>();
            if (destination != null)
            {
                if (File.Exists(destination) || Directory.Exists(destination)) throw new InvalidDataException("更新解压目录必须是全新目录。");
                Directory.CreateDirectory(destination); directories.Add(destination);
            }
            try
            {
                using (var stream = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, false))
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    long total = 0;
                    if (zip.Entries.Count > MaximumFiles * 2) throw new InvalidDataException("更新包文件数过多。");
                    foreach (var entry in zip.Entries)
                    {
                        bool directory = entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.FullName.EndsWith("\\", StringComparison.Ordinal);
                        string name = NormalizeRelativePath(directory ? entry.FullName.Substring(0, entry.FullName.Length - 1) : entry.FullName);
                        if (!all.Add(name)) throw new InvalidDataException("更新包包含重复或大小写冲突的路径。");
                        int unixType = (entry.ExternalAttributes >> 16) & 0xF000;
                        if (unixType == 0xA000 || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                            throw new InvalidDataException("更新包不能包含符号链接。");
                        if (directory)
                        {
                            if (entry.Length != 0 || !manifest.Files.Keys.Any(k => k.StartsWith(name + "/", StringComparison.OrdinalIgnoreCase)))
                                throw new InvalidDataException("更新包包含未列出的目录。");
                            continue;
                        }
                        string expected;
                        if (!manifest.Files.TryGetValue(name, out expected)) throw new InvalidDataException("更新包包含清单以外的文件：" + name);
                        if (!seen.Add(name)) throw new InvalidDataException("更新包包含重复文件。");
                        total = checked(total + entry.Length);
                        if (entry.Length < 0 || entry.Length > MaximumPackageBytes || total > MaximumExpandedBytes)
                            throw new InvalidDataException("更新包解压大小超出限制。");
                        string output = null;
                        if (destination != null)
                        {
                            output = ChildPath(destination, name);
                            string folder = Path.GetDirectoryName(output);
                            if (!Directory.Exists(folder))
                            {
                                var missing = new List<string>();
                                for (string p = folder; !Directory.Exists(p); p = Path.GetDirectoryName(p)) missing.Add(p);
                                missing.Reverse(); foreach (string p in missing) { Directory.CreateDirectory(p); directories.Add(p); }
                            }
                        }
                        using (var input = entry.Open())
                        using (var sha = SHA256.Create())
                        using (var target = output == null ? null : new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            if (output != null) created.Add(output);
                            byte[] buffer = new byte[65536]; int read; long actual = 0;
                            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                actual = checked(actual + read);
                                if (actual > entry.Length || actual > MaximumPackageBytes) throw new InvalidDataException("更新包条目长度无效。");
                                sha.TransformBlock(buffer, 0, read, null, 0);
                                if (target != null) target.Write(buffer, 0, read);
                            }
                            sha.TransformFinalBlock(new byte[0], 0, 0);
                            string hash = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                            if (actual != entry.Length || !HashEquals(hash, expected)) throw new InvalidDataException("更新文件校验失败：" + name);
                        }
                    }
                    if (seen.Count != manifest.Files.Count) throw new InvalidDataException("更新包缺少清单中的文件。");
                }
            }
            catch
            {
                // Delete only files and empty directories created by this extraction.
                foreach (string path in created) { try { RejectReparsePoints(path); File.Delete(path); } catch { } }
                for (int i = directories.Count - 1; i >= 0; i--) { try { RejectReparsePoints(directories[i]); Directory.Delete(directories[i], false); } catch { } }
                throw;
            }
        }
    }
}
