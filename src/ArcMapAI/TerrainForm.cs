using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ArcMapAI
{
    internal sealed class TerrainForm : Form
    {
        private readonly TextBox _source = new TextBox();
        private readonly TextBox _reference = new TextBox();
        private readonly TextBox _destination = new TextBox();
        private readonly ComboBox _style = new ComboBox();
        private readonly ComboBox _labels = new ComboBox();
        private readonly Label _status = new Label();
        private readonly Button _run = new Button();
        internal string ResultPath { get; private set; }
        internal string LabelNote { get; private set; }

        public TerrainForm()
        {
            Text = "地形复刻";
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(676, 350);
            MinimumSize = new Size(610, 390);
            ShowInTaskbar = false;
            BackColor = Color.White;
            TableLayoutPanel grid = new TableLayoutPanel {
                ColumnCount = 3, RowCount = 8, Dock = DockStyle.Fill, Padding = new Padding(14)
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
            for (int i = 0; i < 6; i++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            Controls.Add(grid);
            Label intro = new Label {
                Text = "独立生成可编辑 MXD、PNG 和两组等高线。全程在本机处理，保留当前地图。",
                Dock = DockStyle.Fill, ForeColor = Color.FromArgb(24, 87, 164),
                TextAlign = ContentAlignment.MiddleLeft
            };
            grid.Controls.Add(intro, 0, 0);
            grid.SetColumnSpan(intro, 3);
            AddPath(grid, 1, "高程数据", _source, "DEM|*.zip;*.tif;*.tiff;hdr.adf");
            AddPath(grid, 2, "截图（可选）", _reference, "ArcMap 截图|*.png;*.jpg;*.jpeg");
            AddChoice(grid, 3, "地形样式", _style, new[] {
                "自动识别示例数据", "紫绿山谷 · 细等高线和青色主线", "浅青省域 · 青色和紫色等高线"
            });
            AddChoice(grid, 4, "沿线标注", _labels, new[] {
                "线编号（与截图一致，不代表海拔）", "真实高程（Contour 字段）", "关闭标注"
            });
            AddPath(grid, 5, "新输出目录", _destination, null);
            _status.Dock = DockStyle.Fill;
            _status.UseMnemonic = false;
            _status.ForeColor = Color.DimGray;
            _status.Text = "支持 DEM 压缩包、GeoTIFF 或 Grid 的 hdr.adf。截图须包含左侧完整的 20 级色块。" +
                "留空时采用预设配色。大型栅格可能需要几分钟。";
            grid.Controls.Add(_status, 0, 6);
            grid.SetColumnSpan(_status, 3);
            FlowLayoutPanel buttons = new FlowLayoutPanel {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Margin = Padding.Empty
            };
            _run.Text = "生成地形图";
            _run.Size = new Size(114, 32);
            _run.FlatStyle = FlatStyle.Flat;
            _run.BackColor = Color.FromArgb(42, 111, 219);
            _run.ForeColor = Color.White;
            _run.Click += delegate { Run(); };
            Button cancel = new Button { Text = "关闭", Size = new Size(78, 32), DialogResult = DialogResult.Cancel };
            buttons.Controls.AddRange(new Control[] { _run, cancel });
            grid.Controls.Add(buttons, 0, 7);
            grid.SetColumnSpan(buttons, 3);
            CancelButton = cancel;
            AcceptButton = _run;
        }

        private static void AddChoice(TableLayoutPanel grid, int row, string caption, ComboBox choice, string[] options)
        {
            AddField(grid, row, caption, choice);
            choice.DropDownStyle = ComboBoxStyle.DropDownList;
            choice.Items.AddRange(options);
            choice.SelectedIndex = 0;
            grid.SetColumnSpan(choice, 2);
        }

        private static void AddField(TableLayoutPanel grid, int row, string caption, Control control)
        {
            grid.Controls.Add(new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
            control.AccessibleName = caption;
            control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            grid.Controls.Add(control, 1, row);
        }

        private static void AddPath(TableLayoutPanel grid, int row, string caption, TextBox box, string filter)
        {
            AddField(grid, row, caption, box);
            Button browse = new Button { Text = filter == null ? "选父目录" : "浏览…", Dock = DockStyle.Fill };
            grid.Controls.Add(browse, 2, row);
            browse.Click += delegate
            {
                if (filter == null)
                {
                    using (FolderBrowserDialog dialog = new FolderBrowserDialog { Description = "选择存放新地图的父目录" })
                        if (dialog.ShowDialog(grid) == DialogResult.OK)
                            box.Text = Path.Combine(dialog.SelectedPath, "Terrain_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                    return;
                }
                using (OpenFileDialog dialog = new OpenFileDialog { Filter = filter, RestoreDirectory = true })
                    if (dialog.ShowDialog(grid) == DialogResult.OK) box.Text = dialog.FileName;
            };
        }

        private void Run()
        {
            try
            {
                _run.Enabled = false;
                UseWaitCursor = true;
                ShowStage("准备地形图，处理过程中请保持 ArcMap 打开");
                Dictionary<string, object> args = new Dictionary<string, object> {
                    { "source_path", _source.Text.Trim().Trim('"') },
                    { "reference_path", _reference.Text.Trim().Trim('"') },
                    { "destination_directory", _destination.Text.Trim().Trim('"') },
                    { "profile", new[] { "auto", "valley", "province" }[_style.SelectedIndex] },
                    { "label_mode", new[] { "id", "elevation", "none" }[_labels.SelectedIndex] }
                };
                MapToolExecutor executor = new MapToolExecutor { TerrainProgress = ShowStage };
                Dictionary<string, object> result = (Dictionary<string, object>)executor.Execute("replicate_terrain", args);
                ResultPath = (string)result["mxd_path"];
                LabelNote = (string)result["label_note"];
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                _status.ForeColor = Color.Firebrick;
                _status.Text = ex.GetBaseException().Message;
            }
            finally { UseWaitCursor = false; _run.Enabled = true; }
        }

        private void ShowStage(string stage)
        {
            _status.ForeColor = Color.FromArgb(24, 87, 164);
            _status.Text = stage + "…";
            _status.Refresh();
        }
    }
}
