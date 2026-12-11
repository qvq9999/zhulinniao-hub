using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ZhubHub
{
    // ================= 配置广场 =================
    // 右上角入口 → 玻璃弹窗：搜索/标签/卡片流/迷你曲线；一键添加或直接应用；
    // 索引走下载节点同款镜像通道，24 小时本地缓存兜底；支持本地 json 导入导出。
    internal sealed partial class MainUi
    {
        private bool _plazaNonModal;
        private List<PlazaPreset> _plazaAll = new List<PlazaPreset>();
        private string _plazaTag = "全部";
        private bool _plazaSortNew = true;
        private readonly HashSet<string> _plazaAdded = new HashSet<string>();
        private PlazaPreset _plazaDetail;

        private void OpenPlaza(string previewShot, bool demo)
        {
            FrameworkElement panel;
            try
            {
                using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("pages.Plaza.xaml"))
                {
                    if (s == null) { MessageBox.Show("缺少页面资源：pages.Plaza.xaml"); return; }
                    panel = (FrameworkElement)System.Windows.Markup.XamlReader.Load(s);
                }
            }
            catch (Exception ex) { MessageBox.Show("配置广场打开失败：" + ex.Message); return; }

            Window dlg = GlassDialog(panel, "配置广场", 820, 680);
            WirePlaza(panel, dlg, demo);

            if (previewShot != null)
            {
                dlg.Show();
                var shotTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                shotTimer.Tick += delegate
                {
                    shotTimer.Stop();
                    try { Shots.Capture(dlg, previewShot); } catch { }
                    try { dlg.Close(); } catch { }
                    ForceClose();
                };
                shotTimer.Start();
                return;
            }
            if (_plazaNonModal) { dlg.Show(); return; }
            dlg.ShowDialog();
        }

        private void WirePlaza(FrameworkElement panel, Window dlg, bool demo)
        {
            var search = panel.FindName("plazaSearch") as TextBox;
            var searchHint = panel.FindName("plazaSearchHint") as TextBlock;
            var tagsHost = panel.FindName("plazaTags") as WrapPanel;
            var cardsHost = panel.FindName("plazaCards") as WrapPanel;
            var empty = panel.FindName("plazaEmpty") as TextBlock;
            var status = panel.FindName("plazaStatus") as TextBlock;
            var sortNew = panel.FindName("segSortNew") as Border;
            var sortName = panel.FindName("segSortName") as Border;
            var sortNewText = panel.FindName("segSortNewText") as TextBlock;
            var sortNameText = panel.FindName("segSortNameText") as TextBlock;
            var refresh = panel.FindName("btnPlazaRefresh") as Border;
            var import = panel.FindName("btnPlazaImport") as Border;
            var upload = panel.FindName("btnPlazaUpload") as Border;
            var detail = panel.FindName("plazaDetail") as Grid;
            if (cardsHost == null || tagsHost == null) return;

            _plazaAll = new List<PlazaPreset>();
            _plazaTag = "全部";
            _plazaSortNew = true;
            _plazaDetail = null;

            Action rebuildCards = null;
            Action rebuildTags = null;
            Action<PlazaPreset, bool> addPreset = null;
            Action<PlazaPreset> showDetail = null;

            // ---- 迷你曲线 ----
            Action<Canvas, double[], bool> drawCurve = delegate(Canvas cv, double[] gains, bool big)
            {
                DrawEqCurve(cv, gains, big);
            };

            // ---- 添加 / 应用 ----
            addPreset = delegate(PlazaPreset p, bool apply)
            {
                string name = p.Name;
                int suffix = 2;
                while (_settings.HasCustom(name)) { name = p.Name + "·" + suffix; suffix++; }
                _settings.SaveCustom(name, p.Gains);
                _settings.Save();
                _plazaAdded.Add(p.Name);
                if (apply)
                {
                    LoadEqCustom(name);
                    ShowGameToast("已应用「" + name + "」");
                }
                else
                {
                    ShowGameToast("已添加「" + name + "」到我的曲线");
                }
                if (_currentPage == 2) SelectNav(2);   // 均衡器页开着就刷新我的曲线列表
                if (rebuildCards != null) rebuildCards();
                if (_plazaDetail != null && showDetail != null) showDetail(_plazaDetail);
            };

            // ---- 详情浮层 ----
            var detailName = panel.FindName("detailName") as TextBlock;
            var detailMeta = panel.FindName("detailMeta") as TextBlock;
            var detailDesc = panel.FindName("detailDesc") as TextBlock;
            var detailCurve = panel.FindName("detailCurve") as Canvas;
            var detailAddText = panel.FindName("btnDetailAddText") as TextBlock;
            showDetail = delegate(PlazaPreset p)
            {
                _plazaDetail = p;
                if (detailName != null) detailName.Text = p.Name;
                if (detailMeta != null) detailMeta.Text = "by " + (p.Author.Length > 0 ? p.Author : "匿名") + " · " + p.Created + (p.Tags.Length > 0 ? " · " + string.Join(" / ", p.Tags) : "");
                if (detailDesc != null) detailDesc.Text = p.Desc.Length > 0 ? p.Desc : "作者没有留下简介";
                bool added = _plazaAdded.Contains(p.Name) || _settings.HasCustom(p.Name);
                if (detailAddText != null) detailAddText.Text = added ? "已添加 ✓" : "添加到我的曲线";
                if (detail != null) detail.Visibility = Visibility.Visible;
                if (detailCurve != null)
                {
                    detailCurve.Width = double.NaN;
                    detailCurve.Height = double.NaN;
                    SizeChangedEventHandler sized = null;
                    sized = delegate
                    {
                        detailCurve.SizeChanged -= sized;
                        drawCurve(detailCurve, p.Gains, true);
                    };
                    detailCurve.SizeChanged += sized;
                    drawCurve(detailCurve, p.Gains, true);
                }
            };
            Action hideDetail = delegate
            {
                _plazaDetail = null;
                if (detail != null) detail.Visibility = Visibility.Collapsed;
            };
            var detailBack = panel.FindName("btnDetailBack") as TextBlock;
            var detailClose = panel.FindName("btnDetailClose") as Border;
            var detailAdd = panel.FindName("btnDetailAdd") as Border;
            var detailApply = panel.FindName("btnDetailApply") as Border;
            var detailExport = panel.FindName("btnDetailExport") as Border;
            if (detailBack != null) detailBack.MouseLeftButtonUp += delegate { hideDetail(); };
            if (detailClose != null) detailClose.MouseLeftButtonUp += delegate { hideDetail(); };
            if (detailAdd != null) detailAdd.MouseLeftButtonUp += delegate { if (_plazaDetail != null) addPreset(_plazaDetail, false); };
            if (detailApply != null) detailApply.MouseLeftButtonUp += delegate { if (_plazaDetail != null) addPreset(_plazaDetail, true); };
            if (detailExport != null) detailExport.MouseLeftButtonUp += delegate { if (_plazaDetail != null) ExportPreset(_plazaDetail); };

            // ---- 卡片 ----
            rebuildCards = delegate
            {
                cardsHost.Children.Clear();
                string q = search == null ? "" : (search.Text ?? "").Trim().ToLowerInvariant();
                var list = new List<PlazaPreset>();
                foreach (PlazaPreset p in _plazaAll)
                {
                    if (_plazaTag != "全部")
                    {
                        bool has = false;
                        foreach (string t in p.Tags) if (t == _plazaTag) { has = true; break; }
                        if (!has) continue;
                    }
                    if (q.Length > 0)
                    {
                        string hay = (p.Name + " " + p.Author + " " + p.Desc + " " + string.Join(" ", p.Tags)).ToLowerInvariant();
                        if (hay.IndexOf(q) < 0) continue;
                    }
                    list.Add(p);
                }
                list.Sort(delegate(PlazaPreset a, PlazaPreset b)
                {
                    if (_plazaSortNew) return string.Compare(b.Created, a.Created, StringComparison.OrdinalIgnoreCase);
                    return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
                });

                foreach (PlazaPreset p in list)
                {
                    PlazaPreset cur = p;
                    var card = new Border();
                    card.Width = 340;
                    card.CornerRadius = new CornerRadius(14);
                    card.Background = new SolidColorBrush(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF));
                    card.BorderBrush = new SolidColorBrush(CLine);
                    card.BorderThickness = new Thickness(1);
                    card.Padding = new Thickness(16, 14, 16, 14);
                    card.Margin = new Thickness(0, 0, 12, 12);
                    card.Cursor = Cursors.Hand;

                    var sp = new StackPanel();
                    var t1 = new TextBlock();
                    t1.Text = p.Name;
                    t1.FontSize = 14;
                    t1.FontWeight = FontWeights.SemiBold;
                    t1.Foreground = new SolidColorBrush(CFg);
                    t1.TextTrimming = TextTrimming.CharacterEllipsis;
                    sp.Children.Add(t1);

                    var t2 = new TextBlock();
                    t2.Text = "by " + (p.Author.Length > 0 ? p.Author : "匿名") + (p.Tags.Length > 0 ? " · " + string.Join(" / ", p.Tags) : "");
                    t2.FontSize = 10.5;
                    t2.Foreground = new SolidColorBrush(CFaint);
                    t2.Margin = new Thickness(0, 3, 0, 0);
                    t2.TextTrimming = TextTrimming.CharacterEllipsis;
                    sp.Children.Add(t2);

                    var t3 = new TextBlock();
                    t3.Text = p.Desc.Length > 0 ? p.Desc : "作者没有留下简介";
                    t3.FontSize = 11;
                    t3.Foreground = new SolidColorBrush(CMuted);
                    t3.Margin = new Thickness(0, 6, 0, 0);
                    t3.TextTrimming = TextTrimming.CharacterEllipsis;
                    sp.Children.Add(t3);

                    var cv = new Canvas();
                    cv.Width = 306; cv.Height = 56;
                    cv.Margin = new Thickness(0, 10, 0, 0);
                    cv.ClipToBounds = true;
                    sp.Children.Add(cv);
                    drawCurve(cv, p.Gains, false);

                    var btnRow = new StackPanel();
                    btnRow.Orientation = Orientation.Horizontal;
                    btnRow.Margin = new Thickness(0, 10, 0, 0);
                    bool added = _plazaAdded.Contains(p.Name) || _settings.HasCustom(p.Name);
                    var bAdd = new Border();
                    bAdd.CornerRadius = new CornerRadius(9);
                    bAdd.Padding = new Thickness(12, 6, 12, 6);
                    bAdd.Cursor = added ? Cursors.Arrow : Cursors.Hand;
                    bAdd.Background = new SolidColorBrush(added ? CChip : CAccent);
                    var bAddText = new TextBlock();
                    bAddText.Text = added ? "已添加 ✓" : "添加到我的曲线";
                    bAddText.FontSize = 11;
                    bAddText.Foreground = added ? new SolidColorBrush(CFaint) : Brushes.White;
                    bAdd.Child = bAddText;
                    if (!added) bAdd.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; addPreset(cur, false); };
                    btnRow.Children.Add(bAdd);
                    var bApply = new Border();
                    bApply.CornerRadius = new CornerRadius(9);
                    bApply.Padding = new Thickness(12, 6, 12, 6);
                    bApply.Margin = new Thickness(8, 0, 0, 0);
                    bApply.Cursor = Cursors.Hand;
                    bApply.Background = Brushes.Transparent;
                    bApply.BorderBrush = new SolidColorBrush(CAccent);
                    bApply.BorderThickness = new Thickness(1);
                    var bApplyText = new TextBlock();
                    bApplyText.Text = "直接应用";
                    bApplyText.FontSize = 11;
                    bApplyText.Foreground = new SolidColorBrush(CAccent);
                    bApply.Child = bApplyText;
                    bApply.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; addPreset(cur, true); };
                    btnRow.Children.Add(bApply);
                    sp.Children.Add(btnRow);

                    card.Child = sp;
                    card.MouseLeftButtonUp += delegate { showDetail(cur); };
                    cardsHost.Children.Add(card);
                }
                if (empty != null)
                {
                    empty.Visibility = cardsHost.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                    if (cardsHost.Children.Count == 0 && _plazaAll.Count > 0) empty.Text = "没有匹配的配置，换个关键词或标签试试";
                }
            };

            rebuildTags = delegate
            {
                tagsHost.Children.Clear();
                var tags = new List<string>();
                tags.Add("全部");
                foreach (PlazaPreset p in _plazaAll)
                    foreach (string t in p.Tags)
                        if (!tags.Contains(t)) tags.Add(t);
                foreach (string t in tags)
                {
                    string tag = t;
                    bool on = tag == _plazaTag;
                    var chip = new Border();
                    chip.CornerRadius = new CornerRadius(10);
                    chip.Padding = new Thickness(13, 5, 13, 5);
                    chip.Margin = new Thickness(0, 0, 8, 6);
                    chip.Cursor = Cursors.Hand;
                    chip.Background = new SolidColorBrush(on ? CAccent : CChip);
                    var ct = new TextBlock();
                    ct.Text = tag;
                    ct.FontSize = 11.5;
                    ct.Foreground = on ? Brushes.White : new SolidColorBrush(CFg);
                    chip.Child = ct;
                    chip.MouseLeftButtonUp += delegate { _plazaTag = tag; rebuildTags(); rebuildCards(); };
                    tagsHost.Children.Add(chip);
                }
            };

            // ---- 搜索 / 排序 / 刷新 / 导入 ----
            if (search != null) search.TextChanged += delegate
            {
                if (searchHint != null) searchHint.Visibility = search.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
                rebuildCards();
            };
            Action paintSort = delegate
            {
                if (sortNew == null || sortName == null) return;
                sortNew.Background = _plazaSortNew ? new SolidColorBrush(CAccent) : Brushes.Transparent;
                sortName.Background = _plazaSortNew ? Brushes.Transparent : new SolidColorBrush(CAccent);
                if (sortNewText != null) sortNewText.Foreground = _plazaSortNew ? Brushes.White : new SolidColorBrush(CFg);
                if (sortNameText != null) sortNameText.Foreground = _plazaSortNew ? new SolidColorBrush(CFg) : Brushes.White;
            };
            if (sortNew != null) sortNew.MouseLeftButtonUp += delegate { _plazaSortNew = true; paintSort(); rebuildCards(); };
            if (sortName != null) sortName.MouseLeftButtonUp += delegate { _plazaSortNew = false; paintSort(); rebuildCards(); };

            Action<bool> load = delegate(bool force)
            {
                if (demo)
                {
                    _plazaAll = Plaza.ParseIndex(Plaza.DemoIndex());
                    if (status != null) status.Text = "共 " + _plazaAll.Count + " 条 · 示例数据";
                    rebuildTags(); rebuildCards();
                    return;
                }
                DateTime when;
                List<PlazaPreset> cached = Plaza.LoadCache(out when);
                if (cached.Count > 0)
                {
                    _plazaAll = cached;
                    if (status != null) status.Text = "共 " + cached.Count + " 条 · 缓存 " + when.ToString("MM-dd HH:mm");
                    rebuildTags(); rebuildCards();
                }
                // 缓存只做秒开占位与断网兜底：每次打开都后台拉一次仓库最新索引
                if (status != null && cached.Count == 0) status.Text = "正在获取配置索引…";
                if (empty != null && cached.Count == 0) { empty.Text = "正在获取配置索引…"; empty.Visibility = Visibility.Visible; }
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    string src;
                    string json = null;
                    try { json = AppUpdate.FetchText(Plaza.IndexUrl, out src); }
                    catch { src = null; }
                    string got = json;
                    string node = src;
                    dlg.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        // 仓库是唯一事实：拉取成功就采纳（哪怕为空），只有拉取失败才回退本地缓存
                        bool valid = got != null && got.IndexOf("\"presets\"") >= 0;
                        if (valid)
                        {
                            List<PlazaPreset> list = Plaza.ParseIndex(got);
                            Plaza.SaveCache(got);
                            _plazaAll = list;
                            if (status != null)
                                status.Text = list.Count > 0
                                    ? "共 " + list.Count + " 条 · 更新于 " + DateTime.Now.ToString("HH:mm") + " · 节点 " + (node == "直连" ? "直连" : AppUpdate.NodeLabel(node))
                                    : "广场还没有配置";
                            if (empty != null && list.Count == 0)
                                empty.Text = "广场还没有配置，点左下「上传我的配置」发布第一条";
                        }
                        else
                        {
                            if (status != null) status.Text = _plazaAll.Count > 0 ? "获取失败 · 正在用本地缓存" : "连不上配置广场，稍后点刷新重试";
                            if (empty != null && _plazaAll.Count == 0) empty.Text = "连不上配置广场，稍后点右下刷新重试";
                        }
                        rebuildTags(); rebuildCards();
                    }));
                });
            };
            if (refresh != null) refresh.MouseLeftButtonUp += delegate { load(true); };
            if (import != null) import.MouseLeftButtonUp += delegate
            {
                var ofd = new Microsoft.Win32.OpenFileDialog();
                ofd.Title = "导入均衡器配置";
                ofd.Filter = "朱雀配置 (*.json)|*.json|所有文件 (*.*)|*.*";
                if (ofd.ShowDialog() == true)
                {
                    PlazaPreset p = null;
                    try { p = Plaza.ParseSingle(File.ReadAllText(ofd.FileName, System.Text.Encoding.UTF8)); }
                    catch { }
                    if (p == null) { MessageBox.Show("文件格式不对：需要本软件导出的 .json 配置（format=zhub-eq，10 段增益）。"); return; }
                    addPreset(p, false);
                }
            };
            if (upload != null) upload.MouseLeftButtonUp += delegate { OpenPlazaUpload(); };

            paintSort();
            load(false);
        }

        private void ExportPreset(PlazaPreset p)
        {
            var sfd = new Microsoft.Win32.SaveFileDialog();
            sfd.Title = "导出均衡器配置";
            sfd.FileName = p.Name + ".zhub.json";
            sfd.Filter = "朱雀配置 (*.json)|*.json";
            if (sfd.ShowDialog() == true)
            {
                try
                {
                    if (string.IsNullOrEmpty(p.Id)) p.Id = Guid.NewGuid().ToString("N").Substring(0, 8);
                    if (string.IsNullOrEmpty(p.Created)) p.Created = DateTime.Now.ToString("yyyy-MM-dd");
                    File.WriteAllText(sfd.FileName, Plaza.ToJson(p), new System.Text.UTF8Encoding(false));
                    ShowGameToast("已导出「" + p.Name + "」");
                }
                catch (Exception ex) { MessageBox.Show("导出失败：" + ex.Message); }
            }
        }

        // ================= 自检 / 预览 =================
        public void DebugSetPlazaNonModal(bool on) { _plazaNonModal = on; }

        public void DebugOpenPlazaDemo()
        {
            _plazaNonModal = true;
            OpenPlaza(null, true);
        }

        public void DebugOpenPlazaReal()
        {
            _plazaNonModal = true;
            OpenPlaza(null, false);
        }

        public bool DebugHasCustom(string name) { return _settings.HasCustom(name); }

        public void PreviewPlaza(string path, bool demo)
        {
            _previewNoSave = true;
            OpenPlaza(path, demo);
        }
    }
}