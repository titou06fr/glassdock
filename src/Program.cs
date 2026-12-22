using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace GlassDock
{
    public static class Program
    {
        public static DockConfig Config;
        public static DockWindow Dock;
        static WinForms.NotifyIcon tray;
        static SettingsWindow settings;
        static AppPickerWindow picker;
        static DispatcherTimer saveTimer;
        static Mutex mutex;

        public static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--make-icon") { Logo.WriteIco(args[1]); return 0; }

            bool created;
            mutex = new Mutex(true, @"Local\GlassDock_Instance", out created);
            var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\GlassDock_Signal");
            if (!created) { signal.Set(); return 0; }   // déjà lancé : on ouvre les paramètres de l'instance existante

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (s, e) => { Log(e.Exception); e.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log(e.ExceptionObject as Exception);
            Theme.Init(app);

            Config = DockConfig.Load();
            bool first = !Config.FirstRunDone;
            if (first)
            {
                Config.FirstRunDone = true;
                Config.Items = DockConfig.DefaultItems();
                AutoStart.Set(true);
                try { Config.Save(); } catch (Exception ex) { Log(ex); }
            }
            else if (AutoStart.IsEnabled()) AutoStart.Set(true);   // met à jour le chemin si l'appli a été déplacée

            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            saveTimer.Tick += (s, e) => { saveTimer.Stop(); try { Config.Save(); } catch (Exception ex) { Log(ex); } };

            Dock = new DockWindow(Config);
            CreateTray();
            if (first)
                tray.ShowBalloonTip(6000, "GlassDock est prêt",
                    "Amenez la souris tout en haut de l'écran pour afficher votre Dock. Clic droit dessus pour le personnaliser.",
                    WinForms.ToolTipIcon.Info);

            var t = new Thread(() =>
            {
                while (true) { signal.WaitOne(); app.Dispatcher.BeginInvoke(new Action(ShowSettings)); }
            });
            t.IsBackground = true;
            t.Start();

            app.Run();
            GC.KeepAlive(mutex);
            return 0;
        }

        static void CreateTray()
        {
            tray = new WinForms.NotifyIcon();
            int sz = Math.Max(16, WinForms.SystemInformation.SmallIconSize.Width);
            using (var bmp = Logo.Draw(sz)) tray.Icon = System.Drawing.Icon.FromHandle(bmp.GetHicon());
            tray.Text = "GlassDock";
            var menu = new WinForms.ContextMenuStrip();
            menu.Items.Add("Paramètres…", null, (s, e) => ShowSettings());
            menu.Items.Add("Ajouter des applications…", null, (s, e) => ShowPicker());
            var auto = new WinForms.ToolStripMenuItem("Lancer au démarrage de Windows");
            auto.Click += (s, e) => AutoStart.Set(!AutoStart.IsEnabled());
            menu.Opening += (s, e) => { auto.Checked = AutoStart.IsEnabled(); };
            menu.Items.Add(auto);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Quitter GlassDock", null, (s, e) => Quit());
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (s, e) => { if (e.Button == WinForms.MouseButtons.Left) ShowSettings(); };
            tray.Visible = true;
        }

        public static void SaveSoon()
        {
            saveTimer.Stop();
            saveTimer.Start();
        }

        public static void ShowSettings()
        {
            if (settings == null)
            {
                settings = new SettingsWindow();
                settings.Closed += (s, e) => { settings = null; };
                settings.Show();
            }
            if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
            settings.Activate();
        }

        public static void ShowPicker()
        {
            if (picker == null)
            {
                picker = new AppPickerWindow();
                picker.Closed += (s, e) => { picker = null; };
                picker.Show();
            }
            picker.Activate();
        }

        public static void Quit()
        {
            try { saveTimer.Stop(); Config.Save(); } catch (Exception ex) { Log(ex); }
            tray.Visible = false;
            tray.Dispose();
            Dock.Shutdown();
            Application.Current.Shutdown();
        }

        public static void Log(Exception ex)
        {
            if (ex == null) return;
            try
            {
                Directory.CreateDirectory(DockConfig.Dir);
                File.AppendAllText(Path.Combine(DockConfig.Dir, "erreurs.log"), DateTime.Now + "  " + ex + Environment.NewLine + Environment.NewLine);
            }
            catch { }
        }
    }

    static class AutoStart
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool IsEnabled()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Key))
                return k != null && k.GetValue("GlassDock") != null;
        }

        public static void Set(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                {
                    if (on) k.SetValue("GlassDock", "\"" + Program.ExePath + "\"");
                    else k.DeleteValue("GlassDock", false);
                }
            }
            catch (Exception ex) { Program.Log(ex); }
        }
    }
}
