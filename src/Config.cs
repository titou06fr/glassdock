using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace GlassDock
{
    [DataContract]
    public class DockItem
    {
        [DataMember] public string Name;
        [DataMember] public string Path;     // fichier, dossier, raccourci, URL ou "shell:..."
        [DataMember] public string Icon;     // icône personnalisée (optionnelle)
        [DataMember] public string Target;   // exécutable réel (pour l'indicateur "ouvert")
        [DataMember] public bool Separator;
    }

    [DataContract]
    public class DockConfig
    {
        [DataMember] public List<DockItem> Items;
        [DataMember] public double IconSize;
        [DataMember] public bool Magnify;
        [DataMember] public double MagnifySize;
        [DataMember] public double Spacing;
        [DataMember] public double CornerRadius;
        [DataMember] public string TintColor;
        [DataMember] public double TintOpacity;
        [DataMember] public double BorderOpacity;
        [DataMember] public int BlurMode;          // 0 aucun, 1 flou, 2 acrylique
        [DataMember] public bool Shadow;
        [DataMember] public bool ShowLabels;
        [DataMember] public bool ShowRunning;
        [DataMember] public string Position;       // "Top" ou "Bottom"
        [DataMember] public int ShowDelay;
        [DataMember] public int HideDelay;
        [DataMember] public bool AlwaysVisible;
        [DataMember] public bool FollowMouseScreen;
        [DataMember] public bool HideOnFullscreen;
        [DataMember] public bool FirstRunDone;

        public DockConfig() { Defaults(); }

        [OnDeserializing] void OnDeserializing(StreamingContext c) { Defaults(); }

        void Defaults()
        {
            Items = new List<DockItem>();
            ResetAppearance();
            Position = "Top";
            ShowDelay = 120;
            HideDelay = 400;
            AlwaysVisible = false;
            FollowMouseScreen = true;
            HideOnFullscreen = true;
        }

        public void ResetAppearance()
        {
            IconSize = 52; Magnify = true; MagnifySize = 88; Spacing = 6; CornerRadius = 24;
            TintColor = "#FFFFFF"; TintOpacity = 0.16; BorderOpacity = 0.6; BlurMode = 2;
            Shadow = true; ShowLabels = true; ShowRunning = true;
        }

        public static string Dir
        {
            get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GlassDock"); }
        }
        static string FilePath { get { return System.IO.Path.Combine(Dir, "config.json"); } }

        public static DockConfig Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    byte[] bytes = File.ReadAllBytes(FilePath);
                    int skip = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;  // ignore un éventuel BOM
                    using (var s = new MemoryStream(bytes, skip, bytes.Length - skip))
                    {
                        var c = (DockConfig)new DataContractJsonSerializer(typeof(DockConfig)).ReadObject(s);
                        if (c.Items == null) c.Items = new List<DockItem>();
                        if (c.Position != "Bottom") c.Position = "Top";
                        if (c.BlurMode != 0) c.BlurMode = 2;
                        return c;
                    }
                }
            }
            catch (Exception ex)
            {
                Program.Log(ex);
                try { File.Copy(FilePath, FilePath + ".bad", true); } catch { }
            }
            return new DockConfig();
        }

        public void Save()
        {
            Directory.CreateDirectory(Dir);
            string tmp = FilePath + ".tmp";
            using (var fs = File.Create(tmp))
            using (var w = JsonReaderWriterFactory.CreateJsonWriter(fs, Encoding.UTF8, false, true, "  "))
            {
                new DataContractJsonSerializer(typeof(DockConfig)).WriteObject(w, this);
                w.Flush();
            }
            File.Copy(tmp, FilePath, true);
            File.Delete(tmp);
        }

        public static List<DockItem> DefaultItems()
        {
            var l = new List<DockItem>();
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            l.Add(new DockItem { Name = "Explorateur de fichiers", Path = System.IO.Path.Combine(win, "explorer.exe") });
            string[] browsers = {
                @"%ProgramFiles%\Google\Chrome\Application\chrome.exe|Google Chrome",
                @"%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe|Google Chrome",
                @"%ProgramFiles%\Mozilla Firefox\firefox.exe|Firefox",
                @"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe|Microsoft Edge" };
            foreach (var b in browsers)
            {
                var parts = b.Split('|');
                string p = Environment.ExpandEnvironmentVariables(parts[0]);
                if (File.Exists(p)) { l.Add(new DockItem { Name = parts[1], Path = p }); break; }
            }
            l.Add(new DockItem { Name = "Paramètres", Path = @"shell:AppsFolder\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel" });
            l.Add(new DockItem { Name = "Calculatrice", Path = @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" });
            l.Add(new DockItem { Name = "Bloc-notes", Path = System.IO.Path.Combine(win, "notepad.exe") });
            l.Add(new DockItem { Name = "Séparateur", Separator = true });
            l.Add(new DockItem { Name = "Documents", Path = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) });
            l.Add(new DockItem { Name = "Téléchargements", Path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") });
            l.Add(new DockItem { Name = "Corbeille", Path = "shell:RecycleBinFolder" });
            return l;
        }
    }
}
