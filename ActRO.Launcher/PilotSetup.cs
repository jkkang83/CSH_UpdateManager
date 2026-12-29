using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ActRO.Launcher
{
    // Explicitly elevated, one-time provisioning only. The installed worker is
    // launched from the protected copy, not from a user-writable build directory.
    internal static class PilotSetup
    {
        private static readonly SecurityIdentifier Admin = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        private static readonly SecurityIdentifier SystemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        private static readonly SecurityIdentifier Users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);

        private static string Cert(string exe) { return Path.Combine(Path.GetDirectoryName(exe), "TrustedSigner.cer"); }
        private static string Hash(string file)
        {
            PilotProtection.NoLinks(Path.GetDirectoryName(file));
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("링크 파일 금지: " + file);
            using (var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(stream));
        }
        internal static bool SameBuild(string a, string b)
        {
            try
            {
                return new DriveInfo(Path.GetPathRoot(a)).DriveType == DriveType.Fixed &&
                    new DriveInfo(Path.GetPathRoot(b)).DriveType == DriveType.Fixed &&
                    string.Equals(Hash(a), Hash(b), StringComparison.Ordinal);
            }
            catch { return false; }
        }
        internal static bool IsInstalledFor(string target, string source)
        {
            try
            {
                PilotProtection.CheckInstallation();
                if (File.Exists(Path.Combine(PilotProtection.Root, "SetupPending.txt"))) return false;
                PilotProtection.Check(Path.GetDirectoryName(target), true);
                PilotProtection.Check(PilotProtection.BackupRoot(target), true);
                return string.Equals(File.ReadAllText(PilotProtection.Registration).Trim(), target, StringComparison.OrdinalIgnoreCase) &&
                    SameBuild(source, PilotProtection.InstalledExe) &&
                    Hash(Cert(source)) == Hash(Cert(PilotProtection.InstalledExe));
            }
            catch { return false; }
        }
        private static FileSystemSecurity ProtectedAcl(bool directory)
        {
            FileSystemSecurity acl = directory ? (FileSystemSecurity)new DirectorySecurity() : new FileSecurity();
            acl.SetOwner(Admin);
            acl.SetAccessRuleProtection(true, false);
            var inherit = directory ? InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit : InheritanceFlags.None;
            foreach (var sid in new[] { Admin, SystemSid, Users })
                acl.AddAccessRule(new FileSystemAccessRule(sid, sid.Equals(Users) ? FileSystemRights.ReadAndExecute : FileSystemRights.FullControl,
                    inherit, PropagationFlags.None, AccessControlType.Allow));
            return acl;
        }
        private static void Protect(string path, bool directory)
        {
            // Take ownership explicitly and replace the DACL (not merely append grants).
            if (directory) Directory.SetAccessControl(path, (DirectorySecurity)ProtectedAcl(true));
            else File.SetAccessControl(path, (FileSecurity)ProtectedAcl(false));
            PilotProtection.Check(path, directory);
        }
        private static void NewProtectedDirectory(string path)
        {
            if (Directory.Exists(path) || File.Exists(path)) throw new IOException("설치 경로가 이미 존재합니다: " + path);
            Directory.CreateDirectory(path, (DirectorySecurity)ProtectedAcl(true));
            // Never reset an unexpected existing directory after a creation race.
            PilotProtection.Check(path, true);
        }
        private static void WriteProtectedFile(string path, byte[] content)
        {
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                file.Write(content, 0, content.Length);
            Protect(path, false);
        }
        private static void ReplaceProtectedFile(string path, byte[] content)
        {
            if (!File.Exists(path)) { WriteProtectedFile(path, content); return; }
            PilotProtection.Check(path, false);
            string tmp = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".new");
            WriteProtectedFile(tmp, content);
            try { File.Replace(tmp, path, null); Protect(path, false); }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
        private static bool Overlaps(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) ||
                a.StartsWith(b + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                b.StartsWith(a + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        // Collect original owner/DACL and refuse reparse points or hard links.
        // Files are kept open without write/delete sharing during provisioning.
        private sealed class TargetTree : IDisposable
        {
            private readonly List<FileStream> files = new List<FileStream>();
            private readonly List<Tuple<string, bool>> entries = new List<Tuple<string, bool>>();
            private readonly PilotProtection.Pins pins = new PilotProtection.Pins();
            internal TargetTree(string path)
            {
                try { Scan(path); }
                catch { Dispose(); throw; }
            }
            private void Scan(string path)
            {
                pins.Add(path);
                entries.Add(Tuple.Create(path, true));
                foreach (string file in Directory.EnumerateFiles(path))
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("링크 파일 금지: " + file);
                    var hold = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                    files.Add(hold);
                    PilotProtection.RequireSingleLink(hold);
                    entries.Add(Tuple.Create(file, false));
                }
                foreach (string dir in Directory.EnumerateDirectories(path)) Scan(dir);
            }
            internal void SaveAcl(string path)
            {
                var record = new StringBuilder();
                foreach (var entry in entries)
                {
                    FileSystemSecurity acl = entry.Item2 ? (FileSystemSecurity)Directory.GetAccessControl(entry.Item1) : File.GetAccessControl(entry.Item1);
                    record.Append(entry.Item2 ? "D" : "F").Append('\t')
                        .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(entry.Item1))).Append('\t')
                        .Append(acl.GetSecurityDescriptorSddlForm(AccessControlSections.Owner | AccessControlSections.Group | AccessControlSections.Access)).AppendLine();
                }
                WriteProtectedFile(path, Encoding.UTF8.GetBytes(record.ToString()));
            }
            internal void Apply()
            {
                foreach (var file in files) PilotProtection.RequireSingleLink(file);
                foreach (var entry in entries) Protect(entry.Item1, entry.Item2);
                foreach (var file in files) PilotProtection.RequireSingleLink(file);
            }
            public void Dispose()
            {
                foreach (var file in files) file.Dispose();
                pins.Dispose();
            }
        }
        private static byte[] ReadSource(string path, long max)
        {
            PilotProtection.NoLinks(Path.GetDirectoryName(path));
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("링크 설치 파일 금지: " + path);
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                PilotProtection.RequireSingleLink(f);
                if (f.Length <= 0 || f.Length > max) throw new IOException("설치 파일 크기 오류: " + path);
                var data = new byte[(int)f.Length];
                int offset = 0;
                while (offset < data.Length)
                {
                    int n = f.Read(data, offset, data.Length - offset);
                    if (n == 0) throw new EndOfStreamException();
                    offset += n;
                }
                return data;
            }
        }
        private static void Install(string target, string source)
        {
            if (!PilotProtection.Elevated()) throw new UnauthorizedAccessException();
            target = PilotProtection.TargetRoot(target);
            string directory = Path.GetDirectoryName(target);
            string backup = PilotProtection.BackupRoot(target);
            string sourceDir = Path.GetDirectoryName(source);
            if (new DriveInfo(Path.GetPathRoot(source)).DriveType != DriveType.Fixed ||
                Overlaps(directory, sourceDir) || Overlaps(directory, PilotProtection.Root) ||
                Overlaps(backup, sourceDir) || Overlaps(backup, PilotProtection.Root))
                throw new InvalidOperationException("Launcher와 기존 TEST 폴더를 별도의 로컬 경로에 두세요.");
            if (new ApplicationLauncher().GetStatus(target) != RunStatus.Ready)
                throw new InvalidOperationException("모든 검사 프로그램을 정상 종료한 후 설치하세요.");
            if (PatchInstaller.HasPending(target)) throw new InvalidOperationException("중단된 업데이트 먼저 복구 필요");
            PilotProtection.NoLinks(Path.GetDirectoryName(PilotProtection.Root));
            PilotProtection.Check(Path.GetDirectoryName(PilotProtection.Root), true);
            var exeBytes = ReadSource(source, 64 * 1024 * 1024);
            var certBytes = ReadSource(Cert(source), 1024 * 1024);
            // Reject private-key containers and require an RSA public certificate.
            if (X509Certificate2.GetCertContentType(certBytes) != X509ContentType.Cert)
                throw new InvalidDataException("TrustedSigner.cer 공개 인증서만 허용합니다.");
            using (var cert = new X509Certificate2(certBytes))
            using (var rsa = cert.GetRSAPublicKey())
                if (rsa == null || cert.HasPrivateKey) throw new InvalidDataException("RSA 공개 인증서 필요");

            using (var tree = new TargetTree(directory))
            using (var installPins = new PilotProtection.Pins())
            {
                bool existing = Directory.Exists(PilotProtection.Root);
                if (existing)
                {
                    // A partial setup is not silently overwritten.
                    PilotProtection.CheckInstallation();
                    installPins.Add(PilotProtection.LauncherDir);
                    PilotProtection.Tree(PilotProtection.LauncherDir);
                    if (File.Exists(Path.Combine(PilotProtection.Root, "SetupPending.txt")))
                        throw new InvalidOperationException("이전 설치가 중단됨. 관리자 점검 필요 / SetupPending.txt");
                    if (Hash(Cert(source)) != Hash(Cert(PilotProtection.InstalledExe)))
                        throw new InvalidOperationException("기존 등록된 서명 인증서와 다릅니다. 관리자 인증서 변경 절차 필요.");
                    string old = File.ReadAllText(PilotProtection.Registration).Trim();
                    if (File.Exists(old) && PatchInstaller.HasPending(old))
                        throw new InvalidOperationException("기존 등록 대상에 중단된 업데이트가 있습니다.");
                }
                else
                {
                    NewProtectedDirectory(PilotProtection.Root);
                    NewProtectedDirectory(PilotProtection.LauncherDir);
                    installPins.Add(PilotProtection.LauncherDir);
                }
                bool oldBackup = Directory.Exists(backup);
                if (oldBackup)
                {
                    installPins.Add(backup);
                    PilotProtection.Tree(backup);
                }
                // Record prior ACLs before touching the existing TEST folder.
                string journal = Path.Combine(PilotProtection.Root, "SetupPending.txt");
                WriteProtectedFile(journal, Encoding.UTF8.GetBytes(target));
                string aclFile = Path.Combine(PilotProtection.Root, "OriginalAcl_" + Guid.NewGuid().ToString("N") + ".txt");
                tree.SaveAcl(aclFile);
                if (!oldBackup)
                {
                    NewProtectedDirectory(backup);
                    installPins.Add(backup);
                }
                tree.Apply();
                PilotProtection.Tree(directory);
                PilotProtection.Tree(backup);
                // Copy only approved, fixed files. No plugin DLLs or arbitrary config.
                if (!existing || !SameBuild(source, PilotProtection.InstalledExe))
                    ReplaceProtectedFile(PilotProtection.InstalledExe, exeBytes);
                if (!existing) WriteProtectedFile(Cert(PilotProtection.InstalledExe), certBytes);
                string config = PilotProtection.InstalledExe + ".config";
                if (!File.Exists(config))
                    WriteProtectedFile(config, Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?><configuration><startup><supportedRuntime version=\"v4.0\" sku=\".NETFramework,Version=v4.8\" /></startup></configuration>"));
                ReplaceProtectedFile(PilotProtection.Registration, Encoding.UTF8.GetBytes(target));
                PilotProtection.CheckInstallation();
                PilotProtection.Tree(PilotProtection.LauncherDir);
                File.Delete(journal);
            }
        }

        internal static void Run(string[] args)
        {
            int parentId;
            if (!PilotProtection.Elevated() || args.Length != 5 ||
                !Regex.IsMatch(args[1], @"^ActRO\.CSH\.Setup\.[a-f0-9]{32}$") ||
                !Regex.IsMatch(args[2], @"^ActRO\.CSH\.Pilot\.[a-f0-9]{32}$") ||
                !int.TryParse(args[3], out parentId)) return;
            string source = Process.GetCurrentProcess().MainModule.FileName;
            using (var parent = Process.GetProcessById(parentId))
            using (var pipe = new NamedPipeClientStream(".", args[1], PipeDirection.InOut, PipeOptions.None, TokenImpersonationLevel.Identification))
            {
                if (parent.SessionId != Process.GetCurrentProcess().SessionId ||
                    !string.Equals(parent.MainModule.FileName, source, StringComparison.OrdinalIgnoreCase)) return;
                pipe.Connect(15000);
                uint pid;
                if (!WorkerWire.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out pid) || pid != (uint)parentId) return;
                Process child = null;
                try
                {
                    bool owns;
                    using (var guard = new Mutex(true, @"Global\ActRO.CSH.Phase26.LocalWorker", out owns))
                    {
                        if (!owns) throw new InvalidOperationException("기존 관리자 작업을 먼저 종료하세요.");
                        try { Install(args[4], source); }
                        finally { guard.ReleaseMutex(); }
                    }
                    if (parent.HasExited) return;
                    child = Process.Start(new ProcessStartInfo {
                        FileName = PilotProtection.InstalledExe,
                        Arguments = "--local-worker " + args[2] + " " + parentId + " \"" + args[4] + "\"",
                        WorkingDirectory = PilotProtection.LauncherDir, UseShellExecute = false
                    });
                    if (child == null) throw new IOException("설치된 Helper 실행 실패");
                    WorkerWire.Send(pipe, new WorkerMessage { Op = "Installed", Pid = child.Id });
                }
                catch (Exception ex)
                {
                    try { WorkerWire.Send(pipe, new WorkerMessage { Error = ex.Message }); } catch (IOException) { }
                }
                finally
                {
                    // Keep the process handle returned by the single UAC alive until the worker exits.
                    if (child != null) { using (child) child.WaitForExit(); }
                }
            }
        }
    }
}
