using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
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
    // la página se sirve desde una dirección propia (YouTube no deja incrustar vídeos en páginas sin origen)
    const string AppOrigin = "https://app.goty/";
    // y los audios de la carpeta, desde otra
    const string MusicHost = "musica.goty";
    static readonly string[] AudioExt = { ".mp3", ".m4a", ".aac", ".ogg", ".oga", ".opus", ".wav", ".flac", ".webm" };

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
        CoreWebView2Environment env;
        try
        {
            Directory.CreateDirectory(DataDir);
            env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(DataDir, "WebView2"));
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
        core.NewWindowRequested += (_, a) => { a.Handled = true; OpenWeb(a.Uri); };
        core.NavigationStarting += (_, a) =>
        {
            if (!a.Uri.StartsWith(AppOrigin, StringComparison.OrdinalIgnoreCase)) { a.Cancel = true; OpenWeb(a.Uri); }
        };

        string page;
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ranking.html")!)
        using (var r = new StreamReader(s)) page = r.ReadToEnd();
        core.AddWebResourceRequestedFilter(AppOrigin + "*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, a) =>
        {
            var path = new Uri(a.Request.Uri).AbsolutePath;
            a.Response = path is "/" or "/index.html"
                ? env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(page)), 200, "OK", "Content-Type: text/html; charset=utf-8")
                : env.CreateWebResourceResponse(null, 404, "Not Found", "");
        };

        folder = ResolveFolder();
        WatchFolder();
        core.Navigate(AppOrigin);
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
        var core = web.CoreWebView2;
        if (core != null)
        {
            try { core.ClearVirtualHostNameToFolderMapping(MusicHost); } catch { }
            if (folder != null) core.SetVirtualHostNameToFolderMapping(MusicHost, folder, CoreWebView2HostResourceAccessKind.Allow);
        }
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
            case "setLink":
                SetLink(msg);
                break;
            case "pickAudio":
                PickAudio();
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

    // Escribe el enlace de una canción ("Juego - 2 | enlace") o del remix ("Remix: enlace") en el .txt,
    // respetando la codificación y los saltos de línea que ya tenía el archivo.
    void SetLink(JsonElement msg)
    {
        string Str(string k) => msg.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        var path = SafePath(Str("file"));
        if (path == null) { Post(new { type = "saveError", message = "archivo no válido" }); return; }
        var kind = Str("kind");
        var link = Str("link").Replace("\r", "").Replace("\n", "").Trim();
        if (kind == "song") link = link.Replace("|", "%7C");
        var expect = Str("expect").Trim();
        int line = msg.TryGetProperty("line", out var l) && l.TryGetInt32(out var li) ? li : -1;
        try
        {
            var bytes = ReadShared(path);
            var (text, enc, bom) = DecodeKeep(bytes);
            var eol = text.Contains("\r\n") ? "\r\n" : "\n";
            var lines = text.Split('\n').Select(x => x.TrimEnd('\r')).ToList();
            if (line >= 0)
            {
                if (line >= lines.Count || lines[line].Trim() != expect)
                {
                    Post(new { type = "saveError", message = "el archivo cambió mientras tanto; vuelve a intentarlo" });
                    SendFiles(auto: false);
                    return;
                }
                if (kind == "remix")
                {
                    if (link.Length == 0) lines.RemoveAt(line); else lines[line] = "Remix: " + link;
                }
                else
                {
                    var bar = lines[line].IndexOf('|');
                    var basePart = (bar >= 0 ? lines[line][..bar] : lines[line]).TrimEnd();
                    lines[line] = link.Length == 0 ? basePart : basePart + " | " + link;
                }
            }
            else if (kind == "remix" && link.Length > 0)
            {
                // al final, antes de las líneas vacías del final
                int at = lines.Count;
                while (at > 0 && lines[at - 1].Trim().Length == 0) at--;
                lines.Insert(at, "Remix: " + link);
                if (lines.Count == at + 1) lines.Add("");
            }
            else return;
            var outText = string.Join(eol, lines);
            var outBytes = enc.GetBytes(outText);
            File.WriteAllBytes(path, bom ? Encoding.UTF8.GetPreamble().Concat(outBytes).ToArray() : outBytes);
            Post(new { type = "saved", message = link.Length == 0 ? "✓ Enlace quitado" : (kind == "remix" ? "✓ Remix guardado" : "✓ Canción guardada") });
        }
        catch (Exception ex) { Post(new { type = "saveError", message = ex.Message }); }
    }

    static (string text, Encoding enc, bool bom) DecodeKeep(byte[] b)
    {
        bool bom = b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF;
        var body = bom ? b[3..] : b;
        try { return (new UTF8Encoding(false, true).GetString(body), new UTF8Encoding(false), bom); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var ansi = Encoding.GetEncoding(1252);
            return (ansi.GetString(body), ansi, false);
        }
    }

    // Elige un audio; si está fuera de la carpeta se copia a "canciones" para que la app pueda reproducirlo.
    void PickAudio()
    {
        if (folder == null) { PickFolder(); return; }
        using var dlg = new OpenFileDialog
        {
            Title = "Elige la canción",
            Filter = "Audio|" + string.Join(";", AudioExt.Select(e => "*" + e)) + "|Todos los archivos|*.*",
            InitialDirectory = Directory.Exists(Path.Combine(folder, "canciones")) ? Path.Combine(folder, "canciones") : folder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var src = Path.GetFullPath(dlg.FileName);
            var root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
            string rel;
            if (src.StartsWith(root, StringComparison.OrdinalIgnoreCase)) rel = src[root.Length..];
            else
            {
                var dir = Path.Combine(folder, "canciones");
                Directory.CreateDirectory(dir);
                var dest = Path.Combine(dir, Path.GetFileName(src));
                for (int i = 2; File.Exists(dest); i++)
                    dest = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(src)} ({i}){Path.GetExtension(src)}");
                File.Copy(src, dest);
                rel = Path.Combine("canciones", Path.GetFileName(dest));
            }
            Post(new { type = "audioPicked", path = rel.Replace('\\', '/') });
        }
        catch (Exception ex) { Post(new { type = "saveError", message = ex.Message }); }
    }

    static void OpenWeb(string uri)
    {
        if (uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            OpenShell(uri);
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
