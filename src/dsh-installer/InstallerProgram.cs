using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace DshInstaller;

/// <summary>
/// BUKA 自研安装器：无边框 + WebView2 液态玻璃界面，payload 随安装器分发（同目录 payload.zip 或内嵌资源）。
/// 支持安装 / 卸载 / 目录选择 / WebView2 引导。
/// </summary>
static class InstallerProgram
{
    const string APP_NAME = "BUKA";
    const string REG_PATH = @"Software\BUKA";
    const string REG_INSTALL_DIR = "InstallDir";

    static Form _form;
    static WebView2 _wv;
    static SynchronizationContext _ui;

    [STAThread]
    static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // 安装器本身依赖 WebView2，先引导安装（否则界面无法显示）
        if (!IsWebView2Installed())
        {
            var r = MessageBox.Show(
                "本程序需要 Microsoft Edge WebView2 运行时才能显示安装界面。\n\n是否现在自动下载并安装？（约 150MB，需联网）",
                APP_NAME, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return 1;
            if (!InstallWebView2()) return 1;
        }

        _form = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            Text = APP_NAME + " 安装程序",
            BackColor = Color.FromArgb(0x0b, 0x0e, 0x1a),
            Width = 560,
            Height = 620,
            StartPosition = FormStartPosition.CenterScreen,
            MinimumSize = new Size(480, 540),
        };
        try { _form.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        _wv = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(0x0b, 0x0e, 0x1a) };
        _form.Controls.Add(_wv);

        _form.Load += async (s, e) =>
        {
            _ui = SynchronizationContext.Current;
            ApplyRoundCorners();
            _form.Resize += (s2, e2) => ApplyRoundCorners();

            try
            {
                // 指定 userDataFolder 到 LocalAppData，避免在 exe 所在目录（如桌面）创建 .WebView2 文件夹
                var userDataFolder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BUKA", "webview2-installer");
                var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder, null);
                await _wv.EnsureCoreWebView2Async(env);
                var core = _wv.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;
                core.WebMessageReceived += (s2, e2) =>
                {
                    string raw;
                    try { raw = e2.WebMessageAsJson; } catch { return; }
                    Handle(raw);
                };
                var uiDir = ExtractUi();
                core.Navigate(new Uri(Path.Combine(uiDir, "index.html")).AbsoluteUri);
            }
            catch (Exception ex)
            {
                MessageBox.Show("WebView2 初始化失败: " + ex.Message, APP_NAME);
            }
        };

        _form.FormClosed += (s, e) => Application.Exit();
        Application.Run(_form);
        return 0;
    }

    // ---------- 窗口 ----------

    static void ApplyRoundCorners()
    {
        try
        {
            var rgn = CreateRoundRectRgn(0, 0, _form.Width + 1, _form.Height + 1, 44, 44);
            SetWindowRgn(_form.Handle, rgn, true);
            DeleteObject(rgn);
        }
        catch { }
    }

    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int a, int b, int c, int d, int w, int h);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr r, bool redraw);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);

    // ---------- WebView2 引导 ----------

    static bool IsWebView2Installed()
    {
        const string key = @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        const string keyWow = @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        try
        {
            using var k1 = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(key);
            if (k1 != null) return true;
            using var k2 = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(keyWow);
            if (k2 != null) return true;
            using var k3 = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key);
            return k3 != null;
        }
        catch { return false; }
    }

    static bool InstallWebView2()
    {
        try
        {
            var url = RuntimeInformation.ProcessArchitecture == Architecture.Arm64
                ? "https://go.microsoft.com/fwlink/p/?LinkId=2099617"
                : "https://go.microsoft.com/fwlink/p/?LinkId=2124703";
            var path = Path.Combine(Path.GetTempPath(), "WebView2Setup.exe");
            using (var wc = new WebClient())
            {
                wc.DownloadFile(url, path);
            }
            using var p = Process.Start(new ProcessStartInfo { FileName = path, Arguments = "/silent /install", UseShellExecute = true });
            p.WaitForExit();
            try { File.Delete(path); } catch { }
            return IsWebView2Installed();
        }
        catch (Exception ex)
        {
            MessageBox.Show("WebView2 安装失败: " + ex.Message, APP_NAME, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    // ---------- UI 资源 ----------

    /// <summary>把内嵌的安装器 UI（index.html/styles.css/installer.js）解压到临时目录，返回目录路径。</summary>
    static string ExtractUi()
    {
        var dir = Path.Combine(Path.GetTempPath(), "buka-installer-ui-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Directory.CreateDirectory(dir);
        ExtractResource("ui.index.html", Path.Combine(dir, "index.html"));
        ExtractResource("ui.styles.css", Path.Combine(dir, "styles.css"));
        ExtractResource("ui.installer.js", Path.Combine(dir, "installer.js"));
        return dir;
    }

    static void ExtractResource(string name, string path)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var s = asm.GetManifestResourceStream(name);
        if (s == null) throw new Exception("missing embedded resource: " + name);
        using var f = File.Create(path);
        s.CopyTo(f);
    }

    // ---------- 消息桥 ----------

    static void Handle(string raw)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(raw); } catch { return; }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.String)
            {
                switch (root.GetString())
                {
                    case "close": _form.Close(); break;
                    case "minimize": _form.WindowState = FormWindowState.Minimized; break;
                    case "drag":
                        ReleaseCapture();
                        SendMessage(_form.Handle, 0xA1, (IntPtr)0x0002, IntPtr.Zero);
                        break;
                }
                return;
            }
            if (root.ValueKind != JsonValueKind.Object) return;
            var t = root.TryGetProperty("t", out var te) ? te.GetString() : null;
            switch (t)
            {
                case "get-info": HandleGetInfo(root); return;
                case "select-dir": HandleSelectDir(root); return;
                case "install": HandleInstall(root); return;
                case "uninstall": HandleUninstall(root); return;
                case "launch": HandleLaunch(root); return;
            }
        }
    }

    static void Post(object msg)
    {
        string json = JsonSerializer.Serialize(msg);
        _ui.Post(_ =>
        {
            try { _wv.CoreWebView2?.PostWebMessageAsJson(json); } catch { }
        }, null);
    }

    // ---------- 处理器 ----------

    static void HandleGetInfo(JsonElement root)
    {
        var id = GetId(root);
        var def = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), APP_NAME);
        var installed = GetInstallDir();
        Post(new { t = "info", id, defaultDir = def, installedDir = installed, arch = RuntimeInformation.ProcessArchitecture.ToString() });
    }

    static void HandleSelectDir(JsonElement root)
    {
        var id = GetId(root);
        using var dlg = new FolderBrowserDialog
        {
            Description = "选择 BUKA 安装目录",
            SelectedPath = root.TryGetProperty("current", out var c) && c.ValueKind == JsonValueKind.String && c.GetString().Length > 0
                ? c.GetString() : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), APP_NAME),
        };
        if (dlg.ShowDialog(_form) == DialogResult.OK)
            Post(new { t = "dir-selected", id, dir = dlg.SelectedPath });
    }

    static void HandleInstall(JsonElement root)
    {
        var id = GetId(root);
        var dir = root.GetProperty("dir").GetString();
        if (string.IsNullOrWhiteSpace(dir))
        {
            Post(new { t = "install-done", id, ok = false, error = "请选择安装目录" });
            return;
        }
        var desktopIcon = root.TryGetProperty("desktopIcon", out var di) && di.ValueKind == JsonValueKind.True;
        var startMenu = root.TryGetProperty("startMenu", out var sm) && sm.ValueKind == JsonValueKind.True;
        _ = Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(dir);
                ExtractPayload(dir);
                var exe = Path.Combine(dir, "dsh-gui.exe");
                if (!File.Exists(exe)) throw new Exception("安装内容缺失 dsh-gui.exe");

                if (desktopIcon) CreateShortcut(exe, DesktopPath(APP_NAME + ".lnk"));
                if (startMenu) CreateShortcut(exe, StartMenuPath(APP_NAME + ".lnk"));
                SetInstallDir(dir);
                Post(new { t = "install-done", id, ok = true, exe });
            }
            catch (Exception ex)
            {
                Post(new { t = "install-done", id, ok = false, error = ex.Message });
            }
        });
    }

    static void HandleUninstall(JsonElement root)
    {
        var id = GetId(root);
        _ = Task.Run(() =>
        {
            try
            {
                var dir = GetInstallDir();
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    try { Directory.Delete(dir, true); } catch (Exception ex) { throw new Exception("删除目录失败: " + ex.Message); }
                }
                try { File.Delete(DesktopPath(APP_NAME + ".lnk")); } catch { }
                try { File.Delete(StartMenuPath(APP_NAME + ".lnk")); } catch { }
                ClearInstallDir();
                Post(new { t = "uninstall-done", id, ok = true });
            }
            catch (Exception ex)
            {
                Post(new { t = "uninstall-done", id, ok = false, error = ex.Message });
            }
        });
    }

    static void HandleLaunch(JsonElement root)
    {
        var id = GetId(root);
        var exe = root.GetProperty("exe").GetString();
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = Path.GetDirectoryName(exe),
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Post(new { t = "launch-done", id, ok = false, error = ex.Message });
        }
    }

    static string GetId(JsonElement root)
        => root.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;

    // ---------- 安装核心 ----------

    static void ExtractPayload(string destDir)
    {
        // 1. 优先：exe 尾部附加的 payload（单文件安装包）
        var tail = TryReadPayloadFromSelf();
        if (tail != null)
        {
            using var ms = new MemoryStream(tail);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
            zip.ExtractToDirectory(destDir, true);
            return;
        }
        // 2. 回退：内嵌资源
        var asm = Assembly.GetExecutingAssembly();
        using (var stream = asm.GetManifestResourceStream("BUKA-Installer.payload.zip"))
        {
            if (stream != null)
            {
                using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
                zip.ExtractToDirectory(destDir, true);
                return;
            }
        }
        // 3. 回退：同目录 payload.zip（开发调试）
        var payload = Path.Combine(AppContext.BaseDirectory, "payload.zip");
        if (!File.Exists(payload)) throw new Exception("找不到安装内容 payload");
        ZipFile.ExtractToDirectory(payload, destDir, true);
    }

    /// <summary>读 exe 尾部附加的 payload（最后 8 字节为 payload 字节数），失败返回 null。</summary>
    static byte[] TryReadPayloadFromSelf()
    {
        try
        {
            var exe = Process.GetCurrentProcess().MainModule.FileName;
            var info = new FileInfo(exe);
            if (info.Length < 16) return null;
            using var fs = File.OpenRead(exe);
            fs.Seek(-8, SeekOrigin.End);
            var lenBuf = new byte[8];
            fs.Read(lenBuf, 0, 8);
            var len = BitConverter.ToInt64(lenBuf, 0);
            if (len <= 0 || len > info.Length - 16) return null;
            var payload = new byte[len];
            fs.Seek(-8 - len, SeekOrigin.End);
            fs.Read(payload, 0, (int)len);
            return payload;
        }
        catch { return null; }
    }

    static void CreateShortcut(string target, string shortcutPath)
    {
        try
        {
            var dir = Path.GetDirectoryName(shortcutPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            var shell = Activator.CreateInstance(shellType);
            var shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            var scType = shortcut.GetType();
            scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { target });
            scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(target) });
            scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { target });
            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }
        catch (Exception ex)
        {
            Log("创建快捷方式失败: " + ex.Message);
        }
    }

    // ---------- WebView2 引导 ----------

    static void EnsureWebView2()
    {
        // 已由宿主程序自带 WebView2 运行时（本安装器本身就需要 WebView2 才能显示），无需额外处理。
        // 如果安装器能运行到这里，说明 WebView2 已可用。
    }

    // ---------- 注册表 ----------

    static string GetInstallDir()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(REG_PATH);
            return k?.GetValue(REG_INSTALL_DIR) as string;
        }
        catch { return null; }
    }

    static void SetInstallDir(string dir)
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(REG_PATH);
            k.SetValue(REG_INSTALL_DIR, dir);
        }
        catch { }
    }

    static void ClearInstallDir()
    {
        try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(REG_PATH, false); } catch { }
    }

    // ---------- 工具 ----------

    static string DesktopPath(string name) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name);
    static string StartMenuPath(string name) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), name);
    static void Log(string msg) => Debug.WriteLine(msg);
}
