using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ActRO.PatchMaker
{
    internal sealed class MainForm : Form
    {
        private readonly TextBox oldPath = new TextBox(), newPath = new TextBox();
        private readonly Button compare = new Button(), create = new Button();
        private readonly Label version = new Label(), summary = new Label();
        private readonly ListView entries = new ListView();
        private readonly Button oldBrowse = new Button(), newBrowse = new Button();
        private readonly CheckBox fullMode = new CheckBox();
        private Comparison result;
        private bool busy;

        internal MainForm()
        {
            Text = "ActRO Patch Maker | Phase 1 - Test Only";
            Font = new Font("Malgun Gothic", 10);
            MinimumSize = new Size(800, 520);
            ClientSize = new Size(870, 570);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Padding = new Padding(20) };
            foreach (int height in new[] { 44, 48, 48, 32, 50, 28 })
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            Controls.Add(grid);
            grid.Controls.Add(new Label { Text = "CSH030Ex Patch Maker", Dock = DockStyle.Fill, Font = new Font(Font.FontFamily, 20, FontStyle.Bold), ForeColor = Color.FromArgb(0, 77, 147) });
            grid.Controls.Add(PathRow("이전 Release", oldPath, oldBrowse));
            grid.Controls.Add(PathRow("신규 Release", newPath, newBrowse));
            version.Text = "SW Version: -"; version.Dock = DockStyle.Fill; grid.Controls.Add(version);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            compare.Text = "파일 비교"; compare.Size = new Size(150, 38); compare.Click += Compare;
            create.Text = "서명 Patch 생성"; create.Size = new Size(190, 38); create.Enabled = false; create.Click += Create;
            create.BackColor = Color.FromArgb(0, 87, 166); create.ForeColor = Color.White; create.FlatStyle = FlatStyle.Flat;
            fullMode.Text = "Full (EXE/DLL 전체)";
            fullMode.AutoSize = true; fullMode.Margin = new Padding(16,10,0,0);
            fullMode.CheckedChanged += (s,e) =>
            {
                result = null; create.Enabled = false; entries.Items.Clear();
                version.Text = "SW Version: -"; summary.Text = "배포 모드 변경: 다시 비교하세요.";
                create.Text = fullMode.Checked ? "서명 Full 생성" : "서명 Patch 생성";
            };
            actions.Controls.Add(compare); actions.Controls.Add(create); actions.Controls.Add(fullMode); grid.Controls.Add(actions);
            summary.Text = "SHA-256 비교 결과"; summary.Dock = DockStyle.Fill; grid.Controls.Add(summary);
            entries.Dock = DockStyle.Fill; entries.View = View.Details; entries.FullRowSelect = true; entries.GridLines = true;
            entries.Columns.Add("구분", 120); entries.Columns.Add("파일 경로", 420); entries.Columns.Add("크기 (Bytes)", 150);
            grid.Controls.Add(entries);
            grid.Controls.Add(new Label { Text = "시험용 서명 ZIP (TrustedSigner.cer 및 연구소 개인 키 필요)", Dock = DockStyle.Fill, ForeColor = Color.Firebrick });
            FormClosing += (s,e) => { if(busy) e.Cancel = true; };
        }

        private Control PathRow(string label, TextBox box, Button button)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
            row.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
            box.ReadOnly = true; box.Dock = DockStyle.Fill; row.Controls.Add(box, 1, 0);
            button.Text = "찾아보기"; button.Dock = DockStyle.Fill;
            button.Click += (s,e) =>
            {
                using (var dlg = new FolderBrowserDialog { Description = label + " 선택" })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    box.Text = dlg.SelectedPath;
                    result = null; create.Enabled = false; entries.Items.Clear();
                    version.Text = "SW Version: -"; summary.Text = "다시 비교하세요.";
                }
            };
            row.Controls.Add(button, 2, 0);
            return row;
        }

        private void SetBusy(bool value)
        {
            busy = value;
            oldBrowse.Enabled = newBrowse.Enabled = compare.Enabled = fullMode.Enabled = !value;
            create.Enabled = !value && result != null && result.Review.Count == 0 && result.Manifest.Files.Count > 0;
            UseWaitCursor = value;
        }

        private async void Compare(object sender, EventArgs e)
        {
            if(busy) return;
            string previous = oldPath.Text, current = newPath.Text;
            bool full = fullMode.Checked;
            result = null; entries.Items.Clear(); version.Text = "SW Version: -"; summary.Text = "비교 중...";
            SetBusy(true);
            try
            {
                result = await Task.Run(() => PatchBuilder.Compare(previous, current, full));
                version.Text = "SW Version: " + result.Manifest.BaseVersion + " → " + result.Manifest.TargetVersion;
                long bytes = 0;
                foreach (var f in result.Manifest.Files)
                {
                    var row = new ListViewItem(new[] { full ? (f.BeforeSha256 == f.AfterSha256 ? "Full (동일)" : "Full (변경)") : "Patch", f.Path, f.Size.ToString("N0") });
                    row.ForeColor = Color.SeaGreen; entries.Items.Add(row); bytes += f.Size;
                }
                foreach (var f in result.Review)
                {
                    var row = new ListViewItem(new[] { "검토 필요", f, "-" });
                    row.ForeColor = Color.Firebrick; entries.Items.Add(row);
                }
                summary.Text = (full ? "Full 대상 " : "Patch 대상 ") + result.Manifest.Files.Count + "개 / " + bytes.ToString("N0")
                    + " bytes / 검토 필요 " + result.Review.Count + "개";
            }
            catch (Exception ex) { summary.Text = "비교 실패"; MessageBox.Show(this, ex.Message, "비교 실패", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally { SetBusy(false); }
        }

        private async void Create(object sender, EventArgs e)
        {
            if (busy || result == null || result.Review.Count != 0) return;
            using (var dlg = new SaveFileDialog { Filter = "ZIP 패키지|*.zip", AddExtension = true, DefaultExt = "zip",
                FileName = "TEST_SIGNED_CSH_" + (result.Manifest.Type == "full" ? "Full_" : "Patch_") + result.Manifest.BaseVersion + "_to_" + result.Manifest.TargetVersion + ".zip" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                Comparison reviewed = result;
                string target = dlg.FileName;
                SetBusy(true);
                try
                {
                    await Task.Run(() => PatchBuilder.Create(reviewed, target));
                    MessageBox.Show(this, "시험용 서명 ZIP 생성 완료: " + Path.GetFileName(target), "Patch Maker");
                }
                catch (Exception ex) { result = null; summary.Text = "생성 실패: 다시 비교하세요."; MessageBox.Show(this, ex.Message, "생성 실패", MessageBoxButtons.OK, MessageBoxIcon.Error); }
                finally { SetBusy(false); }
            }
        }
    }
}
