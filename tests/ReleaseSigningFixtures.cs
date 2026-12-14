using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

// Creates ephemeral fixture keys only. This is never bundled or used by the
// actual release-preparation tool, which requires an existing explicit key.
static class ReleaseSigningFixtures
{
    static int Main(string[] args)
    {
        if (args.Length != 1) return 1;
        Directory.CreateDirectory(args[0]);
        foreach (string name in new[] { "correct", "other", "weak" })
            using (var rsa = new RSACryptoServiceProvider(name == "weak" ? 1024 : 2048))
            {
                rsa.PersistKeyInCsp = false;
                File.WriteAllText(Path.Combine(args[0], name + "-private.xml"), rsa.ToXmlString(true), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(args[0], name + "-public.xml"), rsa.ToXmlString(false), new UTF8Encoding(false));
            }
        Console.WriteLine("Created isolated RSA signing fixtures.");
        return 0;
    }
}
