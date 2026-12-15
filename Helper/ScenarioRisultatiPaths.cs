using System;
using System.IO;

namespace CodeMasterAI.Helper;

/// <summary>
/// Percorsi del risultato test scenario (chat+log) da aprire in CMAI.
/// </summary>
public static class ScenarioRisultatiPaths
{
    public static string CartellaHostLatest =>
        Path.Combine(AppPaths.RuntimeRoot, "scenario-results", "latest");

    public static string CartellaArtifactsLatest =>
        @"D:\Sviluppo\CSharp\CodeMasterAI\Cmai.ScenarioTests\artifacts\latest";

    /// <summary>Cartella con chat.html e/o test.log più recente.</summary>
    public static string? TrovaCartellaRisultato()
    {
        var candidati = new[]
        {
            CartellaHostLatest,
            CartellaArtifactsLatest,
            TrovaUltimoRunTest01Dir()
        };

        string? migliore = null;
        DateTime miglioreUtc = DateTime.MinValue;
        foreach (var dir in candidati)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                continue;
            var marker = MarkerFile(dir);
            if (marker == null)
                continue;
            var utc = File.GetLastWriteTimeUtc(marker);
            if (utc >= miglioreUtc)
            {
                miglioreUtc = utc;
                migliore = dir;
            }
        }
        return migliore;
    }

    /// <summary>Trova result.html più recente (compatibilità).</summary>
    public static string? TrovaResultHtml()
    {
        var dir = TrovaCartellaRisultato();
        if (dir == null)
            return null;
        var result = Path.Combine(dir, "result.html");
        if (File.Exists(result))
            return result;
        var chat = Path.Combine(dir, "chat.html");
        return File.Exists(chat) ? chat : null;
    }

    static string? MarkerFile(string dir)
    {
        var log = Path.Combine(dir, "test.log");
        if (File.Exists(log))
            return log;
        var chat = Path.Combine(dir, "chat.html");
        if (File.Exists(chat))
            return chat;
        var result = Path.Combine(dir, "result.html");
        return File.Exists(result) ? result : null;
    }

    static string? TrovaUltimoRunTest01Dir()
    {
        var root = @"D:\Sviluppo\CSharp\CodeMasterAI\Cmai.ScenarioTests\artifacts\test01-wpfapp2";
        if (!Directory.Exists(root))
            return null;
        string? best = null;
        DateTime bestUtc = DateTime.MinValue;
        foreach (var dir in Directory.GetDirectories(root))
        {
            var marker = MarkerFile(dir);
            if (marker == null)
                continue;
            var utc = File.GetLastWriteTimeUtc(marker);
            if (utc >= bestUtc)
            {
                bestUtc = utc;
                best = dir;
            }
        }
        return best;
    }
}
