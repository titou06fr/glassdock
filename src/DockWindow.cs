using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace GlassDock
{
    class ItemView
    {
        public DockItem Item;
        public Grid Root;
        public Image Img;
        public Rectangle SepLine;
        public Ellipse Dot;
        public ScaleTransform Scale;
        public double DrawX, DrawY, DrawS;
        public double Size, Presence, TargetSlot, SlotW, BaseCenter, DotAlpha;
        public double BounceT = -1;
        public bool Running;
        public string Target;
        public bool IsSep { get { return Item.Separator; } }
    }

    /// <summary>Fenêtre qui porte uniquement le flou (acrylique) derrière la barre, découpée en rectangle arrondi.</summary>
    public class GlassBarWindow : Window
    {
        IntPtr hwnd;
        int lw = -1, lh = -1, lr = -1, lx = int.MinValue, ly = int.MinValue;
        public int Mode = 2;
        Color tint = Colors.White;

        public GlassBarWindow()
        {
            // Fenêtre non "layered" : c'est la seule façon d'avoir à la fois le flou DWM et un découpage arrondi.
            WindowStyle = WindowStyle.None; AllowsTransparency = false; Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; ShowActivated = false;
            Left = -32000; Top = -32000; Width = 10; Height = 10; Title = "GlassDock Glass";
            SourceInitialized += (s, e) =>
            {
                hwnd = new WindowInteropHelper(this).Handle;
                var src = HwndSource.FromHwnd(hwnd);
                src.CompositionTarget.BackgroundColor = Colors.Transparent;
                src.AddHook((IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
                {
                    if (msg == 0x84) { handled = true; return new IntPtr(-1); }   // WM_NCHITTEST -> transparent aux clics
                    if (msg == 0x86) { handled = true; return DefWindowProc(h, msg, new IntPtr(1), lp); } // reste "active" : l'acrylique ne s'éteint pas
                    return IntPtr.Zero;
                });
                Native.MakeToolWindow(hwnd, false);
                var m = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                Native.DwmExtendFrameIntoClientArea(hwnd, ref m);
                int pref = 1; Native.DwmSetWindowAttribute(hwnd, 33, ref pref, 4);          // pas d'arrondi Windows 11
                int none = unchecked((int)0xFFFFFFFE); Native.DwmSetWindowAttribute(hwnd, 34, ref none, 4); // pas de bordure
                ApplyAccent();
            };
        }

        public IntPtr EnsureHandle() { return new WindowInteropHelper(this).EnsureHandle(); }

        public void SetMode(int mode, Color t)
        {
            Mode = mode; tint = t;
            if (hwnd != IntPtr.Zero) ApplyAccent();
            if (mode == 0) Hide();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr DefWindowProc(IntPtr h, int msg, IntPtr wp, IntPtr lp);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr wp, IntPtr lp);

        void ApplyAccent()
        {
            // 2 = acrylique (fond flouté), 1 = acrylique de bureau "transient", 0 = aucun
            int type = Mode == 2 ? 3 : Mode == 1 ? 2 : 1;
            Native.DwmSetWindowAttribute(hwnd, 38, ref type, 4);
            int dark = Lum(tint) < 0.5 ? 1 : 0;
            Native.DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
        }

        static double Lum(Color c) { return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255; }

        public void ShowBar()
        {
            if (Mode != 0 && !IsVisible) Show();
            if (hwnd != IntPtr.Zero) SendMessage(hwnd, 0x86, new IntPtr(1), IntPtr.Zero);
        }

        public void Place(int x, int y, int w, int h, int r)
        {
            if (hwnd == IntPtr.Zero || w <= 0 || h <= 0) return;
            if (x == lx && y == ly && w == lw && h == lh && r == lr) return;
            lx = x; ly = y;
            Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            if (w != lw || h != lh || r != lr)
            {
                lw = w; lh = h; lr = r;
                Native.SetWindowRgn(hwnd, Native.CreateRoundRectRgn(0, 0, w + 1, h + 1, r * 2, r * 2), true);
            }
        }
    }

    /// <summary>Le Dock : icônes, agrandissement, glisser-déposer, apparition au bord de l'écran.</summary>
    public class DockWindow : Window
    {
        const double EdgeGap = 8, ShadowPad = 34, LabelSpace = 46, DotSpace = 5, ShadowM = 40;

        DockConfig cfg;
        GlassBarWindow bar;
        Canvas root, content;
        TranslateTransform slide = new TranslateTransform();
        Grid shadowHost; Border[] shadowLayers;
        Canvas frostHost; Image frostImg; RectangleGeometry frostClip;
        bool refreshWanted, capturePending; DateTime captureAt, lastCapture;
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
        bool Frost { get { return cfg.BlurMode != 0; } }
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        double lastT; TimeSpan lastRenderTime;
        Border glassFill, glassSheen, glassRim, label;
        TextBlock labelText, hint;
        double labelAlpha; ItemView labelFor;
        Brush dotBrush, sepBrush;
        List<ItemView> views = new List<ItemView>();

        double scale = 1, winLeft, winTop, winW, winH;
        WinForms.Screen screen;
        double p, targetP;
        bool shown, rendering, hover;
        DateTime lastFrame, lastPoll, lastRunScan;
        double edgeMs, leaveMs;
        double barX, barY, barW = 200, barH, shW = -1, shR = -1;
        int menuOpen;
        public bool Pinned;

        ItemView pressed, dragView;
        Point pressPt;
        bool dragOutside;
        int dropIndex = -1;
        double gapW;
        Dictionary<string, List<IntPtr>> running = new Dictionary<string, List<IntPtr>>(StringComparer.OrdinalIgnoreCase);

        bool IsTop { get { return cfg.Position != "Bottom"; } }
        double Pad { get { return Math.Max(6, Math.Round(cfg.IconSize * 0.15)); } }
        double MaxS { get { return cfg.Magnify ? Math.Max(cfg.IconSize, cfg.MagnifySize) : cfg.IconSize; } }
        double SepW { get { return Math.Max(10, cfg.Spacing * 2 + 4); } }
        public int Count { get { return views.Count; } }

        public DockWindow(DockConfig c)
        {
            cfg = c;
            Title = "GlassDock";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; ShowActivated = false;
            FontFamily = Theme.Font;
            scale = Native.GetScale();

            root = new Canvas();
            content = new Canvas { RenderTransform = slide };
            root.Children.Add(content);
            Content = root;

            // Ombre douce faite de couches superposées (aucun flou à recalculer → beaucoup plus léger)
            shadowHost = new Grid { IsHitTestVisible = false };
            shadowLayers = new Border[8];
            var layerBrush = new SolidColorBrush(Color.FromArgb(11, 0, 0, 0));
            layerBrush.Freeze();
            for (int i = 0; i < shadowLayers.Length; i++)
            {
                shadowLayers[i] = new Border { Background = layerBrush };
                shadowHost.Children.Add(shadowLayers[i]);
            }
            glassFill = new Border();
            glassSheen = new Border { IsHitTestVisible = false };
            glassRim = new Border { IsHitTestVisible = false, BorderThickness = new Thickness(1) };
            hint = new TextBlock { Text = "Glissez vos applications ici", FontSize = 13, IsHitTestVisible = false };
            labelText = new TextBlock { Foreground = Brushes.White, FontSize = 12.5 };
            label = new Border
            {
                CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 4, 10, 5), IsHitTestVisible = false, Opacity = 0,
                Background = new SolidColorBrush(Color.FromArgb(230, 30, 30, 32)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), BorderThickness = new Thickness(1),
                Child = labelText
            };
            // Verre dépoli maison : photo floutée de l'arrière-plan, découpée exactement selon la forme arrondie
            frostImg = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false, Effect = new BlurEffect { Radius = 5 }, CacheMode = new BitmapCache() };
            RenderOptions.SetBitmapScalingMode(frostImg, BitmapScalingMode.HighQuality);
            frostClip = new RectangleGeometry();
            frostHost = new Canvas { IsHitTestVisible = false, Clip = frostClip };
            frostHost.Children.Add(frostImg);
            Add(shadowHost, -1); Add(frostHost, 0); Add(glassFill, 1); Add(glassSheen, 2); Add(glassRim, 3); Add(hint, 4); Add(label, 1000);

            glassFill.MouseRightButtonUp += (s, e) => { ShowDockMenu(); e.Handled = true; };
            root.MouseMove += OnMouseMove;
            root.MouseLeftButtonUp += OnMouseUp;
            root.LostMouseCapture += (s, e) => { if (pressed != null) CancelPress(); };

            AllowDrop = true;
            DragEnter += OnDragOver;
            DragOver += OnDragOver;
            DragLeave += (s, e) => { dropIndex = -1; };
            Drop += OnDrop;

            bar = new GlassBarWindow();
            new WindowInteropHelper(this).Owner = bar.EnsureHandle();
            SourceInitialized += (s, e) => Native.MakeToolWindow(new WindowInteropHelper(this).Handle, false);

            ApplyConfig();
            PlaceOnScreen(WinForms.Screen.PrimaryScreen);

            lastPoll = DateTime.Now;
            var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            poll.Tick += Poll;
            poll.Start();
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (s, e) =>
                Dispatcher.BeginInvoke(new Action(() => PlaceOnScreen(WinForms.Screen.PrimaryScreen)));
        }

        void Add(UIElement el, int z) { Panel.SetZIndex(el, z); content.Children.Add(el); }

        static Color WithA(Color c, double a) { return Color.FromArgb((byte)Math.Max(0, Math.Min(255, a * 255)), c.R, c.G, c.B); }
        static double Lum(Color c) { return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255; }

        // ------------------------------------------------------------------ configuration

        public void ApplyConfig()
        {
            barH = cfg.IconSize + 2 * Pad + DotSpace;
            double r = Math.Min(cfg.CornerRadius, barH / 2);
            Color tint = Theme.ParseColor(cfg.TintColor, Colors.White);
            double a = Math.Max(0.02, cfg.TintOpacity), bo = cfg.BorderOpacity;

            var fill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            fill.GradientStops.Add(new GradientStop(WithA(tint, a * 1.3), 0));
            fill.GradientStops.Add(new GradientStop(WithA(tint, a * 0.8), 1));
            glassFill.Background = fill;
            glassFill.CornerRadius = new CornerRadius(r);

            var rim = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            rim.GradientStops.Add(new GradientStop(WithA(Colors.White, 0.9 * bo), 0));
            rim.GradientStops.Add(new GradientStop(WithA(Colors.White, 0.18 * bo), 0.45));
            rim.GradientStops.Add(new GradientStop(WithA(Colors.White, 0.12 * bo), 0.7));
            rim.GradientStops.Add(new GradientStop(WithA(Colors.White, 0.45 * bo), 1));
            glassRim.BorderBrush = rim;
            glassRim.CornerRadius = new CornerRadius(r);

            var sheen = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            sheen.GradientStops.Add(new GradientStop(WithA(Colors.White, 0.30 * bo), 0));
            sheen.GradientStops.Add(new GradientStop(WithA(Colors.White, 0.06 * bo), 0.42));
            sheen.GradientStops.Add(new GradientStop(WithA(Colors.White, 0), 0.5));
            glassSheen.Background = sheen;
            glassSheen.CornerRadius = new CornerRadius(Math.Max(0, r - 1));

            shadowHost.Visibility = cfg.Shadow ? Visibility.Visible : Visibility.Collapsed;
            shW = -1;
            for (int i = 0; i < shadowLayers.Length; i++)
            {
                double e2 = 2 + i * 3.5;   // chaque couche déborde un peu plus
                shadowLayers[i].Margin = new Thickness(ShadowM - e2, ShadowM - e2 + 7, ShadowM - e2, ShadowM - e2 - 7);
                shadowLayers[i].CornerRadius = new CornerRadius(r + e2);
            }

            bool lightGlass = Lum(tint) > 0.6 && cfg.TintOpacity >= 0.45;
            hint.Foreground = new SolidColorBrush(lightGlass ? Color.FromArgb(220, 29, 29, 31) : Color.FromArgb(235, 255, 255, 255));
            dotBrush = new SolidColorBrush(lightGlass ? Color.FromArgb(210, 29, 29, 31) : Color.FromArgb(240, 255, 255, 255));
            sepBrush = new SolidColorBrush(lightGlass ? Color.FromArgb(70, 0, 0, 0) : Color.FromArgb(110, 255, 255, 255));
            foreach (var v in views)
            {
                if (!v.IsSep) { v.Root.Width = MaxS; v.Root.Height = MaxS; }
                v.Dot.Fill = dotBrush;
                if (v.SepLine != null) v.SepLine.Fill = sepBrush;
            }

            // Le flou natif de Windows 11 ne respecte pas les coins arrondis : on utilise notre propre verre dépoli.
            bar.SetMode(0, Colors.Black);
            frostHost.Visibility = Frost ? Visibility.Visible : Visibility.Collapsed;
            if (shown && Frost) refreshWanted = true;
            if (shown) bar.ShowBar();
            winH = EdgeGap + barH + (MaxS - cfg.IconSize) + LabelSpace + ShadowPad;
            SyncViews();
            if (screen != null) PlaceOnScreen(screen);
        }

        void PlaceOnScreen(WinForms.Screen s)
        {
            screen = s;
            var b = s.Bounds;
            // Fenêtre juste assez large pour le Dock (et non tout l'écran) : beaucoup moins de pixels à redessiner.
            double sw = b.Width / scale;
            winW = Math.Min(sw, EstimateWidth());
            winLeft = b.Left / scale + (sw - winW) / 2;
            winTop = IsTop ? b.Top / scale : b.Bottom / scale - winH;
            if (shown && Frost && Math.Abs(Width - winW) > 0.5) refreshWanted = true;
            Left = winLeft; Top = winTop; Width = winW; Height = winH;
        }

        double EstimateWidth()
        {
            double w = 0;
            foreach (var it in cfg.Items) w += (it.Separator ? SepW : cfg.IconSize) + cfg.Spacing;
            w += 2 * Pad + (MaxS - cfg.IconSize) * 2.6 + cfg.IconSize + cfg.Spacing   // agrandissement + place d'un dépôt
               + 2 * ShadowM + 260;                                                  // ombre + étiquettes aux extrémités
            return Math.Max(420, w);
        }

        // ------------------------------------------------------------------ éléments

        void SyncViews()
        {
            var old = new Dictionary<DockItem, ItemView>();
            foreach (var v in views) old[v.Item] = v;
            var nv = new List<ItemView>();
            foreach (var it in cfg.Items)
            {
                ItemView v;
                if (old.TryGetValue(it, out v)) old.Remove(it); else v = CreateView(it);
                nv.Add(v);
            }
            foreach (var v in old.Values) { content.Children.Remove(v.Root); content.Children.Remove(v.Dot); }
            views = nv;
            if (screen != null) PlaceOnScreen(screen);
        }

        ItemView CreateView(DockItem it)
        {
            var v = new ItemView { Item = it, Size = cfg.IconSize, Presence = shown ? 0 : 1 };
            v.SlotW = shown ? 0 : (it.Separator ? SepW : cfg.IconSize) + cfg.Spacing;
            v.Root = new Grid { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
            if (it.Separator)
            {
                v.SepLine = new Rectangle { Width = 1.2, Fill = sepBrush, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 6) };
                v.Root.Children.Add(v.SepLine);
            }
            else
            {
                v.Img = new Image { Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(v.Img, BitmapScalingMode.HighQuality);
                v.Img.Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Direction = 270, Opacity = 0.3 };
                v.Root.Children.Add(v.Img);
                // Icône dessinée une fois à sa taille maximale puis simplement mise à l'échelle (GPU) :
                // l'agrandissement ne redessine plus l'image ni son ombre à chaque image.
                v.Root.Width = MaxS; v.Root.Height = MaxS;
                v.Scale = new ScaleTransform(1, 1);
                v.Root.RenderTransform = v.Scale;
                v.Root.CacheMode = new BitmapCache(scale) { SnapsToDevicePixels = false };
                LoadIcon(v);
                var disp = Dispatcher;
                IconLoader.Run(() =>
                {
                    string t = Shell.ResolveTarget(it);
                    disp.BeginInvoke(new Action(() => { v.Target = t; v.Running = t != null && running.ContainsKey(t); }));
                });
            }
            v.Dot = new Ellipse { Fill = dotBrush, IsHitTestVisible = false, Opacity = 0 };
            Add(v.Root, 10); Add(v.Dot, 11);
            v.Root.MouseLeftButtonDown += (s, e) => { pressed = v; pressPt = e.GetPosition(root); root.CaptureMouse(); e.Handled = true; };
            v.Root.MouseRightButtonUp += (s, e) => { ShowItemMenu(v); e.Handled = true; };
            return v;
        }

        void LoadIcon(ItemView v)
        {
            if (v.Img == null) return;
            IconLoader.Load(v.Item.Path, v.Item.Icon, v.Item.Name, 256, b => { v.Img.Source = b; });
        }

        public void InsertItems(int idx, List<DockItem> items)
        {
            if (items.Count == 0) return;
            idx = Math.Max(0, Math.Min(cfg.Items.Count, idx));
            cfg.Items.InsertRange(idx, items);
            SyncViews();
            Program.SaveSoon();
        }

        public void AddSeparator()
        {
            InsertItems(cfg.Items.Count, new List<DockItem> { new DockItem { Name = "Séparateur", Separator = true } });
        }

        public bool Contains(string path)
        {
            return cfg.Items.Any(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
        }

        void RemoveView(ItemView v)
        {
            views.Remove(v);
            cfg.Items.Remove(v.Item);
            content.Children.Remove(v.Root);
            content.Children.Remove(v.Dot);
            if (screen != null) PlaceOnScreen(screen);
            Program.SaveSoon();
        }

        public void ReloadAll()
        {
            foreach (var v in views) { content.Children.Remove(v.Root); content.Children.Remove(v.Dot); }
            views.Clear();
            SyncViews();
        }

        void RefreshRunning()
        {
            lastRunScan = DateTime.Now;
            try { running = WindowTracker.Snapshot(); } catch { }
            foreach (var v in views) v.Running = v.Target != null && running.ContainsKey(v.Target);
        }

        void OpenItem(ItemView v, bool newInstance)
        {
            if (v.IsSep) return;
            RefreshRunning();
            List<IntPtr> wins;
            if (!newInstance && v.Target != null && running.TryGetValue(v.Target, out wins) && wins.Count > 0)
            {
                WindowTracker.FocusOrCycle(wins);
                return;
            }
            v.BounceT = 0;
            Shell.Launch(v.Item);
            lastRunScan = DateTime.Now.AddSeconds(-1);
        }

        // ------------------------------------------------------------------ apparition / disparition

        void Poll(object sender, EventArgs e)
        {
            var now = DateTime.Now;
            double dt = (now - lastPoll).TotalMilliseconds;
            lastPoll = now;
            Native.POINT c;
            Native.GetCursorPos(out c);
            bool keep = Pinned || cfg.AlwaysVisible;
            bool busy = menuOpen > 0 || pressed != null || dropIndex >= 0;

            if (targetP < 1)
            {
                if (keep) { ShowOn(screen ?? WinForms.Screen.PrimaryScreen); return; }
                if (shown && p > 0.3 && InZone(c)) { targetP = 1; return; }
                var s = cfg.FollowMouseScreen ? WinForms.Screen.FromPoint(new System.Drawing.Point(c.X, c.Y)) : WinForms.Screen.PrimaryScreen;
                var b = s.Bounds;
                bool inX = c.X >= b.Left && c.X < b.Right;
                bool atEdge = inX && (IsTop ? (c.Y >= b.Top - 1 && c.Y <= b.Top + 1) : (c.Y >= b.Bottom - 2 && c.Y <= b.Bottom));
                if (atEdge)
                {
                    edgeMs += dt;
                    if (edgeMs >= cfg.ShowDelay && !(cfg.HideOnFullscreen && Native.IsFullscreenOn(b.Left, b.Top, b.Right, b.Bottom)))
                    {
                        edgeMs = 0;
                        ShowOn(s);
                    }
                }
                else edgeMs = 0;
            }
            else
            {
                if (keep || busy || InZone(c)) leaveMs = 0;
                else
                {
                    leaveMs += dt;
                    if (leaveMs >= cfg.HideDelay) { leaveMs = 0; targetP = 0; }
                }
            }
            if (shown && (now - lastRunScan).TotalMilliseconds > 1500) RefreshRunning();

            // Rafraîchit la photo de l'arrière-plan pendant que le Dock reste affiché (réglages ouverts, toujours visible…).
            // Le Dock est temporairement exclu des captures pour ne pas se photographier lui-même.
            if (shown && Frost && p >= 0.999)
            {
                if (capturePending)
                {
                    if (now >= captureAt)
                    {
                        CaptureBackdrop();
                        SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0);
                        capturePending = false;
                        refreshWanted = false;
                        lastCapture = now;
                    }
                }
                else if (refreshWanted || ((Pinned || cfg.AlwaysVisible) && (now - lastCapture).TotalMilliseconds > 2000))
                {
                    if (SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0x11))
                    {
                        capturePending = true;
                        captureAt = now.AddMilliseconds(90);
                    }
                    else { refreshWanted = false; lastCapture = now; }
                }
            }
        }

        bool InZone(Native.POINT c)
        {
            double x = c.X / scale - winLeft, y = c.Y / scale - winTop;
            double extra = MaxS - cfg.IconSize;
            if (x < barX - 24 || x > barX + barW + 24) return false;
            if (IsTop) return y >= -20 && y <= barY + barH + extra + 24;
            return y >= barY - extra - 24 && y <= winH + 20;
        }

        void ShowOn(WinForms.Screen s)
        {
            if (!shown)
            {
                PlaceOnScreen(s);
                RefreshRunning();
                shown = true;
                p = 0;
                if (Frost) { CaptureBackdrop(); lastCapture = DateTime.Now; }   // fenêtres encore cachées : capture propre
                UpdateFrame(0.016);
                bar.ShowBar();
                Show();
                StartRendering();
            }
            targetP = 1;
            leaveMs = 0;
        }

        void StartRendering()
        {
            if (rendering) return;
            rendering = true;
            lastT = clock.Elapsed.TotalSeconds;
            CompositionTarget.Rendering += OnRendering;
        }

        void StopRendering()
        {
            if (!rendering) return;
            rendering = false;
            CompositionTarget.Rendering -= OnRendering;
        }

        void OnRendering(object s, EventArgs e)
        {
            // WPF peut appeler Rendering plusieurs fois par image : on ne traite qu'une fois par image.
            var re = e as RenderingEventArgs;
            if (re != null)
            {
                if (re.RenderingTime == lastRenderTime) return;
                lastRenderTime = re.RenderingTime;
            }
            double t = clock.Elapsed.TotalSeconds;   // horloge précise (DateTime.Now n'est précis qu'à ~15 ms)
            double dt = Math.Min(0.05, Math.Max(0.001, t - lastT));
            lastT = t;
            UpdateFrame(dt);
            if (targetP == 0 && p <= 0.001)
            {
                p = 0;
                StopRendering();
                Hide();
                bar.Hide();
                shown = false;
                hover = false;
            }
        }

        public void Shutdown()
        {
            StopRendering();
            Close();
            bar.Close();
        }

        // ------------------------------------------------------------------ mise en page (chaque image)

        /// <summary>Photographie l'écran derrière le Dock, réduite (= floutée) pour le verre dépoli.</summary>
        void CaptureBackdrop()
        {
            try
            {
                int x = (int)Math.Round(winLeft * scale), y = (int)Math.Round(winTop * scale);
                int w = Math.Max(1, (int)Math.Round(winW * scale)), h = Math.Max(1, (int)Math.Round(winH * scale));
                const int factor = 9;   // plus grand = plus flou
                int sw = Math.Max(2, w / factor), sh = Math.Max(2, h / factor);
                using (var full = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                using (var small = new System.Drawing.Bitmap(sw, sh, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                {
                    using (var g = System.Drawing.Graphics.FromImage(full))
                        g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h));
                    using (var g = System.Drawing.Graphics.FromImage(small))
                    using (var attr = new System.Drawing.Imaging.ImageAttributes())
                    {
                        attr.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);   // pas de bords sombres
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                        g.DrawImage(full, new System.Drawing.Rectangle(0, 0, sw, sh), 0, 0, w, h, System.Drawing.GraphicsUnit.Pixel, attr);
                    }
                    var bd = small.LockBits(new System.Drawing.Rectangle(0, 0, sw, sh), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                    var src = BitmapSource.Create(sw, sh, 96, 96, PixelFormats.Bgr32, null, bd.Scan0, bd.Stride * sh, bd.Stride);
                    small.UnlockBits(bd);
                    src.Freeze();
                    frostImg.Source = src;
                }
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        static void Approach(ref double v, double t, double k, double eps)
        {
            v += (t - v) * k;
            if (Math.Abs(t - v) < eps) v = t;
        }

        static void Place(FrameworkElement el, double x, double y, double w, double h)
        {
            Canvas.SetLeft(el, x); Canvas.SetTop(el, y);
            el.Width = Math.Max(0, w); el.Height = Math.Max(0, h);
        }

        void PlaceIcon(ItemView v, double x, double y, double s)
        {
            v.DrawX = x; v.DrawY = y; v.DrawS = s;
            Canvas.SetLeft(v.Root, x); Canvas.SetTop(v.Root, y);
            double f = s / MaxS;
            v.Scale.ScaleX = f; v.Scale.ScaleY = f;
        }

        static double Clamp(double v, double a, double b) { return b < a ? a : Math.Max(a, Math.Min(b, v)); }

        void UpdateFrame(double dt)
        {
            double bs = cfg.IconSize, ms = MaxS, pad = Pad, sp = cfg.Spacing, sepW = SepW, extra = ms - bs;
            bool top = IsTop;

            Approach(ref p, targetP, 1 - Math.Exp(-dt * (targetP > p ? 14 : 18)), 0.002);
            double ease = p;
            double off = (1 - ease) * (barH + EdgeGap + 26) * (top ? -1 : 1);
            slide.Y = off;

            Native.POINT c;
            Native.GetCursorPos(out c);
            double mx = c.X / scale - winLeft, my = c.Y / scale - winTop - off;
            barY = top ? EdgeGap : winH - EdgeGap - barH;

            bool inX = mx >= barX && mx <= barX + barW;
            bool inY = top ? (my >= -40 && my <= barY + barH + (hover ? extra : 0))
                           : (my >= barY - (hover ? extra : 0) && my <= winH + 40);
            hover = inX && inY && p > 0.8 && menuOpen == 0 && dragView == null && dropIndex < 0;

            double k = 1 - Math.Exp(-dt * 18);
            int n = views.Count;

            // Position de base (sans agrandissement) : sert de référence pour l'effet loupe.
            double baseTotal = 0;
            foreach (var v in views)
            {
                v.TargetSlot = (v == dragView && dragOutside) ? 0 : (v.IsSep ? sepW : bs) + sp;
                baseTotal += v.TargetSlot;
            }
            double gapTarget = dropIndex >= 0 ? bs + sp : 0;
            baseTotal += gapTarget;
            double bx = winW / 2 - (baseTotal - sp) / 2;
            for (int i = 0; i < n; i++)
            {
                var v = views[i];
                if (i == dropIndex) bx += gapTarget;
                v.BaseCenter = bx + Math.Max(0, v.TargetSlot - sp) / 2;
                bx += v.TargetSlot;
            }

            double R = bs * 2.8 + sp * 2;
            double total = 0;
            foreach (var v in views)
            {
                double t = bs;
                if (!v.IsSep && hover && cfg.Magnify && extra > 0)
                {
                    double d = Math.Abs(mx - v.BaseCenter);
                    if (d < R) t = bs + extra * (Math.Cos(Math.PI * d / R) + 1) / 2;
                }
                Approach(ref v.Size, t, k, 0.02);
                Approach(ref v.Presence, v.TargetSlot > 0 ? 1 : 0, k, 0.002);
                v.SlotW = ((v.IsSep ? sepW : v.Size) + sp) * v.Presence;
                total += v.SlotW;
            }
            Approach(ref gapW, gapTarget, k, 0.05);
            total = Math.Max(0, total + gapW - sp);

            double contentW = total;
            hint.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (n == 0)
            {
                hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                contentW = Math.Max(contentW, hint.DesiredSize.Width + 24);
                Canvas.SetLeft(hint, winW / 2 - hint.DesiredSize.Width / 2);
                Canvas.SetTop(hint, barY + barH / 2 - hint.DesiredSize.Height / 2);
            }
            barW = contentW + 2 * pad;
            barX = winW / 2 - barW / 2;
            double r = Math.Min(cfg.CornerRadius, barH / 2);
            Place(glassFill, barX, barY, barW, barH);
            Place(glassRim, barX, barY, barW, barH);
            Place(glassSheen, barX + 1, barY + 1, barW - 2, barH - 2);
            if (cfg.Shadow) UpdateShadow(r);
            if (Frost)
            {
                Place(frostHost, barX, barY, barW, barH);
                var cr = new Rect(0, 0, Math.Max(0, barW), Math.Max(0, barH));
                if (frostClip.Rect != cr) frostClip.Rect = cr;
                if (frostClip.RadiusX != r) { frostClip.RadiusX = r; frostClip.RadiusY = r; }
                // la photo reste fixe par rapport à l'écran pendant que le Dock glisse
                Canvas.SetLeft(frostImg, -barX);
                Canvas.SetTop(frostImg, -barY - off);
                frostImg.Width = winW; frostImg.Height = winH;
            }

            double iconTop = barY + pad + DotSpace;
            double iconBottom = barY + barH - pad - DotSpace;
            double dotY = top ? barY + (pad + DotSpace) / 2 : barY + barH - (pad + DotSpace) / 2;
            double ds = Math.Max(4, bs * 0.085);
            double x = barX + pad + (contentW - total) / 2;
            ItemView hovered = null;

            for (int i = 0; i < n; i++)
            {
                var v = views[i];
                if (i == dropIndex) x += gapW;
                double inner = Math.Max(0, v.SlotW - sp * v.Presence);
                double cx = x + inner / 2;
                if (hover && !v.IsSep && mx >= x - sp / 2 && mx < x + v.SlotW - sp / 2) hovered = v;
                x += v.SlotW;

                double bounce = 0;
                if (v.BounceT >= 0)
                {
                    v.BounceT += dt;
                    if (v.BounceT > 1.1) v.BounceT = -1;
                    else bounce = bs * 0.3 * Math.Abs(Math.Sin(v.BounceT * Math.PI * 2.7)) * (1 - v.BounceT / 1.1);
                }

                if (v == dragView)
                {
                    double s = v.Size;
                    if (v.IsSep) Place(v.Root, Clamp(mx - sepW / 2, 0, winW - sepW), Clamp(my - s / 2, 0, winH - s), sepW, s);
                    else PlaceIcon(v, Clamp(mx - s / 2, 0, winW - s), Clamp(my - s / 2, 0, winH - s), s);
                    v.Root.Opacity = dragOutside ? 0.5 : 0.92;
                }
                else if (v.IsSep)
                {
                    Place(v.Root, cx - sepW / 2, top ? iconTop : iconBottom - bs, sepW, bs);
                    v.DrawX = cx - sepW / 2; v.DrawY = top ? iconTop : iconBottom - bs; v.DrawS = bs;
                    v.Root.Opacity = v.Presence;
                }
                else
                {
                    double s = v.Size * v.Presence;
                    PlaceIcon(v, cx - s / 2, top ? iconTop + bounce : iconBottom - s - bounce, s);
                    v.Root.Opacity = 1;
                }

                Approach(ref v.DotAlpha, (cfg.ShowRunning && v.Running && v != dragView) ? 1 : 0, k, 0.01);
                Place(v.Dot, cx - ds / 2, dotY - ds / 2, ds, ds);
                v.Dot.Opacity = v.DotAlpha * v.Presence;
            }

            // Étiquette (nom de l'appli)
            ItemView lv = null; string text = null;
            if (dragView != null && dragOutside) { lv = dragView; text = "Retirer du Dock"; }
            else if (hovered != null && cfg.ShowLabels) { lv = hovered; text = hovered.Item.Name; }
            if (lv != null) { if (labelText.Text != text) labelText.Text = text; labelFor = lv; }
            Approach(ref labelAlpha, lv != null ? 1 : 0, 1 - Math.Exp(-dt * 22), 0.01);
            label.Opacity = labelAlpha;
            if (labelFor != null && labelAlpha > 0)
            {
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var lsz = label.DesiredSize;
                double ix = labelFor.DrawX, iy = labelFor.DrawY, iw = labelFor.IsSep ? SepW : labelFor.DrawS;
                double lx = ix + iw / 2 - lsz.Width / 2;
                double ly = top ? iy + labelFor.DrawS + 8 : iy - lsz.Height - 8;
                Canvas.SetLeft(label, Clamp(lx, 4, winW - lsz.Width - 4));
                Canvas.SetTop(label, Clamp(ly, 0, winH - lsz.Height));
            }

            // Fenêtre de flou placée exactement sous la barre
            if (bar.Mode != 0)
            {
                bar.Place((int)Math.Round((winLeft + barX + 1) * scale), (int)Math.Round((winTop + barY + off + 1) * scale),
                          (int)Math.Round((barW - 2) * scale), (int)Math.Round((barH - 2) * scale), (int)Math.Round(Math.Max(0, r - 1) * scale));
            }
        }

        void UpdateShadow(double r)
        {
            const double m = ShadowM;
            Place(shadowHost, barX - m, barY - m, barW + 2 * m, barH + 2 * m);
            if (Math.Abs(barW - shW) > 0.25 || r != shR)
            {
                shW = barW; shR = r;
                var g = new CombinedGeometry(GeometryCombineMode.Exclude,
                    new RectangleGeometry(new Rect(0, 0, barW + 2 * m, barH + 2 * m)),
                    new RectangleGeometry(new Rect(m, m, barW, barH), r, r));
                g.Freeze();
                shadowHost.Clip = g;
            }
        }

        // ------------------------------------------------------------------ souris : clic, déplacement, retrait

        void OnMouseMove(object s, MouseEventArgs e)
        {
            if (pressed == null) return;
            var pt = e.GetPosition(root);
            if (dragView == null)
            {
                if (Math.Abs(pt.X - pressPt.X) < 6 && Math.Abs(pt.Y - pressPt.Y) < 6) return;
                dragView = pressed;
                Panel.SetZIndex(dragView.Root, 500);
            }
            double cy = pt.Y - slide.Y;
            dragOutside = IsTop ? cy > barY + barH + 45 : cy < barY - 45;
            if (!dragOutside)
            {
                int i = views.IndexOf(dragView);
                while (i > 0 && pt.X < views[i - 1].BaseCenter) { views.RemoveAt(i); views.Insert(i - 1, dragView); i--; }
                while (i >= 0 && i < views.Count - 1 && pt.X > views[i + 1].BaseCenter) { views.RemoveAt(i); views.Insert(i + 1, dragView); i++; }
            }
        }

        void OnMouseUp(object s, MouseButtonEventArgs e)
        {
            if (pressed == null) return;
            var v = pressed; var dv = dragView; bool outside = dragOutside;
            pressed = null; dragView = null; dragOutside = false;
            root.ReleaseMouseCapture();
            if (dv == null) { OpenItem(v, (Keyboard.Modifiers & ModifierKeys.Shift) != 0); return; }
            Panel.SetZIndex(dv.Root, 10);
            if (outside) RemoveView(dv);
            else
            {
                cfg.Items = views.Select(x => x.Item).ToList();
                Program.SaveSoon();
            }
        }

        void CancelPress()
        {
            if (dragView != null) Panel.SetZIndex(dragView.Root, 10);
            pressed = null; dragView = null; dragOutside = false;
            cfg.Items = views.Select(x => x.Item).ToList();
        }

        // ------------------------------------------------------------------ glisser-déposer depuis l'Explorateur

        static string GetUrl(IDataObject d)
        {
            try
            {
                if (!d.GetDataPresent(DataFormats.UnicodeText)) return null;
                string t = (d.GetData(DataFormats.UnicodeText) as string ?? "").Trim();
                return t.StartsWith("http://") || t.StartsWith("https://") ? t : null;
            }
            catch { return null; }
        }

        void OnDragOver(object s, DragEventArgs e)
        {
            e.Handled = true;
            if (!e.Data.GetDataPresent(DataFormats.FileDrop) && GetUrl(e.Data) == null) { e.Effects = DragDropEffects.None; return; }
            e.Effects = (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.Copy;
            var pt = e.GetPosition(root);
            int idx = views.Count;
            for (int i = 0; i < views.Count; i++) if (pt.X < views[i].BaseCenter) { idx = i; break; }
            dropIndex = idx;
        }

        void OnDrop(object s, DragEventArgs e)
        {
            e.Handled = true;
            int idx = dropIndex < 0 ? views.Count : dropIndex;
            dropIndex = -1;
            var added = new List<DockItem>();
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) foreach (var f in files) added.Add(Shell.ItemFromPath(f));
            }
            else
            {
                string url = GetUrl(e.Data);
                if (url != null)
                {
                    string name = url;
                    try { name = new Uri(url).Host; if (name.StartsWith("www.")) name = name.Substring(4); } catch { }
                    added.Add(new DockItem { Name = name, Path = url });
                }
            }
            InsertItems(idx, added);
        }

        // ------------------------------------------------------------------ menus

        static MenuItem MI(string text, Action a)
        {
            var m = new MenuItem { Header = text };
            m.Click += (s, e) => a();
            return m;
        }

        void Popup(ContextMenu m)
        {
            m.Placement = PlacementMode.MousePoint;
            menuOpen++;
            m.Closed += (s, e) => { menuOpen--; };
            m.IsOpen = true;
        }

        void ShowItemMenu(ItemView v)
        {
            var m = new ContextMenu();
            if (!v.IsSep)
            {
                m.Items.Add(MI("Ouvrir", () => OpenItem(v, false)));
                if (v.Target != null) m.Items.Add(MI("Nouvelle fenêtre", () => OpenItem(v, true)));
                string path = Shell.Expand(v.Item.Path);
                if (Shell.IsFileSystem(path)) m.Items.Add(MI("Afficher dans l'Explorateur", () => Shell.Reveal(path)));
                m.Items.Add(new Separator());
                m.Items.Add(MI("Renommer…", () =>
                {
                    string name = InputDialog.Ask("Renommer", "Nom affiché dans le Dock :", v.Item.Name);
                    if (!string.IsNullOrWhiteSpace(name)) { v.Item.Name = name.Trim(); Program.SaveSoon(); }
                }));
                m.Items.Add(MI("Changer l'icône…", () => ChangeIcon(v)));
                if (!string.IsNullOrEmpty(v.Item.Icon))
                    m.Items.Add(MI("Rétablir l'icône d'origine", () => { v.Item.Icon = null; LoadIcon(v); Program.SaveSoon(); }));
                m.Items.Add(new Separator());
            }
            m.Items.Add(MI(v.IsSep ? "Retirer le séparateur" : "Retirer du Dock", () => RemoveView(v)));
            Popup(m);
        }

        void ShowDockMenu()
        {
            var m = new ContextMenu();
            m.Items.Add(MI("Ajouter des applications…", Program.ShowPicker));
            m.Items.Add(MI("Ajouter des fichiers…", AddFiles));
            m.Items.Add(MI("Ajouter un dossier…", AddFolder));
            m.Items.Add(MI("Ajouter un séparateur", AddSeparator));
            m.Items.Add(new Separator());
            m.Items.Add(MI("Paramètres du Dock…", Program.ShowSettings));
            m.Items.Add(MI("Quitter GlassDock", Program.Quit));
            Popup(m);
        }

        void ChangeIcon(ItemView v)
        {
            var d = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choisir une icône",
                Filter = "Images et icônes|*.png;*.ico;*.jpg;*.jpeg;*.bmp;*.gif;*.exe;*.dll|Tous les fichiers|*.*"
            };
            if (d.ShowDialog() == true) { v.Item.Icon = d.FileName; LoadIcon(v); Program.SaveSoon(); }
        }

        void AddFiles()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Ajouter au Dock", Multiselect = true, DereferenceLinks = false, Filter = "Tous les fichiers|*.*" };
            if (d.ShowDialog() == true) InsertItems(cfg.Items.Count, d.FileNames.Select(Shell.ItemFromPath).ToList());
        }

        void AddFolder()
        {
            using (var d = new WinForms.FolderBrowserDialog { Description = "Choisissez un dossier à ajouter au Dock", ShowNewFolderButton = false })
            {
                if (d.ShowDialog() == WinForms.DialogResult.OK)
                    InsertItems(cfg.Items.Count, new List<DockItem> { Shell.ItemFromPath(d.SelectedPath) });
            }
        }
    }
}
