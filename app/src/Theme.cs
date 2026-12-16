using System;
using System.Collections;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ZhubHub
{
    /// <summary>
    /// 浅色 / 深色主题：浅色保持原外观；深色通过统一色板映射现有画刷（含 XAML 静态资源、硬编码颜色与代码动态创建的颜色）。
    /// </summary>
    internal static class Theme
    {
        private static readonly Dictionary<uint, uint> LightToDark = BuildLightToDark();
        private static readonly Dictionary<uint, uint> DarkToLight = BuildDarkToLight();
        private static readonly Dictionary<uint, SolidColorBrush> SharedBrushes = new Dictionary<uint, SolidColorBrush>();
        private static readonly object SharedBrushLock = new object();

        private static bool _installed;

        /// <summary>命令行 --theme 预览覆盖；不写入设置。</summary>
        public static string PreviewOverride;

        public static bool IsDark { get; private set; }

        public static event Action Changed;

        private static uint Key(Color c)
        {
            return ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | (uint)c.B;
        }

        private static Color FromKey(uint k)
        {
            return Color.FromArgb((byte)(k >> 24), (byte)(k >> 16), (byte)(k >> 8), (byte)k);
        }

        private static void Add(Dictionary<uint, uint> d, uint light, uint dark)
        {
            d[light] = dark;
        }

        private static Dictionary<uint, uint> BuildLightToDark()
        {
            var d = new Dictionary<uint, uint>();
            // 半透明玻璃 / 背景 / 光斑（深色：低亮度、低饱和，压暗环境光）
            Add(d, 0x00D83A2E, 0x00CF4034);
            Add(d, 0x003A78E0, 0x003E66D9);
            Add(d, 0x009C6BD8, 0x009478FF);
            Add(d, 0x2E9C6BD8, 0x169478FF);
            Add(d, 0x33D83A2E, 0x24CF4034);
            Add(d, 0x4A3A78E0, 0x1E3E66D9);
            Add(d, 0x5ED83A2E, 0x26CF4034);
            Add(d, 0x6BFFFFFF, 0xA6080B0F);
            Add(d, 0x8CFFFFFF, 0xCC0B0F14);
            Add(d, 0xB4FFFFFF, 0xD6131920);
            Add(d, 0xB6FFFFFF, 0xE010151B);
            Add(d, 0xC8FFFFFF, 0xDC151C24);
            Add(d, 0xCCFFFFFF, 0xD8181F28);
            Add(d, 0xD2D83A2E, 0xD2CF4034);
            Add(d, 0xDCFFFFFF, 0xEA0D1218);
            Add(d, 0xE2FFFFFF, 0xEE0E131A);
            Add(d, 0xE6C0392B, 0xE6CF4034);
            Add(d, 0xE6FFFFFF, 0xDE1F2731);
            Add(d, 0xECFFFFFF, 0xF00F141B);
            Add(d, 0xF2FFFFFF, 0xF211161E);
            Add(d, 0xF6FFFFFF, 0xF4121820);
            Add(d, 0xF7FFFFFF, 0xF80D1218);
            Add(d, 0xFBFFFFFF, 0xF60E131A);
            // 文本
            Add(d, 0xFF15181C, 0xFFD5DCE4);
            Add(d, 0xFF5B636B, 0xFF8B97A4);
            Add(d, 0xFF6B737A, 0xFF84909D);
            Add(d, 0xFF8E959D, 0xFF586470);
            Add(d, 0xFF9AA1A8, 0xFF6E7A87);
            Add(d, 0xFFB4BAC0, 0xFF727E8A);
            Add(d, 0xFFB0605A, 0xFF9E6660);
            // 品牌色 / 状态色
            Add(d, 0xFFD83A2E, 0xFFCF4034);
            Add(d, 0xFFAF3226, 0xFFE06A5E);
            Add(d, 0xFFFDECEA, 0xFF2B1817);
            Add(d, 0xFFF3C9C4, 0xFF472726);
            Add(d, 0xFFF0B9B3, 0xFF53302D);
            Add(d, 0xFFF6D9D5, 0xFF38211F);
            Add(d, 0xFFFBD9D5, 0xFF3B2220);
            Add(d, 0xFF2E9E6E, 0xFF2E9E70);
            Add(d, 0xFFE6F5EE, 0xFF12251C);
            Add(d, 0xFF9A6A10, 0xFFC7963E);
            Add(d, 0xFFC98A16, 0xFFBD8A2F);
            Add(d, 0xFFE0A030, 0xFFD0A040);
            Add(d, 0xFFFDF1E3, 0xFF2A2319);
            Add(d, 0xFFFDF3E4, 0xFF2B241A);
            Add(d, 0xFFF4DFBC, 0xFF463720);
            // 描边 / 分隔线 / 底色
            Add(d, 0xFF1F3352, 0xFF04060A);
            Add(d, 0xFFDCE1E8, 0xFF1D2631);
            Add(d, 0xFFE2E7ED, 0xFF212A35);
            Add(d, 0xFFE4E8ED, 0xFF1C252F);
            Add(d, 0xFFE6EAF0, 0xFF232D39);
            Add(d, 0xFFE7EAED, 0xFF1F2833);
            Add(d, 0xFFE7EAEF, 0xFF202934);
            Add(d, 0xFFE8ECF2, 0xFF1B2735);
            Add(d, 0xFFE9EDF2, 0xFF1D2834);
            Add(d, 0xFFE9EDF3, 0xFF06080B);
            Add(d, 0xFFECEEF1, 0xFF1E2732);
            Add(d, 0xFFEDF0F4, 0xFF171F28);
            Add(d, 0xFFEEF0F3, 0xFF18212B);
            Add(d, 0xFFE1E6ED, 0xFF222C38);
            Add(d, 0xFFDDE0E4, 0xFF252F3C);
            Add(d, 0xFFD5DADF, 0xFF29333F);
            Add(d, 0xFFD5DAE1, 0xFF2A3440);
            Add(d, 0xFFC7CDD3, 0xFF374350);
            Add(d, 0xFFC9D3DF, 0xFF232C37);
            Add(d, 0xFFC4C8CC, 0xFF414C58);
            Add(d, 0xFFD9DDE2, 0xFF2C3642);
            Add(d, 0xFFF0F2F4, 0xFF141A22);
            Add(d, 0xFFF1F3F7, 0xFF161D25);
            Add(d, 0xFFF2F4F7, 0xFF121820);
            Add(d, 0xFFF2F4F8, 0xFF10161D);
            Add(d, 0xFFF4F6F9, 0xFF151C24);
            Add(d, 0xFFF5F6F8, 0xFF131A21);
            Add(d, 0xFFF7F9FC, 0xFF171E26);
            Add(d, 0xFFFBFCFE, 0xFF181F28);
            Add(d, 0xFFFCFDFE, 0xFF1A222C);
            Add(d, 0xFFF8FAFD, 0xFF090C10);
            Add(d, 0xFFE6EBF1, 0xFF05070A);
            return d;
        }

        private static Dictionary<uint, uint> BuildDarkToLight()
        {
            var d = new Dictionary<uint, uint>();
            foreach (KeyValuePair<uint, uint> kv in LightToDark)
            {
                if (!d.ContainsKey(kv.Value)) d[kv.Value] = kv.Key;
            }
            return d;
        }

        public static Color Map(Color c, bool dark)
        {
            uint k = Key(c);
            uint target;
            if (dark)
            {
                if (LightToDark.TryGetValue(k, out target)) return FromKey(target);
            }
            else
            {
                if (DarkToLight.TryGetValue(k, out target)) return FromKey(target);
            }
            return c;
        }

        public static Color Map(Color c) { return Map(c, IsDark); }

        public static Color C(byte r, byte g, byte b)
        {
            return Map(Color.FromRgb(r, g, b), IsDark);
        }

        public static Color C(byte a, byte r, byte g, byte b)
        {
            return Map(Color.FromArgb(a, r, g, b), IsDark);
        }

        /// <summary>按最终颜色共享并冻结纯色画刷；动态控件复用同一实例，避免反复分配新对象。</summary>
        public static SolidColorBrush Brush(Color c)
        {
            uint k = Key(c);
            lock (SharedBrushLock)
            {
                SolidColorBrush b;
                if (SharedBrushes.TryGetValue(k, out b)) return b;
                b = new SolidColorBrush(c);
                b.Freeze();
                SharedBrushes[k] = b;
                return b;
            }
        }

        /// <summary>卡片/弹窗底色：浅色为接近纯白（可映射），深色为深色面板。</summary>
        public static Color CardColor
        {
            get { return IsDark ? Color.FromRgb(0x1A, 0x22, 0x2C) : Color.FromRgb(0xFC, 0xFD, 0xFE); }
        }

        public static Brush CardBrush { get { return Brush(CardColor); } }

        /// <summary>让独立窗口/弹窗在显示时自动套用当前主题（浅色启动后再切深色也会随 SetDark 重映射）。</summary>
        public static void Track(Window w)
        {
            if (w == null) return;
            try { Motion.Attach(w); } catch { }
            RoutedEventHandler h = delegate
            {
                try { ApplyTree(w, IsDark); } catch { }
                try { Motion.DialogIn(w); } catch { }
            };
            w.Loaded += h;
            w.ContentRendered += delegate
            {
                try { ApplyTree(w, IsDark); } catch { }
                try { Motion.DialogIn(w); } catch { }
            };
            try { if (w.IsLoaded) { ApplyTree(w, IsDark); Motion.DialogIn(w); } } catch { }
        }

        private static Style _scrollLight, _scrollDark, _comboLight, _comboDark;

        private static Style GetScrollBarStyle(bool dark)
        {
            if (dark && _scrollDark != null) return _scrollDark;
            if (!dark && _scrollLight != null) return _scrollLight;
            string thumb = dark ? "#3A4756" : "#D9DDE2";
            string hover = dark ? "#4B5A6B" : "#C4C8CC";
            string xaml = @"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>
  <Setter Property='Width' Value='11'/>
  <Setter Property='MinWidth' Value='11'/>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ScrollBar'>
        <Grid Background='Transparent'>
          <Track x:Name='PART_Track' IsDirectionReversed='True' Focusable='False'>
            <Track.DecreaseRepeatButton>
              <RepeatButton Command='{x:Static ScrollBar.PageUpCommand}' Focusable='False'>
                <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template>
              </RepeatButton>
            </Track.DecreaseRepeatButton>
            <Track.IncreaseRepeatButton>
              <RepeatButton Command='{x:Static ScrollBar.PageDownCommand}' Focusable='False'>
                <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template>
              </RepeatButton>
            </Track.IncreaseRepeatButton>
            <Track.Thumb>
              <Thumb Focusable='False'>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'>
                    <Border x:Name='ThumbBd' Background='__THUMB__' CornerRadius='4' Margin='2'/>
                    <ControlTemplate.Triggers>
                      <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='ThumbBd' Property='Background' Value='__HOVER__'/></Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </Grid>
        <ControlTemplate.Triggers>
          <Trigger Property='Orientation' Value='Horizontal'>
            <Setter Property='Width' Value='Auto'/>
            <Setter Property='MinWidth' Value='0'/>
            <Setter Property='Height' Value='11'/>
            <Setter Property='MinHeight' Value='11'/>
            <Setter TargetName='PART_Track' Property='IsDirectionReversed' Value='False'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";
            Style st = (Style)XamlReader.Parse(xaml.Replace("__THUMB__", thumb).Replace("__HOVER__", hover));
            if (dark) _scrollDark = st; else _scrollLight = st;
            return st;
        }

        private static Style GetComboBoxStyle(bool dark)
        {
            if (dark && _comboDark != null) return _comboDark;
            if (!dark && _comboLight != null) return _comboLight;
            string bg = dark ? "#1A222C" : "#F4F6F9";
            string fg = dark ? "#D5DCE4" : "#15181C";
            string line = dark ? "#2A3542" : "#E2E7ED";
            string hover = dark ? "#25303D" : "#E9EDF2";
            string sel = dark ? "#2B1817" : "#FDECEA";
            string xaml = @"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBox'>
  <Setter Property='Foreground' Value='__FG__'/>
  <Setter Property='Background' Value='__BG__'/>
  <Setter Property='BorderBrush' Value='__LINE__'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ComboBox'>
        <Grid>
          <Border x:Name='MainBd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='8'/>
          <ContentPresenter IsHitTestVisible='False' Content='{TemplateBinding SelectionBoxItem}' ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' ContentStringFormat='{TemplateBinding SelectionBoxItemStringFormat}' Margin='8,0,24,0' VerticalAlignment='Center' HorizontalAlignment='Left' TextElement.Foreground='{TemplateBinding Foreground}'/>
          <TextBlock IsHitTestVisible='False' Text='&#xE70D;' FontFamily='Segoe MDL2 Assets' FontSize='9' Foreground='{TemplateBinding Foreground}' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,8,0'/>
          <ToggleButton Focusable='False' ClickMode='Press' IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
            <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border Background='Transparent'/></ControlTemplate></ToggleButton.Template>
          </ToggleButton>
          <Popup x:Name='PART_Popup' IsOpen='{TemplateBinding IsDropDownOpen}' Placement='Bottom' AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>
            <Border Background='__BG__' BorderBrush='__LINE__' BorderThickness='1' CornerRadius='8' Margin='0,3,0,0' MinWidth='{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}' MaxHeight='220'>
              <ScrollViewer VerticalScrollBarVisibility='Auto'><ItemsPresenter/></ScrollViewer>
            </Border>
          </Popup>
        </Grid>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
  <Setter Property='ItemContainerStyle'>
    <Setter.Value>
      <Style TargetType='ComboBoxItem'>
        <Setter Property='Foreground' Value='__FG__'/>
        <Setter Property='Background' Value='Transparent'/>
        <Setter Property='Template'>
          <Setter.Value>
            <ControlTemplate TargetType='ComboBoxItem'>
              <Border x:Name='Bd' Background='{TemplateBinding Background}' CornerRadius='6' Padding='8,5' Margin='3,2'>
                <ContentPresenter TextElement.Foreground='{TemplateBinding Foreground}'/>
              </Border>
              <ControlTemplate.Triggers>
                <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Bd' Property='Background' Value='__HOVER__'/></Trigger>
                <Trigger Property='IsSelected' Value='True'><Setter TargetName='Bd' Property='Background' Value='__SEL__'/></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
          </Setter.Value>
        </Setter>
      </Style>
    </Setter.Value>
  </Setter>
</Style>";
            string x2 = xaml.Replace("__BG__", bg).Replace("__FG__", fg).Replace("__LINE__", line).Replace("__HOVER__", hover).Replace("__SEL__", sel);
            Style st = (Style)XamlReader.Parse(x2);
            if (dark) _comboDark = st; else _comboLight = st;
            return st;
        }

        public static void Install()
        {
            if (_installed) return;
            _installed = true;
            EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent,
                new RoutedEventHandler(OnElementLoaded), true);
        }

        private static void OnElementLoaded(object sender, RoutedEventArgs e)
        {
            if (!IsDark) return;
            FrameworkElement fe = sender as FrameworkElement;
            if (fe == null) return;
            try { ApplyElement(fe, true); } catch { }
        }

        public static void SetDark(bool dark, bool applyNow)
        {
            IsDark = dark;
            if (applyNow)
            {
                if (Application.Current != null)
                {
                    foreach (Window w in Application.Current.Windows)
                    {
                        try { ApplyTree(w, dark); } catch { }
                    }
                }
                Action h = Changed;
                if (h != null) h();
            }
        }

        public static void ApplyTree(DependencyObject root, bool dark)
        {
            if (root == null) return;
            ApplyElement(root, dark);
            int n = 0;
            try { n = VisualTreeHelper.GetChildrenCount(root); } catch { n = 0; }
            for (int i = 0; i < n; i++)
            {
                DependencyObject child = null;
                try { child = VisualTreeHelper.GetChild(root, i); } catch { }
                if (child != null) ApplyTree(child, dark);
            }
        }

        private static void ApplyElement(DependencyObject o, bool dark)
        {
            FrameworkElement fe = o as FrameworkElement;
            if (fe != null)
            {
                try { ApplyResources(fe.Resources, dark); } catch { }
            }
            if (o is ScrollBar)
            {
                try
                {
                    Style sst = GetScrollBarStyle(dark);
                    if (!ReferenceEquals(((ScrollBar)o).Style, sst)) ((ScrollBar)o).Style = sst;
                }
                catch { }
            }
            if (o is ComboBox)
            {
                try
                {
                    Style cst = GetComboBoxStyle(dark);
                    if (!ReferenceEquals(((ComboBox)o).Style, cst)) ((ComboBox)o).Style = cst;
                }
                catch { }
            }

            // 先处理本地值里所有画刷属性（含非标准 Brush 属性）
            try
            {
                var todo = new List<KeyValuePair<DependencyProperty, Brush>>();
                LocalValueEnumerator e = o.GetLocalValueEnumerator();
                while (e.MoveNext())
                {
                    Brush b = e.Current.Value as Brush;
                    if (b != null) todo.Add(new KeyValuePair<DependencyProperty, Brush>(e.Current.Property, b));
                }
                for (int i = 0; i < todo.Count; i++) ApplyBrushValue(o, todo[i].Key, todo[i].Value, dark);
            }
            catch { }

            // 再处理常用属性生效值：覆盖 Style Setter 里冻结的字面颜色
            if (o is Border)
            {
                ApplyProperty(o, Border.BackgroundProperty, dark);
                ApplyProperty(o, Border.BorderBrushProperty, dark);
            }
            if (o is Panel)
            {
                ApplyProperty(o, Panel.BackgroundProperty, dark);
            }
            if (o is Control)
            {
                ApplyProperty(o, Control.BackgroundProperty, dark);
                ApplyProperty(o, Control.ForegroundProperty, dark);
                ApplyProperty(o, Control.BorderBrushProperty, dark);
            }
            if (o is TextBlock)
            {
                ApplyProperty(o, TextBlock.ForegroundProperty, dark);
                ApplyProperty(o, TextBlock.BackgroundProperty, dark);
            }
            if (o is Shape)
            {
                ApplyProperty(o, Shape.FillProperty, dark);
                ApplyProperty(o, Shape.StrokeProperty, dark);
            }

            // 阴影颜色
            UIElement ue = o as UIElement;
            if (ue != null)
            {
                try { ApplyEffectProperty(ue, dark); } catch { }
            }
        }

        private static void ApplyProperty(DependencyObject o, DependencyProperty dp, bool dark)
        {
            object v = null;
            try { v = o.GetValue(dp); } catch { return; }
            Brush b = v as Brush;
            if (b == null) return;
            ApplyBrushValue(o, dp, b, dark);
        }

        private static void ApplyBrushValue(DependencyObject o, DependencyProperty dp, Brush b, bool dark)
        {
            if (b == null) return;
            try
            {
                if (b.IsFrozen)
                {
                    Brush mapped = CloneMapped(b, dark);
                    if (mapped != null && !ReferenceEquals(mapped, b))
                    {
                        o.SetValue(dp, mapped);
                    }
                }
                else
                {
                    MapBrushInPlace(b, dark);
                }
            }
            catch { }
        }

        private static void ApplyResources(ResourceDictionary dict, bool dark)
        {
            if (dict == null) return;
            var keys = new List<object>();
            foreach (object k in dict.Keys) keys.Add(k);
            for (int i = 0; i < keys.Count; i++)
            {
                object key = keys[i];
                object val = null;
                try { val = dict[key]; } catch { continue; }
                Brush b = val as Brush;
                if (b != null)
                {
                    string ks = key as string;
                    if (ks == "GlassRim" && b is LinearGradientBrush)
                    {
                        LinearGradientBrush gr = (LinearGradientBrush)b;
                        if (gr.IsFrozen)
                        {
                            try { dict[key] = CloneGlassRim(gr, dark); } catch { }
                        }
                        else ApplyGlassRim(gr, dark);
                        continue;
                    }
                    if (b.IsFrozen)
                    {
                        Brush mapped = CloneMapped(b, dark);
                        if (mapped != null && !ReferenceEquals(mapped, b))
                        {
                            try { dict[key] = mapped; } catch { }
                        }
                    }
                    else
                    {
                        MapBrushInPlace(b, dark);
                    }
                    continue;
                }
                Style st = val as Style;
                if (st != null)
                {
                    try { ApplyStyle(st, dark); } catch { }
                    continue;
                }
                ResourceDictionary sub = val as ResourceDictionary;
                if (sub != null)
                {
                    try { ApplyResources(sub, dark); } catch { }
                }
            }
        }

        private static void ApplyStyle(Style st, bool dark)
        {
            if (st == null) return;
            foreach (SetterBase sb in st.Setters)
            {
                Setter s = sb as Setter;
                if (s == null) continue;
                Brush b = s.Value as Brush;
                if (b != null)
                {
                    if (b.IsFrozen)
                    {
                        Brush mapped = CloneMapped(b, dark);
                        if (mapped != null && !ReferenceEquals(mapped, b))
                        {
                            try { s.Value = mapped; } catch { }
                        }
                    }
                    else
                    {
                        MapBrushInPlace(b, dark);
                    }
                }
                DropShadowEffect fx = s.Value as DropShadowEffect;
                if (fx != null)
                {
                    try
                    {
                        if (!fx.IsFrozen) fx.Color = Map(fx.Color, dark);
                        else
                        {
                            DropShadowEffect clone = CloneEffect(fx, dark);
                            if (clone != null) s.Value = clone;
                        }
                    }
                    catch { }
                }
            }
        }

        private static LinearGradientBrush CloneGlassRim(LinearGradientBrush g, bool dark)
        {
            LinearGradientBrush ng = new LinearGradientBrush();
            ng.StartPoint = g.StartPoint;
            ng.EndPoint = g.EndPoint;
            for (int i = 0; i < g.GradientStops.Count; i++)
            {
                GradientStop gs = g.GradientStops[i];
                Color c = gs.Color;
                if (i == 0) c = dark ? Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF) : Colors.White;
                else if (i == 1) c = dark ? Color.FromRgb(0x23, 0x2C, 0x37) : Color.FromRgb(0xC9, 0xD3, 0xDF);
                else c = Map(c, dark);
                ng.GradientStops.Add(new GradientStop(c, gs.Offset));
            }
            return ng;
        }

        private static void ApplyGlassRim(LinearGradientBrush g, bool dark)
        {
            if (g.GradientStops.Count == 0) return;
            if (dark)
            {
                g.GradientStops[0].Color = Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF);
                if (g.GradientStops.Count > 1) g.GradientStops[1].Color = Color.FromRgb(0x23, 0x2C, 0x37);
            }
            else
            {
                g.GradientStops[0].Color = Colors.White;
                if (g.GradientStops.Count > 1) g.GradientStops[1].Color = Color.FromRgb(0xC9, 0xD3, 0xDF);
            }
        }

        private static bool IsStageGlow(RadialGradientBrush g, bool dark)
        {
            if (g.GradientStops.Count != 2) return false;
            Color c0 = g.GradientStops[0].Color;
            Color c1 = g.GradientStops[1].Color;
            if (c1.A != 0 || c1.R != 0xFF || c1.G != 0xFF || c1.B != 0xFF) return false;
            return c0.R == 0xFF && c0.G == 0xFF && c0.B == 0xFF && (c0.A == 0xFF || c0.A == 0x0C || c0.A == 0x08);
        }

        private static RadialGradientBrush CloneStageGlow(RadialGradientBrush g, bool dark)
        {
            RadialGradientBrush ng = new RadialGradientBrush();
            ng.Center = g.Center;
            ng.GradientOrigin = g.GradientOrigin;
            ng.RadiusX = g.RadiusX;
            ng.RadiusY = g.RadiusY;
            ng.MappingMode = g.MappingMode;
            ng.SpreadMethod = g.SpreadMethod;
            ng.Opacity = g.Opacity;
            ng.GradientStops.Add(new GradientStop(dark ? Color.FromArgb(0x08, 0xFF, 0xFF, 0xFF) : Colors.White, 0));
            ng.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 1));
            return ng;
        }

        private static void MapBrushInPlace(Brush b, bool dark)
        {
            if (b == null || b.IsFrozen) return;
            SolidColorBrush sb = b as SolidColorBrush;
            if (sb != null)
            {
                Color c = Map(sb.Color, dark);
                if (c != sb.Color) sb.Color = c;
                return;
            }
            RadialGradientBrush rgb = b as RadialGradientBrush;
            if (rgb != null && IsStageGlow(rgb, dark))
            {
                rgb.GradientStops[0].Color = dark ? Color.FromArgb(0x08, 0xFF, 0xFF, 0xFF) : Colors.White;
                return;
            }
            GradientBrush gb = b as GradientBrush;
            if (gb != null)
            {
                for (int i = 0; i < gb.GradientStops.Count; i++)
                {
                    GradientStop gs = gb.GradientStops[i];
                    Color c = Map(gs.Color, dark);
                    if (c != gs.Color) gs.Color = c;
                }
            }
        }

        private static Brush CloneMapped(Brush b, bool dark)
        {
            SolidColorBrush sb = b as SolidColorBrush;
            if (sb != null)
            {
                Color mapped = Map(sb.Color, dark);
                if (mapped == sb.Color) return b;
                SolidColorBrush nb = new SolidColorBrush(mapped);
                nb.Opacity = sb.Opacity;
                return nb;
            }
            LinearGradientBrush lgb = b as LinearGradientBrush;
            if (lgb != null)
            {
                bool isRim = lgb.GradientStops.Count == 2 &&
                    ((dark && lgb.GradientStops[0].Color == Colors.White && lgb.GradientStops[1].Color == Color.FromRgb(0xC9, 0xD3, 0xDF)) ||
                     (!dark && lgb.GradientStops[0].Color == Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF) && lgb.GradientStops[1].Color == Color.FromRgb(0x23, 0x2C, 0x37)));
                if (isRim) return CloneGlassRim(lgb, dark);
                bool changed = false;
                for (int i = 0; i < lgb.GradientStops.Count; i++)
                {
                    if (Map(lgb.GradientStops[i].Color, dark) != lgb.GradientStops[i].Color) { changed = true; break; }
                }
                if (!changed) return b;
                LinearGradientBrush ng = new LinearGradientBrush();
                ng.StartPoint = lgb.StartPoint;
                ng.EndPoint = lgb.EndPoint;
                ng.MappingMode = lgb.MappingMode;
                ng.SpreadMethod = lgb.SpreadMethod;
                ng.Opacity = lgb.Opacity;
                for (int i = 0; i < lgb.GradientStops.Count; i++)
                {
                    GradientStop gs = lgb.GradientStops[i];
                    ng.GradientStops.Add(new GradientStop(Map(gs.Color, dark), gs.Offset));
                }
                return ng;
            }
            RadialGradientBrush rgb = b as RadialGradientBrush;
            if (rgb != null)
            {
                if (IsStageGlow(rgb, dark)) return CloneStageGlow(rgb, dark);
                bool changed = false;
                for (int i = 0; i < rgb.GradientStops.Count; i++)
                {
                    if (Map(rgb.GradientStops[i].Color, dark) != rgb.GradientStops[i].Color) { changed = true; break; }
                }
                if (!changed) return b;
                RadialGradientBrush ng = new RadialGradientBrush();
                ng.Center = rgb.Center;
                ng.GradientOrigin = rgb.GradientOrigin;
                ng.RadiusX = rgb.RadiusX;
                ng.RadiusY = rgb.RadiusY;
                ng.MappingMode = rgb.MappingMode;
                ng.SpreadMethod = rgb.SpreadMethod;
                ng.Opacity = rgb.Opacity;
                for (int i = 0; i < rgb.GradientStops.Count; i++)
                {
                    GradientStop gs = rgb.GradientStops[i];
                    ng.GradientStops.Add(new GradientStop(Map(gs.Color, dark), gs.Offset));
                }
                return ng;
            }
            return b;
        }

        private static void ApplyEffectProperty(UIElement ue, bool dark)
        {
            Effect fx = ue.Effect;
            if (fx == null) return;
            DropShadowEffect sh = fx as DropShadowEffect;
            if (sh == null) return;
            if (sh.IsFrozen)
            {
                DropShadowEffect clone = CloneEffect(sh, dark);
                if (clone != null) ue.SetValue(UIElement.EffectProperty, clone);
            }
            else
            {
                sh.Color = Map(sh.Color, dark);
            }
        }

        private static DropShadowEffect CloneEffect(DropShadowEffect sh, bool dark)
        {
            Color mapped = Map(sh.Color, dark);
            if (mapped == sh.Color) return null;
            DropShadowEffect n = new DropShadowEffect();
            n.Color = mapped;
            n.BlurRadius = sh.BlurRadius;
            n.ShadowDepth = sh.ShadowDepth;
            n.Direction = sh.Direction;
            n.Opacity = sh.Opacity;
            n.RenderingBias = sh.RenderingBias;
            return n;
        }
    }
}