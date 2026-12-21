using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ActRO.Launcher
{
    internal enum RunStatus { Missing, Ready, Running, Ambiguous }

    internal sealed class ApplicationLauncher
    {
        internal const string ExeName = "CSH030Ex.exe";

        internal static string ValidateTarget(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("실행 파일을 지정하세요.");
            string full = Path.GetFullPath(path);
            if (!string.Equals(Path.GetFileName(full), ExeName, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("CSH030Ex.exe만 지정할 수 있습니다.");
            if (!File.Exists(full)) throw new FileNotFoundException("실행 파일이 없습니다.", full);
            return full;
        }

        internal RunStatus GetStatus(string path)
        {
            if (!File.Exists(path)) return RunStatus.Missing;
            Process[] processes;
            try { processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)); }
            catch { return RunStatus.Ambiguous; }
            bool same = false, uncertain = false;
            foreach (var process in processes)
            {
                using (process)
                {
                    try
                    {
                        if (process.HasExited) continue;
                        string runningPath = process.MainModule.FileName;
                        if (string.Equals(Path.GetFullPath(runningPath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                            same = true;
                        else uncertain = true; // 다른 설치 경로도 보수적으로 실행 차단
                    }
                    catch { uncertain = true; }
                }
            }
            return uncertain ? RunStatus.Ambiguous : same ? RunStatus.Running : RunStatus.Ready;
        }

        // TEST only: close exactly one verified process, never Kill or close by name alone.
        internal void RequestNormalExit(string path, int timeoutMs)
        {
            string full = ValidateTarget(path);
            if (GetStatus(full) == RunStatus.Ready) return;
            if (GetStatus(full) != RunStatus.Running)
                throw new InvalidOperationException("검사 프로세스 상태 확인 불가");
            var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName));
            try
            {
                var live = processes.Where(p => !p.HasExited).ToArray();
                if (live.Length != 1 ||
                    !string.Equals(Path.GetFullPath(live[0].MainModule.FileName), full, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("정확히 하나의 대상 검사 프로세스만 종료할 수 있습니다.");
                var process = live[0];
                if (!process.HasExited && !process.CloseMainWindow() && !process.HasExited)
                    throw new InvalidOperationException("검사 프로그램 정상 종료 요청 실패");
                if (!process.WaitForExit(timeoutMs))
                    throw new TimeoutException("검사 프로그램 정상 종료 시간 초과 / 강제 종료하지 않음");
                if (GetStatus(full) != RunStatus.Ready)
                    throw new InvalidOperationException("검사 프로그램 종료 확인 실패");
            }
            finally { foreach (var process in processes) process.Dispose(); }
        }

        internal int Start(string path)
        {
            string full = ValidateTarget(path);
            if (PatchInstaller.HasPending(full)) throw new InvalidOperationException("업데이트 복구 완료 전 실행 금지");
            if (GetStatus(full) != RunStatus.Ready)
                throw new InvalidOperationException("다른 CSH030Ex 프로세스가 실행 중이거나 상태를 확인할 수 없습니다.");
            var info = new ProcessStartInfo
            {
                FileName = full,
                WorkingDirectory = Path.GetDirectoryName(full),
                UseShellExecute = false
            };
            using (var process = Process.Start(info))
            {
                if (process == null) throw new InvalidOperationException("프로세스 시작에 실패했습니다.");
                return process.Id;
            }
        }

        internal string GetFileVersion(string path)
        {
            try
            {
                return File.Exists(path)
                    ? FileVersionInfo.GetVersionInfo(path).ProductVersion ?? "(없음)"
                    : "(없음)";
            }
            catch
            {
                return "(확인 불가)";
            }
        }
    }
}
