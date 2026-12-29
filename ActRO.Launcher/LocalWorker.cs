using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using ActRO.Monitoring;

namespace ActRO.Launcher
{
    // Session-scoped administrator broker. Only the ordinary Launcher accesses SMB.
    // Launcher stays protected; the existing registered TEST target is protected in place.
    internal static class PilotProtection
    {
        internal static readonly string Root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ActRO_CSH_UpdatePilot_262");
        private static readonly string Admin = "S-1-5-32-544", SystemSid = "S-1-5-18";
        private static bool Trusted(SecurityIdentifier sid)
        {
            if (sid == null) return false;
            if (sid.Value == Admin || sid.Value == SystemSid) return true;
            try { return sid.Equals(new NTAccount("NT SERVICE", "TrustedInstaller").Translate(typeof(SecurityIdentifier))); }
            catch { return false; }
        }
        internal static void Check(string path, bool dir)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("링크 경로는 허용되지 않습니다: " + path);
            FileSystemSecurity acl = dir ? (FileSystemSecurity)Directory.GetAccessControl(path) : File.GetAccessControl(path);
            if (!Trusted((SecurityIdentifier)acl.GetOwner(typeof(SecurityIdentifier))))
                throw new UnauthorizedAccessException("관리자 소유 경로 필요: " + path);
            const FileSystemRights writes = FileSystemRights.WriteData | FileSystemRights.AppendData |
                FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete |
                FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
            foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                if (rule.AccessControlType == AccessControlType.Allow &&
                    (rule.PropagationFlags & PropagationFlags.InheritOnly) == 0 &&
                    (rule.FileSystemRights & writes) != 0 && !Trusted((SecurityIdentifier)rule.IdentityReference))
                    throw new UnauthorizedAccessException("일반 사용자 쓰기 권한이 있는 경로: " + path);
        }
        internal static void Tree(string path)
        {
            Check(path, true);
            foreach (var file in Directory.EnumerateFiles(path)) Check(file, false);
            foreach (var child in Directory.EnumerateDirectories(path)) Tree(child);
        }
        internal static string BackupRoot(string exe)
        {
            return Path.GetDirectoryName(exe) + "_ActRO261_Backups";
        }
        internal static string TargetRoot(string target)
        {
            if (string.IsNullOrWhiteSpace(target)) throw new ArgumentException("실행 파일을 지정하세요.");
            string full = Path.GetFullPath(target);
            if (full.Length < 4 || full[1] != ':' || full[2] != Path.DirectorySeparatorChar ||
                full.IndexOf(':', 2) >= 0 || new DriveInfo(Path.GetPathRoot(full)).DriveType != DriveType.Fixed)
                throw new InvalidOperationException("로컬 고정 디스크 경로만 지원합니다.");
            NoLinks(Path.GetDirectoryName(full));
            string exe = ApplicationLauncher.ValidateTarget(full);
            string dir = Path.GetDirectoryName(exe);
            string name = Path.GetFileName(dir);
            if (!name.StartsWith("TEST_", StringComparison.OrdinalIgnoreCase) ||
                name.IndexOf("_Backup_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.EndsWith("_ActRO261_Backups", StringComparison.OrdinalIgnoreCase) ||
                new DriveInfo(Path.GetPathRoot(dir)).DriveType != DriveType.Fixed ||
                !string.Equals(new DriveInfo(Path.GetPathRoot(dir)).DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("로컬 TEST_ Release 폴더만 지원합니다.");
            return exe;
        }
        internal static void NoLinks(string path)
        {
            for (var d = new DirectoryInfo(path); d != null; d = d.Parent)
                if ((d.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("링크 경로 금지: " + d.FullName);
        }
        // Pin each existing ancestor and both protected directories for the whole
        // elevated session. A writable parent must not allow a rename/swap mid-operation.
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, uint share,
            IntPtr security, uint creation, uint flags, IntPtr template);
        [StructLayout(LayoutKind.Sequential)]
        private struct FileInformation
        {
            public uint Attributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
            public uint VolumeSerial, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);
        internal static void RequireSingleLink(FileStream file)
        {
            FileInformation info;
            if (!GetFileInformationByHandle(file.SafeFileHandle, out info) || info.Links != 1 ||
                (info.Attributes & (uint)FileAttributes.ReparsePoint) != 0)
                throw new IOException("하드링크 또는 링크 파일 금지: " + file.Name);
        }
        internal sealed class Pins : IDisposable
        {
            private readonly List<SafeFileHandle> handles = new List<SafeFileHandle>();
            private readonly HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal void Add(string directory)
            {
                var d = new DirectoryInfo(directory);
                if (d.Parent != null) Add(d.Parent.FullName);
                if (!paths.Add(d.FullName)) return;
                // LIST_DIRECTORY|READ_ATTRIBUTES, SHARE_READ|SHARE_WRITE (no SHARE_DELETE),
                // OPEN_EXISTING, BACKUP_SEMANTICS|OPEN_REPARSE_POINT.
                var h = CreateFile(d.FullName, 0x81, 3, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
                if (h.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    h.Dispose();
                    throw new IOException("경로 보호 실패: " + d.FullName + " / Win32 " + error);
                }
                handles.Add(h);
                FileInformation info;
                if (!GetFileInformationByHandle(h, out info) ||
                    (info.Attributes & (uint)FileAttributes.ReparsePoint) != 0 ||
                    (info.Attributes & (uint)FileAttributes.Directory) == 0)
                    throw new IOException("링크 또는 비정상 경로: " + d.FullName);
            }
            public void Dispose()
            {
                for (int i = handles.Count - 1; i >= 0; --i) handles[i].Dispose();
            }
        }
        internal static IDisposable PinTarget(string target)
        {
            string exe = TargetRoot(target);
            var pins = new Pins();
            try
            {
                pins.Add(Path.Combine(Root, "Launcher"));
                pins.Add(Path.GetDirectoryName(exe));
                pins.Add(BackupRoot(exe));
                Validate(exe, true);
                return pins;
            }
            catch { pins.Dispose(); throw; }
        }
        internal static string LauncherDir { get { return Path.Combine(Root, "Launcher"); } }
        internal static string InstalledExe { get { return Path.Combine(LauncherDir, "ActRO_UpdateManager.exe"); } }
        internal static string Registration { get { return Path.Combine(LauncherDir, "RegisteredTarget.txt"); } }
        internal static void CheckInstallation()
        {
            NoLinks(LauncherDir);
            Check(Path.GetDirectoryName(Root), true);
            Check(Root, true); Check(LauncherDir, true);
            Check(InstalledExe, false);
            Check(Path.Combine(LauncherDir, "TrustedSigner.cer"), false);
            Check(Registration, false);
        }
        internal static string Validate(string target, bool deep)
        {
            string exe = TargetRoot(target);
            string launcher = Path.Combine(Root, "Launcher");
            string directory = Path.GetDirectoryName(exe);
            string backup = BackupRoot(exe);
            string registration = Path.Combine(launcher, "RegisteredTarget.txt");
            if (File.Exists(Path.Combine(Root, "SetupPending.txt")))
                throw new InvalidOperationException("이전 설치 미완료 / 관리자 점검 필요");
            if (!string.Equals(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName), launcher, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("보호된 Phase 2.6.2 Helper만 관리자 작업을 수행할 수 있습니다.");
            NoLinks(launcher); NoLinks(directory); NoLinks(backup);
            Check(Path.GetDirectoryName(Root), true);
            Check(Root, true); Check(launcher, true);
            Check(registration, false);
            if (!string.Equals(File.ReadAllText(registration).Trim(), exe, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("관리자가 등록한 TEST 실행 경로와 일치하지 않습니다.");
            Check(directory, true); Check(backup, true);
            Check(Process.GetCurrentProcess().MainModule.FileName, false);
            Check(Path.Combine(launcher, "TrustedSigner.cer"), false);
            Check(exe, false);
            if (deep) { Tree(launcher); Tree(directory); Tree(backup); }
            return exe;
        }
        internal static bool Elevated()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    [DataContract]
    internal sealed class WorkerMessage
    {
        [DataMember] public string Op, Package, Hash, Error, Value;
        [DataMember] public bool Automatic;
        [DataMember] public DeploymentRequest Request;
        [DataMember] public PatchPreview Preview;
        [DataMember] public RollbackCandidate Candidate;
        [DataMember] public List<RollbackCandidate> Candidates;
        [DataMember] public RunStatus Status;
        [DataMember] public int Pid;
    }

    internal sealed class WorkerConnectionException : IOException
    {
        internal WorkerConnectionException(string text, Exception inner) : base(text, inner) { }
    }

    internal static class WorkerWire
    {
        private const int Limit = 8 * 1024 * 1024;
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool GetNamedPipeClientProcessId(SafePipeHandle h, out uint pid);
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool GetNamedPipeServerProcessId(SafePipeHandle h, out uint pid);
        internal static void Send(Stream stream, WorkerMessage message)
        {
            using (var buffer = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(WorkerMessage)).WriteObject(buffer, message);
                if (buffer.Length > Limit) throw new InvalidDataException("로컬 작업 메시지 크기 초과");
                var length = BitConverter.GetBytes((int)buffer.Length);
                stream.Write(length, 0, length.Length);
                byte[] data = buffer.ToArray(); stream.Write(data, 0, data.Length); stream.Flush();
            }
        }
        private static byte[] Exact(Stream stream, int length)
        {
            byte[] data = new byte[length]; int offset = 0;
            while (offset < length)
            {
                int n = stream.Read(data, offset, length - offset);
                if (n == 0) throw new EndOfStreamException();
                offset += n;
            }
            return data;
        }
        internal static WorkerMessage Read(Stream stream)
        {
            int length = BitConverter.ToInt32(Exact(stream, 4), 0);
            if (length < 1 || length > Limit) throw new InvalidDataException("로컬 작업 메시지 크기 오류");
            using (var buffer = new MemoryStream(Exact(stream, length)))
                return (WorkerMessage)new DataContractJsonSerializer(typeof(WorkerMessage)).ReadObject(buffer);
        }
    }

    internal sealed class LocalOperations : IDisposable
    {
        private readonly ApplicationLauncher local = new ApplicationLauncher();
        private readonly object sync = new object();
        private NamedPipeServerStream pipe;
        private Process worker;
        private string target;
        internal bool Ready
        {
            get { try { return pipe != null && pipe.IsConnected && worker != null && !worker.HasExited; } catch { return false; } }
        }
        private static NamedPipeServerStream NewPipe(string name)
        {
            var acl = new PipeSecurity();
            using (var identity = WindowsIdentity.GetCurrent())
            {
                acl.SetAccessRuleProtection(true, false);
                acl.AddAccessRule(new PipeAccessRule(identity.User, PipeAccessRights.FullControl, AccessControlType.Allow));
                acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                    PipeAccessRights.ReadWrite, AccessControlType.Allow));
            }
            return new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous, 4096, 4096, acl);
        }
        private static void Connect(NamedPipeServerStream channel, int expectedPid)
        {
            var connect = channel.WaitForConnectionAsync();
            if (!connect.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("관리자 Helper 연결 시간 초과");
            connect.GetAwaiter().GetResult();
            uint pid;
            if (!WorkerWire.GetNamedPipeClientProcessId(channel.SafePipeHandle, out pid) || pid != (uint)expectedPid)
                throw new UnauthorizedAccessException("Helper 프로세스 확인 실패");
        }
        internal void Enable(string exe)
        {
            lock (sync)
            {
                if (Ready && string.Equals(target, exe, StringComparison.OrdinalIgnoreCase)) return;
                Close();
                exe = PilotProtection.TargetRoot(exe);
                string name = "ActRO.CSH.Pilot." + Guid.NewGuid().ToString("N");
                string args = name + " " + Process.GetCurrentProcess().Id + " \"" + exe + "\"";
                string source = Process.GetCurrentProcess().MainModule.FileName;
                bool setupRequired = !PilotSetup.IsInstalledFor(exe, source);
                pipe = NewPipe(name);
                try
                {
                    int expectedPid;
                    if (setupRequired)
                    {
                        string installName = "ActRO.CSH.Setup." + Guid.NewGuid().ToString("N");
                        using (var setup = NewPipe(installName))
                        {
                            worker = Process.Start(new ProcessStartInfo {
                                FileName = source, Arguments = "--local-setup " + installName + " " + args,
                                WorkingDirectory = Path.GetDirectoryName(source), UseShellExecute = true, Verb = "runas"
                            });
                            if (worker == null) throw new IOException("관리자 설치 실행 실패");
                            Connect(setup, worker.Id);
                            var read = Task.Run(() => WorkerWire.Read(setup));
                            if (!read.Wait(TimeSpan.FromMinutes(10))) throw new TimeoutException("설치 응답 시간 초과. 설치 상태를 확인하세요.");
                            var reply = read.GetAwaiter().GetResult();
                            if (!string.IsNullOrEmpty(reply.Error)) throw new InvalidOperationException(reply.Error);
                            if (reply.Op != "Installed" || reply.Pid <= 0) throw new IOException("설치 응답 오류");
                            expectedPid = reply.Pid;
                        }
                    }
                    else
                    {
                        worker = Process.Start(new ProcessStartInfo {
                            FileName = PilotProtection.InstalledExe, Arguments = "--local-worker " + args,
                            WorkingDirectory = PilotProtection.LauncherDir, UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
                        });
                        if (worker == null) throw new IOException("관리자 Helper 실행 실패");
                        expectedPid = worker.Id;
                    }
                    Connect(pipe, expectedPid);
                    var hello = ReadReply(TimeSpan.FromSeconds(120));
                    if (hello.Error != null) throw new InvalidOperationException(hello.Error);
                    if (hello.Op != "Ready") throw new IOException("Helper 시작 응답 오류");
                    target = exe;
                }
                catch { Close(); throw; }
            }
        }
        private WorkerMessage ReadReply(TimeSpan limit)
        {
            var connected = pipe;
            var read = Task.Run(() => WorkerWire.Read(connected));
            if (!read.Wait(limit)) throw new TimeoutException("관리자 Helper 응답 시간 초과");
            return read.GetAwaiter().GetResult();
        }
        private WorkerMessage Call(string exe, WorkerMessage request, int minutes = 20)
        {
            lock (sync)
            {
                if (!Ready || !string.Equals(target, exe, StringComparison.OrdinalIgnoreCase))
                    throw new WorkerConnectionException("관리자 작업 연결을 먼저 준비하세요.", null);
                WorkerMessage reply;
                try
                {
                    var connection = pipe;
                    var call = Task.Run(() => { WorkerWire.Send(connection, request); return WorkerWire.Read(connection); });
                    if (!call.Wait(minutes == 0 ? TimeSpan.FromSeconds(3) : TimeSpan.FromMinutes(minutes)))
                        throw new TimeoutException("관리자 Helper 응답 시간 초과");
                    reply = call.GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    Close();
                    throw new WorkerConnectionException("관리자 Helper 연결 중단: 작업 결과 확인 필요. " + ex.GetBaseException().Message, ex);
                }
                if (!string.IsNullOrEmpty(reply.Error)) throw new InvalidOperationException(reply.Error);
                return reply;
            }
        }
        internal RunStatus GetStatus(string exe)
        {
            if (!Ready) return local.GetStatus(exe);
            try { return Call(exe, new WorkerMessage { Op = "Status" }, 0).Status; }
            catch { return RunStatus.Ambiguous; }
        }
        internal string GetFileVersion(string exe) { return local.GetFileVersion(exe); }
        internal int Start(string exe) { return Call(exe, new WorkerMessage { Op = "Run" }).Pid; }
        internal void RequestNormalExit(string exe, DeploymentRequest request)
        { Call(exe, new WorkerMessage { Op = "Stop", Request = request }); }
        internal PatchPreview Preview(string exe, string zip, bool automatic = false, DeploymentRequest request = null)
        { return Call(exe, new WorkerMessage { Op = "Preview", Package = zip, Automatic = automatic, Request = request }).Preview; }
        internal string Apply(string exe, string zip, PatchPreview preview, DeploymentRequest request = null)
        { return Call(exe, new WorkerMessage { Op = "Apply", Package = zip, Hash = preview.PackageHash, Request = request }).Value; }
        internal int AutoStart(string exe, DeploymentRequest request)
        { return Call(exe, new WorkerMessage { Op = "AutoRun", Request = request }).Pid; }
        internal List<RollbackCandidate> FindRollbackCandidates(string exe)
        { return Call(exe, new WorkerMessage { Op = "Candidates" }).Candidates; }
        internal string Rollback(string exe, RollbackCandidate selected)
        { return Call(exe, new WorkerMessage { Op = "Rollback", Candidate = selected }).Value; }
        internal void Recover(string exe) { Call(exe, new WorkerMessage { Op = "Recover" }); }
        private void Close()
        {
            var p = pipe; pipe = null; target = null;
            if (p != null) p.Dispose();
            var w = worker; worker = null; if (w != null) w.Dispose();
            // Do not kill the Helper; a running transaction completes or restores before pipe EOF.
        }
        public void Dispose() { lock (sync) Close(); }
    }

    internal static class LocalWorker
    {
        private static bool Same(DeploymentRequest a, DeploymentRequest b)
        {
            return a != null && b != null && a.Id == b.Id && a.Pc == b.Pc && a.Utc == b.Utc &&
                a.Schema == b.Schema && a.AllowAutoRun == b.AllowAutoRun && a.Size == b.Size &&
                a.Sha256 == b.Sha256 && a.Signature == b.Signature;
        }
        private static string LocalZip(string path)
        {
            string full = Path.GetFullPath(path);
            if (new DriveInfo(Path.GetPathRoot(full)).DriveType != DriveType.Fixed ||
                !string.Equals(Path.GetExtension(full), ".zip", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("로컬 고정 디스크 ZIP만 허용합니다.");
            if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) throw new IOException("링크 ZIP 금지");
            for (var d = new DirectoryInfo(Path.GetDirectoryName(full)); d != null; d = d.Parent)
                if ((d.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("링크 ZIP 경로 금지");
            return full;
        }
        internal static void Run(string[] args)
        {
            int parentId;
            if (args.Length != 4 || !PilotProtection.Elevated() ||
                !System.Text.RegularExpressions.Regex.IsMatch(args[1], @"^ActRO\.CSH\.Pilot\.[a-f0-9]{32}$") ||
                !int.TryParse(args[2], out parentId)) return;
            using (var parent = Process.GetProcessById(parentId))
            using (var pipe = new NamedPipeClientStream(".", args[1], PipeDirection.InOut, PipeOptions.None, TokenImpersonationLevel.Identification))
            {
                if (parent.SessionId != Process.GetCurrentProcess().SessionId ||
                    !PilotSetup.SameBuild(parent.MainModule.FileName, Process.GetCurrentProcess().MainModule.FileName)) return;
                pipe.Connect(15000);
                uint pid;
                if (!WorkerWire.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out pid) || pid != (uint)parentId) return;
                // Never allow two elevated transactions on one inspection PC, even if the UI timed out.
                bool owns;
                using (var guard = new System.Threading.Mutex(true, @"Global\ActRO.CSH.Phase26.LocalWorker", out owns))
                {
                    if (!owns) { WorkerWire.Send(pipe, new WorkerMessage { Error = "기존 관리자 작업이 종료되지 않았습니다. 상태를 확인하세요." }); return; }
                    try
                    {
                        string exe;
                        IDisposable pins;
                        try { exe = PilotProtection.Validate(args[3], false); pins = PilotProtection.PinTarget(exe); }
                        catch (Exception ex) { WorkerWire.Send(pipe, new WorkerMessage { Error = ex.Message }); return; }
                        using (pins)
                        {
                        var launcher = new ApplicationLauncher();
                        var installer = new PatchInstaller(launcher, PilotProtection.BackupRoot(exe));
                        PatchPreview preview = null, installed = null;
                        DeploymentRequest approved = null, installedRequest = null;
                        bool approvedAuto = false, installedAuto = false;
                        WorkerWire.Send(pipe, new WorkerMessage { Op = "Ready" });
                        while (!parent.HasExited)
                        {
                            WorkerMessage req;
                            try { req = WorkerWire.Read(pipe); } catch (IOException) { return; }
                            var result = new WorkerMessage();
                            try
                            {
                                if (req.Request != null) req.Request.Validate(Environment.MachineName);
                                if (req.Op != "Status") PilotProtection.Validate(exe, true);
                                switch (req.Op)
                                {
                                    case "Status": result.Status = launcher.GetStatus(exe); break;
                                    case "Run": installed = null; installedRequest = null; result.Pid = launcher.Start(exe); break;
                                    case "Preview":
                                        preview = null; approved = null; installed = null; installedRequest = null; approvedAuto = false; installedAuto = false;
                                        if (req.Automatic && req.Request == null) throw new InvalidDataException("자동 승인 서명 필요");
                                        preview = installer.Preview(exe, LocalZip(req.Package), req.Automatic);
                                        if (req.Request != null && (preview.PackageHash != req.Request.Sha256 || new FileInfo(LocalZip(req.Package)).Length != req.Request.Size))
                                        { preview = null; throw new InvalidDataException("중앙 요청 ZIP 해시 불일치"); }
                                        approved = req.Request; approvedAuto = req.Automatic; result.Preview = preview; break;
                                    case "Stop":
                                        if (preview == null || !approvedAuto || !Same(req.Request, approved)) throw new InvalidOperationException("서명된 사전 검증 필요");
                                        launcher.RequestNormalExit(exe, 30000); break;
                                    case "Apply":
                                        if (preview == null || preview.PackageHash != req.Hash ||
                                            (approved != null ? !Same(req.Request, approved) : req.Request != null))
                                            throw new InvalidOperationException("사전 검증 이후 요청 변경");
                                        var work = preview; bool wasAuto = approvedAuto; preview = null; approved = null; approvedAuto = false;
                                        installed = null; installedRequest = null;
                                        result.Value = installer.Apply(exe, LocalZip(req.Package), work);
                                        installed = work; installedRequest = req.Request; installedAuto = wasAuto; break;
                                    case "AutoRun":
                                        if (installed == null || !installedAuto || !Same(req.Request, installedRequest) || !req.Request.AllowAutoRun || req.Request.Schema != 3)
                                            throw new InvalidOperationException("서명된 자동 Run 승인 및 설치 이력 필요");
                                        var verified = installed; installed = null; installedRequest = null;
                                        installer.VerifyInstalledForRun(exe, verified);
                                        result.Pid = launcher.Start(exe); break;
                                    case "Candidates": result.Candidates = installer.FindRollbackCandidates(exe); break;
                                    case "Rollback": installed = null; installedRequest = null; result.Value = installer.Rollback(exe, req.Candidate); break;
                                    case "Recover": installed = null; installedRequest = null; installer.Recover(exe); break;
                                    default: throw new InvalidOperationException("지원하지 않는 로컬 작업");
                                }
                            }
                            catch (Exception ex) { result.Error = ex.Message; }
                            try { WorkerWire.Send(pipe, result); } catch (IOException) { return; }
                        }
                        }
                    }
                    finally { guard.ReleaseMutex(); }
                }
            }
        }
    }
}
