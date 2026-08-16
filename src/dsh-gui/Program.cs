using System;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace DshGui;

/// <summary>
/// 程序入口：只负责窗口装配（无边框 + WebView2）与依赖接线，
/// 前端消息路由、后端能力全部在 MessageRouter / HarnessBackend / OllamaManager / DownloadManager。
/// </summary>
static class Program
{
    static string ScreenshotPath;

    const int CORNER_RADIUS = 22;

    static void ApplyRoundCorners(Form form)
    {
        try
        {
            if (form.WindowState == FormWindowState.Maximized)
            {
                // 最大化时恢复方形。
                NativeMethods.SetWindowRgn(form.Handle, IntPtr.Zero, true);
                return;
            }
            var rgn = NativeMethods.CreateRoundRectRgn(0, 0, form.Width + 1, form.Height + 1, CORNER_RADIUS * 2, CORNER_RADIUS * 2);
            NativeMethods.SetWindowRgn(form.Handle, rgn, true);
            NativeMethods.DeleteObject(rgn);
        }
        catch (Exception ex)
        {
            Log.Warn("应用圆角失败: " + ex.Message); // 非致命
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length >= 1 && args[0] == "--screenshot" && args.Length >= 2) ScreenshotPath = args[1];
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var uiPath = Path.Combine(AppContext.BaseDirectory, "index.html");
        if (!File.Exists(uiPath))
        {
            MessageBox.Show("找不到界面文件 index.html", "BUKA", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        var form = new Form();
        form.FormBorderStyle = FormBorderStyle.None;   // 无边框，无白色标题栏
        form.MinimumSize = new Size(760, 480);
        form.Text = "BUKA - AI 编码助手";
        form.BackColor = Color.FromArgb(0x0b, 0x0e, 0x1a);
        form.Width = 1320;
        form.Height = 860;
        form.StartPosition = FormStartPosition.CenterScreen;
        try { form.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
        catch (Exception ex) { Log.Warn("加载图标失败: " + ex.Message); }

        var wv = new WebView2();
        wv.Dock = DockStyle.Fill;
        wv.DefaultBackgroundColor = Color.FromArgb(0x0b, 0x0e, 0x1a);
        form.Controls.Add(wv);

        var backend = new HarnessBackend();
        var ollamaRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "dsh-gui");
        var ollama = new OllamaManager(ollamaRoot);
        var downloadManager = new DownloadManager();
        var market = new SkillMarket();

        form.Load += async (s, e) =>
        {
            ApplyRoundCorners(form);
            form.Resize += (s2, e2) => ApplyRoundCorners(form);
            var ui = SynchronizationContext.Current;
            var router = new MessageRouter(wv, ui, form, backend, ollama, downloadManager, market);

            downloadManager.OnUpdate = json =>
            {
                try
                {
                    using var d = JsonDocument.Parse(json);
                    router.Post(new { t = "dl-update", task = d.RootElement.Clone() });
                }
                catch (Exception ex) { Log.Warn("下载进度推送失败: " + ex.Message); }
            };

            try
            {
                // 指定 userDataFolder 到 LocalAppData，避免在 exe 目录（安装目录）创建 .WebView2 文件夹
                var userDataFolder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "dsh-gui", "webview2");
                var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder, null);
                await wv.EnsureCoreWebView2Async(env);
                var core = wv.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;

                core.DownloadStarting += (s2, e2) =>
                {
                    try
                    {
                        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                        Directory.CreateDirectory(dir);
                        var name = Path.GetFileNameWithoutExtension(e2.ResultFilePath ?? "compacted-summary");
                        if (string.IsNullOrEmpty(name)) name = "compacted-summary";
                        e2.ResultFilePath = Path.Combine(dir, name + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".md");
                        e2.Handled = true;
                    }
                    catch (Exception ex) { Log.Warn("设置下载路径失败: " + ex.Message); }
                };

                core.WebMessageReceived += (s2, e2) =>
                {
                    string raw;
                    try { raw = e2.WebMessageAsJson; }
                    catch (Exception ex)
                    {
                        Log.Warn("读取前端消息失败: " + ex.Message);
                        return;
                    }
                    router.Handle(raw);
                };

                core.Navigate(new Uri(uiPath).AbsoluteUri);

                // 页面加载的同时并行启动后端；页面先显示“连接中”，收到 status 后切到在线。
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await backend.StartAsync();
                        if (backend.Ready)
                            router.Post(new { t = "status", connected = true, port = backend.Port, baseUrl = "http://127.0.0.1:" + backend.Port });
                        else
                            router.Post(new { t = "status", connected = false, error = backend.Error });
                    }
                    catch (Exception ex)
                    {
                        Log.Error("后端启动失败", ex);
                        router.Post(new { t = "status", connected = false, error = ex.Message });
                    }
                });

                if (ScreenshotPath != null)
                {
                    await Task.Delay(3500);
                    using (var st = File.Create(ScreenshotPath))
                    {
                        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, st);
                    }
                    form.Close();
                }
            }
            catch (Exception ex)
            {
                Log.Error("WebView 初始化失败", ex);
                MessageBox.Show("WebView 初始化失败: " + ex.Message, "BUKA");
            }
        };

        form.FormClosed += (s, e) =>
        {
            backend.Dispose();
            ollama.Dispose();
            Log.Info("应用已退出");
        };

        Log.Info("应用启动");
        Application.Run(form);
        return 0;
    }
}
