using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CodeMasterAI.Helper;

/// <summary>Mappa compatta della soluzione in .cmai/PROGETTO.md (memoria per non disperdere la chat).</summary>
public static class SolutionManualStore
{
    public const string CartellaCmai = ".cmai";
    public const string NomeFile = "PROGETTO.md";
    public const string NomeFileLegacyAnalisi = "analisi_soluzione.md";
    public const string NomeFileLegacyManuale = "manuale-soluzione.md";
    /// <summary>Se il file esiste ed è più recente di questa soglia, lo sync AI automatico si salta.</summary>
    public static readonly TimeSpan SogliaRecenteAutoSync = TimeSpan.FromHours(24);

    public static string PathFor(SolutionInfo info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            throw new ArgumentException("Soluzione non valida.", nameof(info));
        return Path.Combine(info.SolutionDirectory, CartellaCmai, NomeFile);
    }

    public static string EnsureCmaiDir(SolutionInfo info)
    {
        var dir = Path.Combine(info.SolutionDirectory, CartellaCmai);
        Directory.CreateDirectory(dir);
        AssicuraGitignore(dir);
        AssicuraIgnoraTxt(dir);
        return dir;
    }

    /// <summary>Cartelle da non enumerare (una per riga). Default: OLD, Appoggio, BUTTA.</summary>
    private static void AssicuraIgnoraTxt(string cmaiDir)
    {
        try
        {
            var path = Path.Combine(cmaiDir, "ignora.txt");
            if (File.Exists(path))
                return;
            File.WriteAllText(path,
                "# Cartelle da escludere dall'analisi (una per riga)\nOLD\nAppoggio\nBUTTA\n");
        }
        catch (Exception ex)
        {
            AppLogger.Warn("AssicuraIgnoraTxt: " + ex.Message);
        }
    }

    /// <summary>Evita di versionare backup/indici sotto .cmai.</summary>
    private static void AssicuraGitignore(string cmaiDir)
    {
        try
        {
            var path = Path.Combine(cmaiDir, ".gitignore");
            const string richiesto =
                "cmai.db\ncmai.db-*\ncache/\ntemp/\nbackup/\nrollback/\npatch-backup/\npatch-transactions/\nroslyn-index.json\nmultilang-index.json\nproject.db\nproject.db-*\nscheda-sessione.json\nmigrato-da-host.flag\nSORGENTI.md\n";
            if (File.Exists(path))
            {
                var esistente = File.ReadAllText(path);
                var righeEsistenti = new HashSet<string>(
                    esistente.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries),
                    StringComparer.OrdinalIgnoreCase);
                var mancanti = richiesto.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                    .Where(riga => !righeEsistenti.Contains(riga))
                    .ToArray();
                if (mancanti.Length == 0)
                    return;
                File.AppendAllText(path,
                    (esistente.EndsWith("\n") ? "" : "\n") + string.Join("\n", mancanti) + "\n");
                return;
            }
            File.WriteAllText(path, "# Generato da CodeMasterAI\n" + richiesto);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("AssicuraGitignore: " + ex.Message);
        }
    }

    /// <summary>Migra analisi_soluzione.md / manuale-soluzione.md → PROGETTO.md se manca.</summary>
    public static void MigraSeNecessario(SolutionInfo? info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return;
        try
        {
            var nuovo = PathFor(info);
            if (File.Exists(nuovo))
                return;
            EnsureCmaiDir(info);
            var analisi = Path.Combine(info.SolutionDirectory, CartellaCmai, NomeFileLegacyAnalisi);
            if (File.Exists(analisi))
            {
                File.Move(analisi, nuovo);
                return;
            }
            var legacy = Path.Combine(info.SolutionDirectory, CartellaCmai, NomeFileLegacyManuale);
            if (File.Exists(legacy))
                File.Move(legacy, nuovo);
        }
        catch
        {
            // best effort
        }
    }

    public static bool Exists(SolutionInfo? info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return false;
        try
        {
            MigraSeNecessario(info);
            return File.Exists(PathFor(info));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>True se PROGETTO.md esiste e non è più vecchio della soglia (skip sync AI all'apertura).</summary>
    public static bool ERecente(SolutionInfo? info, TimeSpan? soglia = null)
    {
        if (!Exists(info))
            return false;
        try
        {
            var path = PathFor(info!);
            var eta = DateTime.UtcNow - File.GetLastWriteTimeUtc(path);
            return eta <= (soglia ?? SogliaRecenteAutoSync);
        }
        catch
        {
            return false;
        }
    }

    public static string? TryLoad(SolutionInfo? info)
    {
        if (info == null)
            return null;
        try
        {
            MigraSeNecessario(info);
            var path = PathFor(info);
            if (!File.Exists(path))
                return null;
            var text = File.ReadAllText(path);
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch
        {
            return null;
        }
    }

    public static string TryLoadForChat(SolutionInfo? info)
    {
        var raw = TryLoad(info);
        if (string.IsNullOrWhiteSpace(raw))
            return "";
        return RimuoviIntestazioneInterna(raw!);
    }

    /// <summary>Toglie commento HTML di generazione così il modello non lo ripete all'utente.</summary>
    private static string RimuoviIntestazioneInterna(string testo)
    {
        var t = (testo ?? "").TrimStart();
        if (!t.StartsWith("<!--", StringComparison.Ordinal))
            return testo ?? "";
        var fine = t.IndexOf("-->", StringComparison.Ordinal);
        if (fine < 0)
            return testo ?? "";
        return t.Substring(fine + 3).TrimStart();
    }

    public static void Save(SolutionInfo info, string markdown)
    {
        if (info == null)
            throw new ArgumentNullException(nameof(info));
        var pulito = RispostaAnalisiMarkdown.EstraiPulito(markdown);
        if (string.IsNullOrWhiteSpace(pulito))
            throw new ArgumentException("PROGETTO.md vuoto.", nameof(markdown));
        EnsureCmaiDir(info);
        var path = PathFor(info);
        var header = "<!-- Generato da CodeMasterAI — PROGETTO.md — "
                     + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " -->\n\n";
        File.WriteAllText(path, header + pulito.Trim() + "\n");
    }
}
