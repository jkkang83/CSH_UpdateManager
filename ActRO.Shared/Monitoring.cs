using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;

namespace ActRO.Monitoring
{
    [DataContract]
    internal sealed class PcStatus
    {
        [DataMember(Name = "schema", IsRequired = true)] public int Schema = 1;
        [DataMember(Name = "pc", IsRequired = true)] public string Pc;
        [DataMember(Name = "utc", IsRequired = true)] public string Utc;
        [DataMember(Name = "swVersion", IsRequired = true)] public string SwVersion;
        [DataMember(Name = "launcherState", IsRequired = true)] public string State;
        [DataMember(Name = "deployId", EmitDefaultValue=false)] public string DeployId;
        [DataMember(Name = "deployResult", EmitDefaultValue=false)] public string DeployResult;
        [DataMember(Name = "autoUpdate", EmitDefaultValue=false)] public bool? AutoUpdate;
        [DataMember(Name = "autoRun", EmitDefaultValue=false)] public bool? AutoRun;
        [DataMember(Name = "targetVersion", EmitDefaultValue=false)] public string TargetVersion;
        [DataMember(Name = "deployDetail", EmitDefaultValue=false)] public string DeployDetail;
        [DataMember(Name = "runResult", EmitDefaultValue=false)] public string RunResult;
    }

    internal static class MonitoringFiles
    {
        internal const int MaxBytes = 16384;
        internal static string ValidateMachine(string name)
        {
            name = (name ?? "").Trim();
            if (!Regex.IsMatch(name, @"^[A-Za-z0-9][A-Za-z0-9-]{0,62}$"))
                throw new ArgumentException("Windows PC 이름(영문, 숫자, 하이픈)을 입력하세요.");
            return name;
        }

        // Use an explicitly approved Windows SMB folder, never a device path or a URL.
        internal static string ValidateShare(string path)
        {
            path = (path ?? "").Trim().TrimEnd('\\');
            if (!path.StartsWith(@"\\") || path.StartsWith(@"\\?\") || path.StartsWith(@"\\.\")
                || path.IndexOf('/') >= 0 || path.Length > 220)
                throw new ArgumentException(@"공유 폴더 UNC 경로를 입력하세요 (예: \\OFFICE-PC\ActRO_Update).");
            var parts = path.Substring(2).Split('\\');
            if (parts.Length < 2) throw new ArgumentException("서버와 공유 폴더 이름이 필요합니다.");
            foreach (var part in parts)
                if (string.IsNullOrWhiteSpace(part) || part == "." || part == ".." ||
                    part.EndsWith(".") || part.EndsWith(" ") || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new ArgumentException("올바른 공유 폴더 경로를 입력하세요.");
            return path;
        }

        internal static string StatusPath(string share, string machine)
        {
            return Path.Combine(ValidateShare(share), "status_" + ValidateMachine(machine) + ".json");
        }

        internal static T Read<T>(string file, int limit)
        {
            using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var buffer = new MemoryStream())
            {
                byte[] bytes = new byte[4096];
                int count;
                while ((count = input.Read(bytes, 0, bytes.Length)) > 0)
                {
                    if (buffer.Length + count > limit) throw new InvalidDataException("상태 파일 크기 제한 초과");
                    buffer.Write(bytes, 0, count);
                }
                buffer.Position = 0;
                return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(buffer);
            }
        }

        internal static void WriteAtomic<T>(string file, T value)
        {
            // Same-folder rename/replace prevents readers from seeing incomplete JSON.
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
                    stream.Flush();
                }
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}
