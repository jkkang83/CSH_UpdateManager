using System;
using System.Threading;
using System.Windows.Forms;
namespace ActRO.CentralManager
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool owns;
            using (var mutex = new Mutex(true, @"Local\ActRO.CentralManager", out owns))
            {
                if (!owns) { MessageBox.Show("Central Manager가 이미 실행 중입니다."); return; }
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
