using System;
using System.IO;
using System.Text;

namespace CodeMasterAI.Helper;

/// <summary>
/// Istruzioni utente per-solution (.cmai/istruzioni.md): raffinano la base fabbrica per l’ambiente.
/// Migrazione una tantum da prompt_utente.md e/o regole.md.
/// </summary>
public static class PromptUtenteStore
{
    public const string NomeFile = "istruzioni.md";
    public const string NomeLegacyPrompt = "prompt_utente.md";
    public const string NomeLegacyRegole = "regole.md";

    public static string PathFor(SolutionInfo info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            throw new ArgumentException("Soluzione non valida.", nameof(info));
        return Path.Combine(info.SolutionDirectory, SolutionManualStore.CartellaCmai, NomeFile);
    }

    public static string Carica(SolutionInfo? info)
    {
        try
        {
            if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
                return "";
            AssicuraMigrazione(info);
            var path = PathFor(info);
            if (!File.Exists(path))
                return "";
            var t = File.ReadAllText(path);
            return string.IsNullOrWhiteSpace(t) ? "" : t.Trim();
        }
        catch
        {
            return "";
        }
    }

    public static void Salva(SolutionInfo info, string? testo)
    {
        if (info == null)
            throw new ArgumentNullException(nameof(info));
        SolutionManualStore.EnsureCmaiDir(info);
        var path = PathFor(info);
        var body = (testo ?? "").Trim();
        if (body.Length == 0)
        {
            if (File.Exists(path))
                File.Delete(path);
            return;
        }
        File.WriteAllText(path, body + "\n");
    }

    private static void AssicuraMigrazione(SolutionInfo info)
    {
        try
        {
            var dest = PathFor(info);
            if (File.Exists(dest))
                return;
            var dir = Path.Combine(info.SolutionDirectory, SolutionManualStore.CartellaCmai);
            var legacyPrompt = Path.Combine(dir, NomeLegacyPrompt);
            var legacyRegole = Path.Combine(dir, NomeLegacyRegole);
            var sb = new StringBuilder();
            if (File.Exists(legacyPrompt))
            {
                var t = File.ReadAllText(legacyPrompt).Trim();
                if (t.Length > 0)
                    sb.AppendLine(t);
            }
            if (File.Exists(legacyRegole))
            {
                var t = File.ReadAllText(legacyRegole).Trim();
                if (t.Length > 0)
                {
                    if (sb.Length > 0)
                        sb.AppendLine().AppendLine("---").AppendLine();
                    sb.AppendLine(t);
                }
            }
            if (sb.Length == 0)
                return;
            SolutionManualStore.EnsureCmaiDir(info);
            File.WriteAllText(dest, sb.ToString().TrimEnd() + "\n");
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Migrazione istruzioni.md: " + ex.Message);
        }
    }
}
