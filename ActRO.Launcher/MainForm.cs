using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ActRO.Launcher
{
    internal sealed class MainForm : Form
    {
        private readonly ApplicationLauncher launcher = new ApplicationLauncher();
        private readonly LauncherSettings settings = new LauncherSettings();
        private readonly TextBox targetBox = new TextBox();
        private readonly Label status = new Label();
        private readonly Label version = new Label();
        private readonly Button run = new Button();
        private readonly TextBox log = new TextBox();
        private readonly Timer timer = new Timer();
        private bool busy;

        internal MainForm()
        {
            Text = "ActRO CS-HEAD Launcher | Phase 1 MVP";
            Font = new Font("Malgun Gothic", 10F);
            ClientSize = new Size(780, 450);
            MinimumSize = new Size(730, 475);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, Padding = new Padding(22) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(layout);
            layout.Controls.Add(new Label { Text = "CSH030Ex Launcher", Font = new Font(Font.FontFamily, 20, FontStyle.Bold), Dock = DockStyle.Fill, ForeColor = Color.FromArgb(0, 77, 147) });
            layout.Controls.Add(new Label { Text = "검사 프로그램 실행 파일", Dock = DockStyle.Fill });
            var pathRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
            targetBox.ReadOnly = true; targetBox.Dock = DockStyle.Fill; targetBox.Text = settings.LoadTarget();
            var browse = new Button { Text = "찾아보기", Dock = DockStyle.Fill };
            browse.Click += Browse;
            pathRow.Controls.Add(targetBox, 0, 0); pathRow.Controls.Add(browse, 1, 0);
            layout.Controls.Add(pathRow);
            var info = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            status.AutoSize = true; status.Margin = new Padding(3, 7, 30, 0);
            version.AutoSize = true; version.Margin = new Padding(3, 7, 0, 0);
            info.Controls.Add(status); info.Controls.Add(version); layout.Controls.Add(info);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            run.Text = "Run"; run.Size = new Size(136, 42);
            run.BackColor = Color.FromArgb(0, 87, 166); run.ForeColor = Color.White; run.FlatStyle = FlatStyle.Flat;
            run.Click += Run;
            actions.Controls.Add(run);
            actions.Controls.Add(new Button { Text = "Update (예정)", Size = new Size(148, 42), Enabled = false });
            actions.Controls.Add(new Button { Text = "Rollback (예정)", Size = new Size(148, 42), Enabled = false });
            var refresh = new Button { Text = "상태 확인", Size = new Size(120, 42) };
            refresh.Click += (s, e) => RefreshStatus(); actions.Controls.Add(refresh);
            layout.Controls.Add(actions);
            layout.Controls.Add(new Label { Text = "실행 이력", Dock = DockStyle.Fill });
            log.Multiline = true; log.ReadOnly = true; log.ScrollBars = ScrollBars.Vertical; log.Dock = DockStyle.Fill;
            layout.Controls.Add(log);
            timer.Interval = 2000; timer.Tick += (s, e) => RefreshStatus(); timer.Start();
            FormClosed += (s, e) => { timer.Stop(); timer.Dispose(); };
            RefreshStatus();
            Record("Launcher 시작 (파일 수정 및 강제 종료 기능 없음)");
        }

        private void Browse(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog { Filter = "CSH030Ex 실행 파일|CSH030Ex.exe", CheckFileExists = true, Multiselect = false })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    string path = ApplicationLauncher.ValidateTarget(dialog.FileName);
                    settings.SaveTarget(path); targetBox.Text = path; Record("실행 경로 설정: " + path);
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "경로 설정 실패"); }
            }
            RefreshStatus();
        }

        private void Run(object sender, EventArgs e)
        {
            if (busy) return;
            busy = true; run.Enabled = false;
            try
            {
                //if (MessageBox.Show(this, "검사 설비가 프로그램 실행 가능한 상태인지 확인하셨습니까?", "실행 확인", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                //    return;
                int pid = launcher.Start(targetBox.Text);
                Record("프로세스 시작 요청 성공 (PID " + pid + "). 검사 정상 여부는 별도 확인 필요.");
            }
            catch (Exception ex) { Record("실행 실패: " + ex.Message); MessageBox.Show(this, ex.Message, "실행 실패", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally { busy = false; RefreshStatus(); }
        }

        private void RefreshStatus()
        {
            RunStatus state = launcher.GetStatus(targetBox.Text);
            run.Enabled = !busy && state == RunStatus.Ready;
            status.Text = "상태: " + (state == RunStatus.Ready ? "실행 대기" : state == RunStatus.Running ? "실행 중" : state == RunStatus.Missing ? "파일 없음" : "중복/확인 불가");
            status.ForeColor = state == RunStatus.Ready || state == RunStatus.Running ? Color.SeaGreen : Color.Firebrick;
            version.Text = "SW Version: " + launcher.GetFileVersion(targetBox.Text);
        }

        private void Record(string message)
        {
            log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + message + Environment.NewLine);
            try { settings.Log(message); }
            catch (Exception ex) { log.AppendText("로그 파일 저장 실패: " + ex.Message + Environment.NewLine); }
        }
    }
}
