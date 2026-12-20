using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace OrquestaGoty;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

sealed class MainForm : Form
{
    static readonly Regex FileRe = new(@"GOTY.*?\d{4}.*\.txt$", RegexOptions.IgnoreCase);
    static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OrquestaGoty");
    static readonly string FolderSetting = Path.Combine(DataDir, "carpeta.txt");

    readonly WebView2 web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Black };
    readonly System.Windows.Forms.Timer debounce = new() { Interval = 400 };
    FileSystemWatcher? watcher;
    string? folder;

    public MainForm()
    {
        Text = "Orquesta GOTY — Mi ranking";
        BackColor = Color.Black;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1320, 900);
        MinimumSize = new Size(820, 600);
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { }
        Controls.Add(web);
        debounce.Tick += (_, _) => { debounce.Stop(); SendFiles(); };
        Load += async (_, _) => await InitAsync();
    }

    // barra de título oscura (Windows 10 20H1+ / 11)
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = 1;
        if (DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int)) != 0)
            DwmSetWindowAttribute(Handle, 19, ref on, sizeof(int));
    }

    async Task InitAsync()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(DataDir, "WebView2"));
            await web.EnsureCoreWebView2Async(env);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "No se pudo iniciar WebView2 (el motor de Microsoft Edge).\n\n" + ex.Message,
                "Orquesta GOTY", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
            return;
        }

        var core = web.CoreWebView2;
        core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = Debugger.IsAttached;
        core.Settings.IsWebMessageEnabled = true;
        core.WebMessageReceived += OnMessage;
        // los enlaces externos se abren en el navegador normal, no dentro de la app
        core.NewWindowRequested += (_, a) => { a.Handled = true; OpenShell(a.Uri); };

        folder = ResolveFolder();
        WatchFolder();

        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ranking.html")!;
        using var r = new StreamReader(s);
        core.NavigateToString(r.ReadToEnd());
    }

    // carpeta guardada → carpeta del .exe si tiene los .txt → ninguna (se pregunta)
    static string? ResolveFolder()
    {
        try
        {
            if (File.Exists(FolderSetting))
            {
                var saved = File.ReadAllText(FolderSetting).Trim();
                if (Directory.Exists(saved)) return saved;
            }
        }
        catch { }
        var exeDir = Path.GetDirectoryName(Environment.ProcessPath);
        if (exeDir != null && Directory.EnumerateFiles(exeDir, "*.txt").Any(f => FileRe.IsMatch(Path.GetFileName(f))))
            return exeDir;
        return null;
    }

    void WatchFolder()
    {
        watcher?.Dispose();
        watcher = null;
        if (folder == null) return;
        watcher = new FileSystemWatcher(folder, "*.txt")
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            SynchronizingObject = this,
            EnableRaisingEvents = true,
        };
        FileSystemEventHandler h = (_, _) => { debounce.Stop(); debounce.Start(); };
        watcher.Changed += h; watcher.Created += h; watcher.Deleted += h;
        watcher.Renamed += (_, _) => { debounce.Stop(); debounce.Start(); };
    }

    void Post(object msg) => web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(msg));

    void SendFiles(bool auto = true)
    {
        if (folder == null) { Post(new { type = "nofolder" }); return; }
        try
        {
            var files = Directory.EnumerateFiles(folder, "*.txt")
                .Where(f => FileRe.IsMatch(Path.GetFileName(f)))
                .Select(f => new { name = Path.GetFileName(f), b64 = Convert.ToBase64String(ReadShared(f)) })
                .ToList();
            Post(new { type = "files", folder = Path.GetFileName(folder.TrimEnd('\\')), path = folder, auto, files });
        }
        catch (Exception ex) { Post(new { type = "error", message = ex.Message }); }
    }

    // Bloc de notas puede tener el archivo abierto mientras guardamos: leer en modo compartido
    static byte[] ReadShared(string path)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var ms = new MemoryStream();
                fs.CopyTo(ms);
                return ms.ToArray();
            }
            catch (IOException) when (i < 5) { Thread.Sleep(80); }
        }
    }

    void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonElement msg;
        try { msg = JsonDocument.Parse(e.WebMessageAsJson).RootElement; } catch { return; }
        var type = msg.TryGetProperty("type", out var t) ? t.GetString() : null;
        switch (type)
        {
            case "load":
                if (folder == null) PickFolder(); else SendFiles(auto: false);
                break;
            case "pickFolder":
                PickFolder();
                break;
            case "openFolder":
                if (folder != null) OpenShell(folder);
                break;
            case "edit":
                var name = msg.TryGetProperty("file", out var f) ? f.GetString() : null;
                var path = SafePath(name);
                if (path != null) Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
                break;
            case "newYear":
                NewYear(msg.TryGetProperty("year", out var y) && y.TryGetInt32(out var yy) ? yy : DateTime.Now.Year);
                break;
        }
    }

    // solo archivos "…GOTY año.txt" que estén dentro de la carpeta elegida
    string? SafePath(string? name)
    {
        if (folder == null || string.IsNullOrEmpty(name) || Path.GetFileName(name) != name || !FileRe.IsMatch(name)) return null;
        var p = Path.Combine(folder, name);
        return File.Exists(p) ? p : null;
    }

    void NewYear(int year)
    {
        if (folder == null) { PickFolder(); return; }
        var existing = Directory.EnumerateFiles(folder, "*.txt")
            .FirstOrDefault(f => FileRe.IsMatch(Path.GetFileName(f)) && Path.GetFileName(f).Contains(year.ToString()));
        var path = existing ?? Path.Combine(folder, $"mi opinion orquesta GOTY {year}.txt");
        if (existing == null)
            File.WriteAllText(path, "1. \r\n2. \r\n3. \r\n4. \r\n5. \r\n6. \r\n");
        Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    void PickFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Elige la carpeta con tus archivos “mi opinion orquesta GOTY ….txt”",
            UseDescriptionForTitle = true,
            InitialDirectory = folder ?? Path.GetDirectoryName(Environment.ProcessPath) ?? "",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) { SendFiles(auto: false); return; }
        folder = dlg.SelectedPath;
        try { Directory.CreateDirectory(DataDir); File.WriteAllText(FolderSetting, folder); } catch { }
        WatchFolder();
        SendFiles(auto: false);
    }

    static void OpenShell(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        watcher?.Dispose();
        base.OnFormClosed(e);
    }
}
