using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ActRO.Monitoring;

namespace ActRO.CentralManager
{
    [DataContract]
    internal sealed class PackageHeader
    {
        [DataMember(Name="schemaVersion", IsRequired=true)] public int Schema;
        [DataMember(Name="product", IsRequired=true)] public string Product;
        [DataMember(Name="baseVersion", IsRequired=true)] public string Base;
        [DataMember(Name="targetVersion", IsRequired=true)] public string Target;
        [DataMember(Name="type", IsRequired=true)] public string Type;
        [DataMember(Name="testOnly", IsRequired=true)] public bool TestOnly;
        internal string Hash;
        internal long Size;

        private static byte[] ReadEntry(ZipArchive zip, string name, int limit)
        {
            var matches = zip.Entries.Where(e => e.FullName == name).ToArray();
            if (matches.Length != 1 || matches[0].Length <= 0 || matches[0].Length > limit)
                throw new InvalidDataException("패키지 " + name + " 오류");
            using (var input = matches[0].Open())
            using (var output = new MemoryStream())
            {
                byte[] buffer = new byte[4096]; int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (output.Length + n > limit) throw new InvalidDataException("패키지 크기 오류");
                    output.Write(buffer, 0, n);
                }
                if (output.Length != matches[0].Length) throw new InvalidDataException("패키지 읽기 오류");
                return output.ToArray();
            }
        }

        private static bool VersionValid(string s)
        {
            DateTime d;
            return s != null && s.Length == 8 && s.All(c => c >= '0' && c <= '9') &&
                DateTime.TryParseExact(s.Substring(0, 6), "yyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }

        internal static PackageHeader Read(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                long size = file.Length;
                if (size <= 0 || size > DeploymentFiles.MaxZip) throw new InvalidDataException("ZIP 크기 제한");
                string hash;
                using (var sha = SHA256.Create())
                    hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
                file.Position = 0;
                using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
                {
                    byte[] manifest = ReadEntry(zip, "Version.json", 1024 * 1024);
                    byte[] signature = ReadEntry(zip, "Version.sig", 4096);
                    using (var cert = DeploymentRequest.Trusted())
                    using (var rsa = cert.GetRSAPublicKey())
                        if (signature.Length != (rsa.KeySize + 7) / 8 ||
                            !rsa.VerifyData(manifest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                            throw new InvalidDataException("패키지 서명 검증 실패");
                    PackageHeader header;
                    using (var mem = new MemoryStream(manifest))
                        header = (PackageHeader)new DataContractJsonSerializer(typeof(PackageHeader)).ReadObject(mem);
                    if (header == null || header.Schema != 1 || header.Product != "CSH030Ex" || !header.TestOnly ||
                        (header.Type != "patch" && header.Type != "full") || !VersionValid(header.Base) ||
                        !VersionValid(header.Target) || string.CompareOrdinal(header.Target, header.Base) <= 0)
                        throw new InvalidDataException("지원하지 않는 시험용 패키지");
                    header.Hash = hash; header.Size = size;
                    return header;
                }
            }
        }
    }

    [DataContract]
    internal sealed class HistoryEntry
    {
        [DataMember] public bool RunAuthorized;
        [DataMember] public string Id, Key, Pc, Site, CreatedUtc, Base, Target, InitialVersion,
            ObservedVersion, State, RunResult, Detail, UpdatedUtc;
        internal bool Failed { get { return State == "Failed" || State == "Cancelled" || State == "Interrupted" ||
            State == "CheckRequired" || State == "TransferFailed" || State == "RequestFailed"; } }
        internal bool Final { get { return Failed || State == "Completed"; } }
        internal HistoryEntry Snapshot() { return (HistoryEntry)MemberwiseClone(); }
    }

    internal static class DeploymentHistory
    {
        internal const int MaxEntries = 2000;
        internal const int Limit = 8 * 1024 * 1024;

        internal static string Now() { return DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture); }
        internal static string Short(string s) { return s == null || s.Length <= 500 ? s : s.Substring(0, 500); }
        private static string Csv(string value)
        {
            value = value ?? "";
            if (value.TrimStart().Length != 0 && "=+-@".IndexOf(value.TrimStart()[0]) >= 0)
                value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        internal static void Export(string path, IEnumerable<HistoryEntry> entries)
        {
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
            {
                writer.WriteLine("UTC,Deployment ID,Site,PC,Base,Target,Initial Version,Observed Version,Result,Run Authorized,Auto Run,Last Report UTC,Detail");
                foreach (var e in entries)
                    writer.WriteLine(string.Join(",", new[] { e.CreatedUtc, e.Id, e.Site, e.Pc, e.Base, e.Target,
                        e.InitialVersion, e.ObservedVersion, e.State, e.RunAuthorized ? "ON" : "OFF", e.RunResult, e.UpdatedUtc, e.Detail }.Select(Csv)));
            }
        }
    }
}
