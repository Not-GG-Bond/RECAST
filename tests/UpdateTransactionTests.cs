using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using PSAICanvas;

public static class UpdateTransactionTests
{
    static string root;
    static int passed, failed;
    static RSACryptoServiceProvider signer;
    static string publicKey;

    sealed class Fixture
    {
        public string Folder, Target, Profile, Zip, Manifest, Ready;
        public Dictionary<string, byte[]> Files;
        public Dictionary<string, object> Data;
        public UpdatePlan Plan;
        public int Starts, Delays;
        public UpdateHooks Hooks;

        public Fixture(string name)
        {
            Folder = Path.Combine(root, name); Directory.CreateDirectory(Folder);
            Target = Path.Combine(Folder, "plugin"); Profile = Path.Combine(Folder, "profile");
            Directory.CreateDirectory(Target); Directory.CreateDirectory(Profile);
            Write("PSAIFill.exe", "host-v1"); Write("AI Fill.8li", "native-stable");
            Write("AI-Fill-Properties.ccx", "panel-stable"); Write("web/app.js", "web-v1");
            Write("personal-notes.txt", "keep-user-notes"); Write("results/image.png", "keep-result");
            Channel("test-owner/test-repo",publicKey);
            Files = new Dictionary<string, byte[]>(StringComparer.Ordinal) {
                { "PSAIFill.exe", Bytes("host-v2") }, { "AI Fill.8li", Bytes("native-stable") },
                { "AI-Fill-Properties.ccx", Bytes("panel-stable") }, { "web/app.js", Bytes("web-v2") },
                { "presets/new.json", Bytes("preset-v2") }, { "updates/PSAIFillUpdater.exe", Bytes("helper-v2") }
            };
            Zip = Path.Combine(Folder, "update.zip"); Manifest = Path.Combine(Folder, "manifest.json");
            string operation = Guid.NewGuid().ToString("N");
            Ready = Path.Combine(Profile, "updates", "runner", operation, "ready.json");
            Plan = new UpdatePlan { Target = Target, Profile = Profile, Stage = Zip, Manifest = Manifest,
                PublicKeyXml = publicKey, RepositoryUrl = "https://github.com/test-owner/test-repo", ReadyFile = Ready,
                OperationId = operation, ParentPid = 0, ParentStartTicks = 0 };
            Hooks = new UpdateHooks { IsExactProcessRunning = delegate { return false; }, IsPhotoshopRunning = delegate { return false; },
                Delay = delegate { Delays++; }, StartHost = delegate(string file) { Check(file == Path.Combine(Target, "PSAIFill.exe"), "launches installed host path"); Starts++; } };
            Build();
        }

        public void Write(string name, string content)
        {
            string file = Path.Combine(Target, name.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllText(file, content, new UTF8Encoding(false));
        }

        public string Read(string name) { return File.ReadAllText(Path.Combine(Target, name.Replace('/', '\\')), Encoding.UTF8); }

        public void Build(Action<ZipArchive> extra = null)
        {
            if (File.Exists(Zip)) File.Delete(Zip);
            using (var stream = File.Create(Zip))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (var file in Files) Add(archive, file.Key, file.Value);
                if (extra != null) extra(archive);
            }
            var hashes = new Dictionary<string, string>();
            foreach (var file in Files) hashes.Add(file.Key, Hash(file.Value));
            Data = new Dictionary<string, object> {
                { "schema", 1 }, { "version", "0.3.59" }, { "platform", "windows-x64" },
                { "packageUrl", "https://github.com/test-owner/test-repo/releases/download/v0.3.59/AI-Fill.zip" },
                { "sha256", UpdatePackage.FileHash(Zip) }, { "size", new FileInfo(Zip).Length }, { "notes", "fixture release" },
                { "files", hashes }, { "nativeSha256", hashes["AI Fill.8li"] }, { "panelSha256", hashes["AI-Fill-Properties.ccx"] }
            };
            Sign();
        }

        public void Sign()
        {
            byte[] bytes = Bytes(UpdateJson.Serialize(Data));
            File.WriteAllBytes(Manifest, bytes);
            byte[] signature = signer.SignData(bytes, CryptoConfig.MapNameToOID("SHA256"));
            File.WriteAllText(Manifest + ".sig", Convert.ToBase64String(signature), new UTF8Encoding(false));
        }

        public UpdateManifest Verified() { return UpdatePackage.VerifyManifest(File.ReadAllBytes(Manifest), File.ReadAllBytes(Manifest + ".sig"), publicKey); }
        public UpdateResult Run() { return UpdateTransaction.Execute(Plan, Hooks); }
        public void Channel(string repository, string key)
        { Write("updates/channel.json", UpdateJson.Serialize(new { repository = repository, publicKeyXml = key })); }
        public void Preserved()
        { Check(Read("personal-notes.txt") == "keep-user-notes", "unknown file preserved"); Check(Read("results/image.png") == "keep-result", "personal result preserved"); }
    }

    static byte[] Bytes(string value) { return Encoding.UTF8.GetBytes(value); }
    static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
    static ZipArchiveEntry Add(ZipArchive zip, string name, byte[] bytes)
    { var entry = zip.CreateEntry(name); using (var output = entry.Open()) output.Write(bytes, 0, bytes.Length); return entry; }
    static void Check(bool value, string name)
    { if (!value) throw new Exception(name); passed++; Console.WriteLine("PASS " + name); }
    static void Reject(Action action, string name)
    {
        try { action(); }
        catch (Exception ex) { passed++; Console.WriteLine("PASS " + name + " [" + ex.GetType().Name + "]"); return; }
        throw new Exception("Expected rejection: " + name);
    }
    static void Test(string name, Action action)
    {
        try { action(); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex); }
    }

    public static int Main(string[] args)
    {
        root = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.Combine(Path.GetTempPath(), "aifill-updates-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        signer = new RSACryptoServiceProvider(2048); signer.PersistKeyInCsp = false; publicKey = signer.ToXmlString(false);
        Test("signature and manifest", delegate {
            var f = new Fixture("signature"); var manifest = f.Verified();
            Check(manifest.Version == "0.3.59" && manifest.Files.Count == f.Files.Count, "signed manifest fields");
            byte[] bytes = File.ReadAllBytes(f.Manifest), signature = Convert.FromBase64String(File.ReadAllText(f.Manifest + ".sig"));
            Check(UpdatePackage.VerifyManifest(bytes, signature, publicKey).Size == new FileInfo(f.Zip).Length, "raw RSA signature accepted");
            bytes[bytes.Length - 2] ^= 1; Reject(delegate { UpdatePackage.VerifyManifest(bytes, signature, publicKey); }, "tampered signature rejected");
            using (var wrong = new RSACryptoServiceProvider(2048)) { wrong.PersistKeyInCsp = false; Reject(delegate { UpdatePackage.VerifyManifest(File.ReadAllBytes(f.Manifest), signature, wrong.ToXmlString(false)); }, "wrong signing key rejected"); }
            Check(!typeof(UpdateTransaction).Assembly.GetReferencedAssemblies().Any(a => a.Name == "PSAIFill"), "helper does not reference target host assembly");
        });
        Test("successful unchanged native install", delegate {
            var f = new Fixture("success"); f.Channel("test-owner/test-repo", publicKey);
            string native = Path.Combine(f.Target, "AI Fill.8li"), panel = Path.Combine(f.Target, "AI-Fill-Properties.ccx");
            File.SetLastWriteTimeUtc(native, new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
            DateTime stamp = File.GetLastWriteTimeUtc(native);
            f.Plan.ParentPid = 42; f.Plan.ParentStartTicks = 123456789;
            int observations = 0;
            f.Hooks.IsExactProcessRunning = delegate(int pid, long ticks) { Check(pid == 42 && ticks == 123456789, "wait observes exact parent identity"); return observations++ < 3; };
            f.Hooks.IsPhotoshopRunning = delegate { return true; };
            f.Hooks.ReadyWritten = delegate { Check(f.Read("web/app.js") == "web-v1", "ready handshake precedes replacement"); };
            UpdateResult result;
            using (new FileStream(native, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (new FileStream(panel, FileMode.Open, FileAccess.Read, FileShare.Read)) result = f.Run();
            Check(f.Read("web/app.js") == "web-v2" && f.Read("PSAIFill.exe") == "host-v2", "release files installed");
            Check(File.GetLastWriteTimeUtc(native) == stamp, "identical native plugin never rewritten");
            Check(result.HostStarted && f.Starts == 1 && f.Delays == 3, "host restarts after exact parent exit");
            var ready = UpdateJson.Object(File.ReadAllText(f.Ready));
            Check(Convert.ToBoolean(ready["ok"]) && (string)ready["operationId"] == f.Plan.OperationId, "ready identifies operation");
            Check(File.Exists(Path.Combine(result.BackupFolder, "transaction.json")), "persistent rollback journal created");
            f.Preserved();
        });
        Test("native busy", delegate {
            var f = new Fixture("native-busy"); f.Files["AI Fill.8li"] = Bytes("native-v2"); f.Build(); f.Hooks.IsPhotoshopRunning = delegate { return true; };
            Reject(delegate { f.Run(); }, "changed native refused while Photoshop runs");
            Check(f.Read("PSAIFill.exe") == "host-v1" && f.Starts == 0, "native refusal leaves plugin unchanged");
            Check(!Convert.ToBoolean(UpdateJson.Object(File.ReadAllText(f.Ready))["ok"]), "failed preflight reports failed handshake");
        });
        Test("panel busy", delegate {
            var f = new Fixture("panel-busy"); f.Files["AI-Fill-Properties.ccx"] = Bytes("panel-v2"); f.Build(); f.Hooks.IsPhotoshopRunning = delegate { return true; };
            Reject(delegate { f.Run(); }, "changed properties panel refused while Photoshop runs"); Check(f.Read("web/app.js") == "web-v1", "panel refusal preserves web source");
        });
        Test("wait Photoshop without killing", delegate {
            var f = new Fixture("wait-photoshop"); f.Files["AI Fill.8li"] = Bytes("native-v2"); f.Build(); f.Plan.WaitForPhotoshopExit = true;
            f.Hooks.IsPhotoshopRunning = delegate { return f.Delays < 3; };
            f.Hooks.ReadyWritten = delegate { var ready = UpdateJson.Object(File.ReadAllText(f.Ready)); Check(Convert.ToBoolean(ready["waitingPhotoshop"]), "handshake exposes Photoshop wait"); Check(f.Read("AI Fill.8li") == "native-stable", "native untouched while waiting"); };
            f.Run(); Check(f.Read("AI Fill.8li") == "native-v2" && f.Delays == 3, "native install follows Photoshop exit");
        });
        Test("Photoshop wait bounded", delegate {
            var f = new Fixture("photoshop-timeout"); f.Files["AI Fill.8li"] = Bytes("native-v2"); f.Build(); f.Plan.WaitForPhotoshopExit = true; f.Hooks.IsPhotoshopRunning = delegate { return true; };
            Reject(delegate { f.Run(); }, "Photoshop wait stops after two simulated hours"); Check(f.Delays == 14400 && f.Read("AI Fill.8li") == "native-stable", "Photoshop timeout makes no release changes");
        });
        Test("parent wait bounded", delegate {
            var f = new Fixture("parent-timeout"); f.Plan.ParentPid = 51; f.Plan.ParentStartTicks = 999; f.Hooks.IsExactProcessRunning = delegate { return true; };
            Reject(delegate { f.Run(); }, "parent wait stops after thirty simulated seconds"); Check(f.Delays == 150 && f.Read("web/app.js") == "web-v1", "parent timeout never replaces host files");
            using (var current = Process.GetCurrentProcess())
                Check(!UpdateHooks.Real().IsExactProcessRunning(current.Id, current.StartTime.ToUniversalTime().Ticks + 1), "reused PID with different start time is not waited for");
        });
        Test("host acceptance required", delegate {
            var f=new Fixture("no-acceptance");f.Plan.AcceptanceFile=Path.Combine(Path.GetDirectoryName(f.Ready),"accepted.json");
            Reject(delegate{f.Run();},"ready alone cannot install after host handshake timeout");
            Check(f.Delays==350 && f.Read("PSAIFill.exe")=="host-v1","unaccepted handoff expires without installing");
            var a=new Fixture("accepted");a.Plan.AcceptanceFile=Path.Combine(Path.GetDirectoryName(a.Ready),"accepted.json");
            a.Hooks.ReadyWritten=delegate{File.WriteAllText(a.Plan.AcceptanceFile,UpdateJson.Serialize(new{operationId=a.Plan.OperationId,accept=true}));};
            a.Run();Check(a.Read("PSAIFill.exe")=="host-v2","matching host acknowledgement permits installation");
            var wrong=new Fixture("wrong-acceptance");wrong.Plan.AcceptanceFile=Path.Combine(Path.GetDirectoryName(wrong.Ready),"accepted.json");
            wrong.Hooks.ReadyWritten=delegate{File.WriteAllText(wrong.Plan.AcceptanceFile,UpdateJson.Serialize(new{operationId=Guid.NewGuid().ToString("N"),accept=true}));};
            Reject(delegate{wrong.Run();},"another operation cannot acknowledge this handoff");
        });
        Test("busy release file", delegate {
            var f = new Fixture("busy-file");
            using (new FileStream(Path.Combine(f.Target, "web", "app.js"), FileMode.Open, FileAccess.Read, FileShare.Read))
                Reject(delegate { f.Run(); }, "busy release file stops update before ready");
            Check(f.Read("PSAIFill.exe") == "host-v1", "busy release rejection is atomic");
        });
        Test("permissions", delegate {
            var f = new Fixture("readonly-file"); string file = Path.Combine(f.Target, "web", "app.js"); File.SetAttributes(file, FileAttributes.ReadOnly);
            try { Reject(delegate { f.Run(); }, "read-only release file rejected"); Check(f.Read("PSAIFill.exe") == "host-v1", "read-only error precedes any replacement"); }
            finally { File.SetAttributes(file, FileAttributes.Normal); }
        });
        Test("rollback injected disk failure", delegate {
            var f = new Fixture("write-failure"); f.Files.Add("aaa-new.txt", Bytes("new-file")); f.Build();
            f.Hooks.BeforeWrite = delegate(string path, int index) { if (index == 2) throw new IOException("simulated denied write"); };
            Reject(delegate { f.Run(); }, "injected write failure rolls back transaction");
            Check(f.Read("PSAIFill.exe") == "host-v1" && f.Read("web/app.js") == "web-v1", "changed files restored after write failure");
            Check(!File.Exists(Path.Combine(f.Target, "aaa-new.txt")), "only transaction-added file removed on rollback"); f.Preserved();
            Check(f.Starts == 0, "failed update does not start new host");
        });
        Test("metadata failure rolls back release", delegate {
            var f = new Fixture("metadata-failure"); string pointer = Path.Combine(f.Profile, "updates", "last-install.json");
            Directory.CreateDirectory(Path.GetDirectoryName(pointer)); File.WriteAllText(pointer, "old-pointer"); File.SetAttributes(pointer, FileAttributes.ReadOnly);
            try { Reject(delegate { f.Run(); }, "failed pointer publication rolls back release files"); Check(f.Read("PSAIFill.exe") == "host-v1" && f.Read("web/app.js") == "web-v1", "metadata failure restores original release"); }
            finally { File.SetAttributes(pointer, FileAttributes.Normal); }
        });
        Test("transient metadata lock",delegate{
            var f=new Fixture("transient-metadata");string pointer=Path.Combine(f.Profile,"updates","last-install.json");Directory.CreateDirectory(Path.GetDirectoryName(pointer));File.WriteAllText(pointer,"previous pointer");
            var held=new ManualResetEvent(false);Thread locker=null;
            f.Hooks.BeforeWrite=delegate(string path,int index){if(index==0){locker=new Thread(delegate(){using(new FileStream(pointer,FileMode.Open,FileAccess.Read,FileShare.Read)){held.Set();Thread.Sleep(275);}});locker.Start();held.WaitOne();}};
            try{f.Run();Check(f.Read("PSAIFill.exe")=="host-v2","brief indexer-style metadata lock is retried without aborting installation");}
            finally{if(locker!=null)locker.Join();held.Dispose();}
        });
        Test("success status precedes restart",delegate{
            var f=new Fixture("success-before-restart");string file=Path.Combine(f.Profile,"updates","last-result.json");Directory.CreateDirectory(Path.GetDirectoryName(file));File.WriteAllText(file,UpdateJson.Serialize(new{ok=false,error="obsolete failure"}));
            f.Hooks.StartHost=delegate{var status=UpdateJson.Object(File.ReadAllText(file));Check(Convert.ToBoolean(status["ok"]) && UpdateJson.String(status,"target","")==f.Target,"new host observes installed success instead of obsolete failure");};f.Run();
        });
        Test("accepted failure restores running old host",delegate{
            var f=new Fixture("restart-restored-host");f.Plan.AcceptanceFile=Path.Combine(Path.GetDirectoryName(f.Ready),"accepted.json");f.Plan.ParentPid=42;f.Plan.ParentStartTicks=123;
            f.Hooks.ReadyWritten=delegate{File.WriteAllText(f.Plan.AcceptanceFile,UpdateJson.Serialize(new{operationId=f.Plan.OperationId,accept=true}));};
            f.Hooks.BeforeWrite=delegate(string path,int index){if(index==1)throw new IOException("fixture replacement denied");};
            bool lockReleased=false;
            f.Hooks.StartHost=delegate{
                Check(f.Read("PSAIFill.exe")=="host-v1","failed accepted update restarts original host contents");f.Starts++;
                var beforeStart=UpdateJson.Object(File.ReadAllText(Path.Combine(f.Profile,"updates","last-result.json")));
                Check(!Convert.ToBoolean(beforeStart["ok"]) && UpdateJson.String(beforeStart,"target","")==f.Target && UpdateJson.String(beforeStart,"error","").Length>0,"recovered host sees failure diagnostics before startup");
                var t=new Thread(delegate(){using(var mutex=new Mutex(false,UpdatePackage.LockName(f.Target))){lockReleased=mutex.WaitOne(0);if(lockReleased)mutex.ReleaseMutex();}});t.Start();t.Join();
            };
            Reject(delegate{f.Run();},"accepted failed update reports failure after restoring host");
            Check(f.Starts==1 && lockReleased,"restored host restart occurs after installation mutex release");
            var status=UpdateJson.Object(File.ReadAllText(Path.Combine(f.Profile,"updates","last-result.json")));
            Check(!Convert.ToBoolean(status["ok"]) && Convert.ToBoolean(status["hostStarted"]),"failure status preserves recovery and restart outcome");
        });
        Test("original changes while host leaves", delegate {
            var f = new Fixture("changed-after-ready"); f.Hooks.ReadyWritten = delegate { f.Write("web/app.js", "external-write-after-ready"); };
            Reject(delegate { f.Run(); }, "original changed after ready blocks install"); Check(f.Read("web/app.js") == "external-write-after-ready" && f.Read("PSAIFill.exe") == "host-v1", "post-ready outside edits preserved");
        });
        Test("manual rollback and redo", delegate {
            var f = new Fixture("manual-rollback"); f.Files.Add("aaa-new.txt", Bytes("new-file")); f.Build(); var installed = f.Run();
            f.Plan.Rollback = true; f.Plan.Stage = installed.BackupFolder; f.Plan.ReadyFile = null; var rolledBack = f.Run();
            Check(f.Read("PSAIFill.exe") == "host-v1" && !File.Exists(Path.Combine(f.Target, "aaa-new.txt")), "manual rollback restores previous release and removes its added files");
            Check(Directory.Exists(rolledBack.BackupFolder), "rollback captures its own reversible backup"); f.Preserved();
            f.Plan.Stage = rolledBack.BackupFolder; f.Run(); Check(f.Read("PSAIFill.exe") == "host-v2" && File.Exists(Path.Combine(f.Target, "aaa-new.txt")), "rollback can itself be undone");
        });
        Test("rollback preserves outside changes", delegate {
            var f = new Fixture("rollback-edited"); var installed = f.Run(); f.Write("web/app.js", "custom-user-edits");
            f.Plan.Rollback = true; f.Plan.Stage = installed.BackupFolder; f.Plan.ReadyFile = null;
            Reject(delegate { f.Run(); }, "modified release file blocks manual rollback"); Check(f.Read("web/app.js") == "custom-user-edits" && f.Read("PSAIFill.exe") == "host-v2", "manual rollback never deletes external edits");
        });
        Test("rollback corrupt backup", delegate {
            var f = new Fixture("rollback-corrupt"); var installed = f.Run(); File.WriteAllText(Path.Combine(installed.BackupFolder, "files", "PSAIFill.exe"), "corrupt");
            f.Plan.Rollback = true; f.Plan.Stage = installed.BackupFolder; f.Plan.ReadyFile = null;
            Reject(delegate { f.Run(); }, "corrupt rollback backup rejected"); Check(f.Read("PSAIFill.exe") == "host-v2", "corrupt rollback cannot damage installed host");
        });
        Test("rollback native busy", delegate {
            var f = new Fixture("rollback-native"); f.Files["AI Fill.8li"] = Bytes("native-v2"); f.Build(); var installed = f.Run();
            f.Plan.Rollback = true; f.Plan.Stage = installed.BackupFolder; f.Plan.ReadyFile = null; f.Hooks.IsPhotoshopRunning = delegate { return true; };
            Reject(delegate { f.Run(); }, "native rollback also requires Photoshop exit"); Check(f.Read("AI Fill.8li") == "native-v2", "busy rollback leaves native intact");
        });
        Test("corrupt download", delegate {
            var f = new Fixture("corrupt-download"); byte[] zip = File.ReadAllBytes(f.Zip); zip[12] ^= 0x20; File.WriteAllBytes(f.Zip, zip);
            Reject(delegate { f.Run(); }, "corrupt ZIP SHA rejected"); Check(f.Read("PSAIFill.exe") == "host-v1", "corrupt ZIP leaves installation intact");
        });
        Test("invalid ZIP container", delegate {
            var f = new Fixture("invalid-zip"); File.WriteAllText(f.Zip, "not-a-zip"); f.Data["sha256"] = UpdatePackage.FileHash(f.Zip); f.Data["size"] = new FileInfo(f.Zip).Length; f.Sign();
            Reject(delegate { f.Run(); }, "signed hash cannot make malformed ZIP valid");
        });
        Test("archive contents", delegate {
            var missing = new Fixture("missing-file"); var hashes = (Dictionary<string, string>)missing.Data["files"]; hashes.Add("missing.txt", Hash(Bytes("missing"))); missing.Sign();
            Reject(delegate { UpdatePackage.ValidateArchive(missing.Zip, missing.Verified()); }, "missing listed file rejected");
            var extra = new Fixture("extra-file"); extra.Build(delegate(ZipArchive zip) { Add(zip, "unknown.txt", Bytes("unknown")); });
            Reject(delegate { UpdatePackage.ValidateArchive(extra.Zip, extra.Verified()); }, "unlisted ZIP file rejected");
            var wrong = new Fixture("wrong-hash"); ((Dictionary<string, string>)wrong.Data["files"])["web/app.js"] = Hash(Bytes("other-content")); wrong.Sign();
            Reject(delegate { UpdatePackage.ValidateArchive(wrong.Zip, wrong.Verified()); }, "per-file content hash enforced");
            var duplicate = new Fixture("duplicate-zip"); duplicate.Build(delegate(ZipArchive zip) { Add(zip, "WEB/APP.JS", Bytes("web-v2")); });
            Reject(delegate { UpdatePackage.ValidateArchive(duplicate.Zip, duplicate.Verified()); }, "case duplicate ZIP file rejected");
            var symlink = new Fixture("symlink-zip"); symlink.Build(delegate(ZipArchive zip) { Add(zip, "web/link", Bytes("target")).ExternalAttributes = unchecked((int)0xA1FF0000); });
            Reject(delegate { UpdatePackage.ValidateArchive(symlink.Zip, symlink.Verified()); }, "ZIP symlink rejected");
            var traversal = new Fixture("traversal-zip"); traversal.Build(delegate(ZipArchive zip) { Add(zip, "../escape.txt", Bytes("bad")); });
            Reject(delegate { traversal.Run(); }, "ZIP path traversal rejected before install"); Check(!File.Exists(Path.Combine(traversal.Folder, "escape.txt")), "traversal never writes outside extraction directory");
        });
        Test("path validators", delegate {
            foreach (string name in new string[] { "../x", "web/../../x", "/root", "C:\\x", "web/x:stream", "web/CON.png", "web/lpt1.txt", "web/a.", "web/a ", "web//a", "\\\\server\\x", "web/./a" })
            { string captured = name; Reject(delegate { UpdatePackage.NormalizeRelativePath(captured); }, "unsafe path rejected " + name); }
            foreach (string name in new string[] { "results/out.png", "output/a.png", "profile/key.json", "updates/backups/id/file", ".ai-fill-originals/x.png" })
            { string captured = name; Reject(delegate { UpdatePackage.RequireReleasePath(captured); }, "personal path excluded " + name); }
            Check(UpdatePackage.NormalizeRelativePath("web\\model-icons\\logo.svg") == "web/model-icons/logo.svg", "safe Windows relative path normalized");
            var f = new Fixture("duplicate-manifest"); ((Dictionary<string, string>)f.Data["files"]).Add("WEB/APP.JS", Hash(Bytes("x"))); f.Sign(); Reject(delegate { f.Verified(); }, "case duplicate manifest rejected");
            var prefix = new Fixture("prefix-manifest"); ((Dictionary<string, string>)prefix.Data["files"]).Add("web", Hash(Bytes("x"))); prefix.Sign(); Reject(delegate { prefix.Verified(); }, "file directory collision rejected");
            Reject(delegate { UpdateJson.Object("{\"files\":{\"web/a\":\"1\",\"web/a\":\"2\"}}"); }, "exact duplicate JSON path rejected before parser overwrite");
            Reject(delegate { UpdateJson.Object("{\"files\":{\"web/a\":\"1\",\"web/\\u0061\":\"2\"}}"); }, "escaped duplicate JSON path rejected");
        });
        Test("reparse point", delegate {
            var f = new Fixture("reparse"); string outside = Path.Combine(f.Folder, "outside"), link = Path.Combine(f.Target, "linked"); Directory.CreateDirectory(outside);
            using (var process = Process.Start(new ProcessStartInfo("cmd.exe", "/d /c mklink /J \"" + link + "\" \"" + outside + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }))
            { process.StandardOutput.ReadToEnd(); process.StandardError.ReadToEnd(); process.WaitForExit(); Check(process.ExitCode == 0, "junction fixture created"); }
            Reject(delegate { UpdatePackage.ChildPath(f.Target, "linked/result.png"); }, "existing directory junction rejected");
        });
        Test("repository pin and URL", delegate {
            UpdatePackage.ValidateReleaseUrl("https://github.com/test-owner/test-repo/releases/download/v1/a.zip", "https://github.com/test-owner/test-repo");
            Check(true, "canonical GitHub repository accepted");
            foreach (string url in new string[] { "http://github.com/o/r/releases/download/v/a.zip", "https://evil.test/o/r/releases/download/v/a.zip", "https://github.com/test-owner/other/releases/download/v/a.zip", "https://github.com/test-owner/test-repo/releases/download/v/a.zip?q=1", "https://github.com/test-owner/test-repo/releases/download/v/a%2f.zip", "https://x@github.com/test-owner/test-repo/releases/download/v/a.zip" })
            { string captured = url; Reject(delegate { UpdatePackage.ValidateReleaseUrl(captured, "test-owner/test-repo"); }, "unsafe download URL rejected " + url); }
            var f = new Fixture("pin-mismatch"); f.Channel("different-owner/different-repo", publicKey); Reject(delegate { f.Run(); }, "installed repository pin overrides plan"); Check(f.Read("web/app.js") == "web-v1", "repository mismatch leaves target intact");
            var k = new Fixture("key-pin"); using (var other = new RSACryptoServiceProvider(2048)) { other.PersistKeyInCsp = false; k.Channel("test-owner/test-repo", other.ToXmlString(false)); }
            Reject(delegate { k.Run(); }, "installed public key cannot be replaced by plan");
            var configured = new Fixture("configured-source"); configured.Channel("", publicKey);
            Directory.CreateDirectory(Path.Combine(configured.Profile, "updates")); File.WriteAllText(Path.Combine(configured.Profile, "updates", "settings.json"), UpdateJson.Serialize(new { repository = "test-owner/test-repo" }));
            configured.Run(); Check(configured.Read("PSAIFill.exe") == "host-v2", "user configured source accepted with pinned release key");
            var fixedSource=new Fixture("fixed-source");fixedSource.Write("updates/channel.json",UpdateJson.Serialize(new{repository="test-owner/test-repo",repositoryLocked=true,publicKeyXml=publicKey}));
            Directory.CreateDirectory(Path.Combine(fixedSource.Profile,"updates"));File.WriteAllText(Path.Combine(fixedSource.Profile,"updates","settings.json"),UpdateJson.Serialize(new{repository="old/repository"}));
            fixedSource.Run();Check(fixedSource.Read("PSAIFill.exe")=="host-v2","bundled locked source remains usable when old settings name a different repository");
            var stale = new Fixture("stale-source-plan"); stale.Channel("", publicKey); Directory.CreateDirectory(Path.Combine(stale.Profile, "updates")); File.WriteAllText(Path.Combine(stale.Profile, "updates", "settings.json"), UpdateJson.Serialize(new { repository = "different-owner/different-repo" }));
            Reject(delegate { stale.Run(); }, "stale plan cannot override current configured repository");
        });
        Test("boundary plans", delegate {
            var f = new Fixture("overlap"); f.Plan.Profile = Path.Combine(f.Target, "profile"); Reject(delegate { f.Run(); }, "profile inside release directory rejected");
            var b = new Fixture("rollback-outside"); b.Plan.Rollback = true; b.Plan.Stage = b.Folder; Reject(delegate { b.Run(); }, "rollback source outside backup GUID directory rejected");
            var ready = new Fixture("ready-outside"); ready.Plan.ReadyFile = Path.Combine(ready.Target, "ready.json"); Reject(delegate { ready.Run(); }, "handshake outside private runner rejected"); Check(!File.Exists(ready.Plan.ReadyFile), "invalid handshake plan cannot write arbitrary path");
        });
        Test("same target mutex", delegate {
            var f = new Fixture("mutex"); var held = new ManualResetEvent(false); var release = new ManualResetEvent(false);
            var holder = new Thread(delegate() { using (var gate = new Mutex(false, UpdatePackage.LockName(f.Target))) { gate.WaitOne(); held.Set(); release.WaitOne(); gate.ReleaseMutex(); } });
            holder.Start(); held.WaitOne();
            try { Reject(delegate { f.Run(); }, "concurrent updater for same target rejected"); Check(f.Read("PSAIFill.exe") == "host-v1", "mutex conflict makes no target changes"); }
            finally { release.Set(); holder.Join(); held.Dispose(); release.Dispose(); }
            bool acquiredOnLaunch = false;
            f.Hooks.StartHost = delegate { var t = new Thread(delegate() { using (var gate = new Mutex(false, UpdatePackage.LockName(f.Target))) { acquiredOnLaunch = gate.WaitOne(0); if (acquiredOnLaunch) gate.ReleaseMutex(); } }); t.Start(); t.Join(); };
            f.Run(); Check(acquiredOnLaunch, "update mutex released before host restart");
        });
        Test("semantic version", delegate {
            Check(UpdatePackage.CompareVersions("0.3.59", "0.3.58") > 0, "newer release version compares correctly");
            Check(UpdatePackage.CompareVersions("v1.2.0", "1.2") == 0, "version prefixes and zero components supported");
            Check(UpdatePackage.CompareVersions("1.2.0", "1.2.0-beta.2") > 0 && UpdatePackage.CompareVersions("1.2.0-beta.10", "1.2.0-beta.2") > 0, "prerelease versions compare correctly");
            Reject(delegate { UpdatePackage.CompareVersions("../next", "1.0"); }, "invalid version rejected");
        });
        signer.Dispose();
        Console.WriteLine("RESULT " + passed + " PASS, " + failed + " FAIL"); Console.WriteLine("ARTIFACTS " + root);
        return failed == 0 ? 0 : 1;
    }
}
