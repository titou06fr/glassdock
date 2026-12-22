using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlassDock
{
    /// <summary>Lancement des éléments, résolution des cibles, fenêtres ouvertes.</summary>
    static class Shell
    {
        const StringComparison OIC = StringComparison.OrdinalIgnoreCase;

        public static string Expand(string p) { return string.IsNullOrEmpty(p) ? p : Environment.ExpandEnvironmentVariables(p); }
        public static bool IsShellPath(string p) { return p.StartsWith("shell:", OIC) || p.StartsWith("::"); }
        public static bool IsUrl(string p)
        {
            if (string.IsNullOrEmpty(p) || IsShellPath(p)) return false;
            if (p.Contains("://")) return true;
            int c = p.IndexOf(':');
            return c > 1 && !p.Contains("\\");
        }
        public static bool IsFileSystem(string p)
        {
            return !string.IsNullOrEmpty(p) && !IsShellPath(p) && !IsUrl(p) && (File.Exists(p) || Directory.Exists(p));
        }

        public static void Launch(DockItem it)
        {
            string p = Expand(it.Path);
            try
            {
                if (IsShellPath(p)) { Process.Start("explorer.exe", "\"" + p + "\""); return; }
                var psi = new ProcessStartInfo(p) { UseShellExecute = true };
                if (p.EndsWith(".exe", OIC) && File.Exists(p)) psi.WorkingDirectory = Path.GetDirectoryName(p);
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Impossible d'ouvrir « " + it.Name + " ».\n\n" + ex.Message, "GlassDock", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        public static void Reveal(string p)
        {
            try { Process.Start("explorer.exe", "/select,\"" + p + "\""); } catch { }
        }

        public static DockItem ItemFromPath(string f)
        {
            string name;
            if (Directory.Exists(f))
            {
                string t = f.TrimEnd('\\');
                name = t.Length <= 2 ? "Disque " + t : new DirectoryInfo(f).Name;
            }
            else
            {
                name = Path.GetFileNameWithoutExtension(f);
                if (f.EndsWith(".exe", OIC))
                {
                    try
                    {
                        var vi = FileVersionInfo.GetVersionInfo(f);
                        if (!string.IsNullOrWhiteSpace(vi.FileDescription)) name = vi.FileDescription.Trim();
                    }
                    catch { }
                }
            }
            return new DockItem { Name = name, Path = f };
        }

        /// <summary>Trouve l'exécutable derrière un élément (pour savoir s'il est ouvert).</summary>
        public static string ResolveTarget(DockItem it)
        {
            try
            {
                string t = Expand(it.Target);
                if (!string.IsNullOrEmpty(t) && t.EndsWith(".exe", OIC)) return Path.GetFullPath(t);
                string p = Expand(it.Path);
                if (string.IsNullOrEmpty(p)) return null;
                if (p.StartsWith(@"shell:AppsFolder\", OIC))
                {
                    string r = ResolveKnownFolderPath(p.Substring(17));
                    return r != null && r.EndsWith(".exe", OIC) ? r : null;
                }
                if (IsShellPath(p) || IsUrl(p)) return null;
                if (p.EndsWith(".exe", OIC)) return Path.GetFullPath(p);
                if (p.EndsWith(".lnk", OIC) && File.Exists(p))
                {
                    string lt = LnkTarget(p);
                    if (lt != null && lt.EndsWith(".exe", OIC)) return lt;
                }
            }
            catch { }
            return null;
        }

        static string LnkTarget(string lnk)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object sh = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                string target = sc.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null) as string;
                Marshal.ReleaseComObject(sc); Marshal.ReleaseComObject(sh);
                return string.IsNullOrEmpty(target) ? null : target;
            }
            catch { return null; }
        }

        [DllImport("shell32.dll")]
        static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        /// <summary>"{GUID}\dossier\appli.exe" -> chemin réel.</summary>
        public static string ResolveKnownFolderPath(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            if (s.Length > 2 && s[1] == ':') return s;
            if (!s.StartsWith("{")) return null;
            int i = s.IndexOf("}\\");
            if (i < 0) return null;
            try
            {
                IntPtr ptr;
                if (SHGetKnownFolderPath(new Guid(s.Substring(0, i + 1)), 0, IntPtr.Zero, out ptr) != 0) return null;
                string b = Marshal.PtrToStringUni(ptr);
                Marshal.FreeCoTaskMem(ptr);
                return Path.Combine(b, s.Substring(i + 2));
            }
            catch { return null; }
        }
    }

    /// <summary>Liste des fenêtres ouvertes par exécutable.</summary>
    static class WindowTracker
    {
        public static Dictionary<string, List<IntPtr>> Snapshot()
        {
            var map = new Dictionary<string, List<IntPtr>>(StringComparer.OrdinalIgnoreCase);
            var cache = new Dictionary<uint, string>();
            Native.EnumWindows((h, l) =>
            {
                if (!Native.IsWindowVisible(h)) return true;
                if (Native.GetWindow(h, Native.GW_OWNER) != IntPtr.Zero) return true;
                if ((Native.GetWindowLong(h, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) != 0) return true;
                if (Native.GetWindowTextLength(h) == 0) return true;
                int cloaked;
                if (Native.DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                string cls = Native.ClassOf(h);
                if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return true;
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                string exe;
                if (!cache.TryGetValue(pid, out exe)) { exe = ProcPath(pid); cache[pid] = exe; }
                if (exe == null) return true;
                List<IntPtr> list;
                if (!map.TryGetValue(exe, out list)) { list = new List<IntPtr>(); map[exe] = list; }
                list.Add(h);
                return true;
            }, IntPtr.Zero);
            return map;
        }

        static string ProcPath(uint pid)
        {
            IntPtr h = Native.OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return Native.QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { Native.CloseHandle(h); }
        }

        /// <summary>Met l'appli au premier plan ; si elle l'est déjà, passe à sa fenêtre suivante ou la réduit.</summary>
        public static void FocusOrCycle(List<IntPtr> wins)
        {
            IntPtr fg = Native.GetForegroundWindow();
            int i = wins.IndexOf(fg);
            if (i >= 0)
            {
                if (wins.Count == 1) { Native.ShowWindow(fg, 6); return; }
                Activate(wins[(i + 1) % wins.Count]);
                return;
            }
            Activate(wins[0]);
        }

        static void Activate(IntPtr h)
        {
            if (Native.IsIconic(h)) Native.ShowWindow(h, 9);
            if (!Native.SetForegroundWindow(h))
            {
                Native.keybd_event(0x12, 0, 0, UIntPtr.Zero);
                Native.keybd_event(0x12, 0, 2, UIntPtr.Zero);
                Native.SetForegroundWindow(h);
            }
        }
    }

    // ---------------------------------------------------------------- Icônes

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(IconLoader.SIZE size, int flags, out IntPtr phbm); }

    static class IconLoader
    {
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx; public int cy; }
        [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int bmType; public int bmWidth; public int bmHeight; public int bmWidthBytes; public ushort bmPlanes; public ushort bmBitsPixel; public IntPtr bmBits; }
        [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public uint biSize; public int biWidth; public int biHeight; public ushort biPlanes; public ushort biBitCount; public uint biCompression; public uint biSizeImage; public int biXPelsPerMeter; public int biYPelsPerMeter; public uint biClrUsed; public uint biClrImportant; }
        [StructLayout(LayoutKind.Sequential)] struct BITMAPINFO { public BITMAPINFOHEADER h; public uint c0, c1, c2, c3; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);
        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, out BITMAP bm);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint lines, [Out] byte[] bits, ref BITMAPINFO bmi, uint usage);

        static readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();

        static IconLoader()
        {
            var t = new Thread(() =>
            {
                foreach (var a in queue.GetConsumingEnumerable())
                {
                    try { a(); } catch (Exception ex) { Program.Log(ex); }
                }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        /// <summary>Exécute une action sur le thread d'arrière-plan (COM / shell).</summary>
        public static void Run(Action a) { queue.Add(a); }

        public static void Load(string path, string custom, string name, int px, Action<ImageSource> done)
        {
            var disp = Dispatcher.CurrentDispatcher;
            queue.Add(() =>
            {
                ImageSource b = Get(path, custom, name, px);
                disp.BeginInvoke(new Action(() => done(b)));
            });
        }

        static ImageSource Get(string path, string custom, string name, int px)
        {
            ImageSource b = null;
            if (!string.IsNullOrEmpty(custom)) b = FromCustom(Shell.Expand(custom), px);
            if (b == null && !string.IsNullOrEmpty(path))
            {
                string p = Shell.Expand(path);
                if (!Shell.IsUrl(p)) b = FromShell(p, px);
            }
            return b ?? Letter(name, px);
        }

        static ImageSource FromCustom(string f, int px)
        {
            try
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".exe" || ext == ".dll" || ext == ".lnk") return FromShell(f, px);
                if (!File.Exists(f)) return null;
                using (var fs = File.OpenRead(f))
                {
                    var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    BitmapSource best = dec.Frames[0];
                    foreach (var fr in dec.Frames) if (fr.PixelWidth > best.PixelWidth) best = fr;
                    if (best.PixelWidth > 512)
                    {
                        double s = 512.0 / best.PixelWidth;
                        best = new TransformedBitmap(best, new ScaleTransform(s, s));
                    }
                    best.Freeze();
                    return best;
                }
            }
            catch { return null; }
        }

        // ---- Liste d'icônes "jumbo" du système (bonne transparence, pas de flèche de raccourci)
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEINFO
        {
            public IntPtr hIcon; public int iIcon; public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(string path, uint attr, ref SHFILEINFO info, uint size, uint flags);
        [DllImport("shell32.dll", EntryPoint = "#727")]
        static extern int SHGetImageList(int list, ref Guid riid, out IntPtr himl);
        [DllImport("comctl32.dll")] static extern IntPtr ImageList_GetIcon(IntPtr himl, int i, int flags);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        static BitmapSource FromImageList(string path)
        {
            var info = new SHFILEINFO();
            if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(info), 0x4000 /*SYSICONINDEX*/) == IntPtr.Zero) return null;
            Guid iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
            IntPtr himl;
            if (SHGetImageList(4 /*JUMBO*/, ref iid, out himl) != 0 || himl == IntPtr.Zero)
                if (SHGetImageList(2 /*EXTRALARGE*/, ref iid, out himl) != 0 || himl == IntPtr.Zero) return null;
            IntPtr hicon = ImageList_GetIcon(himl, info.iIcon, 1 /*ILD_TRANSPARENT*/);
            if (hicon == IntPtr.Zero) return null;
            try
            {
                BitmapSource src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(hicon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src = new FormatConvertedBitmap(src, PixelFormats.Pbgra32, null, 0);
                int w = src.PixelWidth, h = src.PixelHeight;
                var px = new byte[w * h * 4];
                src.CopyPixels(px, w * 4, 0);
                return Finish(px, w, h, true);
            }
            finally { DestroyIcon(hicon); }
        }

        static ImageSource FromShell(string path, int px)
        {
            bool fs = !Shell.IsShellPath(path) && (File.Exists(path) || Directory.Exists(path));
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (fs && (Directory.Exists(path) || ext == ".exe" || ext == ".lnk" || ext == ".url" || ext == ".ico" || ext == ".bat" || ext == ".cmd" || ext == ".msc"))
            {
                try { var b = FromImageList(path); if (b != null) return b; } catch { }
            }
            IShellItemImageFactory f;
            try { SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out f); }
            catch { return null; }
            IntPtr hbm = IntPtr.Zero;
            try
            {
                bool iconOnly = Shell.IsShellPath(path) || Directory.Exists(path) ||
                    path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".url", StringComparison.OrdinalIgnoreCase);
                var sz = new SIZE { cx = px, cy = px };
                int hr = f.GetImage(sz, iconOnly ? 0x4 : 0x0, out hbm);
                if (hr != 0 || hbm == IntPtr.Zero) hr = f.GetImage(sz, 0, out hbm);
                if (hr != 0 || hbm == IntPtr.Zero) return null;
                return FromHBitmap(hbm);
            }
            catch { return null; }
            finally
            {
                if (hbm != IntPtr.Zero) Native.DeleteObject(hbm);
                Marshal.ReleaseComObject(f);
            }
        }

        static BitmapSource FromHBitmap(IntPtr hbm)
        {
            BITMAP bm;
            if (GetObject(hbm, Marshal.SizeOf(typeof(BITMAP)), out bm) == 0) return null;
            int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
            if (w <= 0 || h <= 0) return null;
            var bi = new BITMAPINFO();
            bi.h.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bi.h.biWidth = w; bi.h.biHeight = -h; bi.h.biPlanes = 1; bi.h.biBitCount = 32;
            var px = new byte[w * h * 4];
            IntPtr dc = Native.GetDC(IntPtr.Zero);
            int lines = GetDIBits(dc, hbm, 0, (uint)h, px, ref bi, 0);
            Native.ReleaseDC(IntPtr.Zero, dc);
            if (lines == 0) return null;
            return Finish(px, w, h, false);
        }

        /// <summary>Corrige l'alpha si besoin et recadre une petite icône perdue dans un grand cadre vide.</summary>
        static BitmapSource Finish(byte[] px, int w, int h, bool knownPremul)
        {
            bool anyAlpha = false, premul = true;
            for (int i = 0; i < px.Length; i += 4)
            {
                byte a = px[i + 3];
                if (a != 0) anyAlpha = true;
                if (px[i] > a || px[i + 1] > a || px[i + 2] > a) premul = false;
            }
            if (!anyAlpha) { for (int i = 3; i < px.Length; i += 4) px[i] = 255; premul = true; }
            if (knownPremul) premul = true;

            int minX = w, minY = h, maxX = -1, maxY = -1;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (px[(y * w + x) * 4 + 3] > 10)
                    {
                        if (x < minX) minX = x; if (x > maxX) maxX = x;
                        if (y < minY) minY = y; if (y > maxY) maxY = y;
                    }

            BitmapSource src = BitmapSource.Create(w, h, 96, 96, premul ? PixelFormats.Pbgra32 : PixelFormats.Bgra32, null, px, w * 4);
            // Petite icône centrée dans un grand cadre vide : on recadre pour qu'elle remplisse la case.
            if (maxX >= 0)
            {
                int side = Math.Max(maxX - minX + 1, maxY - minY + 1);
                if (side < w * 0.62)
                {
                    side = Math.Min(Math.Min(w, h), (int)(side * 1.06) + 2);
                    int cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
                    int x0 = Math.Max(0, Math.Min(w - side, cx - side / 2));
                    int y0 = Math.Max(0, Math.Min(h - side, cy - side / 2));
                    src = new CroppedBitmap(src, new Int32Rect(x0, y0, side, side));
                }
            }
            src.Freeze();
            return src;
        }

        static ImageSource Letter(string name, int px)
        {
            name = string.IsNullOrEmpty(name) ? "?" : name;
            int hash = 0;
            foreach (char c in name) hash = unchecked(hash * 31 + c);
            double hue = Math.Abs(hash % 360);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var br = new LinearGradientBrush(Hsv(hue, 0.5, 0.98), Hsv((hue + 40) % 360, 0.75, 0.78), 90);
                double m = px * 0.06, s = px - 2 * m;
                dc.DrawRoundedRectangle(br, null, new Rect(m, m, s, s), s * 0.23, s * 0.23);
                var ft = new FormattedText(name.Substring(0, 1).ToUpper(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), px * 0.5, Brushes.White);
                dc.DrawText(ft, new Point(px / 2.0 - ft.Width / 2, px / 2.0 - ft.Height / 2));
            }
            var rtb = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        static Color Hsv(double h, double s, double v)
        {
            double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c, r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; } else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; } else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
            return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
        }
    }
}
