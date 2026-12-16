using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ZhubHub
{
    internal sealed partial class MainUi
    {
        // 侧栏反馈入口（底部独立按钮，不占 nav 序号）
        private Border _btnFeedback;
        private TextBlock _fbNavIcon;
        private TextBlock _fbNavLabel;

        // 反馈页控件
        private Ellipse _fbDot;
        private ContentControl _fbHost;
        private ScrollViewer _fbScroll;
        private TextBlock _fbTitle;
        private TextBlock _fbSub;
        private TextBlock _fbTipText;
        private Border _fbTip;
        private Border _fbNew;
        private TextBlock _fbRefresh;
        private Border _fbBackList;
        private TextBlock _fbAdminState;
        private TextBlock _fbAdminEmail;
        private StackPanel _fbLoginBox;
        private StackPanel _fbAdminBox;
        private TextBox _fbMail;
        private PasswordBox _fbPwd;
        private Border _fbLoginBtn;
        private Border _fbEnterAdmin;
        private TextBlock _fbLogout;
        private Grid _fbAdminMask;
        private Border _fbAdminClose;
        private Border _fbAdminEntry;
        private TextBlock _fbAdminEntryIcon;
        private TextBlock _fbAdminErr;
        private DispatcherTimer _fbTipTimer;

        private List<FbTicket> _fbTickets = new List<FbTicket>();
        private List<FbTicket> _admTickets = new List<FbTicket>();
        private string _fbCat = "bug";
        private string _fbView = "list";
        private string _admFilter;
        private bool _fbBusy;
        private bool _admBusy;
        private bool _fbDemoMode;

        // ================= 红点 =================
        public void RefreshFbDot()
        {
            var th = new Thread(new ThreadStart(delegate
            {
                int total = 0;
                try
                {
                    List<FbTicket> list = FbApi.List(FbLocal.Secret);
                    foreach (FbTicket t in list) total += t.unread;
                }
                catch { return; }
                _win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_fbDot != null)
                        _fbDot.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
                }));
            }));
            th.IsBackground = true;
            th.Start();
        }

        // ================= 页面接线 =================
        private void WireFeedbackPage(FrameworkElement page)
        {
            _fbHost = page.FindName("fbHost") as ContentControl;
            _fbScroll = page.FindName("fbScroll") as ScrollViewer;
            _fbTitle = page.FindName("fbTitle") as TextBlock;
            _fbSub = page.FindName("fbSub") as TextBlock;
            _fbTip = page.FindName("fbTip") as Border;
            _fbTipText = page.FindName("fbTipText") as TextBlock;
            _fbNew = page.FindName("fbNew") as Border;
            _fbRefresh = page.FindName("fbRefresh") as TextBlock;
            _fbBackList = page.FindName("fbBackList") as Border;
            _fbAdminState = page.FindName("fbAdminState") as TextBlock;
            _fbAdminEmail = page.FindName("fbAdminEmail") as TextBlock;
            _fbLoginBox = page.FindName("fbLoginBox") as StackPanel;
            _fbAdminBox = page.FindName("fbAdminBox") as StackPanel;
            _fbMail = page.FindName("fbMail") as TextBox;
            _fbPwd = page.FindName("fbPwd") as PasswordBox;
            _fbLoginBtn = page.FindName("fbLoginBtn") as Border;
            _fbEnterAdmin = page.FindName("fbEnterAdmin") as Border;
            _fbLogout = page.FindName("fbLogout") as TextBlock;
            _fbAdminMask = page.FindName("fbAdminMask") as Grid;
            _fbAdminClose = page.FindName("fbAdminClose") as Border;
            _fbAdminEntry = page.FindName("fbAdminEntry") as Border;
            _fbAdminEntryIcon = page.FindName("fbAdminEntryIcon") as TextBlock;
            _fbAdminErr = page.FindName("fbAdminErr") as TextBlock;

            TextBlock env = page.FindName("fbEnvInfo") as TextBlock;
            if (env != null) env.Text = "v" + FbText.Version();

            if (_fbNew != null) _fbNew.MouseLeftButtonUp += delegate { ShowFbNew(); };
            if (_fbRefresh != null)
                _fbRefresh.MouseLeftButtonUp += delegate
                {
                    if (_fbView == "adm") ShowAdmList(_admFilter, true);
                    else ShowFbList(true);
                };
            if (_fbBackList != null)
                _fbBackList.MouseLeftButtonUp += delegate
                {
                    if (_fbView == "admdetail") ShowAdmList(_admFilter, true);
                    else ShowFbList(true);
                };
            if (_fbLoginBtn != null) _fbLoginBtn.MouseLeftButtonUp += delegate { DoAdminLogin(); };
            if (_fbMail != null)
                _fbMail.KeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter) DoAdminLogin();
                };
            if (_fbPwd != null)
                _fbPwd.KeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter) DoAdminLogin();
                };
            if (_fbAdminEntry != null) _fbAdminEntry.MouseLeftButtonUp += delegate { OpenAdminEntry(); };
            if (_fbAdminClose != null) _fbAdminClose.MouseLeftButtonUp += delegate { CloseAdminEntry(); };
            if (_fbAdminMask != null)
                _fbAdminMask.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    if (object.ReferenceEquals(e.OriginalSource, _fbAdminMask)) CloseAdminEntry();
                };
            if (_fbEnterAdmin != null) _fbEnterAdmin.MouseLeftButtonUp += delegate { CloseAdminEntry(); ShowAdmList(null, true); };
            if (_fbLogout != null)
                _fbLogout.MouseLeftButtonUp += delegate
                {
                    FbLocal.ClearAdmin();
                    _admTickets = new List<FbTicket>();
                    _fbDemoMode = false;
                    CloseAdminEntry();
                    UpdateAdminPanel();
                    ShowFbList(true);
                };

            UpdateAdminPanel();
            ShowFbList(true);
        }

        private void OpenAdminEntry()
        {
            if (_fbAdminMask == null) SelectNav(5);
            if (_fbAdminMask == null) return;
            SetAdminError("");
            UpdateAdminPanel();
            _fbAdminMask.Visibility = Visibility.Visible;
            if (!FbLocal.HasAdmin && _fbMail != null) _fbMail.Focus();
        }

        private void CloseAdminEntry()
        {
            if (_fbAdminMask != null) _fbAdminMask.Visibility = Visibility.Collapsed;
            if (_fbPwd != null) _fbPwd.Password = "";
            SetAdminError("");
        }

        private void SetAdminError(string msg)
        {
            if (_fbAdminErr == null) return;
            _fbAdminErr.Text = msg == null ? "" : msg;
            _fbAdminErr.Visibility = string.IsNullOrEmpty(msg) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UpdateAdminPanel()
        {
            bool admin = FbLocal.HasAdmin;
            if (_fbLoginBox != null)
                _fbLoginBox.Visibility = admin ? Visibility.Collapsed : Visibility.Visible;
            if (_fbAdminBox != null)
                _fbAdminBox.Visibility = admin ? Visibility.Visible : Visibility.Collapsed;
            if (_fbAdminState != null) _fbAdminState.Text = admin ? "已登录" : "未登录";
            if (_fbAdminEmail != null) _fbAdminEmail.Text = admin ? FbLocal.AdminEmail : "";
            if (_fbAdminEntryIcon != null)
            {
                _fbAdminEntryIcon.Foreground = Theme.Brush(admin ? CAccent : CFaint);
                _fbAdminEntryIcon.Opacity = admin ? 0.85 : 0.30;
            }
            if (_fbAdminEntry != null)
                _fbAdminEntry.ToolTip = admin ? "作者入口 · 已登录（Ctrl+Shift+L）" : "作者入口（Ctrl+Shift+L）";
        }

        // 侧栏入口选中态：选中朱红实心，未选中白底
        private void PaintFbNav(bool active)
        {
            if (_btnFeedback != null)
            {
                _btnFeedback.Background = Theme.Brush(active ? CAccent : Theme.C(0xE6, 0xFF, 0xFF, 0xFF));
                _btnFeedback.BorderBrush = Theme.Brush(active ? CAccent : CLine);
            }
            if (_fbNavIcon != null) _fbNavIcon.Foreground = active ? Brushes.White : Theme.Brush(CMuted);
            if (_fbNavLabel != null)
            {
                _fbNavLabel.Foreground = Theme.Brush(active ? CAccent : CMuted);
                _fbNavLabel.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        private void SetFbHeader(string title, string sub)
        {
            if (_fbTitle != null) _fbTitle.Text = title;
            if (_fbSub != null) _fbSub.Text = sub;
        }

        private void ShowFbNav(bool back, bool add)
        {
            if (_fbBackList != null) _fbBackList.Visibility = back ? Visibility.Visible : Visibility.Collapsed;
            if (_fbNew != null) _fbNew.Visibility = add ? Visibility.Visible : Visibility.Collapsed;
            if (_fbRefresh != null) _fbRefresh.Visibility = back ? Visibility.Collapsed : Visibility.Visible;
        }

        private void SetFbView(UIElement v)
        {
            if (_fbHost == null) return;
            _fbHost.Content = v;
            if (_fbScroll != null) _fbScroll.ScrollToTop();
        }

        private void FbTip(string msg)
        {
            if (_fbTip == null || _fbTipText == null) return;
            _fbTipText.Text = msg;
            _fbTip.Visibility = Visibility.Visible;
            if (_fbTipTimer != null) _fbTipTimer.Stop();
            _fbTipTimer = new DispatcherTimer();
            _fbTipTimer.Interval = TimeSpan.FromSeconds(4);
            _fbTipTimer.Tick += delegate
            {
                _fbTipTimer.Stop();
                if (_fbTip != null) _fbTip.Visibility = Visibility.Collapsed;
            };
            _fbTipTimer.Start();
        }

        // ================= 小组件 =================
        private Border FbChip(string text, Color fg, Color bg)
        {
            var b = new Border();
            b.CornerRadius = new CornerRadius(7);
            b.Background = Theme.Brush(bg);
            b.Padding = new Thickness(8, 2, 8, 2);
            b.VerticalAlignment = VerticalAlignment.Center;
            var t = new TextBlock();
            t.Text = text;
            t.FontSize = 10.5;
            t.Foreground = Theme.Brush(fg);
            b.Child = t;
            return b;
        }

        private Border FbBox(UIElement child)
        {
            var b = new Border();
            b.CornerRadius = new CornerRadius(11);
            b.Background = Theme.Brush(Theme.C(0xFC, 0xFD, 0xFE));
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = Theme.Brush(CLine);
            b.Padding = new Thickness(12, 9, 12, 9);
            b.Child = child;
            return b;
        }

        private TextBox FbInput(bool multi, int max, double height)
        {
            var tb = new TextBox();
            tb.FocusVisualStyle = null;
            tb.FontSize = 12;
            tb.Foreground = Theme.Brush(CFg);
            tb.Background = Brushes.Transparent;
            tb.BorderThickness = new Thickness(0);
            tb.Padding = new Thickness(0);
            tb.MaxLength = max;
            tb.AcceptsReturn = multi;
            tb.TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap;
            if (multi)
            {
                tb.Height = height > 0 ? height : 128;
                tb.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                tb.VerticalContentAlignment = VerticalAlignment.Top;
            }
            else
            {
                tb.Height = 21;
                tb.VerticalContentAlignment = VerticalAlignment.Center;
            }
            return tb;
        }

        private TextBlock FbLabel(string text)
        {
            var t = new TextBlock();
            t.Text = text;
            t.FontSize = 10.5;
            t.Foreground = Theme.Brush(CMuted);
            t.Margin = new Thickness(2, 0, 0, 6);
            return t;
        }

        private Border FbError(string msg)
        {
            var b = new Border();
            b.CornerRadius = new CornerRadius(10);
            b.Background = Theme.Brush(CAccentSoft);
            b.Padding = new Thickness(12, 8, 12, 8);
            b.Margin = new Thickness(0, 0, 0, 10);
            var t = new TextBlock();
            t.Text = msg;
            t.FontSize = 10.5;
            t.TextWrapping = TextWrapping.Wrap;
            t.Foreground = Theme.Brush(CAccent);
            b.Child = t;
            return b;
        }

        private Border FbPrimary(string glyph, string text, double marginTop)
        {
            var b = new Border();
            b.Background = Theme.Brush(CAccent);
            b.CornerRadius = new CornerRadius(11);
            b.Padding = new Thickness(18, 9, 18, 9);
            b.Cursor = Cursors.Hand;
            b.HorizontalAlignment = HorizontalAlignment.Right;
            b.Margin = new Thickness(0, marginTop, 0, 0);
            var sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            sp.HorizontalAlignment = HorizontalAlignment.Center;
            if (glyph != null)
            {
                var ic = new TextBlock();
                ic.Text = glyph;
                ic.FontFamily = new FontFamily("Segoe MDL2 Assets");
                ic.FontSize = 11;
                ic.Foreground = Brushes.White;
                ic.VerticalAlignment = VerticalAlignment.Center;
                sp.Children.Add(ic);
            }
            var t = new TextBlock();
            t.Text = text;
            t.FontSize = 12;
            t.Foreground = Brushes.White;
            if (glyph != null) t.Margin = new Thickness(6, 0, 0, 0);
            sp.Children.Add(t);
            b.Child = sp;
            return b;
        }

        private Border FbGhost(string text, double marginTop)
        {
            var b = new Border();
            b.Background = Theme.Brush(Theme.C(0xF1, 0xF3, 0xF7));
            b.CornerRadius = new CornerRadius(11);
            b.Padding = new Thickness(16, 9, 16, 9);
            b.Cursor = Cursors.Hand;
            b.Margin = new Thickness(0, marginTop, 0, 0);
            var t = new TextBlock();
            t.Text = text;
            t.FontSize = 12;
            t.Foreground = Theme.Brush(CFg);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            b.Child = t;
            return b;
        }

        // ================= 用户端：列表 =================
        private void ShowFbList(bool reload)
        {
            if (_fbHost == null) return;
            _fbView = "list";
            SetFbHeader("我的反馈", "遇到问题或有建议都可以告诉作者，作者回复后会显示在这里");
            ShowFbNav(false, true);

            var root = new StackPanel();

            if (_fbTickets.Count == 0)
            {
                var empty = new StackPanel();
                empty.Margin = new Thickness(0, 118, 0, 118);
                var t1 = new TextBlock();
                t1.Text = "还没有提交过反馈";
                t1.FontSize = 12.5;
                t1.Foreground = Theme.Brush(CMuted);
                t1.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Children.Add(t1);
                var t2 = new TextBlock();
                t2.Text = "点右上角「新建反馈」，把遇到的问题或想要的功能写下来";
                t2.FontSize = 11;
                t2.Foreground = Theme.Brush(CFaint);
                t2.HorizontalAlignment = HorizontalAlignment.Center;
                t2.Margin = new Thickness(0, 8, 0, 0);
                empty.Children.Add(t2);
                root.Children.Add(empty);
            }
            else
            {
                var grid = new UniformGrid();
                grid.Columns = _fbTickets.Count > 1 ? 2 : 1;
                foreach (FbTicket t in _fbTickets)
                {
                    Border card = TicketCard(t, false);
                    card.Margin = new Thickness(0, 0, 8, 8);
                    grid.Children.Add(card);
                }
                root.Children.Add(grid);
            }

            var note = new TextBlock();
            note.Text = "会同时附上程序版本与系统版本，不含任何账号数据；邮箱仅用于作者回复时通知你。";
            note.FontSize = 10;
            note.Foreground = Theme.Brush(CFaint);
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(2, 10, 0, 0);
            root.Children.Add(note);

            SetFbView(root);
            if (reload) LoadFbList();
        }

        private void LoadFbList()
        {
            if (_fbBusy) return;
            _fbBusy = true;
            var th = new Thread(new ThreadStart(delegate
            {
                string err = null;
                List<FbTicket> list = null;
                try { list = FbApi.List(FbLocal.Secret); }
                catch (Exception ex) { err = ex.Message; }
                _win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _fbBusy = false;
                    if (err == null && list != null) _fbTickets = list;
                    int total = 0;
                    foreach (FbTicket t in _fbTickets) total += t.unread;
                    if (_fbDot != null)
                        _fbDot.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
                    if (_fbView != "list") return;
                    ShowFbList(false);
                    if (err != null) FbTip(err);
                }));
            }));
            th.IsBackground = true;
            th.Start();
        }

        private Border TicketCard(FbTicket t, bool admin)
        {
            var b = new Border();
            b.CornerRadius = new CornerRadius(12);
            b.Background = Theme.Brush(Theme.C(0xFC, 0xFD, 0xFE));
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = Theme.Brush(CLine);
            b.Padding = new Thickness(14, 11, 14, 11);
            b.Margin = new Thickness(0, 0, 0, 8);
            b.Cursor = Cursors.Hand;

            var sp = new StackPanel();

            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var chips = new StackPanel();
            chips.Orientation = Orientation.Horizontal;
            chips.Children.Add(FbChip(FbText.Category(t.category), CMuted, CChip));

            Color stFg = t.status == "replied" ? Theme.C(0x2E, 0x9E, 0x6E)
                       : (t.status == "closed" ? CFaint : CAccent);
            Color stBg = t.status == "replied" ? Theme.C(0xE6, 0xF5, 0xEE)
                       : (t.status == "closed" ? CChip : CAccentSoft);
            Border stChip = FbChip(FbText.Status(t.status), stFg, stBg);
            stChip.Margin = new Thickness(6, 0, 0, 0);
            chips.Children.Add(stChip);

            if (admin && !string.IsNullOrEmpty(t.device_label))
            {
                Border lb = FbChip(t.device_label, CMuted, CChip);
                lb.Margin = new Thickness(6, 0, 0, 0);
                chips.Children.Add(lb);
            }
            Grid.SetColumn(chips, 0);
            top.Children.Add(chips);

            var right = new StackPanel();
            right.Orientation = Orientation.Horizontal;
            right.HorizontalAlignment = HorizontalAlignment.Right;
            right.VerticalAlignment = VerticalAlignment.Center;
            var tm = new TextBlock();
            tm.Text = FbText.Time(string.IsNullOrEmpty(t.last_at) ? t.created_at : t.last_at);
            tm.FontSize = 9.5;
            tm.Foreground = Theme.Brush(CFaint);
            tm.VerticalAlignment = VerticalAlignment.Center;
            right.Children.Add(tm);
            if (t.unread > 0)
            {
                var dot = new Ellipse();
                dot.Width = 6; dot.Height = 6;
                dot.Fill = Theme.Brush(CAccent);
                dot.Margin = new Thickness(6, 0, 0, 0);
                dot.VerticalAlignment = VerticalAlignment.Center;
                right.Children.Add(dot);
            }
            Grid.SetColumn(right, 1);
            top.Children.Add(right);

            sp.Children.Add(top);

            var body = new TextBlock();
            string text = string.IsNullOrEmpty(t.last_body) ? t.body : t.last_body;
            body.Text = FbText.Short(text, 96);
            body.FontSize = 11.5;
            body.Foreground = Theme.Brush(Theme.C(0x5B, 0x63, 0x6B));
            body.TextWrapping = TextWrapping.Wrap;
            body.LineHeight = 17;
            body.MaxHeight = 52;
            body.Margin = new Thickness(0, 8, 0, 0);
            sp.Children.Add(body);

            if (admin)
            {
                var meta = new TextBlock();
                meta.Text = "v" + (t.app_version == null ? "?" : t.app_version) + " · "
                    + FbText.Short(t.os_version, 28) + " · " + t.msg_count + " 条消息";
                meta.FontSize = 9.5;
                meta.Foreground = Theme.Brush(CFaint);
                meta.Margin = new Thickness(0, 6, 0, 0);
                sp.Children.Add(meta);
            }

            b.Child = sp;
            FbTicket captured = t;
            b.MouseEnter += delegate { b.BorderBrush = Theme.Brush(Theme.C(0xF3, 0xC9, 0xC4)); };
            b.MouseLeave += delegate { b.BorderBrush = Theme.Brush(CLine); };
            b.MouseLeftButtonUp += delegate
            {
                if (admin) ShowAdmDetail(captured);
                else ShowFbDetail(captured);
            };
            return b;
        }

        // ================= 用户端：新建 =================
        private void ShowFbNew()
        {
            if (_fbHost == null) return;
            _fbView = "new";
            _fbCat = "bug";
            SetFbHeader("新建反馈", "写清楚在哪一步出的问题，作者更容易复现");
            ShowFbNav(true, false);

            var root = new StackPanel();
            root.MaxWidth = 720;

            root.Children.Add(FbLabel("问题类型"));

            var catRow = new StackPanel();
            catRow.Orientation = Orientation.Horizontal;
            var chips = new List<Border>();
            string[] keys = new string[] { "bug", "play", "idea", "other" };
            string[] names = new string[] { "程序问题", "音效问题", "功能建议", "其他" };
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                var c = new Border();
                c.CornerRadius = new CornerRadius(9);
                c.Padding = new Thickness(12, 6, 12, 6);
                c.BorderThickness = new Thickness(1);
                c.Cursor = Cursors.Hand;
                c.Tag = key;
                c.Margin = new Thickness(0, 0, 6, 0);
                var ct = new TextBlock();
                ct.Text = names[i];
                ct.FontSize = 11;
                c.Child = ct;
                chips.Add(c);
                c.MouseLeftButtonUp += delegate
                {
                    _fbCat = key;
                    foreach (Border cb in chips) PaintCatChip(cb);
                };
                catRow.Children.Add(c);
            }
            root.Children.Add(catRow);
            foreach (Border cb in chips) PaintCatChip(cb);

            TextBlock contentLabel = FbLabel("具体描述");
            contentLabel.Margin = new Thickness(2, 16, 0, 6);
            root.Children.Add(contentLabel);

            TextBox txt = FbInput(true, 2000, 170);
            root.Children.Add(FbBox(txt));

            var count = new TextBlock();
            count.Text = "0 / 2000";
            count.FontSize = 9.5;
            count.Foreground = Theme.Brush(CFaint);
            count.HorizontalAlignment = HorizontalAlignment.Right;
            count.Margin = new Thickness(0, 5, 2, 0);
            root.Children.Add(count);
            txt.TextChanged += delegate { count.Text = txt.Text.Length + " / 2000"; };

            TextBlock mailLabel = FbLabel("邮箱（选填，作者回复后邮件通知你）");
            mailLabel.Margin = new Thickness(2, 12, 0, 6);
            root.Children.Add(mailLabel);
            TextBox mail = FbInput(false, 120, 0);
            root.Children.Add(FbBox(mail));

            var tip = new TextBlock();
            tip.Text = "提交时会自动附带程序版本 v" + FbText.Version() + " 与系统版本，方便作者定位问题。";
            tip.FontSize = 10;
            tip.Foreground = Theme.Brush(CFaint);
            tip.TextWrapping = TextWrapping.Wrap;
            tip.Margin = new Thickness(2, 12, 0, 0);
            root.Children.Add(tip);

            var errHost = new StackPanel();
            errHost.Margin = new Thickness(0, 12, 0, 0);
            root.Children.Add(errHost);

            var btnRow = new StackPanel();
            btnRow.Orientation = Orientation.Horizontal;
            btnRow.HorizontalAlignment = HorizontalAlignment.Right;
            btnRow.Margin = new Thickness(0, 16, 0, 0);

            Border cancel = FbGhost("取消", 0);
            cancel.Margin = new Thickness(0, 0, 10, 0);
            cancel.MouseLeftButtonUp += delegate { ShowFbList(false); };
            btnRow.Children.Add(cancel);

            Border submit = FbPrimary("\uE724", "提交反馈", 0);
            btnRow.Children.Add(submit);
            root.Children.Add(btnRow);

            bool sending = false;
            submit.MouseLeftButtonUp += delegate
            {
                if (sending) return;
                string text = txt.Text == null ? "" : txt.Text.Trim();
                if (text.Length < 5) { FbTip("内容太短了，至少写 5 个字"); return; }
                if (text.Length > 2000) { FbTip("内容超过 2000 字，请精简一下"); return; }
                string email = mail.Text == null ? "" : mail.Text.Trim();
                if (email.Length > 0 && email.IndexOf('@') <= 0) { FbTip("邮箱格式不正确"); return; }

                sending = true;
                errHost.Children.Clear();
                var sendingTip = new TextBlock();
                sendingTip.Text = "正在提交…";
                sendingTip.FontSize = 10.5;
                sendingTip.Foreground = Theme.Brush(CMuted);
                sendingTip.Margin = new Thickness(2, 0, 0, 0);
                errHost.Children.Add(sendingTip);

                string cat = _fbCat;
                string label = DeviceShortLabel();
                var th = new Thread(new ThreadStart(delegate
                {
                    string err = null;
                    try
                    {
                        FbApi.Submit(FbLocal.Secret, cat, text, email,
                            FbText.Version(), FbText.OsText(), label);
                    }
                    catch (Exception ex) { err = ex.Message; }
                    _win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        sending = false;
                        if (_fbHost == null) return;
                        if (err == null)
                        {
                            FbTip("提交成功，作者回复后会显示在这里");
                            ShowFbList(true);
                        }
                        else
                        {
                            errHost.Children.Clear();
                            errHost.Children.Add(FbError(err));
                        }
                    }));
                }));
                th.IsBackground = true;
                th.Start();
            };

            SetFbView(root);
        }

        private void PaintCatChip(Border c)
        {
            bool on = Convert.ToString(c.Tag) == _fbCat;
            c.Background = Theme.Brush(on ? CAccent : Theme.C(0xFC, 0xFD, 0xFE));
            c.BorderBrush = Theme.Brush(on ? CAccent : CLine);
            var t = c.Child as TextBlock;
            if (t != null) t.Foreground = Theme.Brush(on ? Colors.White : CFg);
        }

        private string DeviceShortLabel()
        {
            try
            {
                if (_device != null && !string.IsNullOrEmpty(_device.Name))
                    return FbText.Short(_device.Name, 30);
            }
            catch { }
            try { return "ZhuAudio " + Environment.MachineName; }
            catch { return "ZhuAudio"; }
        }

        // ================= 用户端：详情 =================
        private void ShowFbDetail(FbTicket t)
        {
            if (_fbHost == null) return;
            _fbView = "detail";
            SetFbHeader(FbText.Category(t.category) + " · " + FbText.Status(t.status),
                "提交于 " + FbText.Time(t.created_at)
                + (string.IsNullOrEmpty(t.last_at) ? "" : " · 最后更新 " + FbText.Time(t.last_at)));
            ShowFbNav(true, false);

            var root = new StackPanel();
            root.MaxWidth = 760;

            var msgs = new StackPanel();
            var loading = new TextBlock();
            loading.Text = "加载中…";
            loading.FontSize = 11;
            loading.Foreground = Theme.Brush(CFaint);
            loading.Margin = new Thickness(0, 20, 0, 20);
            loading.HorizontalAlignment = HorizontalAlignment.Center;
            msgs.Children.Add(loading);
            root.Children.Add(msgs);

            if (t.status == "closed")
            {
                var closed = new TextBlock();
                closed.Text = "这条反馈已关闭。";
                closed.FontSize = 10.5;
                closed.Foreground = Theme.Brush(CFaint);
                closed.HorizontalAlignment = HorizontalAlignment.Center;
                closed.Margin = new Thickness(0, 16, 0, 0);
                root.Children.Add(closed);
            }
            else
            {
                var replyBox = FbInput(true, 2000, 88);
                Border wrap = FbBox(replyBox);
                wrap.Margin = new Thickness(0, 16, 0, 0);
                root.Children.Add(wrap);

                Border send = FbPrimary(null, "继续回复", 10);
                root.Children.Add(send);

                bool sending = false;
                send.MouseLeftButtonUp += delegate
                {
                    if (sending) return;
                    string body = replyBox.Text == null ? "" : replyBox.Text.Trim();
                    if (body.Length == 0) { FbTip("内容不能为空"); return; }
                    sending = true;
                    var th = new Thread(new ThreadStart(delegate
                    {
                        string err = null;
                        try { FbApi.Reply(FbLocal.Secret, t.id, body); }
                        catch (Exception ex) { err = ex.Message; }
                        _win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        sending = false;
                        if (_fbHost == null || _fbView != "detail") return;
                        if (err != null) { FbTip(err); return; }
                        ShowFbDetail(t);
                    }));
                    }));
                    th.IsBackground = true;
                    th.Start();
                };
            }

            SetFbView(root);

            var loadTh = new Thread(new ThreadStart(delegate
            {
                string err = null;
                FbThread th = null;
                try { th = FbApi.Thread(FbLocal.Secret, t.id); }
                catch (Exception ex) { err = ex.Message; }
                _win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_fbHost == null) return;
                    msgs.Children.Clear();
                    if (err != null)
                    {
                        msgs.Children.Add(FbError(err));
                        return;
                    }
                    if (th != null && th.msgs != null)
                        foreach (FbMsg m in th.msgs) msgs.Children.Add(MsgBubble(m, false));
                }));
            }));
            loadTh.IsBackground = true;
            loadTh.Start();
        }

        private Border MsgBubble(FbMsg m, bool adminView)
        {
            bool fromAuthor = m.role == "author";
            bool mine = adminView ? fromAuthor : !fromAuthor;
            var b = new Border();
            b.CornerRadius = new CornerRadius(12);
            b.Background = Theme.Brush(fromAuthor ? CAccentSoft : CChip);
            b.Padding = new Thickness(13, 10, 13, 10);
            b.Margin = new Thickness(0, 0, 0, 8);
            b.HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            b.MaxWidth = 520;

            var sp = new StackPanel();
            var headRow = new StackPanel();
            headRow.Orientation = Orientation.Horizontal;
            headRow.VerticalAlignment = VerticalAlignment.Center;

            var head = new TextBlock();
            head.Text = adminView ? (fromAuthor ? "我（作者）" : "用户") : (fromAuthor ? "qvq9999" : "我");
            head.FontSize = 10;
            head.FontWeight = FontWeights.SemiBold;
            head.Foreground = Theme.Brush(fromAuthor ? CAccent : CFaint);
            head.VerticalAlignment = VerticalAlignment.Center;
            headRow.Children.Add(head);

            if (fromAuthor && !adminView)
            {
                var badge = new Border();
                badge.CornerRadius = new CornerRadius(5);
                badge.Background = Theme.Brush(CAccent);
                badge.Padding = new Thickness(5, 1, 5, 1);
                badge.Margin = new Thickness(6, 0, 0, 0);
                badge.VerticalAlignment = VerticalAlignment.Center;
                var bt = new TextBlock();
                bt.Text = "作者";
                bt.FontSize = 9;
                bt.Foreground = Brushes.White;
                badge.Child = bt;
                headRow.Children.Add(badge);
            }
            sp.Children.Add(headRow);

            var body = new TextBlock();
            body.Text = m.body;
            body.FontSize = 12;
            body.TextWrapping = TextWrapping.Wrap;
            body.LineHeight = 19;
            body.Foreground = Theme.Brush(CFg);
            body.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(body);

            var tm = new TextBlock();
            tm.Text = FbText.Time(m.created_at);
            tm.FontSize = 9.5;
            tm.Foreground = Theme.Brush(CFaint);
            tm.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(tm);

            b.Child = sp;
            return b;
        }

        // ================= 作者：登录（侧卡） =================
        private void DoAdminLogin()
        {
            if (_fbMail == null || _fbPwd == null) return;
            string em = _fbMail.Text == null ? "" : _fbMail.Text.Trim();
            string pw = _fbPwd.Password == null ? "" : _fbPwd.Password;
            if (em.Length == 0 || pw.Length == 0) { SetAdminError("请填写邮箱和密码"); return; }
            SetAdminError("");

            if (_fbLoginBtn != null)
            {
                _fbLoginBtn.IsEnabled = false;
                _fbLoginBtn.Opacity = 0.6;
            }
            var th = new Thread(new ThreadStart(delegate
            {
                string err = null;
                FbSession s = null;
                try { s = FbApi.Login(em, pw); }
                catch (Exception ex) { err = ex.Message; }
                _win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_fbLoginBtn != null)
                    {
                        _fbLoginBtn.IsEnabled = true;
                        _fbLoginBtn.Opacity = 1;
                    }
                    if (err != null || s == null || string.IsNullOrEmpty(s.access_token))
                    {
                        SetAdminError(err == null ? "登录失败，请检查账号密码" : err);
                        return;
                    }
                    FbLocal.SetAdmin(s.email, s.access_token, s.refresh_token, s.expires_in);
                    _fbDemoMode = false;
                    if (_fbPwd != null) _fbPwd.Password = "";
                    UpdateAdminPanel();
                    CloseAdminEntry();
                    FbTip("已登录：" + s.email);
                    ShowAdmList(null, true);
                }));
            }));
            th.IsBackground = true;
            th.Start();
        }

        // ================= 作者：处理台 =================
        private void ShowAdmList(string status, bool reload)
        {
            if (_fbHost == null) return;
            if (reload) _admFilter = status;
            if (!FbLocal.HasAdmin && !_fbDemoMode) { ShowFbList(true); return; }
            _fbView = "adm";

            SetFbHeader("反馈处理台", "共 " + _admTickets.Count + " 条反馈");
            ShowFbNav(false, false);

            var root = new StackPanel();

            var filters = new StackPanel();
            filters.Orientation = Orientation.Horizontal;
            filters.Margin = new Thickness(0, 0, 0, 12);
            string[] keys = new string[] { null, "open", "replied", "closed" };
            string[] names = new string[] { "全部", "待回复", "已回复", "已关闭" };
            var fchips = new List<Border>();
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                var c = new Border();
                c.CornerRadius = new CornerRadius(9);
                c.Padding = new Thickness(12, 5, 12, 5);
                c.BorderThickness = new Thickness(1);
                c.Cursor = Cursors.Hand;
                c.Tag = key == null ? "" : key;
                c.Margin = new Thickness(0, 0, 6, 0);
                var ct = new TextBlock();
                ct.Text = names[i];
                ct.FontSize = 10.5;
                c.Child = ct;
                fchips.Add(c);
                c.MouseLeftButtonUp += delegate
                {
                    _admFilter = string.IsNullOrEmpty(key) ? null : key;
                    foreach (Border cb in fchips) PaintFilterChip(cb);
                    ShowAdmList(_admFilter, true);
                };
                filters.Children.Add(c);
            }
            foreach (Border cb in fchips) PaintFilterChip(cb);
            root.Children.Add(filters);

            if (_admTickets.Count == 0)
            {
                var empty = new TextBlock();
                empty.Text = "暂无反馈";
                empty.FontSize = 11.5;
                empty.Foreground = Theme.Brush(CFaint);
                empty.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Margin = new Thickness(0, 46, 0, 46);
                root.Children.Add(empty);
            }
            else
            {
                var grid = new UniformGrid();
                grid.Columns = _admTickets.Count > 1 ? 2 : 1;
                foreach (FbTicket t in _admTickets)
                {
                    Border card = TicketCard(t, true);
                    card.Margin = new Thickness(0, 0, 8, 8);
                    grid.Children.Add(card);
                }
                root.Children.Add(grid);
            }

            SetFbView(root);
            if (reload) LoadAdmList(_admFilter);
        }

        private void PaintFilterChip(Border c)
        {
            string key = Convert.ToString(c.Tag);
            string cur = _admFilter == null ? "" : _admFilter;
            bool on = key == cur;
            c.Background = Theme.Brush(on ? CAccent : Theme.C(0xFC, 0xFD, 0xFE));
            c.BorderBrush = Theme.Brush(on ? CAccent : CLine);
            var t = c.Child as TextBlock;
            if (t != null) t.Foreground = Theme.Brush(on ? Colors.White : CMuted);
        }

        private void LoadAdmList(string status)
        {
            if (_admBusy) return;
            _admBusy = true;
            var th = new Thread(new ThreadStart(delegate
            {
                string err = null;
                List<FbTicket> list = null;
                try { list = FbApi.AdminList(status); }
                catch (Exception ex) { err = ex.Message; }
                _win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _admBusy = false;
                    if (_fbHost == null) return;
                    if (err != null)
                    {
                        FbTip(err);
                        if (err.IndexOf("权限", StringComparison.Ordinal) >= 0 ||
                            err.IndexOf("过期", StringComparison.Ordinal) >= 0 ||
                            err.IndexOf("登录", StringComparison.Ordinal) >= 0)
                        {
                            FbLocal.ClearAdmin();
                            UpdateAdminPanel();
                            ShowFbList(true);
                        }
                        return;
                    }
                    _admTickets = list;
                    if (_fbView != "adm") return;
                    ShowAdmList(_admFilter, false);
                }));
            }));
            th.IsBackground = true;
            th.Start();
        }

        private void ShowAdmDetail(FbTicket t)
        {
            ShowAdmDetail(t, null);
        }

        private void ShowAdmDetail(FbTicket t, List<FbMsg> preset)
        {
            if (_fbHost == null) return;
            _fbView = "admdetail";
            SetFbHeader(FbText.Category(t.category) + " · " + FbText.Status(t.status),
                (string.IsNullOrEmpty(t.device_label) ? "未知设备" : t.device_label)
                + " · v" + (t.app_version == null ? "?" : t.app_version)
                + (string.IsNullOrEmpty(t.os_version) ? "" : " · " + t.os_version));
            ShowFbNav(true, false);

            var root = new StackPanel();
            root.MaxWidth = 760;

            if (!string.IsNullOrEmpty(t.email))
            {
                var mail = new TextBlock();
                mail.Text = "联系邮箱：" + t.email;
                mail.FontSize = 10;
                mail.Foreground = Theme.Brush(CFaint);
                mail.Margin = new Thickness(0, 0, 0, 10);
                root.Children.Add(mail);
            }

            var msgs = new StackPanel();
            var loading = new TextBlock();
            loading.Text = "加载中…";
            loading.FontSize = 11;
            loading.Foreground = Theme.Brush(CFaint);
            loading.Margin = new Thickness(0, 18, 0, 18);
            loading.HorizontalAlignment = HorizontalAlignment.Center;
            msgs.Children.Add(loading);
            root.Children.Add(msgs);

            var replyBox = FbInput(true, 2000, 88);
            Border wrap = FbBox(replyBox);
            wrap.Margin = new Thickness(0, 16, 0, 0);
            if (t.status == "closed") wrap.Visibility = Visibility.Collapsed;
            root.Children.Add(wrap);

            var btnRow = new StackPanel();
            btnRow.Orientation = Orientation.Horizontal;
            btnRow.HorizontalAlignment = HorizontalAlignment.Right;
            btnRow.Margin = new Thickness(0, 10, 0, 0);

            if (t.status != "closed")
            {
                Border closeBtn = FbGhost("关闭反馈", 0);
                closeBtn.Margin = new Thickness(0, 0, 10, 0);
                closeBtn.MouseLeftButtonUp += delegate
                {
                    var th = new Thread(new ThreadStart(delegate
                    {
                        string err = null;
                        try { FbApi.AdminClose(t.id); }
                        catch (Exception ex) { err = ex.Message; }
                        _win.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (_fbHost == null) return;
                            if (err != null) { FbTip(err); return; }
                            if (_fbView != "admdetail") return;
                            ShowAdmList(_admFilter, true);
                        }));
                    }));
                    th.IsBackground = true;
                    th.Start();
                };
                btnRow.Children.Add(closeBtn);
            }

            Border send = FbPrimary(null, "回复", 0);
            if (t.status != "closed")
            {
                btnRow.Children.Add(send);
                root.Children.Add(btnRow);
            }
            else
            {
                var closedHint = new TextBlock();
                closedHint.Text = "这条反馈已关闭，无法继续回复。";
                closedHint.FontSize = 10.5;
                closedHint.Foreground = Theme.Brush(CFaint);
                closedHint.Margin = new Thickness(0, 14, 0, 0);
                root.Children.Add(closedHint);
            }

            bool sending = false;
            send.MouseLeftButtonUp += delegate
            {
                if (sending) return;
                string body = replyBox.Text == null ? "" : replyBox.Text.Trim();
                if (body.Length == 0) { FbTip("回复内容不能为空"); return; }
                sending = true;
                var th = new Thread(new ThreadStart(delegate
                {
                    string err = null;
                    try { FbApi.AdminReply(t.id, body); }
                    catch (Exception ex) { err = ex.Message; }
                    _win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        sending = false;
                        if (_fbHost == null || _fbView != "admdetail") return;
                        if (err != null) { FbTip(err); return; }
                        t.status = "replied";
                        ShowAdmDetail(t);
                    }));
                }));
                th.IsBackground = true;
                th.Start();
            };

            SetFbView(root);

            if (preset != null)
            {
                msgs.Children.Clear();
                foreach (FbMsg m in preset) msgs.Children.Add(MsgBubble(m, true));
                return;
            }

            var loadTh = new Thread(new ThreadStart(delegate
            {
                string err = null;
                FbThread th = null;
                try { th = FbApi.AdminThread(t.id); }
                catch (Exception ex) { err = ex.Message; }
                _win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_fbHost == null) return;
                    msgs.Children.Clear();
                    if (err != null) { msgs.Children.Add(FbError(err)); return; }
                    if (th != null && th.msgs != null)
                        foreach (FbMsg m in th.msgs) msgs.Children.Add(MsgBubble(m, true));
                }));
            }));
            loadTh.IsBackground = true;
            loadTh.Start();
        }

        // ================= 截图预览（自检） =================
        private FbTicket DemoTicket(string id, string cat, string status, string body,
            string ver, string os, string label, int cnt, int minutesAgo)
        {
            FbTicket t = new FbTicket();
            t.id = id;
            t.category = cat;
            t.status = status;
            t.body = body;
            t.last_body = status == "replied" ? "收到，这个我记下来了，下个版本一起处理。" : body;
            t.app_version = ver;
            t.os_version = os;
            t.device_label = label;
            t.msg_count = cnt;
            t.email = "";
            t.created_at = DateTime.UtcNow.AddMinutes(-minutesAgo).ToString("o");
            t.last_at = DateTime.UtcNow.AddMinutes(-(minutesAgo > 20 ? 20 : minutesAgo)).ToString("o");
            t.unread = status == "replied" ? 1 : 0;
            return t;
        }

        private List<FbMsg> DemoMsgs()
        {
            List<FbMsg> l = new List<FbMsg>();
            FbMsg a = new FbMsg();
            a.id = "m1";
            a.role = "user";
            a.body = "安装 2.0.8 之后，切到游戏里音效会短暂断一下，大约半秒后恢复，想确认是不是驱动重载导致的。";
            a.created_at = DateTime.UtcNow.AddMinutes(-40).ToString("o");
            l.Add(a);
            FbMsg b = new FbMsg();
            b.id = "m2";
            b.role = "author";
            b.body = "收到，这个是切游戏时驱动整体重载造成的，下个版本会改成只重载受影响的通道，就不会断了。";
            b.created_at = DateTime.UtcNow.AddMinutes(-20).ToString("o");
            l.Add(b);
            return l;
        }

        public void PreviewFeedback(string path, string mode)
        {
            SelectNav(5);
            var t = new DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(600);
            t.Tick += delegate
            {
                t.Stop();
                if (mode == "new") ShowFbNew();
                else if (mode == "adminlogin") OpenAdminEntry();
                else if (mode == "detail" && _fbTickets.Count > 0) ShowFbDetail(_fbTickets[0]);
                else if (mode == "admdemo" || mode == "admdemo2")
                {
                    List<FbTicket> ds = new List<FbTicket>();
                    ds.Add(DemoTicket("a", "bug", "open",
                        "安装 2.0.8 之后，切到游戏里音效会短暂断一下，大约半秒后恢复，想确认是不是驱动重载导致的。",
                        "2.0.8", "Windows 11 26100", "台式机 · 玄鸟", 1, 40));
                    ds.Add(DemoTicket("b", "idea", "replied",
                        "希望均衡器能记住每个耳机型号的曲线，换耳机的时候自动套用对应的方案。",
                        "2.0.8", "Windows 11 26100", "笔记本 · 朱雀", 3, 300));
                    ds.Add(DemoTicket("c", "play", "closed",
                        "麦克风降噪开启之后人声有点发闷，关掉就正常。",
                        "2.0.7", "Windows 10 19045", "台式机 · 玄鸟", 4, 2000));
                    _admTickets = ds;
                    _fbDemoMode = true;
                    if (mode == "admdemo2") ShowAdmDetail(ds[0], DemoMsgs());
                    else ShowAdmList(null, false);
                }

                var t2 = new DispatcherTimer();
                t2.Interval = TimeSpan.FromMilliseconds(700);
                t2.Tick += delegate
                {
                    t2.Stop();
                    try
                    {
                        Shots.Capture((FrameworkElement)_win.Content, path);
                    }
                    catch (Exception ex)
                    {
                        try { File.WriteAllText(path, ex.Message); } catch { }
                    }
                    ForceClose();
                };
                t2.Start();
            };
            t.Start();
        }
    }
}
