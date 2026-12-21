using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Forms;
using ActRO.Monitoring;

namespace ActRO.CentralManager
{
    internal sealed class MainForm : Form
    {
        private readonly DataGridView grid = new DataGridView();
        private readonly Label summary = new Label();
        private readonly Button add = new Button(), remove = new Button(), refresh = new Button();
        private readonly Timer timer = new Timer();
        private readonly List<Endpoint> endpoints = new List<Endpoint>();
        private readonly Dictionary<Endpoint, DataGridViewRow> rows = new Dictionary<Endpoint, DataGridViewRow>();
        private readonly Dictionary<Endpoint, DateTime> inFlight = new Dictionary<Endpoint, DateTime>();
        private readonly string config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ActRO", "CentralManager", "endpoints.json");
        private bool closed, settingsOk = true, deploying;
        private readonly Button deploy = new Button(), historyButton = new Button(), selectFailed = new Button();
        private readonly Label deploySummary = new Label();
        private readonly List<HistoryEntry> history = new List<HistoryEntry>();
        private readonly Dictionary<Endpoint, MonitorResult> live = new Dictionary<Endpoint, MonitorResult>();
        private bool historyOk = true;
        private string HistoryPath { get { return Path.Combine(Path.GetDirectoryName(config), "deployment-history.json"); } }
        private string LatestId { get { return history.Count == 0 ? null : history[history.Count - 1].Id; } }

        internal MainForm()
        {
            Text = "ActRO Central Update Manager | Phase 2.5 TEST";
            Font = new Font("Malgun Gothic", 10F);
            ClientSize = new Size(1450, 650); MinimumSize = new Size(1240, 500);
            StartPosition = FormStartPosition.CenterScreen; BackColor = Color.White;
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(20) };
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            Controls.Add(panel);
            panel.Controls.Add(new Label { Text = "CS-HEAD Central Update Manager", Dock = DockStyle.Fill, Font = new Font(Font.FontFamily, 20, FontStyle.Bold), ForeColor = Color.FromArgb(0,77,147) });
            summary.Dock = DockStyle.Fill; panel.Controls.Add(summary);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            add.Text = "PC 등록"; add.Size = new Size(125, 38); add.Click += AddEndpoint;
            add.BackColor = Color.FromArgb(0,87,166); add.ForeColor = Color.White; add.FlatStyle = FlatStyle.Flat;
            remove.Text = "선택 삭제"; remove.Size = new Size(125, 38); remove.Click += RemoveEndpoint;
            refresh.Text = "새로 고침"; refresh.Size = new Size(125, 38); refresh.Click += (s,e) => Poll();
            deploy.Text = "선택 PC 배포"; deploy.Size = new Size(150, 38); deploy.Click += DeploySelected;
            historyButton.Text = "배포 이력 / CSV"; historyButton.Size = new Size(155, 38); historyButton.Click += ShowHistory;
            selectFailed.Text = "실패 PC 선택"; selectFailed.Size = new Size(145, 38); selectFailed.Click += SelectFailures;
            actions.Controls.AddRange(new Control[]{add, remove, refresh, deploy, historyButton, selectFailed});
            panel.Controls.Add(actions);
            deploySummary.Dock = DockStyle.Fill; panel.Controls.Add(deploySummary);
            grid.Dock = DockStyle.Fill; grid.ReadOnly = true; grid.AllowUserToAddRows = false; grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false; grid.RowHeadersVisible = false; grid.MultiSelect = true;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; grid.BackgroundColor = Color.White;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill; grid.RowTemplate.Height = 34;
            AddColumn("Site / 설비", 90); AddColumn("PC 이름", 100); AddColumn("공유 폴더", 185); AddColumn("연결", 85);
            AddColumn("SW Version", 90); AddColumn("Launcher 상태", 110); AddColumn("최근 보고", 85); AddColumn("상세 / 배포 ID", 155); AddColumn("배포 상태", 130); AddColumn("목표 Version", 100); AddColumn("자동 Run", 115);
            panel.Controls.Add(grid);
            panel.Controls.Add(new Label { Text = "TEST 배포 / Launcher 자동 감지 10초 / 서명된 중앙 승인 / 자동 Update 선택 / 자동 Run 별도 선택 / 설비 분리 TEST", Dock = DockStyle.Fill, ForeColor = Color.DimGray });
            LoadHistory();
            LoadEndpoints();
            timer.Interval = 5000; timer.Tick += (s,e) => Poll();
            Shown += (s,e) => { timer.Start(); Poll(); };
            FormClosing += (s,e) => { if (deploying) e.Cancel = true; };
            FormClosed += (s,e) => { closed = true; timer.Stop(); timer.Dispose(); };
            UpdateSummary();
        }

        private void AddColumn(string title, float weight)
        {
            var c = new DataGridViewTextBoxColumn { HeaderText = title, FillWeight = weight, MinimumWidth = 68, SortMode = DataGridViewColumnSortMode.NotSortable };
            grid.Columns.Add(c);
        }

        private void LoadEndpoints()
        {
            try
            {
                if (!File.Exists(config)) return;
                var list = MonitoringFiles.Read<List<Endpoint>>(config, 262144);
                if (list == null || list.Count > 20) throw new InvalidDataException("등록 목록 오류 (최대 20대)");
                var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var endpoint in list)
                {
                    endpoint.Validate();
                    if (!unique.Add(endpoint.Key)) throw new InvalidDataException("중복 등록");
                }
                foreach (var endpoint in list) Insert(endpoint);
            }
            catch (Exception ex)
            {
                settingsOk = false; add.Enabled = remove.Enabled = false;
                MessageBox.Show(this, "등록 목록을 읽지 못했습니다. 파일 보존을 위해 등록/삭제를 막습니다.\n" + config + "\n" + ex.Message);
            }
        }

        private void SaveEndpoints(List<Endpoint> list)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(config));
            MonitoringFiles.WriteAtomic(config, list);
        }

        private void Insert(Endpoint endpoint)
        {
            endpoints.Add(endpoint);
            int idx = grid.Rows.Add(endpoint.Site, endpoint.Pc, endpoint.Share, "대기", "-", "-", "-", "", "-");
            rows.Add(endpoint, grid.Rows[idx]);
        }

        private void AddEndpoint(object sender, EventArgs e)
        {
            if (!settingsOk || deploying) return;
            if (endpoints.Count >= 20) { MessageBox.Show(this, "이번 시험 버전은 최대 20대입니다."); return; }
            using (var dialog = new Form { Text = "시험 PC 등록", Font = Font, StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(620, 230), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false })
            {
                dialog.Controls.Add(new Label { Left = 15, Top = 20, Width = 115, Text = "Site / 설비" });
                dialog.Controls.Add(new Label { Left = 15, Top = 65, Width = 115, Text = "PC 이름" });
                dialog.Controls.Add(new Label { Left = 15, Top = 110, Width = 115, Text = "공유 폴더" });
                var site = new TextBox { Left = 136, Top = 17, Width = 465, Text = "ActRO 연구소", MaxLength = 60 };
                var machine = new TextBox { Left = 136, Top = 62, Width = 465, MaxLength = 63 };
                var share = new TextBox { Left = 136, Top = 107, Width = 465, MaxLength = 220 };
                dialog.Controls.AddRange(new Control[] { site, machine, share });
                dialog.Controls.Add(new Label { Left = 136, Top = 139, Width = 465, Text = @"예: \\OFFICE-PC\ActRO_Update (Launcher의 동일 경로)" });
                var ok = new Button { Left = 385, Top = 176, Width = 100, Height = 36, Text = "등록" };
                var cancel = new Button { Left = 500, Top = 176, Width = 100, Height = 36, Text = "취소", DialogResult = DialogResult.Cancel };
                dialog.Controls.AddRange(new Control[] { ok, cancel }); dialog.AcceptButton = ok; dialog.CancelButton = cancel;
                ok.Click += (s,a) =>
                {
                    try
                    {
                        var ep = new Endpoint { Site = site.Text, Pc = machine.Text, Share = share.Text }; ep.Validate();
                        if (endpoints.Any(x => string.Equals(x.Key, ep.Key, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("이미 등록된 PC/공유 폴더입니다.");
                        var updated = endpoints.Concat(new[] { ep }).ToList(); SaveEndpoints(updated); Insert(ep);
                        dialog.DialogResult = DialogResult.OK;
                    }
                    catch (Exception ex) { MessageBox.Show(dialog, ex.Message, "등록 실패"); }
                };
                dialog.ShowDialog(this);
            }
            Poll();
        }

        private void RemoveEndpoint(object sender, EventArgs e)
        {
            if (!settingsOk || deploying || grid.SelectedRows.Count != 1) return;
            var row = grid.SelectedRows[0];
            var endpoint = rows.FirstOrDefault(x => x.Value == row).Key;
            if (endpoint == null || MessageBox.Show(this, "등록만 삭제합니다. 원격 파일은 변경하지 않습니다.", "등록 삭제",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try
            {
                SaveEndpoints(endpoints.Where(x => x != endpoint).ToList());
                endpoints.Remove(endpoint); live.Remove(endpoint); rows.Remove(endpoint); grid.Rows.Remove(row); UpdateSummary();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "삭제 실패"); }
        }

        private async void DeploySelected(object sender, EventArgs e)
        {
            if (deploying || !settingsOk || !historyOk) return;
            var selected = endpoints.Where(ep => rows[ep].Selected).ToList();
            if (selected.Count == 0) { MessageBox.Show(this, "대상 PC를 선택하세요 (Ctrl / Shift 다중 선택)."); return; }
            if (selected.Any(ep => Convert.ToString(rows[ep].Cells[3].Value) != "Online"))
            { MessageBox.Show(this, "Online PC만 선택하세요."); return; }
            using (var dlg = new OpenFileDialog { Filter = "시험용 서명 ZIP|*.zip", CheckFileExists = true })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                PackageHeader header;
                try { header = PackageHeader.Read(dlg.FileName); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "서명 ZIP 확인 실패"); return; }
                if (selected.Any(ep => Convert.ToString(rows[ep].Cells[4].Value) != header.Base ||
                    (Convert.ToString(rows[ep].Cells[5].Value) != "Ready" && Convert.ToString(rows[ep].Cells[5].Value) != "Running")))
                { MessageBox.Show(this, "모든 대상이 Ready/Running이고 ZIP 기준 버전과 일치해야 합니다."); return; }
                if (history.Count + selected.Count > DeploymentHistory.MaxEntries)
                { MessageBox.Show(this, "배포 이력 최대 2000건 도달. CSV 보관 및 관리자 점검 필요."); return; }
                var runApproved = new HashSet<Endpoint>(selected.Where(ep => live.ContainsKey(ep) && live[ep].Connection == "Online" && live[ep].AutoRun == true));
                if (MessageBox.Show(this, "시험용 중앙 배포 승인: " + header.Base + " → " + header.Target + "\n대상: " +
                    string.Join(", ", selected.Select(ep => ep.Pc)) +
                    "\n자동 Run 허용 대상: " + (runApproved.Count == 0 ? "없음" : string.Join(", ", runApproved.Select(ep => ep.Pc))) +
                    "\n자동 Update ON: 정상 종료 후 설치. 자동 Run ON: 설치 검증 후 검사 프로그램 자동 실행." +
                    "\n실제 설비와 분리된 TEST 복사본인지 확인하세요. 기존 대기 요청은 교체됩니다.",
                    "배포 확인", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                deploying = true; deploy.Enabled = add.Enabled = remove.Enabled = false;
                var path = dlg.FileName;
                var id = Guid.NewGuid().ToString("N");
                var created = selected.Select(ep => new HistoryEntry { Id=id, Key=ep.Key, Pc=ep.Pc, Site=ep.Site,
                    CreatedUtc=DeploymentHistory.Now(), Base=header.Base, Target=header.Target,
                    InitialVersion=Convert.ToString(rows[ep].Cells[4].Value), RunAuthorized=runApproved.Contains(ep), State="Preparing" }).ToList();
                history.AddRange(created);
                try
                {
                    if (!SaveHistory()) throw new IOException("배포 이력 저장 실패: 요청 생성 중단");
                    UpdateSummary();
                    var report = await Task.Run(() =>
                    {
                        var results = new Dictionary<Endpoint, Tuple<string, string>>();
                        long size = header.Size;
                        foreach (var group in selected.GroupBy(ep => ep.Share, StringComparer.OrdinalIgnoreCase))
                        {
                            string target = DeploymentFiles.ZipPath(group.Key, id), temp = target + ".tmp";
                            string hash;
                            try
                            {
                                hash = DeploymentFiles.CopyNew(path, temp, size);
                                if (hash != header.Hash) throw new InvalidDataException("승인 이후 ZIP 변경");
                                File.Move(temp, target);
                            }
                            catch (Exception ex)
                            {
                                foreach (var ep in group) results[ep] = Tuple.Create("TransferFailed", ex.Message);
                                continue;
                            }
                            finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
                            foreach (var ep in group)
                            {
                                try
                                {
                                    var request = new DeploymentRequest { Id=id, Pc=ep.Pc,
                                        Utc=DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture), Size=size, Sha256=hash, AllowAutoRun=runApproved.Contains(ep) };
                                    request.Sign();
                                    MonitoringFiles.WriteAtomic(DeploymentFiles.RequestPath(ep.Share, ep.Pc), request);
                                    results[ep] = Tuple.Create("Requested", "요청 등록");
                                }
                                catch (Exception ex) { results[ep] = Tuple.Create("RequestFailed", ex.Message); }
                            }
                        }
                        return results;
                    });
                    foreach (var entry in created)
                    {
                        var ep = selected.First(x => x.Key == entry.Key);
                        var result = report[ep];

                        if (entry.State == "Preparing")
                        {
                            entry.State = result.Item1;
                            entry.Detail = DeploymentHistory.Short(result.Item2);
                            entry.UpdatedUtc = DeploymentHistory.Now();
                        }
                    }
                    SaveHistory(); UpdateSummary();
                    if (!closed) MessageBox.Show(this, "배포 ID: " + id.Substring(0,8) + "\n" +
                        string.Join(Environment.NewLine, report.Select(x => x.Key.Pc + ": " + x.Value.Item1 + " / " + x.Value.Item2)) +
                        "\n설치 결과는 Launcher 보고에서 확인하세요.", "배포 전송 결과");
                }
                catch (Exception ex) { if (!closed) MessageBox.Show(this, ex.Message, "배포 실패"); }
                finally { deploying = false; if (!closed) { add.Enabled = remove.Enabled = settingsOk; deploy.Enabled = settingsOk && historyOk; } }
            }
        }

        private void Poll()
        {
            foreach (var endpoint in endpoints.ToArray())
            {
                DateTime started;
                if (inFlight.TryGetValue(endpoint, out started))
                {
                    if ((DateTime.UtcNow - started).TotalSeconds > 10)
                        SetResult(endpoint, MonitorResult.Failure("Timeout", "공유 응답 지연 / 연결 확인"));
                    continue;
                }
                // One outstanding SMB read per endpoint; no new worker queue while a read is stuck.
                // Removed entries still count until the read completes.
                if (inFlight.Count < 20) ReadAsync(endpoint);
                else SetResult(endpoint, MonitorResult.Failure("대기", "기존 공유 조회 완료 대기"));
            }
            UpdateSummary();
        }

        private async void ReadAsync(Endpoint endpoint)
        {
            inFlight.Add(endpoint, DateTime.UtcNow);
            MonitorResult result;
            try { result = await Task.Run(() => MonitorResult.Read(endpoint)); }
            catch (Exception ex) { result = MonitorResult.Failure("Error", ex.GetType().Name); }
            inFlight.Remove(endpoint);
            if (!closed && rows.ContainsKey(endpoint)) { SetResult(endpoint, result); UpdateSummary(); }
        }

        private void SetResult(Endpoint endpoint, MonitorResult result)
        {
            DataGridViewRow row;
            if (!rows.TryGetValue(endpoint, out row)) return;
            row.Cells[3].Value = result.Connection; row.Cells[4].Value = result.Version;
            row.Cells[5].Value = result.State; row.Cells[6].Value = result.ReportTime; row.Cells[7].Value = result.Detail;
            row.Cells[8].Value = result.DeployState ?? "-";
            live[endpoint] = result;
            Observe(endpoint, result);
            var latest = history.LastOrDefault(h => string.Equals(h.Key, endpoint.Key, StringComparison.OrdinalIgnoreCase));
            row.Cells[9].Value = latest == null ? "-" : latest.Target;
            row.Cells[9].Style.ForeColor = latest != null && result.Version == latest.Target ? Color.SeaGreen : Color.DimGray;
            row.Cells[10].Value = (result.AutoRun.HasValue ? (result.AutoRun.Value ? "ON" : "OFF") : "-") +
                (result.RunResult == null ? "" : " / " + result.RunResult);
            row.Cells[10].ToolTipText = result.RunResult + " / " + result.DeployDetail;
            row.Cells[8].ToolTipText = (result.DeployState ?? "-") + " / " + result.Detail + (result.DeployDetail == null ? "" : "\n" + result.DeployDetail) +
                "\n배포 결과는 요청 처리 이력이며 현재 SW Version과 별도입니다.";
            row.Cells[8].Style.ForeColor = result.DeployState == "Completed" ? Color.SeaGreen :
                result.DeployState == "Failed" || result.DeployState == "Interrupted" || result.DeployState == "CheckRequired" ? Color.Firebrick :
                result.DeployState == "Pending" || result.DeployState == "WaitingReady" || result.DeployState == "AwaitingApproval" || result.DeployState == "Stopping" ? Color.DarkOrange : Color.Black;
            row.Cells[3].Style.ForeColor = result.Connection == "Online" ? Color.SeaGreen : Color.Firebrick;
        }

        private void LoadHistory()
        {
            try
            {
                if (!File.Exists(HistoryPath)) return;
                var entries = MonitoringFiles.Read<List<HistoryEntry>>(HistoryPath, DeploymentHistory.Limit);
                if (entries == null || entries.Count > DeploymentHistory.MaxEntries ||
                    entries.Any(e => e == null || !DeploymentFiles.ValidId(e.Id) || string.IsNullOrEmpty(e.Key)))
                    throw new InvalidDataException("배포 이력 형식 오류");
                history.AddRange(entries);
            }
            catch (Exception ex)
            {
                historyOk = false; deploy.Enabled = false;
                MessageBox.Show(this, "배포 이력 로드 실패 (원본 유지): " + ex.Message);
            }
        }

        private bool SaveHistory()
        {
            if (!historyOk) return false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath));
                MonitoringFiles.WriteAtomic(HistoryPath, history);
                return true;
            }
            catch (Exception ex)
            {
                historyOk = false; deploy.Enabled = false;
                deploySummary.Text = "배포 이력 저장 실패 / 신규 배포 차단: " + ex.Message;
                return false;
            }
        }

        private void Observe(Endpoint ep, MonitorResult result)
        {
            if (!historyOk || result.Connection != "Online" || result.DeployId == null) return;
            var entry = history.LastOrDefault(h => h.Id == result.DeployId &&
                string.Equals(h.Key, ep.Key, StringComparison.OrdinalIgnoreCase));
            if (entry == null) return;
            // Never replace historical completion with a later rollback/current version.
            if (entry.Final)
            {
                if (entry.State != "Completed" || entry.RunResult != "Starting" ||
                    result.RunResult == null || result.RunResult == "Starting") return;
                entry.RunResult = result.RunResult;
                entry.Detail = DeploymentHistory.Short(result.DeployDetail);
            }
            else
            {
                string state = result.DeployState;
                if (state == "Completed" && (result.State == "Busy" || result.RunResult == "Starting")) return;
                if (state == "Completed" && (result.Version != entry.Target ||
                    (result.TargetVersion != null && result.TargetVersion != entry.Target))) state = "CheckRequired";
                string observed = result.Version == "-" ? entry.ObservedVersion : result.Version;
                string detail = DeploymentHistory.Short(result.DeployDetail);
                if (state == "CheckRequired" && result.DeployState == "Completed") detail = "완료 보고와 현재/목표 버전 불일치";
                if (entry.State == state && entry.ObservedVersion == observed &&
                    entry.RunResult == result.RunResult && entry.Detail == detail) return;
                entry.State = state; entry.ObservedVersion = observed;
                entry.RunResult = result.RunResult; entry.Detail = detail;
            }
            entry.UpdatedUtc = DeploymentHistory.Now(); SaveHistory();
        }

        private void SelectFailures(object sender, EventArgs e)
        {
            if (deploying) return;
            grid.ClearSelection();
            foreach (var ep in endpoints)
                if (history.Any(h => h.Id == LatestId && h.Key == ep.Key && h.Failed) &&
                    Convert.ToString(rows[ep].Cells[3].Value) == "Online")
                    rows[ep].Selected = true;
            if (grid.SelectedRows.Count == 0) MessageBox.Show(this, "최근 배포의 Online 실패 PC가 없습니다.");
            else MessageBox.Show(this, "실패 PC 선택 완료. 현재 버전 및 복구 상태 확인 후 선택 PC 배포에서 해당 기준 ZIP을 선택하세요. 자동 재시도는 하지 않습니다.");
        }

        private void ShowHistory(object sender, EventArgs e)
        {
            using (var dialog = new Form { Text = "중앙 배포 이력 (수신된 보고 기준)", Width=1300, Height=600,
                StartPosition=FormStartPosition.CenterParent, Font=Font })
            {
                var table = new DataGridView { Dock=DockStyle.Fill, ReadOnly=true, AllowUserToAddRows=false,
                    AllowUserToDeleteRows=false, AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.DisplayedCells };
                foreach (string title in new[] {"UTC","배포 ID","Site","PC","기준","목표","배포 전 버전","보고 버전","결과","Run 허용","자동 Run","상세"})
                    table.Columns.Add(title,title);
                var snapshot = history.AsEnumerable().Reverse().Select(h => h.Snapshot()).ToArray();
                foreach (var h in snapshot)
                    table.Rows.Add(h.CreatedUtc,h.Id,h.Site,h.Pc,h.Base,h.Target,h.InitialVersion,h.ObservedVersion,h.State,h.RunAuthorized ? "ON" : "OFF",h.RunResult,h.Detail);
                var export = new Button { Text="CSV 저장", Dock=DockStyle.Bottom, Height=42 };
                export.Click += (s,a) =>
                {
                    using (var save = new SaveFileDialog { Filter="CSV|*.csv", FileName="DeploymentHistory.csv" })
                        if (save.ShowDialog(dialog)==DialogResult.OK)
                            try { DeploymentHistory.Export(save.FileName, snapshot); }
                            catch (Exception ex) { MessageBox.Show(dialog, ex.Message, "CSV 저장 실패"); }
                };
                dialog.Controls.Add(table); dialog.Controls.Add(export); dialog.ShowDialog(this);
            }
        }

        private void UpdateSummary()
        {
            int online = rows.Values.Count(r => Convert.ToString(r.Cells[3].Value) == "Online");
            summary.Text = "등록 PC " + endpoints.Count + "대     Online " + online + "대     미확인/오프라인 " + (endpoints.Count - online) + "대";
            var batch = history.Where(h => h.Id == LatestId).ToArray();
            int complete = batch.Count(h => h.State == "Completed"), failed = batch.Count(h => h.Failed);
            deploySummary.Text = !historyOk ? "배포 이력 저장 오류 / 신규 배포 차단" : batch.Length == 0 ? "배포 이력 없음" :
                "최근 배포 " + LatestId.Substring(0,8) + " / 목표 " + batch[0].Target +
                " / 완료 " + complete + " / 실패 " + failed + " / 미확인 " + (batch.Length - complete - failed) +
                " / 완료율 " + (complete * 100 / batch.Length) + "% / Run 확인 " +
                batch.Count(h => h.RunResult == "RunFailed" || h.RunResult == "RunCheckRequired");
        }
    }
}
