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

namespace ActRO.PatchMaker
{
    [DataContract]
    internal sealed class PatchFile
    {
        [DataMember(Name = "path")] public string Path;
        [DataMember(Name = "beforeSha256")] public string BeforeSha256;
        [DataMember(Name = "afterSha256")] public string AfterSha256;
        [DataMember(Name = "size")] public long Size;
    }

    [DataContract]
    internal sealed class Manifest
    {
        [DataMember(Name = "schemaVersion")] public int SchemaVersion = 1;
        [DataMember(Name = "product")] public string Product = "CSH030Ex";
        [DataMember(Name = "baseVersion")] public string BaseVersion;
        [DataMember(Name = "targetVersion")] public string TargetVersion;
        [DataMember(Name = "type")] public string Type = "patch";
        [DataMember(Name = "createdUtc")] public string CreatedUtc;
        [DataMember(Name = "testOnly")] public bool TestOnly = true;
        [DataMember(Name = "files")] public List<PatchFile> Files = new List<PatchFile>();
    }

    internal sealed class Comparison
    {
        public string OldRoot, NewRoot;
        public Manifest Manifest;
        public List<string> Review = new List<string>();
    }

    internal static class PatchBuilder
    {
        private const string Exe = "CSH030Ex.exe";
        private static readonly HashSet<string> Allowed = new HashSet<string>(
            new[] { Exe, "FAutoLearn.dll" }, StringComparer.OrdinalIgnoreCase);

        private static string Root(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("Release 폴더를 선택하세요.");
            string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!Directory.Exists(full)) throw new DirectoryNotFoundException(full);
            if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("링크 폴더는 사용할 수 없습니다.");
            return full;
        }

        private static bool Within(string path, string root)
        {
            return string.Equals(path, root, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static string VersionOf(string root)
        {
            string exe = Path.Combine(root, Exe);
            if (!File.Exists(exe)) throw new FileNotFoundException("CSH030Ex.exe가 없습니다.", exe);
            if ((File.GetAttributes(exe) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("링크 실행 파일은 사용할 수 없습니다.");
            string v = FileVersionInfo.GetVersionInfo(exe).ProductVersion;
            DateTime date;
            if (v == null || v.Length != 8 || v.Any(c => c < '0' || c > '9')
                || !DateTime.TryParseExact(v.Substring(0, 6), "yyMMdd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out date))
                throw new InvalidOperationException("ProductVersion을 YYMMDDNN으로 설정하세요: " + exe);
            return v;
        }

        private static string Hash(Stream stream)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private static string HashFile(string file)
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                return Hash(stream);
        }

        private static void Scan(string root, string directory, Dictionary<string, string> files)
        {
            foreach (string file in Directory.EnumerateFiles(directory))
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("링크 파일 발견: " + file);
                if (string.Equals(Path.GetExtension(file), ".pdb", StringComparison.OrdinalIgnoreCase))
                    continue; // debug symbols excluded intentionally
                string relative = file.Substring(root.Length + 1).Replace('\\', '/');
                files.Add(relative, HashFile(file));
            }
            foreach (string child in Directory.EnumerateDirectories(directory))
            {
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("링크 폴더 발견: " + child);
                Scan(root, child, files);
            }
        }

        internal static Comparison Compare(string oldPath, string newPath)
        {
            string oldRoot = Root(oldPath), newRoot = Root(newPath);
            if (Within(oldRoot, newRoot) || Within(newRoot, oldRoot))
                throw new InvalidOperationException("서로 분리된 이전/신규 Release를 선택하세요.");
            var result = new Comparison { OldRoot = oldRoot, NewRoot = newRoot,
                Manifest = new Manifest { BaseVersion = VersionOf(oldRoot), TargetVersion = VersionOf(newRoot) } };
            if (string.CompareOrdinal(result.Manifest.TargetVersion, result.Manifest.BaseVersion) <= 0)
                throw new InvalidOperationException("신규 SW Version은 이전 버전보다 높아야 합니다.");
            var previous = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Scan(oldRoot, oldRoot, previous);
            Scan(newRoot, newRoot, current);

            foreach (string name in previous.Keys.Union(current.Keys, StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                string a, b;
                bool existsBefore = previous.TryGetValue(name, out a);
                bool existsAfter = current.TryGetValue(name, out b);
                if (existsBefore && existsAfter && a == b) continue;
                if (!Allowed.Contains(name) || !existsBefore || !existsAfter)
                {
                    result.Review.Add((!existsBefore ? "추가" : !existsAfter ? "삭제" : "변경") + ": " + name);
                    continue;
                }
                result.Manifest.Files.Add(new PatchFile { Path = name, BeforeSha256 = a, AfterSha256 = b,
                    Size = new FileInfo(Path.Combine(newRoot, name)).Length });
            }
            if (!previous.ContainsKey("FAutoLearn.dll") || !current.ContainsKey("FAutoLearn.dll"))
                result.Review.Add("필수 FAutoLearn.dll 누락");
            if (!result.Manifest.Files.Any(f => string.Equals(f.Path, Exe, StringComparison.OrdinalIgnoreCase)))
                result.Review.Add("CSH030Ex.exe 버전 변경과 파일 변경이 일치하지 않습니다.");
            if (VersionOf(oldRoot) != result.Manifest.BaseVersion || VersionOf(newRoot) != result.Manifest.TargetVersion)
                throw new InvalidOperationException("비교 중 버전 변경 감지. 다시 비교하세요.");
            return result;
        }

        internal static void Create(Comparison expected, string target)
        {
            var result = Compare(expected.OldRoot, expected.NewRoot);
            var actual = result.Manifest;
            var reviewed = expected.Manifest;
            if (actual.BaseVersion != reviewed.BaseVersion || actual.TargetVersion != reviewed.TargetVersion
                || actual.Files.Count != reviewed.Files.Count
                || actual.Files.Where((file, i) => file.Path != reviewed.Files[i].Path
                    || file.BeforeSha256 != reviewed.Files[i].BeforeSha256
                    || file.AfterSha256 != reviewed.Files[i].AfterSha256 || file.Size != reviewed.Files[i].Size).Any())
                throw new InvalidOperationException("비교 이후 파일 변경 감지. 다시 비교하세요.");
            if (result.Review.Count > 0 || result.Manifest.Files.Count == 0)
                throw new InvalidOperationException("검토 대상 파일이 있거나 변경 파일이 없습니다. 다시 비교하세요.");
            string finalPath = Path.GetFullPath(target);
            if (Within(finalPath, result.OldRoot) || Within(finalPath, result.NewRoot))
                throw new InvalidOperationException("Release 외부에 ZIP을 저장하세요.");
            if (File.Exists(finalPath)) throw new IOException("동일한 ZIP이 이미 존재합니다.");
            string temp = finalPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                result.Manifest.CreatedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    using (var ms = zip.CreateEntry("Version.json", CompressionLevel.Optimal).Open())
                        new DataContractJsonSerializer(typeof(Manifest)).WriteObject(ms, result.Manifest);
                    foreach (var file in result.Manifest.Files)
                    {
                        string source = Path.Combine(result.NewRoot, file.Path);
                        if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0)
                            throw new InvalidOperationException("링크 파일 발견: " + source);
                        using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
                        {
                            if (input.Length != file.Size || Hash(input) != file.AfterSha256)
                                throw new IOException("생성 중 대상 파일 변경: " + file.Path);
                            input.Position = 0;
                            using (var entry = zip.CreateEntry("payload/" + file.Path, CompressionLevel.Optimal).Open())
                                input.CopyTo(entry);
                        }
                    }
                }
                using (var zip = ZipFile.OpenRead(temp))
                {
                    foreach (var file in result.Manifest.Files)
                    using (var payload = zip.GetEntry("payload/" + file.Path).Open())
                        if (Hash(payload) != file.AfterSha256) throw new IOException("ZIP 검증 실패: " + file.Path);
                }
                File.Move(temp, finalPath);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
