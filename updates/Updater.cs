using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace PSAICanvas
{
    public sealed class UpdatePlan
    {
        public string Target;
        public string Profile;
        public string Stage;
        public string Manifest;
        public string PublicKeyXml;
        public string RepositoryUrl;
        public int ParentPid;
        public long ParentStartTicks;
        public bool Rollback;
        public string ReadyFile;
        public string OperationId;
        public string AcceptanceFile;
        public bool WaitForPhotoshopExit;

        public static UpdatePlan Read(string path)
        {
            string planPath = UpdatePackage.FullPath(path);
            if (new FileInfo(planPath).Length > 4194304) throw new InvalidDataException("更新计划过大。");
            var obj = UpdateJson.Object(File.ReadAllText(planPath, Encoding.UTF8));
            int pid; long ticks; bool rollback, wait;
            if (!Int32.TryParse(UpdateJson.String(obj, "parentPid", "0"), out pid) ||
                !Int64.TryParse(UpdateJson.String(obj, "parentStartTicks", "0"), out ticks) ||
                !Boolean.TryParse(UpdateJson.String(obj, "rollback", "false"), out rollback) ||
                !Boolean.TryParse(UpdateJson.String(obj, "waitForPhotoshopExit", "false"), out wait))
                throw new InvalidDataException("更新计划字段无效。");
            return new UpdatePlan {
                Target = UpdateJson.String(obj, "target", null), Profile = UpdateJson.String(obj, "profile", null),
                Stage = UpdateJson.String(obj, "stage", null), Manifest = UpdateJson.String(obj, "manifest", null),
                PublicKeyXml = UpdateJson.String(obj, "publicKeyXml", null), RepositoryUrl = UpdateJson.String(obj, "repositoryUrl", null),
                ParentPid = pid, ParentStartTicks = ticks, Rollback = rollback,
                ReadyFile = UpdateJson.String(obj, "readyFile", null), OperationId = UpdateJson.String(obj, "operationId", null), WaitForPhotoshopExit = wait
                , AcceptanceFile = UpdateJson.String(obj, "acceptanceFile", null)
            };
        }
    }

    // Test hooks affect process observation and launch only. File operations,
    // signatures, permissions, archive checks and rollback always use real FS.
    public sealed class UpdateHooks
    {
        public Func<int, long, bool> IsExactProcessRunning;
        public Func<bool> IsPhotoshopRunning;
        public Action<string> StartHost;
        public Action<int> Delay;
        public Action<string, int> BeforeWrite;
        public Action<string> ReadyWritten;

        public static UpdateHooks Real()
        {
            return new UpdateHooks {
                IsExactProcessRunning = delegate(int pid, long ticks) {
                    if (pid <= 0) return false;
                    try { using (var p = Process.GetProcessById(pid)) return !p.HasExited && p.StartTime.ToUniversalTime().Ticks == ticks; }
                    catch (ArgumentException) { return false; }
                    catch (InvalidOperationException) { return false; }
                    // An inaccessible process must not be treated as exited.
                    catch { return true; }
                },
                IsPhotoshopRunning = delegate {
                    var processes = Process.GetProcessesByName("Photoshop");
                    try { return processes.Length != 0; }
                    finally { foreach (var process in processes) process.Dispose(); }
                },
                Delay = Thread.Sleep,
                StartHost = delegate(string file) {
                    Process.Start(new ProcessStartInfo(file) { WorkingDirectory = Path.GetDirectoryName(file), UseShellExecute = false,
                        CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
                }
            };
        }
    }

    public sealed class UpdateResult
    {
        public string BackupFolder;
        public string Version;
        public bool HostStarted;
    }

    public sealed class UpdateBackupEntry
    {
        public string RelativePath;
        public bool HadOriginal;
        public string OriginalSha256;
        public string InstalledSha256;
        public bool Applied;
    }

    public sealed class UpdateBackupRecord
    {
        public int Schema = 1;
        public string Target;
        public string Version;
        public string State;
        public string CreatedUtc;
        public List<UpdateBackupEntry> Entries = new List<UpdateBackupEntry>();
        public List<string> CreatedDirectories = new List<string>();
    }

    internal sealed class UpdateWrite
    {
        public string RelativePath;
        public string Source;
        public string DesiredHash;
    }

    public static class UpdateTransaction
    {
        public static UpdateResult Execute(UpdatePlan plan, UpdateHooks hooks)
        {
            if (plan == null) throw new ArgumentNullException("plan");
            hooks = hooks ?? UpdateHooks.Real();
            if (hooks.Delay == null || hooks.IsExactProcessRunning == null || hooks.IsPhotoshopRunning == null || hooks.StartHost == null)
                throw new ArgumentException("更新进程回调不完整。");
            bool locked = false, ready = false;
            Mutex gate = null;
            UpdateResult result = null;
            string failure = null;
            Exception failureException=null;
            bool accepted=false;
            UpdateBackupRecord transactionRecord=null;
            string transactionBackup=null;
            try
            {
                NormalizePlan(plan);
                gate = new Mutex(false, UpdatePackage.LockName(plan.Target));
                try { locked = gate.WaitOne(0); }
                catch (AbandonedMutexException) { locked = true; }
                if (!locked) throw new IOException("另一个更新正在处理同一个插件目录。");

                var operations = new List<UpdateWrite>();
                string version;
                if (plan.Rollback)
                {
                    var previous = ReadBackup(plan.Stage, plan.Profile, plan.Target);
                    if (previous.State != "installed") throw new InvalidDataException("该更新尚未成功安装，不能作为手动回退源。");
                    version = "rollback";
                    foreach (var entry in previous.Entries)
                    {
                        string target = UpdatePackage.ChildPath(plan.Target, entry.RelativePath);
                        string current = File.Exists(target) ? UpdatePackage.FileHash(target) : null;
                        string desired = entry.HadOriginal ? entry.OriginalSha256 : null;
                        if (UpdatePackage.HashEquals(current, desired)) continue;
                        if (!UpdatePackage.HashEquals(current, entry.InstalledSha256))
                            throw new IOException("文件在更新后已被修改，已保留该文件，无法回退：" + entry.RelativePath);
                        string source = entry.HadOriginal ? UpdatePackage.ChildPath(Path.Combine(plan.Stage, "files"), entry.RelativePath) : null;
                        if (source != null && (!File.Exists(source) || !UpdatePackage.HashEquals(UpdatePackage.FileHash(source), desired)))
                            throw new InvalidDataException("回退备份损坏：" + entry.RelativePath);
                        operations.Add(new UpdateWrite { RelativePath = entry.RelativePath, Source = source, DesiredHash = desired });
                    }
                }
                else
                {
                    string repository = ReadChannelRepository(plan);
                    string extractParent = UpdatePackage.ChildPath(plan.Profile, "updates/staging");
                    Directory.CreateDirectory(extractParent);
                    string extraction = UpdatePackage.ChildPath(extractParent, Guid.NewGuid().ToString("N"));
                    var manifest = UpdatePackage.VerifyAndExtract(plan.Stage, plan.Manifest, plan.Manifest + ".sig", plan.PublicKeyXml, extraction);
                    UpdatePackage.ValidateReleaseUrl(manifest.PackageUrl, repository);
                    version = manifest.Version;
                    foreach (var file in manifest.Files.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
                    {
                        string target = UpdatePackage.ChildPath(plan.Target, file.Key);
                        // Unchanged files (especially the native .8li) are never
                        // opened for writing, replaced or assigned a new timestamp.
                        if (File.Exists(target) && UpdatePackage.HashEquals(UpdatePackage.FileHash(target), file.Value)) continue;
                        operations.Add(new UpdateWrite { RelativePath = file.Key,
                            Source = UpdatePackage.ChildPath(extraction, file.Key), DesiredHash = file.Value });
                    }
                }

                // When Photoshop is running, RECAST.8li is only a lightweight menu
                // launcher held open by PS. Skip locked .8li files during live
                // updates so RECAST.exe + web/ + properties/ hot-swap immediately
                // and relaunch without forcing the user to close Photoshop.
                bool psRunning = hooks.IsPhotoshopRunning();
                if (psRunning && !plan.Rollback && operations.Any(o => IsPhotoshopComponent(o.RelativePath)))
                {
                    var liveOps = operations.Where(o => !IsPhotoshopComponent(o.RelativePath)).ToList();
                    if (liveOps.Count > 0) operations = liveOps;
                }
                bool guarded = operations.Any(o => IsPhotoshopComponent(o.RelativePath));
                bool waitingPhotoshop = guarded && psRunning;
                if (waitingPhotoshop && !plan.WaitForPhotoshopExit)
                    throw new IOException("此更新包含原生插件或属性面板变化，请保存作品并关闭 Photoshop 后再安装。");

                string backup = PrepareBackup(plan, operations, version);
                var record = ReadBackup(backup, plan.Profile, plan.Target);
                transactionRecord=record;transactionBackup=backup;
                // A busy Photoshop component may be loaded until PS exits. Probe
                // every other destination before asking the host to leave.
                Preflight(plan.Target, operations, waitingPhotoshop, plan.ParentPid > 0);
                WriteReady(plan, true, null, waitingPhotoshop);
                ready = true;
                if (hooks.ReadyWritten != null) hooks.ReadyWritten(plan.ReadyFile);
                WaitForAcceptance(plan,hooks);
                accepted=!String.IsNullOrEmpty(plan.AcceptanceFile);
                if (waitingPhotoshop)
                {
                    int elapsed = 0;
                    while (hooks.IsPhotoshopRunning())
                    {
                        if (elapsed >= 7200000) throw new TimeoutException("等待 Photoshop 关闭已超过两小时，未更改插件文件。");
                        hooks.Delay(500); elapsed += 500;
                    }
                }
                WaitForParent(plan, hooks);
                if (guarded && hooks.IsPhotoshopRunning())
                    throw new IOException("Photoshop 又已启动，已停止更新，请关闭后重试。");
                // Host/PS exits can change files or permissions. Validate the
                // captured originals once more before the first replacement.
                ValidateOriginals(plan.Target, record);
                Preflight(plan.Target, operations, false, false);
                Apply(plan.Target, backup, record, operations, hooks, delegate { WritePointer(plan, backup, version); });
                result = new UpdateResult { BackupFolder = backup, Version = version };
            }
            catch (Exception ex)
            {
                failure = ex.Message;
                failureException=ex;
                if (!ready) { try { WriteReady(plan, false, failure, false); } catch { } }
                TryWriteStatus(plan, false, failure, null);
            }
            finally
            {
                if (locked && gate != null) { try { gate.ReleaseMutex(); } catch { } }
                if (gate != null) gate.Dispose();
            }
            // Release the installation mutex before starting the host, because
            // the host checks the same mutex in its startup path.
            if(failureException!=null){
                bool restart=false;
                try{restart=accepted && plan.ParentPid>0 && !hooks.IsExactProcessRunning(plan.ParentPid,plan.ParentStartTicks) &&
                    (transactionRecord==null || transactionRecord.State!="rollback-incomplete") && File.Exists(Path.Combine(plan.Target,"RECAST.exe"));}catch{}
                if(restart){
                    result=new UpdateResult{BackupFolder=transactionBackup,Version=transactionRecord==null?null:transactionRecord.Version};
                    try{hooks.StartHost(Path.Combine(plan.Target,"RECAST.exe"));result.HostStarted=true;}
                    catch(Exception ex){failure+="；原插件自动启动失败："+ex.Message;}
                }
                TryWriteStatus(plan,false,failure,result);
                throw new IOException(failure,failureException);
            }
            TryWriteStatus(plan,true,null,result);
            try { hooks.StartHost(Path.Combine(plan.Target, "RECAST.exe")); result.HostStarted = true; }
            catch (Exception ex) { failure = "更新完成；插件未能自动启动：" + ex.Message; }
            TryWriteStatus(plan, true, failure, result);
            return result;
        }

        static void NormalizePlan(UpdatePlan plan)
        {
            plan.Target = UpdatePackage.FullPath(plan.Target);
            plan.Profile = UpdatePackage.FullPath(plan.Profile);
            plan.Stage = UpdatePackage.FullPath(plan.Stage);
            if (!Directory.Exists(plan.Target)) throw new DirectoryNotFoundException("插件目录不存在。");
            if (String.Equals(plan.Target, plan.Profile, StringComparison.OrdinalIgnoreCase) ||
                UpdatePackage.IsWithin(plan.Profile, plan.Target) || UpdatePackage.IsWithin(plan.Target, plan.Profile))
                throw new InvalidDataException("个人资料目录与插件发行目录必须分开。");
            if (plan.ParentPid < 0 || (plan.ParentPid > 0 && plan.ParentStartTicks <= 0))
                throw new InvalidDataException("父进程身份无效。");
            if (!plan.Rollback)
            {
                plan.Manifest = UpdatePackage.FullPath(plan.Manifest);
                if (!File.Exists(plan.Manifest) || !File.Exists(plan.Stage)) throw new FileNotFoundException("更新清单或更新包不存在。");
            }
            if (!String.IsNullOrEmpty(plan.ReadyFile))
            {
                Guid operation;
                if (!Guid.TryParse(plan.OperationId, out operation)) throw new InvalidDataException("更新操作标识无效。");
                plan.ReadyFile = UpdatePackage.FullPath(plan.ReadyFile);
                string runner = UpdatePackage.ChildPath(plan.Profile, "updates/runner");
                if (!UpdatePackage.IsWithin(plan.ReadyFile, runner) || Path.GetFileName(plan.ReadyFile) != "ready.json")
                    throw new InvalidDataException("更新握手文件必须位于个人资料的 updates/runner 目录。");
            }
            if (!String.IsNullOrEmpty(plan.AcceptanceFile))
            {
                plan.AcceptanceFile=UpdatePackage.FullPath(plan.AcceptanceFile);
                if (String.IsNullOrEmpty(plan.ReadyFile) || !String.Equals(Path.GetDirectoryName(plan.AcceptanceFile),Path.GetDirectoryName(plan.ReadyFile),StringComparison.OrdinalIgnoreCase) ||
                    Path.GetFileName(plan.AcceptanceFile)!="accepted.json") throw new InvalidDataException("更新确认文件必须与握手文件位于同一操作目录。");
            }
        }

        static string ReadChannelRepository(UpdatePlan plan)
        {
            string channel = UpdatePackage.ChildPath(plan.Target, "updates/channel.json");
            if (!File.Exists(channel))
            {
                throw new InvalidDataException("插件包缺少固定更新通道公钥，请重新解压完整插件包。");
            }
            if (new FileInfo(channel).Length > 65536) throw new InvalidDataException("更新通道配置过大。");
            var obj = UpdateJson.Object(File.ReadAllText(channel, Encoding.UTF8));
            string repository = UpdateJson.String(obj, "repository", UpdateJson.String(obj, "repositoryUrl", null));
            string key = UpdateJson.String(obj, "publicKeyXml", null);
            if (String.IsNullOrWhiteSpace(key) || !SamePublicKey(key, plan.PublicKeyXml))
                throw new InvalidDataException("更新计划公钥与插件内固定的公钥不一致。");
            // New packages pin the repository in their signed channel; older
            // installations retain their previously configured update source.
            string settings = UpdatePackage.ChildPath(plan.Profile, "updates/settings.json");
            object lockedSource;
            bool repositoryLocked=obj.TryGetValue("repositoryLocked",out lockedSource)&&lockedSource is bool&&(bool)lockedSource;
            if (!repositoryLocked && File.Exists(settings))
            {
                if (new FileInfo(settings).Length > 65536) throw new InvalidDataException("更新设置过大。");
                var saved = UpdateJson.Object(File.ReadAllText(settings, Encoding.UTF8));
                if (saved.ContainsKey("repository")) repository = UpdateJson.String(saved, "repository", null);
            }
            repository = UpdatePackage.NormalizeRepository(repository);
            if (!String.IsNullOrWhiteSpace(plan.RepositoryUrl) && !String.Equals(repository,
                UpdatePackage.NormalizeRepository(plan.RepositoryUrl), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新计划与插件内固定的仓库不一致。");
            return repository;
        }

        static bool SamePublicKey(string left, string right)
        {
            using (var a = new RSACryptoServiceProvider())
            using (var b = new RSACryptoServiceProvider())
            {
                a.PersistKeyInCsp = false; b.PersistKeyInCsp = false;
                a.FromXmlString(left); b.FromXmlString(right);
                return a.ToXmlString(false) == b.ToXmlString(false);
            }
        }

        static void WaitForParent(UpdatePlan plan, UpdateHooks hooks)
        {
            int elapsed = 0;
            while (plan.ParentPid > 0 && hooks.IsExactProcessRunning(plan.ParentPid, plan.ParentStartTicks))
            {
                if (elapsed >= 30000) throw new TimeoutException("插件主进程仍在运行，未更改任何插件文件。");
                hooks.Delay(200); elapsed += 200;
            }
        }

        static void WaitForAcceptance(UpdatePlan plan,UpdateHooks hooks)
        {
            if(String.IsNullOrEmpty(plan.AcceptanceFile))return;
            int elapsed=0;
            while(!File.Exists(plan.AcceptanceFile))
            {
                if(elapsed>=35000)throw new TimeoutException("主插件未确认更新交接，未更改插件文件。");
                hooks.Delay(100);elapsed+=100;
            }
            UpdatePackage.RejectReparsePoints(plan.AcceptanceFile);
            if(new FileInfo(plan.AcceptanceFile).Length>65536)throw new InvalidDataException("更新确认文件过大。");
            var acceptance=UpdateJson.Object(File.ReadAllText(plan.AcceptanceFile,Encoding.UTF8));
            if(UpdateJson.String(acceptance,"operationId","")!=plan.OperationId || UpdateJson.String(acceptance,"accept","")!="True")
                throw new InvalidDataException("主插件未确认这次更新操作。");
        }

        static bool IsPhotoshopComponent(string relative)
        { return relative.EndsWith(".8li", StringComparison.OrdinalIgnoreCase) || String.Equals(relative, "RECAST-Properties.ccx", StringComparison.OrdinalIgnoreCase); }

        static void Preflight(string target, IList<UpdateWrite> operations, bool skipPhotoshop, bool skipHost)
        {
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var operation in operations)
            {
                string destination = UpdatePackage.ChildPath(target, operation.RelativePath);
                if (Directory.Exists(destination)) throw new IOException("更新目标被同名目录占用：" + operation.RelativePath);
                if (File.Exists(destination))
                {
                    if ((File.GetAttributes(destination) & FileAttributes.ReadOnly) != 0) throw new UnauthorizedAccessException("插件文件为只读：" + operation.RelativePath);
                    string extension = Path.GetExtension(operation.RelativePath);
                    bool skipped = skipPhotoshop && IsPhotoshopComponent(operation.RelativePath) || skipHost &&
                        (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) || extension.Equals(".dll", StringComparison.OrdinalIgnoreCase));
                    if (!skipped)
                        using (new FileStream(destination, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                }
                string existing = Path.GetDirectoryName(destination);
                while (!Directory.Exists(existing))
                {
                    if (File.Exists(existing)) throw new IOException("更新目录被同名文件占用。");
                    existing = Path.GetDirectoryName(existing);
                }
                if (folders.Add(existing))
                {
                    string probe = Path.Combine(existing, ".recast-update-probe-" + Guid.NewGuid().ToString("N"));
                    try { using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { } }
                    finally { if (File.Exists(probe)) File.Delete(probe); }
                }
            }
        }

        static string PrepareBackup(UpdatePlan plan, IList<UpdateWrite> operations, string version)
        {
            string folder = UpdatePackage.ChildPath(plan.Profile, "updates/backups/" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var record = new UpdateBackupRecord { Target = plan.Target, Version = version, State = "prepared", CreatedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) };
            foreach (var operation in operations)
            {
                string original = UpdatePackage.ChildPath(plan.Target, operation.RelativePath);
                var entry = new UpdateBackupEntry { RelativePath = operation.RelativePath, HadOriginal = File.Exists(original), InstalledSha256 = operation.DesiredHash };
                if (entry.HadOriginal)
                {
                    entry.OriginalSha256 = UpdatePackage.FileHash(original);
                    string copy = UpdatePackage.ChildPath(Path.Combine(folder, "files"), operation.RelativePath);
                    Directory.CreateDirectory(Path.GetDirectoryName(copy));
                    File.Copy(original, copy, false);
                    if (!UpdatePackage.HashEquals(UpdatePackage.FileHash(copy), entry.OriginalSha256) ||
                        !UpdatePackage.HashEquals(UpdatePackage.FileHash(original), entry.OriginalSha256))
                        throw new IOException("备份期间插件文件发生变化。");
                }
                record.Entries.Add(entry);
            }
            SaveRecord(folder, record);
            return folder;
        }

        static UpdateBackupRecord ReadBackup(string folder, string profile, string target)
        {
            string root = UpdatePackage.ChildPath(profile, "updates/backups");
            folder = UpdatePackage.FullPath(folder);
            Guid id;
            if (!String.Equals(Path.GetDirectoryName(folder), root, StringComparison.OrdinalIgnoreCase) || !Guid.TryParseExact(Path.GetFileName(folder), "N", out id))
                throw new InvalidDataException("回退备份必须位于个人资料的 updates/backups/GUID 目录。");
            string file = UpdatePackage.ChildPath(folder, "transaction.json");
            if (!File.Exists(file) || new FileInfo(file).Length > 4194304) throw new InvalidDataException("找不到有效的更新事务备份。");
            var record = UpdateJson.Deserialize<UpdateBackupRecord>(File.ReadAllText(file, Encoding.UTF8));
            if (record == null || record.Schema != 1 || record.Entries == null || record.Entries.Count > UpdatePackage.MaximumFiles ||
                !String.Equals(UpdatePackage.FullPath(record.Target), target, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("备份与插件目录不匹配。");
            if (record.State != "prepared" && record.State != "installed") throw new InvalidDataException("该备份事务不是可回退的状态。");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in record.Entries)
            {
                entry.RelativePath = UpdatePackage.NormalizeRelativePath(entry.RelativePath);
                UpdatePackage.RequireReleasePath(entry.RelativePath);
                if (!names.Add(entry.RelativePath)) throw new InvalidDataException("备份包含重复路径。");
                if (entry.HadOriginal) UpdatePackage.RequireHash(entry.OriginalSha256);
                if (entry.InstalledSha256 != null) UpdatePackage.RequireHash(entry.InstalledSha256);
                UpdatePackage.ChildPath(target, entry.RelativePath);
                if (entry.HadOriginal) UpdatePackage.ChildPath(Path.Combine(folder, "files"), entry.RelativePath);
            }
            return record;
        }

        static void ValidateOriginals(string target, UpdateBackupRecord record)
        {
            foreach (var entry in record.Entries)
            {
                string path = UpdatePackage.ChildPath(target, entry.RelativePath);
                string current = File.Exists(path) ? UpdatePackage.FileHash(path) : null;
                if (!UpdatePackage.HashEquals(current, entry.HadOriginal ? entry.OriginalSha256 : null))
                    throw new IOException("准备更新时插件文件已被修改，更新已停止：" + entry.RelativePath);
            }
        }

        static void Apply(string target, string backup, UpdateBackupRecord record, IList<UpdateWrite> operations, UpdateHooks hooks, Action publishPointer)
        {
            try
            {
                for (int i = 0; i < operations.Count; i++)
                {
                    var operation = operations[i];
                    if (hooks.BeforeWrite != null) hooks.BeforeWrite(operation.RelativePath, i);
                    string destination = UpdatePackage.ChildPath(target, operation.RelativePath);
                    EnsureDirectories(target, Path.GetDirectoryName(destination), record, backup);
                    if (operation.Source == null) File.Delete(destination);
                    else
                    {
                        if (!UpdatePackage.HashEquals(UpdatePackage.FileHash(operation.Source), operation.DesiredHash))
                            throw new InvalidDataException("暂存文件在验证后发生变化：" + operation.RelativePath);
                        ReplaceFrom(operation.Source, destination, operation.DesiredHash);
                    }
                    record.Entries[i].Applied = true;
                    SaveRecord(backup, record);
                }
                record.State = "installed"; SaveRecord(backup, record);
                publishPointer();
            }
            catch (Exception installError)
            {
                var errors = new List<string>();
                for (int i = record.Entries.Count - 1; i >= 0; i--)
                {
                    var entry = record.Entries[i];
                    try
                    {
                        string destination = UpdatePackage.ChildPath(target, entry.RelativePath);
                        string current = File.Exists(destination) ? UpdatePackage.FileHash(destination) : null;
                        string original = entry.HadOriginal ? entry.OriginalSha256 : null;
                        if (UpdatePackage.HashEquals(current, original)) continue;
                        if (!UpdatePackage.HashEquals(current, entry.InstalledSha256))
                            throw new IOException("文件被外部修改，已保留：" + entry.RelativePath);
                        if (entry.HadOriginal) ReplaceFrom(UpdatePackage.ChildPath(Path.Combine(backup, "files"), entry.RelativePath), destination, original);
                        else File.Delete(destination);
                    }
                    catch (Exception restoreError) { errors.Add(restoreError.Message); }
                }
                for (int i = record.CreatedDirectories.Count - 1; i >= 0; i--)
                {
                    try { Directory.Delete(UpdatePackage.ChildPath(target, record.CreatedDirectories[i]), false); }
                    catch { } // Preserve any new files created by someone else.
                }
                record.State = errors.Count == 0 ? "rolledback" : "rollback-incomplete";
                try { SaveRecord(backup, record); } catch (Exception ex) { errors.Add(ex.Message); }
                if (errors.Count > 0) throw new IOException("更新失败，部分回退未完成。备份：" + backup + "；" + String.Join("；", errors.ToArray()), installError);
                throw new IOException("更新失败，已恢复全部已更改文件：" + installError.Message, installError);
            }
        }

        static void EnsureDirectories(string target, string directory, UpdateBackupRecord record, string backup)
        {
            var missing = new List<string>();
            for (string p = directory; !Directory.Exists(p); p = Path.GetDirectoryName(p)) missing.Add(p);
            missing.Reverse();
            foreach (string p in missing)
            {
                UpdatePackage.RejectReparsePoints(p);
                if (!UpdatePackage.IsWithin(p, target)) throw new InvalidDataException("新目录越出插件目录。");
                string relative = p.Substring(target.Length + 1).Replace('\\', '/');
                record.CreatedDirectories.Add(relative); SaveRecord(backup, record);
                Directory.CreateDirectory(p);
            }
        }

        static void ReplaceFrom(string source, string destination, string expectedHash)
        {
            UpdatePackage.RejectReparsePoints(source); UpdatePackage.RejectReparsePoints(destination);
            string temp = Path.Combine(Path.GetDirectoryName(destination), ".recast-update-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.Copy(source, temp, false);
                if (!UpdatePackage.HashEquals(UpdatePackage.FileHash(temp), expectedHash)) throw new InvalidDataException("更新替换文件哈希不一致。");
                CommitTemporary(temp,destination,expectedHash);
            }
            finally { DeleteTemporary(temp); }
        }

        static void SaveRecord(string backup, UpdateBackupRecord record)
        { AtomicJson(UpdatePackage.ChildPath(backup, "transaction.json"), record); }

        static void WritePointer(UpdatePlan plan, string backup, string version)
        {
            AtomicJson(UpdatePackage.ChildPath(plan.Profile, "updates/last-install.json"), new {
                backupFolder = backup, installedVersion = version, target = plan.Target, updatedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)
            });
        }

        static void WriteReady(UpdatePlan plan, bool ok, string error, bool waitingPhotoshop)
        {
            if (String.IsNullOrEmpty(plan.ReadyFile)) return;
            // Revalidate even on failure paths; malformed plans cannot choose an
            // arbitrary file for the updater's error report.
            string profile = UpdatePackage.FullPath(plan.Profile), file = UpdatePackage.FullPath(plan.ReadyFile);
            string runner = UpdatePackage.ChildPath(profile, "updates/runner");
            if (!UpdatePackage.IsWithin(file, runner) || Path.GetFileName(file) != "ready.json") return;
            AtomicJson(file, new { ok = ok, operationId = plan.OperationId, error = error, waitingPhotoshop = waitingPhotoshop });
        }

        static void TryWriteStatus(UpdatePlan plan, bool ok, string error, UpdateResult result)
        {
            try
            {
                if (String.IsNullOrEmpty(plan.Profile)) return;
                string file = UpdatePackage.ChildPath(plan.Profile, "updates/last-result.json");
                AtomicJson(file, new { ok = ok, operationId = plan.OperationId, error = error,
                    target=plan.Target,rollback=plan.Rollback,state=ok?"installed":"failed",
                    backupFolder = result == null ? null : result.BackupFolder, version = result == null ? null : result.Version,
                    hostStarted = result != null && result.HostStarted, updatedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) });
            }
            catch { }
        }

        static void AtomicJson(string file, object value)
        {
            UpdatePackage.RejectReparsePoints(file);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, UpdateJson.Serialize(value), new UTF8Encoding(false));
                CommitTemporary(temp,file,UpdatePackage.FileHash(temp));
            }
            finally { DeleteTemporary(temp); }
        }

        static void CommitTemporary(string temp,string destination,string expectedHash)
        {
            for(int attempt=0;;attempt++){
                try{if(File.Exists(destination))File.Replace(temp,destination,null);else File.Move(temp,destination);return;}
                catch(IOException ex){
                    // Search/indexing or virus scanning can briefly hold a new
                    // JSON journal on Windows. Retry only transient share/lock
                    // failures, never missing files, permissions or bad paths.
                    if(!File.Exists(temp) && File.Exists(destination) && UpdatePackage.HashEquals(UpdatePackage.FileHash(destination),expectedHash))return;
                    int code=ex.HResult & 65535;
                    if(attempt>=5 || (code!=32 && code!=33 && code!=1175 && code!=1176 && code!=1177))throw;
                    Thread.Sleep(50*(1<<attempt));
                }
            }
        }

        static void DeleteTemporary(string temp)
        {
            try{if(File.Exists(temp)){UpdatePackage.RejectReparsePoints(temp);File.Delete(temp);}}
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    public static class UpdateHelperProgram
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if (args.Length != 2 || args[0] != "--plan") throw new ArgumentException("用法：RECAST-Updater.exe --plan <绝对路径 plan.json>");
                UpdateTransaction.Execute(UpdatePlan.Read(args[1]), UpdateHooks.Real());
                return 0;
            }
            catch (Exception ex)
            {
                // WinExe runs silently. Detailed results are written in profile
                // updates/last-result.json for the next host startup to display.
                Trace.WriteLine(ex.ToString());
                return 1;
            }
        }
    }
}
