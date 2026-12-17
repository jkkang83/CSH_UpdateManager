using System;
using System.IO;
using System.Text;

namespace ActRO.Launcher
{
    internal sealed class LauncherSettings
    {
        internal readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ActRO", "CSH030ExLauncher");
        private string SettingsPath { get { return Path.Combine(DataDir, "target.txt"); } }
        internal string LogPath { get { return Path.Combine(DataDir, "Launcher.log"); } }

        internal string LoadTarget()
        {
            try
            {
                if (File.Exists(SettingsPath)) return File.ReadAllText(SettingsPath, Encoding.UTF8).Trim();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Release", ApplicationLauncher.ExeName);
        }

        internal void SaveTarget(string path)
        {
            Directory.CreateDirectory(DataDir);
            File.WriteAllText(SettingsPath, path, Encoding.UTF8);
        }

        internal void Log(string message)
        {
            Directory.CreateDirectory(DataDir);
            File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine, Encoding.UTF8);
        }
    }
}
