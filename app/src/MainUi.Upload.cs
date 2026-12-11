using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ZhubHub
{
    // ================= 配置上传 =================
    // 表单 → 标准 JSON → 浏览器预填 GitHub Issue（用户自己的账号提交）；
    // 仓库侧由 GitHub Action 自动校验收录，软件内不内置任何凭据。
    internal sealed partial class MainUi
    {
        // 均衡器曲线绘制（广场卡片 / 详情 / 上传预览共用）
        private static void DrawEqCurve(Canvas cv, double[] gains, bool big)
        {
            cv.Children.Clear();
            double w = cv.Width > 0 && !double.IsNaN(cv.Width) ? cv.Width : cv.ActualWidth;
            double h = cv.Height > 0 && !double.IsNaN(cv.Height) ? cv.Height : cv.ActualHeight;
            if (w < 40 || h < 20) return;
            double pad = big ? 14 : 6;
            double iw = w - pad * 2, ih = h - pad * 2;
            for (int li = 0; li < 3; li++)
            {
                var line = new Line();
                line.X1 = pad; line.X2 = w - pad;
                double y = pad + ih * li / 2.0;
                line.Y1 = y; line.Y2 = y;
                line.Stroke = new SolidColorBrush(li == 1 ? Color.FromRgb(0xD5, 0xDA, 0xE1) : Color.FromRgb(0xE9, 0xED, 0xF2));
                line.StrokeThickness = 1;
                cv.Children.Add(line);
            }
            var poly = new Polyline();
            poly.Stroke = new SolidColorBrush(CAccent);
            poly.StrokeThickness = big ? 2.5 : 2;
            poly.StrokeLineJoin = PenLineJoin.Round;
            for (int i = 0; i < 10; i++)
            {
                double x = pad + iw * i / 9.0;
                double g = Math.Max(-20, Math.Min(20, gains[i]));
                double y = pad + ih * (20 - g) / 40.0;
                poly.Points.Add(new Point(x, y));
                var dot = new Ellipse();
                double ds = big ? 7 : 4.5;
                dot.Width = ds; dot.Height = ds;
                dot.Fill = new SolidColorBrush(CAccent);
                Canvas.SetLeft(dot, x - ds / 2);
                Canvas.SetTop(dot, y - ds / 2);
                cv.Children.Add(dot);
            }
            cv.Children.Add(poly);
        }

        private void OpenPlazaUpload()
        {
            FrameworkElement panel;
            try
            {
                using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("pages.PlazaUpload.xaml"))
                {
                    if (s == null) { MessageBox.Show("缺少页面资源：pages.PlazaUpload.xaml"); return; }
                    panel = (FrameworkElement)System.Windows.Markup.XamlReader.Load(s);
                }
            }
            catch (Exception ex) { MessageBox.Show("上传面板打开失败：" + ex.Message); return; }

            Window dlg = GlassDialog(panel, "上传我的配置", 600, 560);

            var name = panel.FindName("upName") as TextBox;
            var author = panel.FindName("upAuthor") as TextBox;
            var desc = panel.FindName("upDesc") as TextBox;
            var tags = panel.FindName("upTags") as TextBox;
            var source = panel.FindName("upSource") as ComboBox;
            var curve = panel.FindName("upCurve") as Canvas;
            var err = panel.FindName("upErr") as TextBlock;
            var ok = panel.FindName("btnUploadOk") as Border;
            var cancel = panel.FindName("btnUploadCancel") as Border;
            if (name == null || source == null || ok == null) return;

            source.Items.Add("当前 EQ 曲线");
            foreach (string cn in _settings.CustomNames()) source.Items.Add(cn);
            source.SelectedIndex = 0;

            Func<double[]> picked = delegate
            {
                int i = source.SelectedIndex;
                if (i <= 0) return _settings.GetEq();
                string cn = source.SelectedItem as string;
                return cn != null && _settings.HasCustom(cn) ? _settings.GetCustomGains(cn) : _settings.GetEq();
            };
            Action redraw = delegate
            {
                if (curve == null) return;
                curve.Width = double.NaN;
                DrawEqCurve(curve, picked(), true);
            };
            source.SelectionChanged += delegate { redraw(); };
            if (curve != null) curve.SizeChanged += delegate { redraw(); };

            if (cancel != null) cancel.MouseLeftButtonUp += delegate { dlg.Close(); };
            ok.MouseLeftButtonUp += delegate
            {
                string n = (name.Text ?? "").Trim();
                if (n.Length == 0) { if (err != null) err.Text = "请先填写配置名称"; return; }
                var p = new PlazaPreset();
                p.Id = Guid.NewGuid().ToString("N").Substring(0, 8);
                p.Name = n;
                p.Author = (author.Text ?? "").Trim();
                if (p.Author.Length == 0) p.Author = "匿名";
                p.Desc = (desc.Text ?? "").Trim();
                p.Created = DateTime.Now.ToString("yyyy-MM-dd");
                p.Gains = picked();
                var tl = new List<string>();
                foreach (string t in (tags.Text ?? "").Split(new char[] { ',', '，', ' ', '、' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string tt = t.Trim();
                    if (tt.Length > 0 && tt.Length <= 12 && tl.Count < 4 && !tl.Contains(tt)) tl.Add(tt);
                }
                p.Tags = tl.ToArray();

                string json = Plaza.ToJson(p);
                string body = "请收录以下均衡器配置（由朱雀 Hub 自动生成，格式已校验）：\n\n```json\n" + json + "\n```\n";
                string url = Plaza.NewIssueUrl
                    + "?title=" + Uri.EscapeDataString("[preset] " + p.Name)
                    + "&body=" + Uri.EscapeDataString(body);
                try
                {
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                    ShowGameToast("已打开提交页，点 Submit 后约 1 分钟上架");
                    dlg.Close();
                }
                catch (Exception ex)
                {
                    if (err != null) err.Text = "打开浏览器失败：" + ex.Message;
                }
            };

            dlg.Show();
        }

        public void PreviewUpload(string path)
        {
            _previewNoSave = true;
            OpenPlazaUpload();
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            t.Tick += delegate
            {
                t.Stop();
                Window dlg = null;
                foreach (Window w in Application.Current.Windows)
                    if (w.Title == "上传我的配置") { dlg = w; break; }
                if (dlg != null)
                {
                    try { Shots.Capture(dlg, path); } catch { }
                    try { dlg.Close(); } catch { }
                }
                ForceClose();
            };
            t.Start();
        }
    }
}