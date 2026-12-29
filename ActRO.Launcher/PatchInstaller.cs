using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ActRO.Launcher
{
    [DataContract]
    internal sealed class UpdateFile
    {
        [DataMember(Name="path", IsRequired=true)] public string Path;
        [DataMember(Name="beforeSha256", IsRequired=true)] public string Before;
        [DataMember(Name="afterSha256", IsRequired=true)] public string After;
        [DataMember(Name="size", IsRequired=true)] public long Size;
    }

    [DataContract]
    internal sealed class UpdateManifest
    {
        [DataMember(Name="schemaVersion", IsRequired=true)] public int Schema;
        [DataMember(Name="product", IsRequired=true)] public string Product;
        [DataMember(Name="baseVersion", IsRequired=true)] public string Base;
        [DataMember(Name="targetVersion", IsRequired=true)] public string Target;
        [DataMember(Name="type", IsRequired=true)] public string Type;
        [DataMember(Name="testOnly", IsRequired=true)] public bool TestOnly;
        [DataMember(Name="files", IsRequired=true)] public List<UpdateFile> Files;
    }

    [DataContract]
    internal sealed class UpdateJournal
    {
        [DataMember(IsRequired=true)] public string Backup;
        [DataMember(IsRequired=true)] public UpdateManifest Manifest;
    }

    [DataContract]
    internal sealed class PatchPreview
    {
        [DataMember] public UpdateManifest Manifest;
        [DataMember] public string PackageHash;
    }

    [DataContract]
    internal sealed class RollbackCandidate
    {
        [DataMember] public string Directory;
        [DataMember] public UpdateManifest Manifest;
        [DataMember] public string ManifestHash;
        public override string ToString()
        {
            return (Manifest.Type == "full" ? "Full " : "Patch ") + Manifest.Target + " → " + Manifest.Base + "    (" + Path.GetFileName(Directory) + ")";
        }
    }

    internal sealed class PatchInstaller
    {
        private const string Marker = ".actro-update-pending.json";
        private const long MaxPayload = 64L * 1024 * 1024;
        private static readonly HashSet<string> Allowed = new HashSet<string>(
            new[] { "CSH030Ex.exe", "FAutoLearn.dll" }, StringComparer.OrdinalIgnoreCase);
        private readonly ApplicationLauncher launcher;
        private readonly string backupRoot;
        internal PatchInstaller(ApplicationLauncher launcher, string backupRoot = null)
        {
            this.launcher = launcher;
            this.backupRoot = backupRoot;
        }
        private string BackupParent(string root)
        {
            return backupRoot ?? Path.GetDirectoryName(root);
        }

        private static bool FullPathAllowed(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 220) return false;
            string[] parts = path.Split('/');
            foreach (string part in parts)
            {
                if (part.Length == 0 || part.Length > 100 || part.EndsWith(".")
                    || !part.All(c => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')
                        || (c >= '0' && c <= '9') || c == '_' || c == '-' || c == '.')) return false;
                string stem = part.Split('.')[0].ToUpperInvariant();
                if (stem.Length == 0 || stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL"
                    || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT"))
                        && stem[3] >= '0' && stem[3] <= '9')) return false;
            }
            if (parts.Length == 1 && string.Equals(path,"CSH030Ex.exe",StringComparison.OrdinalIgnoreCase)) return true;
            return (parts.Length == 1 || string.Equals(parts[0],"dll",StringComparison.OrdinalIgnoreCase))
                && string.Equals(Path.GetExtension(parts[parts.Length-1]),".dll",StringComparison.OrdinalIgnoreCase);
        }

        private const long FullMaxFile = 256L * 1024 * 1024;
        private const long FullMaxTotal = 1024L * 1024 * 1024;
        private const int ManifestLimit = 1024 * 1024;

        private static bool IsFull(UpdateManifest m)
        {
            return m.Type == "full" || m.Type == "fullRollback";
        }

        private static long FileLimit(UpdateManifest m) { return IsFull(m) ? FullMaxFile : MaxPayload; }

        private static void MakeParent(string path)
        {
            string parent = Path.GetDirectoryName(path);
            Directory.CreateDirectory(parent);
            SafeDir(parent);
        }

        // Copy the complete test installation into a dedicated snapshot, including settings.
        // Configuration is only backed up, never installed or rolled back by this package.
        private static void SnapshotDirectory(string source, string target)
        {
            SafeDir(source);
            Directory.CreateDirectory(target);
            SafeDir(target);
            foreach (string file in Directory.EnumerateFiles(source))
            {
                SafeFile(file);
                string copy = Path.Combine(target,Path.GetFileName(file));
                File.Copy(file,copy,false);
                if (FileHash(copy) != FileHash(file))
                    throw new IOException("전체 백업 검증 실패: "+file);
            }
            foreach (string child in Directory.EnumerateDirectories(source))
            {
                SafeDir(child);
                SnapshotDirectory(child,Path.Combine(target,Path.GetFileName(child)));
            }
        }

        private static string Root(string exe)
        {
            return Path.GetDirectoryName(ApplicationLauncher.ValidateTarget(exe));
        }

        // Fail closed if a path component is a junction/symlink.
        private static void SafeDir(string path)
        {
            for (DirectoryInfo dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("링크 폴더는 지원하지 않습니다: " + dir.FullName);
        }

        private static void SafeFile(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("파일 없음", path);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("링크 파일은 지원하지 않습니다: " + path);
        }

        private static string TestRoot(string exe)
        {
            string root = Root(exe);
            if (!Path.GetFileName(root).StartsWith("TEST_", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(root).IndexOf("_Backup_", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new InvalidOperationException("시험용 복사본 폴더(TEST_ 로 시작)만 업데이트할 수 있습니다.");
            if (new DriveInfo(Path.GetPathRoot(root)).DriveType != DriveType.Fixed)
                throw new InvalidOperationException("로컬 고정 디스크의 시험 폴더만 지원합니다.");
            SafeDir(root);
            return root;
        }

        internal static bool HasPending(string exe)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(exe)) return false;
                string root = Path.GetDirectoryName(Path.GetFullPath(exe));
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return false;
                return Directory.EnumerateFileSystemEntries(root, Marker).Any();
            }
            catch { return true; } // Uncertain target is not safe to launch.
        }

        private void EnsureStopped(string exe)
        {
            if (launcher.GetStatus(exe) != RunStatus.Ready)
                throw new InvalidOperationException("CSH030Ex를 정상 종료하고 모든 실행 상태를 확인하세요.");
        }

        private static string Hash(Stream stream)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private static string FileHash(string path)
        {
            SafeDir(Path.GetDirectoryName(path));
            SafeFile(path);
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                return Hash(fs);
        }

        private static bool HashValid(string s)
        {
            return s != null && s.Length == 64 && s.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));
        }

        private static bool VersionValid(string s)
        {
            DateTime d;
            return s != null && s.Length == 8 && s.All(c => c >= '0' && c <= '9')
                && DateTime.TryParseExact(s.Substring(0,6), "yyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }

        private static void ValidateManifest(UpdateManifest m, bool allowRollback = false)
        {
            bool forward = m != null && (m.Type == "patch" || m.Type == "full") && string.CompareOrdinal(m.Target,m.Base) > 0;
            bool backward = m != null && allowRollback && (m.Type == "rollback" || m.Type == "fullRollback") && string.CompareOrdinal(m.Target,m.Base) < 0;
            if (m == null || m.Schema != 1 || m.Product != "CSH030Ex" || !m.TestOnly
                || !VersionValid(m.Base) || !VersionValid(m.Target) || (!forward && !backward)
                || m.Files == null || m.Files.Count < 1 || m.Files.Count > (IsFull(m) ? 2000 : 2))
                throw new InvalidDataException("지원하지 않는 시험용 package manifest입니다.");
            bool full = IsFull(m);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var f in m.Files)
            {
                if (f == null || f.Path == null || !(full ? FullPathAllowed(f.Path) : Allowed.Contains(f.Path)) || !names.Add(f.Path)
                    || !HashValid(f.Before) || !HashValid(f.After) || (!full && f.Before == f.After)
                    || f.Size <= 0 || f.Size > FileLimit(m))
                    throw new InvalidDataException("잘못된 package 파일 정보입니다.");
                total += f.Size;
                if (full && total > FullMaxTotal) throw new InvalidDataException("Full 용량 제한 초과.");
            }
            if (!m.Files.Any(f => string.Equals(f.Path,ApplicationLauncher.ExeName,StringComparison.OrdinalIgnoreCase) && f.Before != f.After))
                throw new InvalidDataException("변경된 CSH030Ex.exe가 누락되었습니다.");
            if (full && !names.Contains("FAutoLearn.dll"))
                throw new InvalidDataException("Full 패키지에 FAutoLearn.dll 누락.");
        }

        private static T ReadJson<T>(Stream s)
        {
            return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(s);
        }

        private static void WriteJson<T>(string path, T data)
        {
            using (var s = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(s, data);
                s.Flush(true);
            }
        }

        private static string ProductVersion(string exe)
        {
            SafeFile(exe);
            return FileVersionInfo.GetVersionInfo(exe).ProductVersion;
        }


        private static byte[] ReadSmallEntry(ZipArchive zip,string name,int max)
        {
            var entry = zip.GetEntry(name);
            if (entry == null || entry.Length <= 0 || entry.Length > max)
                throw new InvalidDataException(name+" 누락 또는 크기 오류");
            using (var input = entry.Open())
            using (var output = new MemoryStream())
            {
                var buffer = new byte[4096];
                int n;
                while ((n=input.Read(buffer,0,buffer.Length)) != 0)
                {
                    if (output.Length+n > max) throw new InvalidDataException(name+" 크기 제한 초과");
                    output.Write(buffer,0,n);
                }
                if (output.Length != entry.Length) throw new InvalidDataException(name+" 크기 불일치");
                return output.ToArray();
            }
        }

        private static void VerifySignature(byte[] manifest,byte[] signature)
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"TrustedSigner.cer");
            SafeFile(path);
            using (var cert = new X509Certificate2(path))
            {
                if (cert.HasPrivateKey || DateTime.Now < cert.NotBefore || DateTime.Now > cert.NotAfter)
                    throw new InvalidDataException("유효한 승인 공개 인증서가 필요합니다.");
                var usage = cert.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault();
                if (usage == null || (usage.KeyUsages & X509KeyUsageFlags.DigitalSignature) == 0)
                    throw new InvalidDataException("DigitalSignature 인증서가 필요합니다.");
                using (var rsa = cert.GetRSAPublicKey())
                {
                    if (rsa == null || rsa.KeySize < 2048 || signature.Length != (rsa.KeySize+7)/8
                        || !rsa.VerifyData(manifest,signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
                        throw new CryptographicException("Patch 서명 검증 실패. 설치 차단.");
                }
            }
        }

        private static UpdateManifest ReadPackage(ZipArchive zip)
        {
            byte[] manifest = ReadSmallEntry(zip,"Version.json",ManifestLimit);
            byte[] signature = ReadSmallEntry(zip,"Version.sig",4096);
            VerifySignature(manifest,signature);
            UpdateManifest m;
            using (var stream = new MemoryStream(manifest)) m = ReadJson<UpdateManifest>(stream);
            ValidateManifest(m);
            var names = new HashSet<string>(m.Files.Select(f => "payload/" + f.Path), StringComparer.Ordinal);
            names.Add("Version.json");
            names.Add("Version.sig");
            if (zip.Entries.Count != names.Count || zip.Entries.Any(e => !names.Remove(e.FullName)) || names.Count != 0)
                throw new InvalidDataException("ZIP에 중복 또는 예상하지 않은 파일이 포함되어 있습니다.");
            foreach (var f in m.Files)
            {
                var entry = zip.GetEntry("payload/" + f.Path);
                if (entry.Length != f.Size) throw new InvalidDataException("파일 크기 불일치: " + f.Path);
                using (var s = entry.Open()) if (Hash(s) != f.After)
                    throw new InvalidDataException("신규 파일 해시 불일치: " + f.Path);
            }
            return m;
        }

        private static void CollectDlls(string root,string directory,HashSet<string> paths)
        {
            SafeDir(directory);
            foreach (string file in Directory.EnumerateFiles(directory))
            {
                string relative = file.Substring(root.Length+1).Replace('\\','/');
                if (FullPathAllowed(relative)) { SafeFile(file); paths.Add(relative); }
                else if (string.Equals(Path.GetExtension(file),".dll",StringComparison.OrdinalIgnoreCase))
                    throw new IOException("지원하지 않는 DLL 경로: "+relative);
            }
            foreach (string child in Directory.EnumerateDirectories(directory))
                CollectDlls(root,child,paths);
        }

        private static void VerifyFullSet(string root,UpdateManifest m)
        {
            var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ApplicationLauncher.ExeName };
            foreach (string file in Directory.EnumerateFiles(root))
            {
                string name = Path.GetFileName(file);
                if (FullPathAllowed(name)) { SafeFile(file); installed.Add(name); }
                else if (string.Equals(Path.GetExtension(name),".dll",StringComparison.OrdinalIgnoreCase))
                    throw new IOException("지원하지 않는 DLL 이름: "+name);
            }
            string dll = Path.Combine(root,"dll");
            if (Directory.Exists(dll)) CollectDlls(root,dll,installed);
            if (!installed.SetEquals(m.Files.Select(f=>f.Path)))
                throw new InvalidDataException("Full 패키지와 설치된 EXE/DLL 파일 목록이 다릅니다.");
        }

        private static void VerifyBase(string root, UpdateManifest m)
        {
            if (IsFull(m)) VerifyFullSet(root,m);
            if (ProductVersion(Path.Combine(root, ApplicationLauncher.ExeName)) != m.Base)
                throw new InvalidDataException("현재 SW Version이 Patch 기준 버전과 다릅니다.");
            foreach (var file in m.Files)
                if (FileHash(Path.Combine(root,file.Path)) != file.Before)
                    throw new InvalidDataException("기존 파일 해시 불일치: " + file.Path);
        }

        internal PatchPreview Preview(string exe, string package, bool allowRunningForPreflight = false)
        {
            string root = TestRoot(exe);
            if (!allowRunningForPreflight) EnsureStopped(exe);
            else
            {
                var status = launcher.GetStatus(exe);
                if (status != RunStatus.Ready && status != RunStatus.Running)
                    throw new InvalidOperationException("정확한 검사 프로세스 상태 확인 필요");
            }
            // Read-only preflight; Apply always requires stopped and repeats verification.
            if (HasPending(exe)) throw new InvalidOperationException("이전 업데이트 복구가 필요합니다.");
            using (var fs = new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fs.Length > 2 * FullMaxTotal) throw new InvalidDataException("ZIP 크기 제한 초과");
                string hash = Hash(fs); fs.Position = 0;
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    var m = ReadPackage(zip);
                    if (!IsFull(m) && fs.Length > 2 * MaxPayload) throw new InvalidDataException("Patch ZIP 크기 제한 초과");
                    VerifyBase(root, m);
                    return new PatchPreview { Manifest = m, PackageHash = hash };
                }
            }
        }

        internal void VerifyInstalledForRun(string exe, PatchPreview preview)
        {
            string root = TestRoot(exe);
            EnsureStopped(exe);
            if (HasPending(exe) || ProductVersion(exe) != preview.Manifest.Target)
                throw new InvalidOperationException("설치 버전 또는 복구 상태 확인 필요");
            foreach (var file in preview.Manifest.Files)
                if (FileHash(Path.Combine(root, file.Path)) != file.After)
                    throw new InvalidDataException("자동 Run 직전 해시 불일치: " + file.Path);
        }

        // Phase 2.6.1 uses a protected backup parent, on the same volume.
        internal string Apply(string exe, string package, PatchPreview preview)
        {
            string root = TestRoot(exe);
            EnsureStopped(exe);
            if (HasPending(exe)) throw new InvalidOperationException("이전 업데이트 복구가 필요합니다.");
            string backup = Path.Combine(BackupParent(root),
                Path.GetFileName(root) + "_Backup_" + preview.Manifest.Base + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0,8));
            string marker = Path.Combine(root, Marker);
            bool pending = false;
            try
            {
                using (var fs = new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length > 2 * FullMaxTotal || Hash(fs) != preview.PackageHash)
                        throw new InvalidDataException("확인 이후 ZIP 변경. 다시 선택하세요.");
                    fs.Position = 0;
                    using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
                    {
                        UpdateManifest m = ReadPackage(zip);
                        if (!IsFull(m) && fs.Length > 2 * MaxPayload) throw new InvalidDataException("Patch ZIP 크기 제한 초과");
                        VerifyBase(root, m);
                        if (Directory.Exists(backup) || File.Exists(backup)) throw new IOException("백업 경로 충돌");
                        Directory.CreateDirectory(backup);
                        SafeDir(backup);
                        if (IsFull(m)) SnapshotDirectory(root,Path.Combine(backup,"_full_snapshot"));
                        string stage = Path.Combine(backup,"_stage");
                        Directory.CreateDirectory(stage);
                        foreach (var f in m.Files)
                        {
                            string original = Path.Combine(root,f.Path);
                            string copy = Path.Combine(backup,f.Path);
                            MakeParent(copy);
                            File.Copy(original,copy,false);
                            if (FileHash(copy) != f.Before) throw new IOException("백업 검증 실패: " + f.Path);
                            string next = Path.Combine(stage,f.Path);
                            MakeParent(next);
                            using (var input = zip.GetEntry("payload/"+f.Path).Open())
                            using (var output = new FileStream(next,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                            { input.CopyTo(output); output.Flush(true); }
                            if (FileHash(next) != f.After) throw new IOException("임시 파일 검증 실패: " + f.Path);
                        }
                        if (ProductVersion(Path.Combine(stage, ApplicationLauncher.ExeName)) != m.Target)
                            throw new InvalidDataException("신규 EXE ProductVersion 불일치");
                        WriteJson(Path.Combine(backup,"Version.json"),m);
                        File.WriteAllBytes(Path.Combine(backup,"PackageVersion.json"),ReadSmallEntry(zip,"Version.json",ManifestLimit));
                        File.WriteAllBytes(Path.Combine(backup,"PackageVersion.sig"),ReadSmallEntry(zip,"Version.sig",4096));
                        VerifyBase(root,m);
                        EnsureStopped(exe);
                        // The marker is created before any executable is replaced.
                        string journalTemp = Path.Combine(backup,"pending.json");
                        WriteJson(journalTemp,new UpdateJournal { Backup = backup, Manifest = m });
                        File.Move(journalTemp,marker);
                        pending = true;
                        foreach (var f in m.Files)
                        {
                            EnsureStopped(exe);
                            string original = Path.Combine(root,f.Path);
                            if (FileHash(original) != f.Before) throw new IOException("교체 직전 기존 파일 변경: "+f.Path);
                            if (f.Before != f.After) File.Replace(Path.Combine(stage,f.Path),original,null);
                            if (FileHash(original) != f.After) throw new IOException("교체 검증 실패: "+f.Path);
                        }
                        if (ProductVersion(exe) != m.Target) throw new IOException("설치 후 버전 불일치");
                        foreach (var f in m.Files)
                            if (FileHash(Path.Combine(root,f.Path)) != f.After)
                                throw new IOException("최종 해시 불일치: " + f.Path);
                        File.Delete(marker);
                        pending = false;
                    }
                }
                return backup;
            }
            catch (Exception error)
            {
                if (!pending) throw;
                try { Recover(exe); }
                catch (Exception recovery)
                {
                    throw new IOException("업데이트 실패. 복구 실패: " + recovery.Message
                        + " / 기존 백업: " + backup + " / 실행 금지. 원인: " + error.Message, error);
                }
                throw new IOException("업데이트 실패, 기존 파일 복원 및 해시 확인 완료: " + error.Message, error);
            }
        }


        private RollbackCandidate ReadRollbackCandidate(string root, string backup)
        {
            backup = Path.GetFullPath(backup);
            if (!string.Equals(Path.GetDirectoryName(backup),BackupParent(root),StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(backup).StartsWith(Path.GetFileName(root)+"_Backup_",StringComparison.OrdinalIgnoreCase))
                throw new IOException("다른 Release의 백업 폴더입니다.");
            SafeDir(backup);
            string info = Path.Combine(backup,"Version.json");
            SafeFile(info);
            UpdateManifest m;
            string manifestHash;
            using (var fs = new FileStream(info,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if (fs.Length <= 0 || fs.Length > ManifestLimit) throw new IOException("백업 manifest 크기 오류");
                manifestHash = Hash(fs);
                fs.Position = 0;
                m = ReadJson<UpdateManifest>(fs);
            }
            // Only forward-patch backups are eligible; rollback snapshots remain recovery-only.
            ValidateManifest(m);
            if (IsFull(m))
            {
                VerifyFullSet(root,m);
                // Bind the full rollback candidate to the original signed forward manifest.
                string signedPath = Path.Combine(backup,"PackageVersion.json");
                string sigPath = Path.Combine(backup,"PackageVersion.sig");
                SafeFile(signedPath); SafeFile(sigPath);
                if (new FileInfo(signedPath).Length > ManifestLimit || new FileInfo(sigPath).Length > 4096)
                    throw new InvalidDataException("Full 백업 서명 정보 크기 초과.");
                byte[] signed = File.ReadAllBytes(signedPath);
                VerifySignature(signed,File.ReadAllBytes(sigPath));
                UpdateManifest original;
                using (var stream = new MemoryStream(signed)) original = ReadJson<UpdateManifest>(stream);
                ValidateManifest(original);
                if (original.Type != m.Type || original.Base != m.Base || original.Target != m.Target
                    || original.Files.Count != m.Files.Count || original.Files.Where((f,i) =>
                        f.Path != m.Files[i].Path || f.Before != m.Files[i].Before
                        || f.After != m.Files[i].After || f.Size != m.Files[i].Size).Any())
                    throw new InvalidDataException("Full 백업 정보와 서명된 manifest 불일치.");
            }
            if (ProductVersion(Path.Combine(root,ApplicationLauncher.ExeName)) != m.Target
                || ProductVersion(Path.Combine(backup,ApplicationLauncher.ExeName)) != m.Base)
                throw new InvalidDataException("백업과 현재 SW Version 불일치");
            foreach (var f in m.Files)
            {
                if (FileHash(Path.Combine(root,f.Path)) != f.After)
                    throw new InvalidDataException("현재 파일 해시 불일치: "+f.Path);
                string saved = Path.Combine(backup,f.Path);
                if (FileHash(saved) != f.Before || new FileInfo(saved).Length > FileLimit(m))
                    throw new InvalidDataException("백업 파일 해시 또는 크기 오류: "+f.Path);
            }
            return new RollbackCandidate { Directory = backup, Manifest = m, ManifestHash = manifestHash };
        }

        internal List<RollbackCandidate> FindRollbackCandidates(string exe)
        {
            string root = TestRoot(exe);
            EnsureStopped(exe);
            if (HasPending(exe)) throw new InvalidOperationException("중단된 작업을 먼저 복구하세요.");
            var list = new List<RollbackCandidate>();
            foreach (string directory in Directory.EnumerateDirectories(BackupParent(root),Path.GetFileName(root)+"_Backup_*"))
            {
                try { list.Add(ReadRollbackCandidate(root,directory)); }
                catch (InvalidDataException) { } // incompatible or corrupted backup
                catch (IOException) { } // unreadable backup
                catch (UnauthorizedAccessException) { }
                catch (SerializationException) { }
                catch (CryptographicException) { }
                catch (System.Xml.XmlException) { }
                catch (ArgumentException) { }
            }
            return list.OrderByDescending(x => x.Manifest.Base,StringComparer.Ordinal)
                .ThenByDescending(x => Path.GetFileName(x.Directory),StringComparer.Ordinal).ToList();
        }

        internal string Rollback(string exe, RollbackCandidate selected)
        {
            string root = TestRoot(exe);
            EnsureStopped(exe);
            if (HasPending(exe)) throw new InvalidOperationException("중단된 작업을 먼저 복구하세요.");
            var candidate = ReadRollbackCandidate(root,selected.Directory);
            if (candidate.ManifestHash != selected.ManifestHash)
                throw new IOException("선택 이후 백업 정보 변경. 다시 선택하세요.");
            var old = candidate.Manifest;
            var reverse = new UpdateManifest
            {
                Schema = 1, Product = "CSH030Ex", Base = old.Target, Target = old.Base,
                Type = IsFull(old) ? "fullRollback" : "rollback", TestOnly = true, Files = old.Files.Select(f => new UpdateFile
                {
                    Path = f.Path, Before = f.After, After = f.Before,
                    Size = new FileInfo(Path.Combine(candidate.Directory,f.Path)).Length
                }).ToList()
            };
            ValidateManifest(reverse,true);
            string backup = Path.Combine(BackupParent(root),
                Path.GetFileName(root)+"_Backup_"+reverse.Base+"_Rollback_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")
                +"_"+Guid.NewGuid().ToString("N").Substring(0,8));
            string marker = Path.Combine(root,Marker);
            bool pending = false;
            try
            {
                VerifyBase(root,reverse);
                if (Directory.Exists(backup) || File.Exists(backup)) throw new IOException("백업 경로 충돌");
                Directory.CreateDirectory(backup);
                SafeDir(backup);
                if (IsFull(reverse)) SnapshotDirectory(root,Path.Combine(backup,"_full_snapshot"));
                string stage = Path.Combine(backup,"_stage");
                Directory.CreateDirectory(stage);
                foreach (var f in reverse.Files)
                {
                    string current = Path.Combine(root,f.Path);
                    string snapshot = Path.Combine(backup,f.Path);
                    MakeParent(snapshot);
                    File.Copy(current,snapshot,false);
                    if (FileHash(snapshot) != f.Before) throw new IOException("현재 버전 백업 검증 실패: "+f.Path);
                    string source = Path.Combine(candidate.Directory,f.Path);
                    SafeFile(source);
                    string next = Path.Combine(stage,f.Path);
                    MakeParent(next);
                    using (var input = new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read))
                    using (var output = new FileStream(next,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    { input.CopyTo(output); output.Flush(true); }
                    if (new FileInfo(next).Length != f.Size || FileHash(next) != f.After)
                        throw new IOException("복원 대상 백업 검증 실패: "+f.Path);
                }
                if (ProductVersion(Path.Combine(stage,ApplicationLauncher.ExeName)) != reverse.Target)
                    throw new InvalidDataException("복원 대상 버전 불일치");
                WriteJson(Path.Combine(backup,"Version.json"),reverse);
                VerifyBase(root,reverse);
                EnsureStopped(exe);
                string journalTemp = Path.Combine(backup,"pending.json");
                WriteJson(journalTemp,new UpdateJournal { Backup = backup, Manifest = reverse });
                File.Move(journalTemp,marker);
                pending = true;
                foreach (var f in reverse.Files)
                {
                    EnsureStopped(exe);
                    string current = Path.Combine(root,f.Path);
                    if (FileHash(current) != f.Before) throw new IOException("복원 직전 파일 변경: "+f.Path);
                    if (f.Before != f.After) File.Replace(Path.Combine(stage,f.Path),current,null);
                    if (FileHash(current) != f.After) throw new IOException("복원 검증 실패: "+f.Path);
                }
                if (ProductVersion(exe) != reverse.Target) throw new IOException("복원 후 버전 불일치");
                foreach (var f in reverse.Files)
                    if (FileHash(Path.Combine(root,f.Path)) != f.After) throw new IOException("최종 복원 해시 불일치: "+f.Path);
                File.Delete(marker);
                pending = false;
                return backup;
            }
            catch (Exception error)
            {
                if (!pending) throw;
                try { Recover(exe); }
                catch (Exception recovery)
                {
                    throw new IOException("Rollback 실패 및 복구 실패. 실행 금지: "+recovery.Message+" / 백업: "+backup+" / 원인: "+error.Message,error);
                }
                throw new IOException("Rollback 실패, 복원 전 버전으로 복구 및 검증 완료: "+error.Message,error);
            }
        }

        internal void Recover(string exe)
        {
            string root = TestRoot(exe);
            EnsureStopped(exe);
            string marker = Path.Combine(root,Marker);
            SafeFile(marker);
            UpdateJournal j;
            using (var fs = new FileStream(marker,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if (fs.Length > 2L * ManifestLimit) throw new IOException("복구 기록 크기 오류");
                j = ReadJson<UpdateJournal>(fs);
            }
            if (j == null || string.IsNullOrWhiteSpace(j.Backup)) throw new IOException("복구 기록 오류");
            ValidateManifest(j.Manifest, true);
            string backup = Path.GetFullPath(j.Backup);
            if (!string.Equals(Path.GetDirectoryName(backup),BackupParent(root),StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(backup).StartsWith(Path.GetFileName(root)+"_Backup_",StringComparison.OrdinalIgnoreCase))
                throw new IOException("복구 경로 검증 실패");
            SafeDir(backup);
            // Validate every backup and destination before restoring anything.
            foreach (var f in j.Manifest.Files)
            {
                if (FileHash(Path.Combine(backup,f.Path)) != f.Before) throw new IOException("백업 손상: "+f.Path);
                string current = FileHash(Path.Combine(root,f.Path));
                if (current != f.Before && current != f.After) throw new IOException("대상 상태 불명: "+f.Path);
            }
            foreach (var f in j.Manifest.Files)
            {
                EnsureStopped(exe);
                string path = Path.Combine(root,f.Path);
                string current = FileHash(path);
                if (current == f.Before) continue;
                if (current != f.After) throw new IOException("복구 직전 파일 변경: "+f.Path);
                string temp = Path.Combine(backup,Guid.NewGuid().ToString("N")+".restore");
                File.Copy(Path.Combine(backup,f.Path),temp,false);
                if (FileHash(temp) != f.Before) throw new IOException("복구 복사본 오류");
                File.Replace(temp,path,null);
            }
            VerifyBase(root,j.Manifest);
            File.Delete(marker);
        }
    }
}
