using System;
using System.IO;
using System.Globalization;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ActRO.Monitoring
{
    [DataContract]
    internal sealed class DeploymentRequest
    {
        [DataMember(IsRequired=true)] public int Schema = 3;
        [DataMember(IsRequired=true)] public string Id, Pc, Utc, Sha256;
        [DataMember(IsRequired=true)] public long Size;
        [DataMember(IsRequired=true)] public string Signature;
        [DataMember(EmitDefaultValue=false)] public bool AllowAutoRun;
        private void ValidateFields(string pc)
        {
            DateTime utc;
            if ((Schema != 2 && Schema != 3) || (Schema == 2 && AllowAutoRun) || !DeploymentFiles.ValidId(Id) ||
                !string.Equals(Pc, pc, StringComparison.OrdinalIgnoreCase) ||
                Pc == null || !Regex.IsMatch(Pc, @"^[A-Za-z0-9][A-Za-z0-9-]{0,62}\z") ||
                Sha256 == null || !Regex.IsMatch(Sha256, @"^[a-f0-9]{64}\z") ||
                Size < 1 || Size > DeploymentFiles.MaxZip ||
                !DateTime.TryParseExact(Utc, "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out utc) ||
                utc.Kind != DateTimeKind.Utc || utc > DateTime.UtcNow.AddMinutes(2) || utc < DateTime.UtcNow.AddHours(-24))
                throw new InvalidDataException("배포 요청 형식 / 대상 PC / 유효기간(24시간) 오류");
        }

        // Domain separation: a package signature cannot authorize a deployment.
        private byte[] SignedBytes()
        {
            string fields = string.Join("\n", Schema == 2 ? "ActRO.DeploymentRequest.v2" : "ActRO.DeploymentRequest.v3",
                Id, Pc, Utc, Size.ToString(CultureInfo.InvariantCulture), Sha256);
            if (Schema == 3) fields += AllowAutoRun ? "\n1" : "\n0";
            return Encoding.UTF8.GetBytes(fields);
        }

        internal static X509Certificate2 Trusted()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TrustedSigner.cer");
            if (!File.Exists(path)) throw new FileNotFoundException("TrustedSigner.cer를 실행 폴더에 배치하세요.", path);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("링크 인증서는 지원하지 않습니다.");
            var cert = new X509Certificate2(path);
            try
            {
                var usage = cert.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault();
                if (cert.HasPrivateKey || DateTime.Now < cert.NotBefore || DateTime.Now > cert.NotAfter ||
                    usage == null || (usage.KeyUsages & X509KeyUsageFlags.DigitalSignature) == 0)
                    throw new InvalidDataException("유효한 승인 공개 인증서가 필요합니다.");
                using (var rsa = cert.GetRSAPublicKey())
                    if (rsa == null || rsa.KeySize < 2048) throw new InvalidDataException("RSA 인증서 오류");
                return cert;
            }
            catch { cert.Dispose(); throw; }
        }

        internal void Sign()
        {
            ValidateFields(Pc);
            using (var trusted = Trusted())
            using (var store = new X509Store(StoreName.My, StoreLocation.CurrentUser))
            {
                store.Open(OpenFlags.ReadOnly);
                var found = store.Certificates.Find(X509FindType.FindByThumbprint, trusted.Thumbprint, false);
                try
                {
                    foreach (X509Certificate2 signer in found)
                    {
                        if (!signer.HasPrivateKey || !signer.RawData.SequenceEqual(trusted.RawData)) continue;
                        using (var rsa = signer.GetRSAPrivateKey())
                        {
                            if (rsa == null) continue;
                            Signature = Convert.ToBase64String(rsa.SignData(SignedBytes(),
                                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
                        }
                        Validate(Pc);
                        return;
                    }
                }
                finally { foreach (X509Certificate2 signer in found) signer.Dispose(); }
            }
            throw new InvalidOperationException("중앙 관리자 CurrentUser 인증서 저장소에 서명 개인 키가 없습니다.");
        }

        internal void Validate(string pc)
        {
            ValidateFields(pc);
            if (Signature == null || Signature.Length > 5500)
                throw new InvalidDataException("중앙 배포 요청 서명 누락 / 크기 오류");
            byte[] signature = Convert.FromBase64String(Signature);
            using (var cert = Trusted())
            using (var rsa = cert.GetRSAPublicKey())
                if (signature.Length != (rsa.KeySize + 7) / 8 ||
                    !rsa.VerifyData(SignedBytes(), signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                    throw new CryptographicException("중앙 배포 요청 서명 검증 실패");
        }
    }

    [DataContract]
    internal sealed class DeploymentReceipt
    {
        [DataMember(IsRequired=true)] public string Id, Result;
        [DataMember(EmitDefaultValue=false)] public string TargetVersion, Detail, RunResult;
    }

    internal static class DeploymentFiles
    {
        internal const long MaxZip = 256L * 1024 * 1024;
        internal static bool ValidId(string id) { return id != null && Regex.IsMatch(id, @"^[a-f0-9]{32}\z"); }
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
