using System;
using System.IO;
using System.Text;
using ActRO.Monitoring;

namespace ActRO.Launcher
{
    internal sealed class StatusReporter
    {
        private readonly string configPath;
        internal StatusReporter(string dataDir) { configPath = Path.Combine(dataDir, "monitor-share.txt"); }

        internal string LoadShare()
        {
            try
            {
                if (File.Exists(configPath))
                {
                    var value = File.ReadAllText(configPath, Encoding.UTF8).Trim();
                    return value.Length == 0 ? "" : MonitoringFiles.ValidateShare(value);
                }
            }
            catch (Exception) { }
            return "";
        }

        internal void SaveShare(string share)
        {
            if (!string.IsNullOrWhiteSpace(share)) share = MonitoringFiles.ValidateShare(share);
            else share = "";
            Directory.CreateDirectory(Path.GetDirectoryName(configPath));
            File.WriteAllText(configPath, share, Encoding.UTF8);
        }

        internal void Publish(string share, PcStatus status)
        {
            MonitoringFiles.WriteAtomic(MonitoringFiles.StatusPath(share, status.Pc), status);
        }
    }
}
