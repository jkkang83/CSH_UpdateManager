using System;
using System.IO;
using System.Globalization;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace ActRO.Monitoring
{
    [DataContract]
    internal sealed class DeploymentRequest
    {
        [DataMember(IsRequired=true)] public int Schema = 1;
        [DataMember(IsRequired=true)] public string Id, Pc, Utc, Sha256;
        [DataMember(IsRequired=true)] public long Size;
        internal void Validate(string pc)
        {
            DateTime utc;
            if (Schema != 1 || !DeploymentFiles.ValidId(Id) ||
                !string.Equals(Pc, pc, StringComparison.OrdinalIgnoreCase) ||
                Sha256 == null || !Regex.IsMatch(Sha256, @"^[a-f0-9]{64}$") ||
                Size < 1 || Size > DeploymentFiles.MaxZip ||
                !DateTime.TryParseExact(Utc, "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out utc) ||
                utc.Kind != DateTimeKind.Utc || utc > DateTime.UtcNow.AddMinutes(2) || utc < DateTime.UtcNow.AddHours(-24))
                throw new InvalidDataException("배포 요청 형식 / 대상 PC / 유효기간(24시간) 오류");
        }
    }

    [DataContract]
    internal sealed class DeploymentReceipt
    {
        [DataMember(IsRequired=true)] public string Id, Result;
    }

    internal static class DeploymentFiles
    {
        internal const long MaxZip = 256L * 1024 * 1024;
        internal static bool ValidId(string id) { return id != null && Regex.IsMatch(id, @"^[a-f0-9]{32}$"); }
        internal static string RequestPath(string share, string pc)
        { return Path.Combine(MonitoringFiles.ValidateShare(share), "deploy_" + MonitoringFiles.ValidateMachine(pc) + ".json"); }
        internal static string ZipPath(string share, string id)
        {
            if (!ValidId(id)) throw new InvalidDataException("배포 ID 오류");
            return Path.Combine(MonitoringFiles.ValidateShare(share), "package_" + id + ".zip");
        }

        // Copy into a new file only, bound size during transfer and compute hash on copied bytes.
        internal static string CopyNew(string source, string destination, long expectedSize)
        {
            if (expectedSize < 1 || expectedSize > MaxZip) throw new InvalidDataException("시험 ZIP 크기 제한: 256 MB");
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var sha = SHA256.Create())
            {
                if (input.Length != expectedSize) throw new InvalidDataException("ZIP 크기 변경");
                byte[] buffer = new byte[65536];
                long total = 0;
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    total += n;
                    if (total > expectedSize) throw new InvalidDataException("ZIP 크기 변경");
                    output.Write(buffer, 0, n);
                    sha.TransformBlock(buffer, 0, n, buffer, 0);
                }
                if (total != expectedSize) throw new InvalidDataException("ZIP 전송 중단");
                sha.TransformFinalBlock(new byte[0], 0, 0);
                output.Flush(true);
                return BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
            }
        }
    }
}
