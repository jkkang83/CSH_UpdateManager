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

    internal sealed class PatchPreview
    {
        public UpdateManifest Manifest;
        public string PackageHash;
    }

    internal sealed class PatchInstaller
    {
        private const string Marker = ".actro-update-pending.json";
        private const long MaxPayload = 64L * 1024 * 1024;
        private static readonly HashSet<string> Allowed = new HashSet<string>(
            new[] { "CSH030Ex.exe", "FAutoLearn.dll" }, StringComparer.OrdinalIgnoreCase);
        private readonly ApplicationLauncher launcher;
        internal PatchInstaller(ApplicationLauncher launcher) { this.launcher = launcher; }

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
            if (!Path.GetFileName(root).StartsWith("TEST_", StringComparison.OrdinalIgnoreCase))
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

        private static void ValidateManifest(UpdateManifest m)
        {
            if (m == null || m.Schema != 1 || m.Product != "CSH030Ex" || m.Type != "patch" || !m.TestOnly
                || !VersionValid(m.Base) || !VersionValid(m.Target) || string.CompareOrdinal(m.Target,m.Base) <= 0
                || m.Files == null || m.Files.Count < 1 || m.Files.Count > 2)
                throw new InvalidDataException("지원하지 않는 시험용 Patch manifest입니다.");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in m.Files)
                if (f == null || f.Path == null || !Allowed.Contains(f.Path) || !names.Add(f.Path)
                    || !HashValid(f.Before) || !HashValid(f.After) || f.Before == f.After || f.Size <= 0 || f.Size > MaxPayload)
                    throw new InvalidDataException("잘못된 Patch 파일 정보입니다.");
            if (!names.Contains(ApplicationLauncher.ExeName))
                throw new InvalidDataException("CSH030Ex.exe가 누락되었습니다.");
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

        private static UpdateManifest ReadPackage(ZipArchive zip)
        {
            var info = zip.GetEntry("Version.json");
            if (info == null || info.Length <= 0 || info.Length > 64 * 1024)
                throw new InvalidDataException("Version.json 누락 또는 크기 오류");
            UpdateManifest m;
            using (var s = info.Open()) m = ReadJson<UpdateManifest>(s);
            ValidateManifest(m);
            var names = new HashSet<string>(m.Files.Select(f => "payload/" + f.Path), StringComparer.Ordinal);
            names.Add("Version.json");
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

        private static void VerifyBase(string root, UpdateManifest m)
        {
            if (ProductVersion(Path.Combine(root, ApplicationLauncher.ExeName)) != m.Base)
                throw new InvalidDataException("현재 SW Version이 Patch 기준 버전과 다릅니다.");
            foreach (var file in m.Files)
                if (FileHash(Path.Combine(root,file.Path)) != file.Before)
                    throw new InvalidDataException("기존 파일 해시 불일치: " + file.Path);
        }

        internal PatchPreview Preview(string exe, string package)
        {
            string root = TestRoot(exe);
            EnsureStopped(exe);
            if (HasPending(exe)) throw new InvalidOperationException("이전 업데이트 복구가 필요합니다.");
            using (var fs = new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fs.Length > 2 * MaxPayload) throw new InvalidDataException("ZIP 크기 제한 초과");
                string hash = Hash(fs); fs.Position = 0;
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    var m = ReadPackage(zip);
                    VerifyBase(root, m);
                    return new PatchPreview { Manifest = m, PackageHash = hash };
                }
            }
        }

        // Backup directory is a unique sibling of the test Release, on the same volume.
        internal string Apply(string exe, string package, PatchPreview preview)
        {
            string root = TestRoot(exe);
            EnsureStopped(exe);
            if (HasPending(exe)) throw new InvalidOperationException("이전 업데이트 복구가 필요합니다.");
            string backup = Path.Combine(Path.GetDirectoryName(root),
                Path.GetFileName(root) + "_Backup_" + preview.Manifest.Base + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0,8));
            string marker = Path.Combine(root, Marker);
            bool pending = false;
            try
            {
                using (var fs = new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length > 2 * MaxPayload || Hash(fs) != preview.PackageHash)
                        throw new InvalidDataException("확인 이후 ZIP 변경. 다시 선택하세요.");
                    fs.Position = 0;
                    using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
                    {
                        UpdateManifest m = ReadPackage(zip);
                        VerifyBase(root, m);
                        if (Directory.Exists(backup) || File.Exists(backup)) throw new IOException("백업 경로 충돌");
                        Directory.CreateDirectory(backup);
                        SafeDir(backup);
                        string stage = Path.Combine(backup,"_stage");
                        Directory.CreateDirectory(stage);
                        foreach (var f in m.Files)
                        {
                            string original = Path.Combine(root,f.Path);
                            string copy = Path.Combine(backup,f.Path);
                            File.Copy(original,copy,false);
                            if (FileHash(copy) != f.Before) throw new IOException("백업 검증 실패: " + f.Path);
                            string next = Path.Combine(stage,f.Path);
                            using (var input = zip.GetEntry("payload/"+f.Path).Open())
                            using (var output = new FileStream(next,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                            { input.CopyTo(output); output.Flush(true); }
                            if (FileHash(next) != f.After) throw new IOException("임시 파일 검증 실패: " + f.Path);
                        }
                        if (ProductVersion(Path.Combine(stage, ApplicationLauncher.ExeName)) != m.Target)
                            throw new InvalidDataException("신규 EXE ProductVersion 불일치");
                        WriteJson(Path.Combine(backup,"Version.json"),m);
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
                            File.Replace(Path.Combine(stage,f.Path),original,null);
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

        internal void Recover(string exe)
        {
            string root = TestRoot(exe);
            EnsureStopped(exe);
            string marker = Path.Combine(root,Marker);
            SafeFile(marker);
            UpdateJournal j;
            using (var fs = new FileStream(marker,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if (fs.Length > 64*1024) throw new IOException("복구 기록 크기 오류");
                j = ReadJson<UpdateJournal>(fs);
            }
            if (j == null || string.IsNullOrWhiteSpace(j.Backup)) throw new IOException("복구 기록 오류");
            ValidateManifest(j.Manifest);
            string backup = Path.GetFullPath(j.Backup);
            if (!string.Equals(Path.GetDirectoryName(backup),Path.GetDirectoryName(root),StringComparison.OrdinalIgnoreCase)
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
