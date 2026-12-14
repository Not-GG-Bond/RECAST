using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
#if RELEASE_VERIFY
using PSAICanvas;
#endif

// Compiled separately for release preparation. Neither executable references
// RECAST.exe, opens Photoshop, uses a network client, or copies a private key.
namespace PSAIRelease
{
    static class ReleaseArguments
    {
        internal static Dictionary<string, string> Read(string[] args, params string[] names)
        {
            var allowed = new HashSet<string>(names, StringComparer.Ordinal);
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (args.Length % 2 != 0) throw new ArgumentException("Arguments must be named path/value pairs.");
            for (int i = 0; i < args.Length; i += 2)
            {
                if (!allowed.Contains(args[i]) || result.ContainsKey(args[i]) || String.IsNullOrWhiteSpace(args[i + 1]))
                    throw new ArgumentException("Invalid, duplicate or empty release argument: " + args[i]);
                result.Add(args[i], args[i + 1]);
            }
            foreach (string name in names)
                if (!result.ContainsKey(name)) throw new ArgumentException("Missing release argument: " + name);
            return result;
        }

        internal static string LocalFile(string value)
        {
            if (!Path.IsPathRooted(value) || value.StartsWith("\\\\", StringComparison.Ordinal))
                throw new ArgumentException("Release paths must be absolute local paths.");
            string path = Path.GetFullPath(value);
            for (string current = path; !String.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
            {
                if ((File.Exists(current) || Directory.Exists(current)) &&
                    (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Release paths cannot traverse links or junctions.");
            }
            return path;
        }

        internal static void NewFile(string path, byte[] bytes)
        {
            using (var output = new FileStream(LocalFile(path), FileMode.CreateNew, FileAccess.Write, FileShare.None))
                output.Write(bytes, 0, bytes.Length);
        }
    }

#if !RELEASE_VERIFY
    public static class ReleaseSigner
    {
        public static int Main(string[] args)
        {
            try
            {
                var options = ReleaseArguments.Read(args, "--private-key", "--manifest", "--signature", "--public-key");
                string keyPath = ReleaseArguments.LocalFile(options["--private-key"]);
                string manifestPath = ReleaseArguments.LocalFile(options["--manifest"]);
                if (new FileInfo(keyPath).Length > 65536) throw new InvalidDataException("Signing key is unexpectedly large.");
                if (new FileInfo(manifestPath).Length == 0 || new FileInfo(manifestPath).Length > 4194304)
                    throw new InvalidDataException("Release manifest length is invalid.");
                var document = new XmlDocument { XmlResolver = null };
                using (var reader = XmlReader.Create(keyPath, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                    document.Load(reader);
                if (document.DocumentElement == null || document.DocumentElement.Name != "RSAKeyValue")
                    throw new InvalidDataException("Signing key must be an RSA XML private key.");
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (XmlNode child in document.DocumentElement.ChildNodes)
                {
                    if (child.NodeType != XmlNodeType.Element) continue;
                    if (!names.Add(child.Name) || Array.IndexOf(new[] { "Modulus", "Exponent", "P", "Q", "DP", "DQ", "InverseQ", "D" }, child.Name) < 0)
                        throw new InvalidDataException("Signing key fields are invalid.");
                }
                if (names.Count != 8) throw new InvalidDataException("A complete RSA private key is required.");
                using (var rsa = new RSACryptoServiceProvider(new CspParameters(24)))
                {
                    rsa.PersistKeyInCsp = false;
                    rsa.FromXmlString(document.OuterXml);
                    if (rsa.PublicOnly || rsa.KeySize < 2048) throw new InvalidDataException("Signing requires a private RSA key of at least 2048 bits.");
                    byte[] bytes = File.ReadAllBytes(manifestPath);
                    // RSACryptoServiceProvider.SignData uses RSA PKCS#1 v1.5.
                    byte[] signature = rsa.SignData(bytes, CryptoConfig.MapNameToOID("SHA256"));
                    ReleaseArguments.NewFile(options["--signature"], Encoding.ASCII.GetBytes(Convert.ToBase64String(signature) + "\n"));
                    ReleaseArguments.NewFile(options["--public-key"], new UTF8Encoding(false).GetBytes(rsa.ToXmlString(false)));
                }
                Console.WriteLine("Signed the exact manifest bytes with RSA SHA-256 PKCS#1 v1.5.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine("Release signing failed: " + ex.Message); return 1; }
        }
    }
#else
    public static class ReleaseVerifier
    {
        public static int Main(string[] args)
        {
            try
            {
                var options = ReleaseArguments.Read(args, "--manifest", "--signature", "--package", "--public-key", "--repository");
                string manifest = ReleaseArguments.LocalFile(options["--manifest"]), signature = ReleaseArguments.LocalFile(options["--signature"]);
                string package = ReleaseArguments.LocalFile(options["--package"]), key = ReleaseArguments.LocalFile(options["--public-key"]);
                if (new FileInfo(manifest).Length > 4194304 || new FileInfo(signature).Length > 16384 || new FileInfo(key).Length > 65536)
                    throw new InvalidDataException("Release verification input is too large.");
                var verified = UpdatePackage.VerifyManifest(File.ReadAllBytes(manifest), File.ReadAllBytes(signature), File.ReadAllText(key, Encoding.UTF8));
                UpdatePackage.ValidateReleaseUrl(verified.PackageUrl, "https://github.com/" + UpdatePackage.NormalizeRepository(options["--repository"]));
                UpdatePackage.ValidateArchive(package, verified);
                Console.WriteLine("Verified manifest signature, GitHub repository, ZIP hash, and all " + verified.Files.Count + " file hashes.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine("Release verification failed: " + ex.Message); return 1; }
        }
    }
#endif
}
