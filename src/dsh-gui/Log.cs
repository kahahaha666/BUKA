using System;
using System.IO;
using System.Text;

namespace DshGui;

/// <summary>
/// 极简文件日志：单文件、按天滚动、线程安全、写失败静默。
/// 路径：%LocalAppData%\dsh-gui\logs\dsh-gui-YYYYMMDD.log
/// </summary>
static class Log
{
    static readonly object Sync = new object();
    static string _dir;
    static string _file;
    static string _today;

    static Log()
    {
        try
        {
            _dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "dsh-gui", "logs");
            Directory.CreateDirectory(_dir);
            _today = DateTime.Now.ToString("yyyyMMdd");
            _file = Path.Combine(_dir, "dsh-gui-" + _today + ".log");
        }
        catch
        {
            // 日志目录创建失败时静默降级（不写日志，不影响主流程）。
            _dir = null;
            _file = null;
        }
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message) => Write("ERROR", message);

    public static void Error(string message, Exception ex) =>
        Write("ERROR", message + Environment.NewLine + (ex?.ToString() ?? "null"));

    static void Write(string level, string message)
    {
        if (_file == null) return;
        lock (Sync)
        {
            try
            {
                RollIfNeeded();
                File.AppendAllText(
                    _file,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}",
                    Encoding.UTF8);
            }
            catch
            {
                // 日志写入失败不能影响业务主流程。
            }
        }
    }

    static void RollIfNeeded()
    {
        var today = DateTime.Now.ToString("yyyyMMdd");
        if (today == _today) return;
        _today = today;
        _file = Path.Combine(_dir, "dsh-gui-" + today + ".log");
    }
}
