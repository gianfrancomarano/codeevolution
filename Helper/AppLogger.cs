using System;
using System.IO;
using System.Text;

namespace CodeMasterAI.Helper;

/// <summary>Log file minimale in <c>.cmai-host/logs</c> (best effort, non blocca l'UI).</summary>
public static class AppLogger
{
    private static readonly object Sync = new object();

    public static void Info(string messaggio) => Scrivi("INFO", messaggio, null);

    public static void Warn(string messaggio) => Scrivi("WARN", messaggio, null);

    public static void Error(string messaggio, Exception? ex = null) => Scrivi("ERROR", messaggio, ex);

    private static void Scrivi(string livello, string messaggio, Exception? ex)
    {
        try
        {
            var dir = Path.Combine(AppPaths.RuntimeRoot, "logs");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "cmai-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
            var sb = new StringBuilder();
            sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
            sb.Append(" [");
            sb.Append(livello);
            sb.Append("] ");
            sb.Append(messaggio ?? "");
            if (ex != null)
            {
                sb.AppendLine();
                sb.Append(ex.ToString());
            }
            sb.AppendLine();
            lock (Sync)
                File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
        }
        catch
        {
            // non propagare errori di log
        }
    }
}
