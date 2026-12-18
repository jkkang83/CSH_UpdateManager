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

        private static string Root(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("Release 폴더를 선택하세요.");
            string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!Directory.Exists(full)) throw new DirectoryNotFoundException(full);
            for (var dir = new DirectoryInfo(full); dir != null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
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

        internal static Comparison Compare(string oldPath, string newPath, bool full = false)
        {
            string oldRoot = Root(oldPath), newRoot = Root(newPath);
            if (Within(oldRoot, newRoot) || Within(newRoot, oldRoot))
                throw new InvalidOperationException("서로 분리된 이전/신규 Release를 선택하세요.");
            var result = new Comparison { OldRoot = oldRoot, NewRoot = newRoot,
                Manifest = new Manifest { BaseVersion = VersionOf(oldRoot), TargetVersion = VersionOf(newRoot), Type = full ? "full" : "patch" } };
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
                bool allowed = full ? FullPathAllowed(name) : Allowed.Contains(name);
                if (full && !allowed && string.Equals(Path.GetExtension(name),".dll",StringComparison.OrdinalIgnoreCase)
                    && (name.IndexOf('/') < 0 || name.StartsWith("dll/",StringComparison.OrdinalIgnoreCase)))
                {
                    result.Review.Add("지원하지 않는 DLL 경로: " + name);
                    continue;
                }
                if (existsBefore && existsAfter && a == b && (!full || !allowed)) continue;
                if (!allowed || !existsBefore || !existsAfter)
                {
                    result.Review.Add((!existsBefore ? "추가" : !existsAfter ? "삭제" : "변경") + ": " + name);
                    continue;
                }
                result.Manifest.Files.Add(new PatchFile { Path = name, BeforeSha256 = a, AfterSha256 = b,
                    Size = new FileInfo(Path.Combine(newRoot, name)).Length });
            }
            if (!previous.ContainsKey("FAutoLearn.dll") || !current.ContainsKey("FAutoLearn.dll"))
                result.Review.Add("필수 FAutoLearn.dll 누락");
            if (!result.Manifest.Files.Any(f => string.Equals(f.Path, Exe, StringComparison.OrdinalIgnoreCase) && f.BeforeSha256 != f.AfterSha256))
                result.Review.Add("CSH030Ex.exe 버전 변경과 파일 변경이 일치하지 않습니다.");
            if (full && (result.Manifest.Files.Count > 2000
                || result.Manifest.Files.Any(f => f.Size <= 0 || f.Size > 256L*1024*1024)
                || result.Manifest.Files.Sum(f => f.Size) > 1024L*1024*1024))
                result.Review.Add("Full 패키지 크기 제한 초과");
            if (VersionOf(oldRoot) != result.Manifest.BaseVersion || VersionOf(newRoot) != result.Manifest.TargetVersion)
                throw new InvalidOperationException("비교 중 버전 변경 감지. 다시 비교하세요.");
            return result;
        }


        // The public certificate is provisioned independently; the private key stays in Windows Certificate Store.
        private const string TrustCertificate = "TrustedSigner.cer";

        internal static X509Certificate2 ReadTrustedCertificate()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, TrustCertificate);
            if (!File.Exists(path)) throw new FileNotFoundException("TrustedSigner.cer를 Patch Maker 실행 폴더에 배치하세요.",path);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("링크 인증서는 지원하지 않습니다.");
            var certificate = new X509Certificate2(path);
            try
            {
                if (certificate.HasPrivateKey || DateTime.Now < certificate.NotBefore || DateTime.Now > certificate.NotAfter)
                    throw new InvalidOperationException("유효한 공개 인증서(.cer)가 필요합니다.");
                using (var rsa = certificate.GetRSAPublicKey())
                    if (rsa == null || rsa.KeySize < 2048) throw new InvalidOperationException("RSA 2048bit 이상 인증서가 필요합니다.");
                var usage = certificate.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault();
                if (usage == null || (usage.KeyUsages & X509KeyUsageFlags.DigitalSignature) == 0)
                    throw new InvalidOperationException("DigitalSignature 용도 인증서가 필요합니다.");
                return certificate;
            }
            catch { certificate.Dispose(); throw; }
        }

        private static byte[] SignManifest(byte[] bytes, X509Certificate2 trusted)
        {
            using (var store = new X509Store(StoreName.My,StoreLocation.CurrentUser))
            {
                store.Open(OpenFlags.ReadOnly);
                var found = store.Certificates.Find(X509FindType.FindByThumbprint,trusted.Thumbprint,false);
                try
                {
                    foreach (X509Certificate2 signer in found)
                    {
                        if (!signer.RawData.SequenceEqual(trusted.RawData) || !signer.HasPrivateKey) continue;
                        using (var rsa = signer.GetRSAPrivateKey())
                        {
                            if (rsa == null || rsa.KeySize < 2048) continue;
                            return rsa.SignData(bytes,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
                        }
                    }
                }
                finally { foreach (X509Certificate2 signer in found) signer.Dispose(); }
            }
            throw new InvalidOperationException("CurrentUser 개인 인증서 저장소에 일치하는 서명용 개인 키가 없습니다.");
        }

        private static void WriteEntry(ZipArchive zip,string name,byte[] data)
        {
            using (var entry = zip.CreateEntry(name,CompressionLevel.Optimal).Open())
                entry.Write(data,0,data.Length);
        }

        internal static void Create(Comparison expected, string target)
        {
            var result = Compare(expected.OldRoot, expected.NewRoot, expected.Manifest.Type == "full");
            var actual = result.Manifest;
            var reviewed = expected.Manifest;
            if (actual.Type != reviewed.Type || actual.BaseVersion != reviewed.BaseVersion || actual.TargetVersion != reviewed.TargetVersion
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
                byte[] manifestBytes;
                using (var ms = new MemoryStream())
                {
                    new DataContractJsonSerializer(typeof(Manifest)).WriteObject(ms,result.Manifest);
                    manifestBytes = ms.ToArray();
                    if (manifestBytes.Length > 1024*1024) throw new IOException("manifest 크기 제한 초과");
                }
                byte[] signature;
                using (var trusted = ReadTrustedCertificate())
                {
                    signature = SignManifest(manifestBytes,trusted);
                    using (var rsa = trusted.GetRSAPublicKey())
                        if (!rsa.VerifyData(manifestBytes,signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
                            throw new CryptographicException("자체 서명 검증 실패.");
                }
                using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    WriteEntry(zip,"Version.json",manifestBytes);
                    WriteEntry(zip,"Version.sig",signature);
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
                    using (var ms = new MemoryStream())
                    {
                        using (var entry = zip.GetEntry("Version.json").Open()) entry.CopyTo(ms);
                        if (!ms.ToArray().SequenceEqual(manifestBytes)) throw new IOException("ZIP manifest 검증 실패.");
                    }
                    using (var ms = new MemoryStream())
                    {
                        using (var entry = zip.GetEntry("Version.sig").Open()) entry.CopyTo(ms);
                        if (!ms.ToArray().SequenceEqual(signature)) throw new IOException("ZIP signature 검증 실패.");
                    }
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
