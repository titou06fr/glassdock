using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using D = System.Drawing;
using WinForms = System.Windows.Forms;

namespace GlassDock
{
    // ====================================================================== Thème

    static class Theme
    {
        public static readonly FontFamily Font = new FontFamily("Segoe UI Variable Text, Segoe UI");
        public static bool Light = true;

        public static void Init(Application app)
        {
            try
            {
                object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
                Light = !(v is int) || (int)v != 0;
            }
            catch { }
            var r = app.Resources;
            if (Light)
            {
                Set(r, "Fg", "#FF1D1D1F"); Set(r, "SubFg", "#FF6E6E73"); Set(r, "CardBg", "#99FFFFFF");
                Set(r, "ControlBg", "#1A000000"); Set(r, "ControlBorder", "#14000000"); Set(r, "Knob", "#FFFFFFFF");
                Set(r, "MenuBg", "#F5F7F7F9"); Set(r, "MenuBorder", "#22000000"); Set(r, "SeparatorBrush", "#1A000000");
                Set(r, "ScrollThumbBrush", "#40000000"); Set(r, "WindowBg", "#FFF3F3F5"); Set(r, "Hover", "#14000000");
            }
            else
            {
                Set(r, "Fg", "#FFF5F5F7"); Set(r, "SubFg", "#FFA1A1A6"); Set(r, "CardBg", "#1FFFFFFF");
                Set(r, "ControlBg", "#26FFFFFF"); Set(r, "ControlBorder", "#1AFFFFFF"); Set(r, "Knob", "#FFE5E5EA");
                Set(r, "MenuBg", "#F22B2B2E"); Set(r, "MenuBorder", "#33FFFFFF"); Set(r, "SeparatorBrush", "#26FFFFFF");
                Set(r, "ScrollThumbBrush", "#50FFFFFF"); Set(r, "WindowBg", "#FF202022"); Set(r, "Hover", "#1AFFFFFF");
            }
            Set(r, "Accent", "#FF0A84FF");
            Set(r, "AccentSoft", "#400A84FF");
            using (var s = typeof(Theme).Assembly.GetManifestResourceStream("Styles.xaml"))
                r.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(s));
        }

        static void Set(ResourceDictionary r, string key, string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            r[key] = b;
        }

        public static Color ParseColor(string s, Color fallback)
        {
            try { return (Color)ColorConverter.ConvertFromString(s); } catch { return fallback; }
        }

        /// <summary>Fond acrylique Windows 11 pour les fenêtres normales (paramètres, sélecteur…).</summary>
        public static void ApplyBackdrop(Window w)
        {
            w.FontFamily = Font;
            w.SetResourceReference(Control.ForegroundProperty, "Fg");
            w.Background = Brushes.Transparent;
            w.SourceInitialized += (s, e) =>
            {
                IntPtr h = new WindowInteropHelper(w).Handle;
                int dark = Light ? 0 : 1;
                Native.DwmSetWindowAttribute(h, 20, ref dark, 4);
                bool ok = false;
                if (Native.WindowsBuild >= 22621)
                {
                    HwndSource.FromHwnd(h).CompositionTarget.BackgroundColor = Colors.Transparent;
                    var m = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                    Native.DwmExtendFrameIntoClientArea(h, ref m);
                    int type = 3;
                    ok = Native.DwmSetWindowAttribute(h, 38, ref type, 4) == 0;
                }
                if (!ok) w.SetResourceReference(Window.BackgroundProperty, "WindowBg");
            };
        }

        public static TextBlock Sub(string text)
        {
            var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 4) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
            return t;
        }

        public static Button Btn(string text, bool accent, Action click)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 4, 8, 4) };
            if (accent) b.SetResourceReference(FrameworkElement.StyleProperty, "AccentButton");
            b.Click += (s, e) => click();
            return b;
        }
    }

    // ====================================================================== Logo

    static class Logo
    {
        static D.Drawing2D.GraphicsPath Round(D.RectangleF r, float rad)
        {
            var p = new D.Drawing2D.GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static D.Bitmap Draw(int s)
        {
            var bmp = new D.Bitmap(s, s, D.Imaging.PixelFormat.Format32bppArgb);
            using (var g = D.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = D.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(D.Color.Transparent);
                var rect = new D.RectangleF(s * 0.03f, s * 0.03f, s * 0.94f, s * 0.94f);
                using (var path = Round(rect, s * 0.22f))
                using (var br = new D.Drawing2D.LinearGradientBrush(rect, D.Color.FromArgb(255, 100, 210, 255), D.Color.FromArgb(255, 94, 92, 230), 60f))
                    g.FillPath(br, path);
                var barR = new D.RectangleF(s * 0.13f, s * 0.17f, s * 0.74f, s * 0.32f);
                using (var path = Round(barR, s * 0.1f))
                using (var br = new D.SolidBrush(D.Color.FromArgb(105, 255, 255, 255)))
                using (var pen = new D.Pen(D.Color.FromArgb(230, 255, 255, 255), Math.Max(1f, s / 60f)))
                {
                    g.FillPath(br, path);
                    g.DrawPath(pen, path);
                }
                float ic = s * 0.16f, gap = s * 0.055f;
                float tx = s / 2f - (3 * ic + 2 * gap) / 2, ty = barR.Y + (barR.Height - ic) / 2;
                for (int i = 0; i < 3; i++)
                    using (var p = Round(new D.RectangleF(tx + i * (ic + gap), ty, ic, ic), ic * 0.28f))
                    using (var b = new D.SolidBrush(D.Color.FromArgb(245, 255, 255, 255)))
                        g.FillPath(b, p);
            }
            return bmp;
        }

        public static ImageSource ToImageSource(int s)
        {
            using (var bmp = Draw(s))
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, D.Imaging.ImageFormat.Png);
                ms.Position = 0;
                var bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = ms; bi.EndInit();
                bi.Freeze();
                return bi;
            }
        }

        /// <summary>Écrit un .ico multi-tailles (utilisé à la compilation pour l'icône de l'exe).</summary>
        public static void WriteIco(string path)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
            var data = new List<byte[]>();
            foreach (int s in sizes)
            {
                using (var b = Draw(s))
                {
                    if (s >= 256)
                    {
                        using (var ms = new MemoryStream()) { b.Save(ms, D.Imaging.ImageFormat.Png); data.Add(ms.ToArray()); }
                        continue;
                    }
                    // Entrée BMP classique (BGRA de bas en haut + masque)
                    var bd = b.LockBits(new D.Rectangle(0, 0, s, s), D.Imaging.ImageLockMode.ReadOnly, D.Imaging.PixelFormat.Format32bppArgb);
                    var px = new byte[s * s * 4];
                    System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, px, 0, px.Length);
                    b.UnlockBits(bd);
                    int maskRow = ((s + 31) / 32) * 4;
                    using (var ms = new MemoryStream())
                    using (var w = new BinaryWriter(ms))
                    {
                        w.Write(40); w.Write(s); w.Write(s * 2); w.Write((short)1); w.Write((short)32);
                        w.Write(0); w.Write(s * s * 4 + maskRow * s); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
                        for (int y = s - 1; y >= 0; y--) w.Write(px, y * s * 4, s * 4);
                        w.Write(new byte[maskRow * s]);
                        data.Add(ms.ToArray());
                    }
                }
            }
            using (var fs = File.Create(path))
            using (var w = new BinaryWriter(fs))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte d = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                    w.Write(d); w.Write(d); w.Write((byte)0); w.Write((byte)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(data[i].Length); w.Write(offset);
                    offset += data[i].Length;
                }
                foreach (var d in data) w.Write(d);
            }
        }
    }

    // ====================================================================== Petite boîte de saisie

    class InputDialog : Window
    {
        TextBox box;
        string result;

        public static string Ask(string title, string prompt, string value)
        {
            var d = new InputDialog(title, prompt, value);
            d.ShowDialog();
            return d.result;
        }

        InputDialog(string title, string prompt, string value)
        {
            Title = title; Width = 400; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; Topmost = true; ShowInTaskbar = false;
            Theme.ApplyBackdrop(this);
            var sp = new StackPanel { Margin = new Thickness(20) };
            sp.Children.Add(new TextBlock { Text = prompt, Margin = new Thickness(0, 0, 0, 8) });
            box = new TextBox { Text = value ?? "" };
            sp.Children.Add(box);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var cancel = Theme.Btn("Annuler", false, Close);
            cancel.IsCancel = true;
            var ok = Theme.Btn("OK", true, () => { result = box.Text; Close(); });
            ok.IsDefault = true; ok.MinWidth = 80; ok.Margin = new Thickness(0, 4, 0, 4);
            row.Children.Add(cancel); row.Children.Add(ok);
            sp.Children.Add(row);
            Content = sp;
            Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
        }
    }

    // ====================================================================== Paramètres

    public class SettingsWindow : Window
    {
        DockConfig c;
        List<Ellipse> swatches = new List<Ellipse>();
        static readonly string[] Presets = { "#FFFFFF", "#1C1C1E", "#0A84FF", "#5E5CE6", "#BF5AF2", "#FF375F", "#FF9F0A", "#30D158", "#64D2FF" };

        public SettingsWindow()
        {
            c = Program.Config;
            Title = "Paramètres de GlassDock";
            // Taille raisonnable et centrée, sous le Dock (qui reste affiché pendant les réglages)
            var wa = SystemParameters.WorkArea;
            Width = 480; Height = Math.Max(380, Math.Min(620, wa.Height - 220)); MinWidth = 420; MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Theme.ApplyBackdrop(this);

            var st = new StackPanel { Margin = new Thickness(22, 14, 22, 24) };
            Content = new ScrollViewer { Content = st, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

            // DockPanel (et non StackPanel horizontal) : le texte connaît sa largeur et passe à la ligne au lieu d'être coupé
            var hdr = new DockPanel { Margin = new Thickness(2, 0, 0, 12) };
            hdr.Children.Add(new Image { Width = 46, Height = 46, Source = Logo.ToImageSource(96), Margin = new Thickness(0, 0, 14, 0) });
            var ht = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            ht.Children.Add(new TextBlock { Text = "GlassDock", FontSize = 22, FontWeight = FontWeights.SemiBold });
            ht.Children.Add(Theme.Sub("Votre Dock en verre, à portée de souris. Les réglages s'appliquent en direct."));
            hdr.Children.Add(ht);
            st.Children.Add(hdr);

            // --- Contenu
            var k = Card(st, "Contenu");
            var row = new WrapPanel();
            row.Children.Add(Theme.Btn("Ajouter des applications…", true, Program.ShowPicker));
            row.Children.Add(Theme.Btn("Ajouter un séparateur", false, () => Program.Dock.AddSeparator()));
            row.Children.Add(Theme.Btn("Contenu par défaut", false, () =>
            {
                if (MessageBox.Show(this, "Remplacer le contenu du Dock par les applications par défaut ?", "GlassDock", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    c.Items = DockConfig.DefaultItems();
                    Program.Dock.ReloadAll();
                    Program.SaveSoon();
                }
            }));
            k.Children.Add(row);
            k.Children.Add(Theme.Sub("Astuces : glissez-déposez fichiers, dossiers ou raccourcis sur le Dock. Faites glisser une icône pour la déplacer, " +
                                     "ou vers le bas, hors du Dock, pour la retirer. Clic droit sur une icône : renommer, changer l'icône… Maj + clic : nouvelle fenêtre."));

            // --- Apparence
            var a = Card(st, "Apparence");
            a.Children.Add(SliderRow("Taille des icônes", 32, 96, c.IconSize, "{0:0} px", v => c.IconSize = Math.Round(v)));
            a.Children.Add(Toggle("Agrandissement au survol", c.Magnify, v => c.Magnify = v));
            a.Children.Add(SliderRow("Taille agrandie", 48, 160, c.MagnifySize, "{0:0} px", v => c.MagnifySize = Math.Round(v)));
            a.Children.Add(SliderRow("Espacement", 0, 24, c.Spacing, "{0:0} px", v => c.Spacing = Math.Round(v)));
            a.Children.Add(SliderRow("Arrondi des coins", 0, 40, c.CornerRadius, "{0:0} px", v => c.CornerRadius = Math.Round(v)));
            a.Children.Add(Segment("Effet de verre", new[] { "Verre dépoli", "Transparent" }, c.BlurMode == 0 ? 1 : 0,
                                   i => c.BlurMode = i == 0 ? 2 : 0));
            a.Children.Add(Label("Teinte du verre"));
            a.Children.Add(Swatches());
            a.Children.Add(SliderRow("Opacité de la teinte", 0, 90, c.TintOpacity * 100, "{0:0} %", v => c.TintOpacity = Math.Round(v) / 100));
            a.Children.Add(SliderRow("Reflet des bords", 0, 100, c.BorderOpacity * 100, "{0:0} %", v => c.BorderOpacity = Math.Round(v) / 100));
            a.Children.Add(Toggle("Ombre portée", c.Shadow, v => c.Shadow = v));
            a.Children.Add(Toggle("Afficher le nom au survol", c.ShowLabels, v => c.ShowLabels = v));
            a.Children.Add(Toggle("Point sous les applications ouvertes", c.ShowRunning, v => c.ShowRunning = v));

            // --- Comportement
            var b = Card(st, "Comportement");
            b.Children.Add(Segment("Position", new[] { "En haut", "En bas" }, c.Position == "Bottom" ? 1 : 0, i => c.Position = i == 1 ? "Bottom" : "Top"));
            b.Children.Add(SliderRow("Délai d'apparition", 0, 1000, c.ShowDelay, "{0:0} ms", v => c.ShowDelay = (int)Math.Round(v / 10) * 10));
            b.Children.Add(SliderRow("Délai avant masquage", 100, 2000, c.HideDelay, "{0:0} ms", v => c.HideDelay = (int)Math.Round(v / 10) * 10));
            b.Children.Add(Toggle("Toujours visible", c.AlwaysVisible, v => c.AlwaysVisible = v));
            b.Children.Add(Toggle("Apparaître sur l'écran de la souris (multi-écrans)", c.FollowMouseScreen, v => c.FollowMouseScreen = v));
            b.Children.Add(Toggle("Ne pas apparaître pendant un jeu ou une vidéo plein écran", c.HideOnFullscreen, v => c.HideOnFullscreen = v));

            // --- Système
            var sys = Card(st, "Système");
            var auto = new CheckBox { Content = "Lancer GlassDock au démarrage de Windows", IsChecked = AutoStart.IsEnabled(), Margin = new Thickness(0, 6, 0, 6) };
            auto.Click += (s, e) => AutoStart.Set(auto.IsChecked == true);
            sys.Children.Add(auto);
            var row2 = new WrapPanel();
            row2.Children.Add(Theme.Btn("Réinitialiser l'apparence", false, () =>
            {
                c.ResetAppearance();
                Program.Dock.ApplyConfig();
                Program.SaveSoon();
                Close();
                Program.ShowSettings();
            }));
            row2.Children.Add(Theme.Btn("Ouvrir le dossier de configuration", false, () =>
            {
                System.IO.Directory.CreateDirectory(DockConfig.Dir);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + DockConfig.Dir + "\"");
            }));
            row2.Children.Add(Theme.Btn("Quitter GlassDock", false, Program.Quit));
            sys.Children.Add(row2);
            sys.Children.Add(Theme.Sub("GlassDock 1.0"));

            Loaded += (s, e) => { Program.Dock.Pinned = true; };
            Closed += (s, e) => { Program.Dock.Pinned = false; Program.SaveSoon(); };
        }

        void Changed()
        {
            Program.Dock.ApplyConfig();
            Program.SaveSoon();
        }

        StackPanel Card(Panel parent, string title)
        {
            var t = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 14, 0, 6) };
            parent.Children.Add(t);
            var sp = new StackPanel();
            var border = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 10, 16, 10), Child = sp };
            border.SetResourceReference(Border.BackgroundProperty, "CardBg");
            parent.Children.Add(border);
            return sp;
        }

        static TextBlock Label(string text) { return new TextBlock { Text = text, Margin = new Thickness(0, 8, 0, 4) }; }

        FrameworkElement SliderRow(string label, double min, double max, double val, string fmt, Action<double> set)
        {
            var g = new Grid { Margin = new Thickness(0, 6, 0, 2) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = label });
            var vt = new TextBlock { Text = string.Format(CultureInfo.CurrentCulture, fmt, val), FontSize = 12 };
            vt.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
            Grid.SetColumn(vt, 1);
            g.Children.Add(vt);
            var s = new Slider { Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, val)), LargeChange = (max - min) / 10 };
            Grid.SetRow(s, 1); Grid.SetColumnSpan(s, 2);
            s.ValueChanged += (o, e) =>
            {
                vt.Text = string.Format(CultureInfo.CurrentCulture, fmt, s.Value);
                set(s.Value);
                Changed();
            };
            g.Children.Add(s);
            return g;
        }

        FrameworkElement Toggle(string label, bool val, Action<bool> set)
        {
            var cb = new CheckBox { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, IsChecked = val, Margin = new Thickness(0, 7, 0, 7) };
            cb.Click += (s, e) => { set(cb.IsChecked == true); Changed(); };
            return cb;
        }

        FrameworkElement Segment(string label, string[] options, int sel, Action<int> set)
        {
            var g = new Grid { Margin = new Thickness(0, 7, 0, 7) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            var box = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(2) };
            box.SetResourceReference(Border.BackgroundProperty, "ControlBg");
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            string group = "seg" + Guid.NewGuid().ToString("N");
            for (int i = 0; i < options.Length; i++)
            {
                int idx = i;
                var rb = new RadioButton { Content = options[i], GroupName = group, IsChecked = i == sel };
                rb.SetResourceReference(FrameworkElement.StyleProperty, "Segment");
                rb.Checked += (s, e) => { set(idx); Changed(); };
                sp.Children.Add(rb);
            }
            box.Child = sp;
            Grid.SetColumn(box, 1);
            g.Children.Add(box);
            return g;
        }

        FrameworkElement Swatches()
        {
            var wp = new WrapPanel { Margin = new Thickness(0, 2, 0, 4) };
            foreach (var hex in Presets)
            {
                string h = hex;
                var e = new Ellipse { Width = 28, Height = 28, Margin = new Thickness(0, 2, 10, 2), Cursor = Cursors.Hand, Tag = h,
                                      Fill = new SolidColorBrush(Theme.ParseColor(h, Colors.White)) };
                e.MouseLeftButtonUp += (s, ev) => { c.TintColor = h; RefreshSwatches(); Changed(); };
                swatches.Add(e);
                wp.Children.Add(e);
            }
            var custom = Theme.Btn("Autre…", false, () =>
            {
                var col = Theme.ParseColor(c.TintColor, Colors.White);
                using (var d = new WinForms.ColorDialog { FullOpen = true, Color = D.Color.FromArgb(col.R, col.G, col.B) })
                {
                    if (d.ShowDialog() == WinForms.DialogResult.OK)
                    {
                        c.TintColor = string.Format("#{0:X2}{1:X2}{2:X2}", d.Color.R, d.Color.G, d.Color.B);
                        RefreshSwatches();
                        Changed();
                    }
                }
            });
            custom.Padding = new Thickness(10, 4, 10, 4);
            wp.Children.Add(custom);
            RefreshSwatches();
            return wp;
        }

        void RefreshSwatches()
        {
            foreach (var e in swatches)
            {
                bool sel = string.Equals((string)e.Tag, c.TintColor, StringComparison.OrdinalIgnoreCase);
                e.StrokeThickness = sel ? 3 : 1;
                e.SetResourceReference(Shape.StrokeProperty, sel ? "Accent" : "ControlBorder");
            }
        }
    }

    // ====================================================================== Sélecteur d'applications

    class AppEntry
    {
        public string Name, Path, Target;
        public bool Selected, InDock;
        public Border Tile;
    }

    public class AppPickerWindow : Window
    {
        List<AppEntry> apps = new List<AppEntry>();
        WrapPanel wrap;
        TextBox search;
        TextBlock status;
        Button addBtn;

        public AppPickerWindow()
        {
            Title = "Ajouter des applications au Dock";
            var wa = SystemParameters.WorkArea;
            Width = Math.Min(760, wa.Width - 80); Height = Math.Max(380, Math.Min(580, wa.Height - 220)); MinWidth = 500; MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Theme.ApplyBackdrop(this);

            var dp = new DockPanel { Margin = new Thickness(18) };
            var top = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            top.Children.Add(new TextBlock { Text = "Choisissez vos applications", FontSize = 20, FontWeight = FontWeights.SemiBold });
            top.Children.Add(Theme.Sub("Cliquez sur les applications à ajouter, puis sur « Ajouter au Dock »."));
            search = new TextBox { Margin = new Thickness(0, 8, 0, 0) };
            var hintHost = new Grid();
            var ph = new TextBlock { Text = "Rechercher…", Margin = new Thickness(11, 15, 0, 0), IsHitTestVisible = false, FontSize = 14 };
            ph.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
            hintHost.Children.Add(search); hintHost.Children.Add(ph);
            search.TextChanged += (s, e) => { ph.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Filter(); };
            top.Children.Add(hintHost);
            DockPanel.SetDock(top, System.Windows.Controls.Dock.Top);
            dp.Children.Add(top);

            var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(bottom, System.Windows.Controls.Dock.Bottom);
            var browse = Theme.Btn("Parcourir…", false, Browse);
            DockPanel.SetDock(browse, System.Windows.Controls.Dock.Left);
            bottom.Children.Add(browse);
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(right, System.Windows.Controls.Dock.Right);
            right.Children.Add(Theme.Btn("Annuler", false, Close));
            addBtn = Theme.Btn("Ajouter au Dock", true, AddSelected);
            addBtn.IsEnabled = false; addBtn.Margin = new Thickness(0, 4, 0, 4);
            right.Children.Add(addBtn);
            bottom.Children.Add(right);
            status = Theme.Sub("Chargement des applications…");
            status.VerticalAlignment = VerticalAlignment.Center;
            status.Margin = new Thickness(6, 0, 0, 0);
            bottom.Children.Add(status);
            dp.Children.Add(bottom);

            wrap = new WrapPanel();
            dp.Children.Add(new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            Content = dp;

            Loaded += (s, e) => search.Focus();
            var disp = Dispatcher;
            var t = new Thread(() =>
            {
                List<AppEntry> list;
                try { list = Enumerate(); } catch (Exception ex) { Program.Log(ex); list = new List<AppEntry>(); }
                disp.BeginInvoke(new Action(() => Populate(list)));
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        static List<AppEntry> Enumerate()
        {
            var list = new List<AppEntry>();
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            dynamic folder = shell.NameSpace("shell:::{4234d49b-0245-4df3-b780-3893943456e1}");
            foreach (dynamic fi in folder.Items())
            {
                try
                {
                    string name = fi.Name;
                    string id = fi.Path;
                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(id)) continue;
                    string ln = name.ToLowerInvariant();
                    if (ln.Contains("uninstall") || ln.Contains("désinstall") || ln.Contains("desinstall")) continue;
                    if (id.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                    string target = null;
                    try { target = fi.ExtendedProperty("System.Link.TargetParsingPath") as string; } catch { }
                    if (string.IsNullOrEmpty(target)) target = Shell.ResolveKnownFolderPath(id);
                    list.Add(new AppEntry { Name = name, Path = @"shell:AppsFolder\" + id, Target = target });
                }
                catch { }
            }
            list.Sort((x, y) => string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        void Populate(List<AppEntry> list)
        {
            apps = list;
            foreach (var a in apps)
            {
                a.InDock = Program.Dock.Contains(a.Path);
                wrap.Children.Add(MakeTile(a));
            }
            UpdateStatus();
            Filter();
        }

        Border MakeTile(AppEntry a)
        {
            var img = new Image { Width = 44, Height = 44, Margin = new Thickness(0, 12, 0, 6) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var tb = new TextBlock { Text = a.Name, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                                     MaxHeight = 34, FontSize = 12, Margin = new Thickness(6, 0, 6, 8) };
            var sp = new StackPanel();
            sp.Children.Add(img); sp.Children.Add(tb);
            if (a.InDock) sp.Children.Add(Theme.Sub("Déjà dans le Dock"));
            var b = new Border { Width = 116, Height = 112, CornerRadius = new CornerRadius(12), Margin = new Thickness(4), Child = sp,
                                 Background = Brushes.Transparent, BorderThickness = new Thickness(1.5), BorderBrush = Brushes.Transparent,
                                 Cursor = Cursors.Hand, ToolTip = a.Name };
            if (a.InDock) b.Opacity = 0.45;
            a.Tile = b;
            b.MouseEnter += (s, e) => { if (!a.Selected) b.SetResourceReference(Border.BackgroundProperty, "Hover"); };
            b.MouseLeave += (s, e) => { if (!a.Selected) b.Background = Brushes.Transparent; };
            b.MouseLeftButtonUp += (s, e) =>
            {
                if (a.InDock) return;
                a.Selected = !a.Selected;
                if (a.Selected) { b.SetResourceReference(Border.BackgroundProperty, "AccentSoft"); b.SetResourceReference(Border.BorderBrushProperty, "Accent"); }
                else { b.SetResourceReference(Border.BackgroundProperty, "Hover"); b.BorderBrush = Brushes.Transparent; }
                UpdateStatus();
            };
            IconLoader.Load(a.Path, null, a.Name, 96, src => { img.Source = src; });
            return b;
        }

        void UpdateStatus()
        {
            int n = apps.Count(x => x.Selected);
            addBtn.IsEnabled = n > 0;
            addBtn.Content = n > 0 ? "Ajouter au Dock (" + n + ")" : "Ajouter au Dock";
            status.Text = apps.Count + " applications trouvées";
        }

        void Filter()
        {
            string q = search.Text.Trim();
            var ci = CultureInfo.CurrentCulture.CompareInfo;
            foreach (var a in apps)
            {
                bool ok = q.Length == 0 || ci.IndexOf(a.Name, q, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
                a.Tile.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        void AddSelected()
        {
            var items = apps.Where(x => x.Selected).Select(x => new DockItem { Name = x.Name, Path = x.Path, Target = x.Target }).ToList();
            Program.Dock.InsertItems(Program.Dock.Count, items);
            Close();
        }

        void Browse()
        {
            var d = new OpenFileDialog { Title = "Ajouter au Dock", Multiselect = true, DereferenceLinks = false,
                                         Filter = "Applications et raccourcis|*.exe;*.lnk;*.url;*.bat;*.cmd|Tous les fichiers|*.*" };
            if (d.ShowDialog(this) == true)
            {
                Program.Dock.InsertItems(Program.Dock.Count, d.FileNames.Select(Shell.ItemFromPath).ToList());
                Close();
            }
        }
    }
}
