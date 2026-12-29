using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Globalization;
using ActRO.Monitoring;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ActRO.Launcher
{
    internal sealed class MainForm : Form
    {
        private readonly LocalOperations launcher = new LocalOperations();
        private readonly Button prepare = new Button();
        private readonly LauncherSettings settings = new LauncherSettings();
        private readonly TextBox targetBox = new TextBox();
        private readonly Label status = new Label();
        private readonly Label version = new Label();
        private readonly Button run = new Button();
        private readonly Button update = new Button(), rollback = new Button(), recover = new Button(), browse = new Button();
        private readonly TextBox log = new TextBox();
        private readonly Timer timer = new Timer();
        private bool busy;
        private readonly StatusReporter reporter;
        private readonly Timer reportTimer = new Timer();
        private readonly Label reportLabel = new Label();
        private readonly Button reportConfig = new Button();
        private readonly Button receive = new Button();
        private DeploymentReceipt lastReceipt;
        private readonly Timer watchTimer = new Timer();
        private readonly Label watchLabel = new Label();
        private readonly CheckBox autoUpdate = new CheckBox(), autoRun = new CheckBox();
        private readonly HashSet<string> prompted = new HashSet<string>(StringComparer.Ordinal);
        private bool watching, choosing;
        private int watchGeneration;
        private DeploymentRequest detectedRequest;

        private sealed class DetectedDeployment
        {
            internal DeploymentRequest Request;
            internal DeploymentReceipt Receipt;
        }
        private readonly ToolTip reportTip = new ToolTip();
        private string reportShare;
        private bool reporting, closed;
        private string lastReportError;
        private string reportState = "확인 중", reportVersion = "-";

        internal MainForm()
        {
            reporter = new StatusReporter(settings.DataDir);
            reportShare = reporter.LoadShare();
            Text = "ActRO CS-HEAD Launcher | Phase 2.6.2 One-Click Setup / Auto Update / Run (TEST)";
            Font = new Font("Malgun Gothic", 10F);
            ClientSize = new Size(1050, 620);
            MinimumSize = new Size(1000, 600);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 10, Padding = new Padding(22) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(layout);
            layout.Controls.Add(new Label { Text = "CSH030Ex Launcher", Font = new Font(Font.FontFamily, 20, FontStyle.Bold), Dock = DockStyle.Fill, ForeColor = Color.FromArgb(0, 77, 147) });
            layout.Controls.Add(new Label { Text = "검사 프로그램 실행 파일", Dock = DockStyle.Fill });
            var pathRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
            targetBox.ReadOnly = true; targetBox.Dock = DockStyle.Fill; targetBox.Text = settings.LoadTarget();
            browse.Text = "찾아보기"; browse.Dock = DockStyle.Fill;
            browse.Click += Browse;
            pathRow.Controls.Add(targetBox, 0, 0); pathRow.Controls.Add(browse, 1, 0);
            layout.Controls.Add(pathRow);
            var info = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            status.AutoSize = true; status.Margin = new Padding(3, 7, 30, 0);
            version.AutoSize = true; version.Margin = new Padding(3, 7, 0, 0);
            info.Controls.Add(status); info.Controls.Add(version); layout.Controls.Add(info);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            run.Text = "Run"; run.Size = new Size(100, 42);
            run.BackColor = Color.FromArgb(0, 87, 166); run.ForeColor = Color.White; run.FlatStyle = FlatStyle.Flat;
            run.Click += Run;
            actions.Controls.Add(run);
            update.Text = "Update (시험용)"; update.Size = new Size(134, 42); update.Click += UpdatePatch;
            recover.Text = "복구 (중단 시)"; recover.Size = new Size(132, 42); recover.Click += RecoverPatch;
            rollback.Text = "Rollback"; rollback.Size = new Size(110, 42); rollback.Click += RollbackPatch;
            actions.Controls.Add(update); actions.Controls.Add(rollback); actions.Controls.Add(recover);
            var refresh = new Button { Text = "상태 확인", Size = new Size(100, 42) };
            refresh.Click += (s, e) => RefreshStatus(); actions.Controls.Add(refresh);
            prepare.Text = "설치 / 관리자 준비"; prepare.Size = new Size(160, 42); prepare.Click += PrepareWorker;
            actions.Controls.Add(prepare);
            layout.Controls.Add(actions);
            var monitorRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            reportConfig.Text = "중앙 연결 설정"; reportConfig.Size = new Size(138, 32);
            reportConfig.Click += ConfigureReporting;
            reportLabel.AutoSize = true; reportLabel.Margin = new Padding(8, 8, 0, 0);
            receive.Text = "중앙 Update"; receive.Size = new Size(128, 32); receive.Click += ReceiveDeployment;
            monitorRow.Controls.Add(reportConfig); monitorRow.Controls.Add(receive); monitorRow.Controls.Add(reportLabel);
            layout.Controls.Add(monitorRow);
            var watchRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            autoUpdate.Text = "자동 Update (이번 실행만 / TEST)";
            autoUpdate.AutoSize = true; autoUpdate.Margin = new Padding(3, 8, 18, 0);
            autoUpdate.CheckedChanged += (s, e) =>
            {
                if (!autoUpdate.Checked) { autoRun.Checked = false; RefreshStatus(); return; }
                choosing = true;
                try
                {
                    if (MessageBox.Show(this, "이번 Launcher 실행 동안 서명된 중앙 배포를 자동 적용합니다.\n"
                        + "기존 대기 요청도 대상입니다. TEST 복사본과 설비 안전 상태를 확인하세요.\n"
                        + "검사 프로그램을 정상 종료합니다. 자동 Run은 별도 체크 시에만 수행합니다.",
                        "자동 Update 활성화", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes) autoUpdate.Checked = false;
                }
                finally { choosing = false; }
                RefreshStatus();
                if (autoUpdate.Checked) WatchDeployment();
            };
            watchLabel.AutoSize = true; watchLabel.Margin = new Padding(3, 8, 0, 0);
            watchLabel.Text = "배포 자동 감지 대기";
            watchRow.Controls.Add(autoUpdate); watchRow.Controls.Add(watchLabel);
            layout.Controls.Add(watchRow);
            autoRun.Text = "자동 Run (자동 Update 성공 후 / 이번 실행만 / TEST)";
            autoRun.AutoSize = true;
            autoRun.CheckedChanged += (s, e) =>
            {
                if (!autoRun.Checked) return;
                choosing = true;
                try
                {
                    if (!autoUpdate.Checked || MessageBox.Show(this,
                        "자동 Update 성공 후 중앙 승인에서 허용한 경우 검사 프로그램을 자동 실행합니다.\n"
                        + "기존 대기 요청도 대상입니다. 실제 설비와 분리된 TEST 복사본에서만 사용하세요.\n"
                        + "검사 가능 상태를 자동 판정하는 기능은 아직 없습니다.",
                        "자동 Run 활성화", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes) autoRun.Checked = false;
                }
                finally { choosing = false; }
            };
            layout.Controls.Add(autoRun);
            layout.Controls.Add(new Label { Text = "실행 이력", Dock = DockStyle.Fill });
            log.Multiline = true; log.ReadOnly = true; log.ScrollBars = ScrollBars.Vertical; log.Dock = DockStyle.Fill;
            layout.Controls.Add(log);
            timer.Interval = 2000; timer.Tick += (s, e) => RefreshStatus(); timer.Start();
            FormClosing += (s, e) => { if (busy) e.Cancel = true; };
            reportTimer.Interval = 5000;
            reportTimer.Tick += (s, e) => PublishStatus();
            watchTimer.Interval = 10000;
            watchTimer.Tick += (s, e) => WatchDeployment();
            FormClosed += (s, e) => { closed = true; timer.Stop(); timer.Dispose(); reportTimer.Stop(); reportTimer.Dispose();
                watchTimer.Stop(); watchTimer.Dispose(); reportTip.Dispose(); launcher.Dispose(); };
            RefreshStatus();
            Record("Launcher 일반 권한 시작 (관리자 작업 준비 필요 / TEST_ 복사본만 업데이트 / 강제 종료 없음)");
            reportLabel.Text = reportShare.Length == 0 ? "중앙 보고 OFF" : "중앙 보고 연결 대기";
            Shown += (s, e) => { reportTimer.Start(); watchTimer.Start(); PublishStatus(); WatchDeployment(); };
        }

        private void Browse(object sender, EventArgs e)
        {
            if (busy) return;
            using (var dialog = new OpenFileDialog { Filter = "CSH030Ex 실행 파일|CSH030Ex.exe", CheckFileExists = true, Multiselect = false })
            {
                if (ShowLocalDialog(dialog) != DialogResult.OK) return;
                try
                {
                    string path = ApplicationLauncher.ValidateTarget(dialog.FileName);
                    settings.SaveTarget(path); launcher.Dispose(); targetBox.Text = path; ResetWatch(); Record("실행 경로 설정: " + path);
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "경로 설정 실패"); }
            }
            RefreshStatus();
        }

        private async void PrepareWorker(object sender, EventArgs e)
        {
            if (busy || launcher.Ready) return;
            string exe = targetBox.Text;
            if (MessageBox.Show(this, "이 Launcher 실행 동안 선택한 검사 프로그램에만 관리자 작업을 허용합니다.\n"
                + "최초 설치 또는 경로 변경 시 선택된 TEST 폴더의 소유권/쓰기 권한을 보호합니다. 검사 프로그램을 종료하고 TEST 폴더의 별도 백업을 확인하세요.\n"
                + "Helper 설치 및 등록은 자동으로 진행되며 중앙 통신은 일반 권한으로 유지합니다.\n대상: " + exe,
                "관리자 작업 준비", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            busy = true; RefreshStatus();
            try
            {
                await Task.Run(() => launcher.Enable(exe));
                Record("관리자 Helper 설치/등록 확인 및 준비 완료 / 이번 실행만");
            }
            catch (Exception ex) { Record("관리자 Helper 준비 실패: " + ex.GetBaseException().Message); MessageBox.Show(this, ex.GetBaseException().Message, "준비 실패"); }
            finally { busy = false; RefreshStatus(); PublishStatus(); }
        }

        private async void Run(object sender, EventArgs e)
        {
            if (busy || !launcher.Ready || PatchInstaller.HasPending(targetBox.Text)) return;
            busy = true; RefreshStatus();
            try
            {
                //if (MessageBox.Show(this, "검사 설비가 프로그램 실행 가능한 상태인지 확인하셨습니까?", "실행 확인", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                //    return;
                string exe = targetBox.Text;
                int pid = await Task.Run(() => launcher.Start(exe));
                Record("프로세스 시작 요청 성공 (PID " + pid + "). 검사 정상 여부는 별도 확인 필요.");
            }
            catch (Exception ex) { Record("실행 실패: " + ex.Message); MessageBox.Show(this, ex.Message, "실행 실패", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally { busy = false; RefreshStatus(); }
        }


        private async void UpdatePatch(object sender, EventArgs e)
        {
            if (busy) return;
            using (var dlg = new OpenFileDialog { Filter = "Update ZIP (Patch / Full)|*.zip", CheckFileExists = true, Multiselect = false })
            {
                if (ShowLocalDialog(dlg) != DialogResult.OK) return;
                string exe = targetBox.Text, package = dlg.FileName;
                busy = true; RefreshStatus();
                try
                {
                    Record("시험용 ZIP 서명 및 해시 검증: " + Path.GetFileName(package));
                    var preview = await Task.Run(() => launcher.Preview(exe, package));
                    bool full = preview.Manifest.Type == "full";
                    string files = full ? "Full (EXE/DLL 전체): " + preview.Manifest.Files.Count + "개 / "
                        + (preview.Manifest.Files.Sum(f=>f.Size)/1048576.0).ToString("N1") + " MB\n설정 및 Resources 유지"
                        : string.Join(Environment.NewLine, preview.Manifest.Files.Select(f => f.Path));
                    string prompt = "연구소 시험용 복사본에만 적용합니다. 승인 인증서로 서명이 확인된 시험용 ZIP입니다.\n"
                        + "검사 종료 및 설비 안전 상태를 확인하세요.\n\n"
                        + "대상: " + exe + "\n"
                        + preview.Manifest.Base + " → " + preview.Manifest.Target + "\n\n"
                        + files + (full ? "\n\nRelease 전체 복사 백업 후 업데이트하시겠습니까?" : "\n\n변경 대상 백업 후 업데이트하시겠습니까?");
                    if (MessageBox.Show(this, prompt, "시험용 Update 확인", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    { Record("사용자 취소"); return; }
                    string backup = await Task.Run(() => launcher.Apply(exe, package, preview));
                    Record("Update 완료: " + preview.Manifest.Target + " / 서명·신규 버전·파일 해시 확인");
                    Record("Backup: " + backup);
                    MessageBox.Show(this, "파일 업데이트 및 검증 완료.\n자동 실행하지 않습니다.\n"
                        + "Run을 누르기 전 설비 안전 상태를 확인하세요.\n\nBackup: " + backup, "Update 완료");
                }
                catch (Exception ex)
                {
                    Record("Update 실패: " + ex.Message);
                    MessageBox.Show(this, ex.Message, "Update 실패", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally { busy = false; RefreshStatus(); }
            }
        }


        // No approval dialog can be opened on top of an existing file/settings dialog.
        private DialogResult ShowLocalDialog(CommonDialog dialog)
        {
            choosing = true;
            try { return dialog.ShowDialog(this); }
            finally { choosing = false; }
        }

        private DialogResult ShowLocalDialog(Form dialog)
        {
            choosing = true;
            try { return dialog.ShowDialog(this); }
            finally { choosing = false; }
        }

        private void ResetWatch()
        {
            watchGeneration++;
            detectedRequest = null;
            if (lastReceipt != null && (lastReceipt.Result == "Pending" || lastReceipt.Result == "WaitingReady"))
                lastReceipt = null;
            autoUpdate.Checked = false; autoRun.Checked = false;
            watchLabel.Text = reportShare.Length == 0 ? "배포 감지 OFF" : "배포 자동 감지 대기";
            reportTip.SetToolTip(watchLabel, "");
        }

        private static bool SameRequest(DeploymentRequest a, DeploymentRequest b)
        {
            return a != null && b != null && a.Id == b.Id && a.Pc == b.Pc &&
                a.Schema == b.Schema && a.AllowAutoRun == b.AllowAutoRun && a.Utc == b.Utc && a.Size == b.Size && a.Sha256 == b.Sha256 && a.Signature == b.Signature;
        }

        private static DeploymentReceipt ReadReceipt(string dataDir, string id)
        {
            try
            {
                var receipt = MonitoringFiles.Read<DeploymentReceipt>(
                    Path.Combine(dataDir, "DeploymentReceipts", id + ".json"), MonitoringFiles.MaxBytes);
                if (receipt == null || receipt.Id != id ||
                    !new HashSet<string> { "Applying", "Completed", "Failed", "CheckRequired" }.Contains(receipt.Result))
                    throw new InvalidDataException("배포 처리 기록 불일치");
                // An Applying receipt left on disk means a prior approved operation was interrupted.
                if (receipt.Result == "Applying") receipt.Result = "Interrupted";
                if (receipt.RunResult == "Starting") receipt.RunResult = "RunCheckRequired";
                return receipt;
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) when (!Directory.Exists(Path.Combine(dataDir, "DeploymentReceipts"))) { return null; }
        }

        private static DetectedDeployment ReadDeployment(string share, string pc, string dataDir)
        {
            DeploymentRequest request;
            try { request = MonitoringFiles.Read<DeploymentRequest>(DeploymentFiles.RequestPath(share, pc), MonitoringFiles.MaxBytes); }
            catch (FileNotFoundException) { return new DetectedDeployment(); }
            if (request == null) throw new InvalidDataException("빈 배포 요청");
            request.Validate(pc);
            return new DetectedDeployment { Request = request, Receipt = ReadReceipt(dataDir, request.Id) };
        }

        // At most one in-flight read; no directory enumeration, ICMP, or ZIP transfer while waiting.
        private async void WatchDeployment()
        {
            if (closed || watching || busy || choosing) return;
            if (reportShare.Length == 0)
            {
                watchLabel.Text = "배포 감지 OFF";
                return;
            }
            string share = reportShare, target = targetBox.Text, pc = Environment.MachineName, dataDir = settings.DataDir;
            int generation = watchGeneration;
            watching = true;
            try
            {
                var found = await Task.Run(() => ReadDeployment(share, pc, dataDir));
                if (closed || busy || choosing || watchGeneration != generation ||
                    share != reportShare || target != targetBox.Text) return;
                var previous = detectedRequest;
                detectedRequest = found.Request;
                reportTip.SetToolTip(watchLabel, "");
                if (detectedRequest == null)
                {
                    if (lastReceipt != null && (lastReceipt.Result == "Pending" || lastReceipt.Result == "WaitingReady"))
                        lastReceipt = null;
                    watchLabel.Text = "새 배포 없음";
                    watchLabel.ForeColor = Color.DimGray;
                    return;
                }
                string id = detectedRequest.Id;
                if (found.Receipt != null)
                {
                    lastReceipt = found.Receipt;
                    watchLabel.Text = "처리 이력: " + id.Substring(0, 8) + " " + found.Receipt.Result + (found.Receipt.RunResult == null ? "" : " / " + found.Receipt.RunResult);
                    watchLabel.ForeColor = found.Receipt.Result == "Completed" ? Color.SeaGreen : Color.Firebrick;
                    reportTip.SetToolTip(watchLabel, "이전 요청의 처리 이력입니다. 현재 SW Version은 별도 확인하세요.");
                    return;
                }
                RefreshStatus();
                bool canReceive = receive.Enabled;
                bool canAuto = autoUpdate.Checked && CanAutoUpdate();
                bool terminalAttempt = lastReceipt != null && lastReceipt.Id == id &&
                    (lastReceipt.Result == "Cancelled" || lastReceipt.Result == "Failed" ||
                     lastReceipt.Result == "CheckRequired" || lastReceipt.Result == "Interrupted");
                if (!terminalAttempt)
                    lastReceipt = new DeploymentReceipt { Id = id, Result = canReceive || canAuto ? "Pending" : "WaitingReady" };
                watchLabel.Text = "배포 " + id.Substring(0, 8) + " / " +
                    (terminalAttempt ? lastReceipt.Result + " (수동 재시도)" :
                    canAuto ? "자동 Update 대기" : canReceive ? "승인 대기 (중앙 Update)" : "대기 (실행/경로/복구 상태 확인)");
                watchLabel.ForeColor = Color.DarkOrange;
                if (previous == null || previous.Id != id)
                    Record("새 중앙 배포 감지: " + id.Substring(0, 8) + " / 서명된 중앙 요청");
                // No focus requirement: session opt-in is the only automatic mode.
                if (canAuto && !terminalAttempt && !prompted.Contains(id) && !choosing && Enabled)
                    await ReceiveDeploymentCore(detectedRequest);
            }
            catch (Exception ex)
            {
                if (!closed && !busy && !choosing && generation == watchGeneration && share == reportShare)
                {
                    detectedRequest = null;
                    watchLabel.Text = "배포 감지 실패 (마우스로 상세 확인)";
                    watchLabel.ForeColor = Color.Firebrick;
                    reportTip.SetToolTip(watchLabel, ex.Message);
                    // Do not report a stale pending request as current on a failed read.
                    if (lastReceipt != null && (lastReceipt.Result == "Pending" || lastReceipt.Result == "WaitingReady"))
                        lastReceipt = null;
                }
            }
            finally { watching = false; }
        }

        private async void ReceiveDeployment(object sender, EventArgs e)
        {
            await ReceiveDeploymentCore(null);
        }

        private async Task ReceiveDeploymentCore(DeploymentRequest expected)
        {
            bool automatic = expected != null;
            if (busy || choosing || (automatic ? !autoUpdate.Checked || !CanAutoUpdate() : !receive.Enabled)) return;
            watchGeneration++;
            string exe = targetBox.Text, share = reportShare, cache = null, receiptPath = null;
            DeploymentRequest request = null;
            bool claimed = false, installed = false;
            string targetVersion = null;
            bool startAfter = automatic && autoUpdate.Checked && autoRun.Checked;
            busy = true; RefreshStatus();
            try
            {
                request = await Task.Run(() => MonitoringFiles.Read<DeploymentRequest>(
                    DeploymentFiles.RequestPath(share, Environment.MachineName), MonitoringFiles.MaxBytes));
                if (request == null) throw new InvalidDataException("빈 배포 요청");
                request.Validate(Environment.MachineName);
                if (expected != null && !SameRequest(expected, request))
                    throw new InvalidDataException("감지한 배포 요청이 변경되었습니다. 다시 확인하세요.");
                startAfter = startAfter && request.Schema == 3 && request.AllowAutoRun;
                prompted.Add(request.Id);
                detectedRequest = request;
                string receipts = Path.Combine(settings.DataDir, "DeploymentReceipts");
                Directory.CreateDirectory(receipts);
                receiptPath = Path.Combine(receipts, request.Id + ".json");
                if (File.Exists(receiptPath))
                {
                    lastReceipt = MonitoringFiles.Read<DeploymentReceipt>(receiptPath, MonitoringFiles.MaxBytes);
                    if (lastReceipt.Id != request.Id) throw new InvalidDataException("배포 처리 기록 불일치");
                    if (lastReceipt.Result == "Applying") lastReceipt.Result = "Interrupted";
                    if (lastReceipt.RunResult == "Starting") lastReceipt.RunResult = "RunCheckRequired";
                    if (!automatic) MessageBox.Show(this, "이미 승인된 요청입니다. 설치 상태를 확인하고 필요하면 새 배포를 요청하세요. " + lastReceipt.Result);
                    return;
                }
                lastReceipt = new DeploymentReceipt { Id = request.Id, Result = "Receiving" };
                watchLabel.Text = "배포 " + request.Id.Substring(0, 8) + " / 수신 및 검증 중";
                PublishStatus();
                cache = Path.Combine(settings.DataDir, "receive_" + Guid.NewGuid().ToString("N") + ".zip");
                var preview = await Task.Run(() =>
                {
                    string hash = DeploymentFiles.CopyNew(DeploymentFiles.ZipPath(share, request.Id), cache, request.Size);
                    if (hash != request.Sha256) throw new InvalidDataException("전송 ZIP SHA-256 불일치");
                    return launcher.Preview(exe, cache, automatic, request);
                });
                targetVersion = preview.Manifest.Target;
                if (automatic)
                {
                    if (!autoUpdate.Checked) throw new InvalidOperationException("자동 Update가 해제되었습니다.");
                    Record("중앙 자동 Update 사전 검증 완료: " + preview.Manifest.Base + " → " + preview.Manifest.Target);
                }
                else
                {
                    lastReceipt = new DeploymentReceipt { Id = request.Id, Result = "AwaitingApproval" };
                    watchLabel.Text = "배포 " + request.Id.Substring(0, 8) + " / 현장 승인 대기";
                    PublishStatus();
                    if (MessageBox.Show(this, "중앙 요청 " + request.Id.Substring(0,8) +
                        "\n대상: " + exe + "\n" + preview.Manifest.Base + " → " + preview.Manifest.Target +
                        "\n" + preview.Manifest.Type + " / " + preview.Manifest.Files.Count + "개" +
                        "\n서명 및 기준 파일 검증 완료. 시험 복사본이며 검사 종료 및 설비 안전 상태를 확인하세요.\n백업 후 설치하시겠습니까?",
                        "중앙 Update 승인", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    { lastReceipt = new DeploymentReceipt { Id=request.Id, Result="Cancelled", TargetVersion=targetVersion, Detail="사용자 취소" }; Record("중앙 Update 취소"); return; }
                }
                request.Validate(Environment.MachineName);
                // Reject a request replaced while downloading or awaiting approval.
                var current = await Task.Run(() => MonitoringFiles.Read<DeploymentRequest>(
                    DeploymentFiles.RequestPath(share, Environment.MachineName), MonitoringFiles.MaxBytes));
                if (current == null) throw new InvalidDataException("배포 요청 없음");
                current.Validate(Environment.MachineName);
                if (!SameRequest(current, request))
                    throw new InvalidDataException("배포 요청이 변경되었습니다. 다시 확인하세요.");
                // Atomic exclusive receipt before modifying the inspection installation.
                using (var stream = new FileStream(receiptPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(DeploymentReceipt))
                        .WriteObject(stream, new DeploymentReceipt { Id=request.Id, Result="Applying", TargetVersion=targetVersion });
                    stream.Flush(true);
                }
                claimed = true;
                if (automatic && await Task.Run(() => launcher.GetStatus(exe)) != RunStatus.Ready)
                {
                    lastReceipt = new DeploymentReceipt { Id=request.Id, Result="Stopping", TargetVersion=targetVersion };
                    watchLabel.Text = "배포 " + request.Id.Substring(0, 8) + " / 정상 종료 요청";
                    Record("검사 프로그램 정상 종료 요청 (최대 30초, 강제 종료 없음)");
                    PublishStatus();
                    await Task.Run(() => launcher.RequestNormalExit(exe, request));
                    Record("검사 프로그램 종료 확인");
                    // A replacement or expired command after shutdown aborts installation.
                    current = await Task.Run(() => MonitoringFiles.Read<DeploymentRequest>(
                        DeploymentFiles.RequestPath(share, Environment.MachineName), MonitoringFiles.MaxBytes));
                    if (current == null) throw new InvalidDataException("배포 요청 없음");
                    current.Validate(Environment.MachineName);
                    if (!SameRequest(current, request))
                        throw new InvalidDataException("종료 중 배포 요청 변경: 설치 중단");
                }
                lastReceipt = new DeploymentReceipt { Id=request.Id, Result="Applying", TargetVersion=targetVersion };
                watchLabel.Text = "배포 " + request.Id.Substring(0, 8) + " / 설치 중";
                PublishStatus();
                string backup = await Task.Run(() => launcher.Apply(exe, cache, preview, request));
                installed = true;
                lastReceipt = new DeploymentReceipt { Id=request.Id, Result="Completed", TargetVersion=targetVersion,
                    RunResult=startAfter ? "Starting" : "NotRequested" };
                // Installation success and intent to run are durable before starting the process.
                MonitoringFiles.WriteAtomic(receiptPath, lastReceipt);
                Record("중앙 Update 완료: " + preview.Manifest.Target + " / Backup: " + backup);
                if (startAfter)
                {
                    bool started = false;
                    try
                    {
                        if (!autoUpdate.Checked || !autoRun.Checked) throw new InvalidOperationException("자동 Run 해제");
                        watchLabel.Text = "배포 " + request.Id.Substring(0, 8) + " / 자동 Run";
                        PublishStatus();
                        int pid = await Task.Run(() =>
                        {
                            var latest = MonitoringFiles.Read<DeploymentRequest>(
                                DeploymentFiles.RequestPath(share, Environment.MachineName), MonitoringFiles.MaxBytes);
                            if (latest == null) throw new InvalidDataException("배포 요청 없음");
                            latest.Validate(Environment.MachineName);
                            if (!SameRequest(request, latest)) throw new InvalidDataException("배포 변경: 자동 Run 중단");
                            return launcher.AutoStart(exe, request);
                        });
                        started = true;
                        Record("자동 Run 시작 요청 성공 (PID " + pid + "). 검사 정상 여부는 별도 확인 필요.");
                        await Task.Delay(1500);
                        lastReceipt.RunResult = await Task.Run(() => launcher.GetStatus(exe)) == RunStatus.Running ? "Started" : "RunCheckRequired";
                        if (lastReceipt.RunResult != "Started") lastReceipt.Detail = "시작 후 프로세스 상태 확인 필요";
                    }
                    catch (Exception ex)
                    {
                        lastReceipt.RunResult = started || ex is WorkerConnectionException ? "RunCheckRequired" : "RunFailed";
                        lastReceipt.Detail = LimitDetail(ex.Message);
                        Record("자동 Run 확인 필요: " + ex.Message);
                    }
                    MonitoringFiles.WriteAtomic(receiptPath, lastReceipt);
                }
                if (!automatic) MessageBox.Show(this, "Update 검증 완료. 자동 실행하지 않습니다.\nBackup: " + backup);
            }
            catch (Exception ex)
            {
                if (request != null && DeploymentFiles.ValidId(request.Id))
                {
                    lastReceipt = new DeploymentReceipt { Id=request.Id, Result=installed || (claimed && ex is WorkerConnectionException) || PatchInstaller.HasPending(exe) ? "CheckRequired" : "Failed",
                        TargetVersion=targetVersion, Detail=LimitDetail(ex.Message), RunResult=installed && startAfter ? "RunCheckRequired" : null };
                    if (claimed) try { MonitoringFiles.WriteAtomic(receiptPath, lastReceipt); } catch { }
                }
                Record("중앙 Update 실패: " + ex.Message);
                if (!automatic)
                    MessageBox.Show(this, ex.Message, "중앙 Update 실패");
            }
            finally
            {
                if (cache != null) try { File.Delete(cache); } catch { }
                busy = false; RefreshStatus(); PublishStatus();
                if (lastReceipt != null && DeploymentFiles.ValidId(lastReceipt.Id))
                {
                    watchLabel.Text = "배포 " + lastReceipt.Id.Substring(0, 8) + " / " + lastReceipt.Result + (lastReceipt.RunResult == null ? "" : " / " + lastReceipt.RunResult);
                    watchLabel.ForeColor = lastReceipt.Result == "Completed" ? Color.SeaGreen :
                        lastReceipt.Result == "Failed" || lastReceipt.Result == "Interrupted" || lastReceipt.Result == "CheckRequired" ? Color.Firebrick : Color.DarkOrange;
                }
            }
        }

        private RollbackCandidate SelectRollback(System.Collections.Generic.List<RollbackCandidate> candidates)
        {
            using (var dialog = new Form { Text = "Rollback - 이전 버전 선택", StartPosition = FormStartPosition.CenterParent,
                Size = new Size(790, 340), MinimumSize = new Size(670, 300), Font = Font, ShowInTaskbar = false })
            {
                var panel = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(14) };
                panel.RowStyles.Add(new RowStyle(SizeType.Absolute,36));
                panel.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                panel.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
                dialog.Controls.Add(panel);
                panel.Controls.Add(new Label { Text = "현재 버전과 SHA-256이 일치하는 이전 백업만 표시합니다.", Dock = DockStyle.Fill },0,0);
                var list = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false };
                foreach (var c in candidates) list.Items.Add(c);
                list.SelectedIndex = 0;
                panel.Controls.Add(list,0,1);
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
                var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, Size = new Size(100,36) };
                var select = new Button { Text = "선택", DialogResult = DialogResult.OK, Size = new Size(100,36) };
                buttons.Controls.Add(cancel); buttons.Controls.Add(select);
                panel.Controls.Add(buttons,0,2);
                dialog.CancelButton = cancel;
                return dialog.ShowDialog(this) == DialogResult.OK ? list.SelectedItem as RollbackCandidate : null;
            }
        }

        private async void RollbackPatch(object sender, EventArgs e)
        {
            if (busy) return;
            string exe = targetBox.Text;
            busy = true; RefreshStatus();
            try
            {
                var candidates = await Task.Run(() => launcher.FindRollbackCandidates(exe));
                if (candidates.Count == 0)
                {
                    Record("Rollback: 현재 버전과 일치하는 검증된 백업 없음");
                    MessageBox.Show(this,"호환되는 백업이 없습니다. 백업 위치, 현재 SW Version 및 파일 해시를 확인하세요.","Rollback");
                    return;
                }
                var selected = SelectRollback(candidates);
                if (selected == null) return;
                string prompt = "시험용 복사본의 이전 버전으로 복원합니다.\n검사 종료 및 설비 안전 상태를 확인하세요.\n\n"
                    + selected.Manifest.Target + " → " + selected.Manifest.Base + "\n"
                    + "백업: " + selected.Directory + "\n\n"
                    + (selected.Manifest.Type == "full" ? "Full EXE/DLL " + selected.Manifest.Files.Count + "개 (설정 유지, 전체 백업)" : string.Join(Environment.NewLine,selected.Manifest.Files.Select(f=>f.Path)))
                    + "\n\n현재 파일도 백업하고 Rollback 하시겠습니까?";
                if (MessageBox.Show(this,prompt,"Rollback 확인",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                Record("Rollback 시작: "+selected.Manifest.Target+" → "+selected.Manifest.Base);
                string backup = await Task.Run(() => launcher.Rollback(exe,selected));
                Record("Rollback 완료: "+selected.Manifest.Base+" / 버전·파일 해시 확인");
                Record("Rollback 전 Backup: "+backup);
                MessageBox.Show(this,"Rollback 및 해시 검증 완료. 자동 실행하지 않습니다.\n\nBackup: "+backup,"Rollback 완료");
            }
            catch (Exception ex)
            {
                Record("Rollback 실패: "+ex.Message);
                MessageBox.Show(this,ex.Message,"Rollback 실패",MessageBoxButtons.OK,MessageBoxIcon.Error);
            }
            finally { busy = false; RefreshStatus(); }
        }

        private async void RecoverPatch(object sender, EventArgs e)
        {
            if (busy || !PatchInstaller.HasPending(targetBox.Text)) return;
            string exe = targetBox.Text;
            busy = true; RefreshStatus();
            try
            {
                if (MessageBox.Show(this, "중단된 업데이트의 기존 백업으로 복구합니다. 검사 프로그램이 종료된 상태인지 확인하세요.",
                    "복구 확인", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                await Task.Run(() => launcher.Recover(exe));
                Record("중단된 업데이트 복구 완료 / 기존 버전 및 해시 확인");
            }
            catch (Exception ex)
            {
                Record("복구 실패: " + ex.Message);
                MessageBox.Show(this, ex.Message + "\n검사 재개 금지. 담당자 확인 필요.", "복구 실패");
            }
            finally { busy = false; RefreshStatus(); }
        }

        private bool CanAutoUpdate()
        {
            if (busy || !launcher.Ready || reportShare.Length == 0 || PatchInstaller.HasPending(targetBox.Text)) return false;
            try
            {
                string name = Path.GetFileName(Path.GetDirectoryName(targetBox.Text));
                if (!name.StartsWith("TEST_", StringComparison.OrdinalIgnoreCase) ||
                    name.IndexOf("_Backup_", StringComparison.OrdinalIgnoreCase) >= 0) return false;
                var state = launcher.GetStatus(targetBox.Text);
                return state == RunStatus.Ready || state == RunStatus.Running;
            }
            catch { return false; }
        }

        private void RefreshStatus()
        {
            // A long-running Helper RPC must not block the UI or the 5-second SMB report timer.
            bool ready = launcher.Ready;
            RunStatus state = busy ? RunStatus.Ambiguous : launcher.GetStatus(targetBox.Text);
            ready = launcher.Ready;
            if (!ready && !busy && autoUpdate.Checked) { autoUpdate.Checked = false; autoRun.Checked = false; }
            prepare.Enabled = !busy && !ready;
            prepare.Text = ready ? "관리자 준비 완료" : "설치 / 관리자 준비";
            bool pending = PatchInstaller.HasPending(targetBox.Text);
            bool testTarget = false;
            try { string name = Path.GetFileName(Path.GetDirectoryName(targetBox.Text)); testTarget = name.StartsWith("TEST_", StringComparison.OrdinalIgnoreCase) && name.IndexOf("_Backup_", StringComparison.OrdinalIgnoreCase) < 0; } catch { }
            browse.Enabled = !busy;
            run.Enabled = !busy && ready && !pending && state == RunStatus.Ready;
            update.Enabled = !busy && ready && !pending && testTarget && state == RunStatus.Ready;
            rollback.Enabled = !busy && ready && !pending && testTarget && state == RunStatus.Ready;
            receive.Enabled = update.Enabled && reportShare.Length != 0;
            autoUpdate.Enabled = !busy && ready && testTarget && reportShare.Length != 0;
            autoRun.Enabled = autoUpdate.Enabled && autoUpdate.Checked && !pending;
            recover.Enabled = !busy && ready && pending && testTarget && state == RunStatus.Ready;
            status.Text = "상태: " + (busy ? "작업 중" : pending ? "복구 필요" : state == RunStatus.Ready ? "실행 대기" : state == RunStatus.Running ? "실행 중" : state == RunStatus.Missing ? "파일 없음" : "중복/확인 불가");
            status.ForeColor = !pending && (state == RunStatus.Ready || state == RunStatus.Running) ? Color.SeaGreen : Color.Firebrick;
            string currentVersion = launcher.GetFileVersion(targetBox.Text);
            reportVersion = busy ? "-" : currentVersion;
            reportState = busy ? "Busy" : pending ? "RecoveryRequired" : state.ToString();
            version.Text = "SW Version: " + currentVersion;
        }

        private void ConfigureReporting(object sender, EventArgs e)
        {
            if (busy) { MessageBox.Show(this, "현재 작업이 끝난 뒤 설정하세요."); return; }
            using (var dialog = new Form { Text = "중앙 상태 보고 설정 (시험용)", Font = Font, StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(590, 175), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false })
            {
                var label = new Label { Left = 16, Top = 15, Width = 558, Height = 48,
                    Text = "PC 이름: " + Environment.MachineName + "\n승인된 상태 공유 폴더 UNC 경로 (빈칸: 보고 OFF)" };
                var box = new TextBox { Left = 16, Top = 68, Width = 558, Text = reportShare };
                var save = new Button { Left = 360, Top = 113, Width = 100, Height = 36, Text = "저장" };
                var cancel = new Button { Left = 470, Top = 113, Width = 104, Height = 36, Text = "취소", DialogResult = DialogResult.Cancel };
                dialog.Controls.AddRange(new Control[] { label, box, save, cancel });
                dialog.AcceptButton = save; dialog.CancelButton = cancel;
                save.Click += (s, a) =>
                {
                    try { reporter.SaveShare(box.Text); reportShare = reporter.LoadShare(); dialog.DialogResult = DialogResult.OK; }
                    catch (Exception ex) { MessageBox.Show(dialog, ex.Message, "설정 실패"); }
                };
                if (ShowLocalDialog(dialog) != DialogResult.OK) return;
            }
            ResetWatch(); RefreshStatus();
            reportLabel.Text = reportShare.Length == 0 ? "중앙 보고 OFF" : "중앙 보고 연결 대기";
            reportTip.SetToolTip(reportLabel, "");
            PublishStatus();
        }

        private async void PublishStatus()
        {
            if (closed || reporting || reportShare.Length == 0) return;
            string share = reportShare;
            var snapshot = new PcStatus { Pc = Environment.MachineName, Utc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                SwVersion = reportVersion, State = reportState, AutoUpdate = autoUpdate.Checked, AutoRun = autoRun.Checked,
                TargetVersion = lastReceipt == null ? null : lastReceipt.TargetVersion,
                DeployDetail = lastReceipt == null ? null : lastReceipt.Detail,
                RunResult = lastReceipt == null ? null : lastReceipt.RunResult,
                DeployId = lastReceipt == null ? null : lastReceipt.Id,
                DeployResult = lastReceipt == null ? null : lastReceipt.Result };
            reporting = true;
            reportLabel.Text = "중앙 보고 전송 중";
            try
            {
                await Task.Run(() => reporter.Publish(share, snapshot));
                if (!closed && reportShare == share) { reportLabel.Text = "중앙 보고 OK (" + DateTime.Now.ToString("HH:mm:ss") + ")"; reportTip.SetToolTip(reportLabel, share); lastReportError = null; }
            }
            catch (Exception ex)
            {
                if (!closed && reportShare == share) { reportLabel.Text = "중앙 보고 실패 (마우스로 상세 확인)"; reportTip.SetToolTip(reportLabel, ex.Message); if (lastReportError != ex.Message) { lastReportError = ex.Message; Record("중앙 보고 실패: " + ex.Message); } }
            }
            finally
            {
                reporting = false;
            }
        }

        private static string LimitDetail(string message)
        { return message == null || message.Length <= 500 ? message : message.Substring(0, 500); }

        private void Record(string message)
        {
            log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + message + Environment.NewLine);
            try { settings.Log(message); }
            catch (Exception ex) { log.AppendText("로그 파일 저장 실패: " + ex.Message + Environment.NewLine); }
        }
    }
}
