using System;
using System.Threading;
using System.Windows.Forms;

namespace ActRO.Launcher
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length > 0)
            {
                if (args[0] == "--local-worker")
                    try { LocalWorker.Run(args); } catch (Exception) { }
                else if (args[0] == "--local-setup")
                    try { PilotSetup.Run(args); } catch (Exception) { }
                return;
            }
            if (PilotProtection.Elevated())
            {
                MessageBox.Show("일반 권한으로 Launcher를 다시 실행하세요. 관리자 작업 준비 버튼에서만 권한을 상승합니다.", "ActRO");
                return;
            }
            bool owns;
            using (var mutex = new Mutex(true, @"Local\ActRO.CSH030Ex.Launcher", out owns))
            {
                if (!owns)
                {
                    MessageBox.Show("Update Manager가 이미 실행 중입니다.", "ActRO");
                    return;
                }
                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new MainForm());
                }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }
}
