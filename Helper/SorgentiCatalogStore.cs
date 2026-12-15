using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CodeMasterAI.Helper;

/// <summary>
/// Catalogo leggero dei sorgenti in <c>.cmai/SORGENTI.md</c>: serve a scegliere quali file leggere
/// per la domanda, non a sostituire i corpi del codice.
/// </summary>
public static class SorgentiCatalogStore
{
    public const string NomeFile = "SORGENTI.md";
    public static readonly TimeSpan SogliaRinnovo = TimeSpan.FromHours(24);

    private static readonly Regex RigaFile = new Regex(
        @"^\-\s*`([^`]+)`(?:\s*\|\s*(.*))?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string PathFor(SolutionInfo info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            throw new ArgumentException("Soluzione non valida.", nameof(info));
        return Path.Combine(info.SolutionDirectory, SolutionManualStore.CartellaCmai, NomeFile);
    }

    public static bool Exists(SolutionInfo? info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return false;
        try { return File.Exists(PathFor(info)); }
        catch { return false; }
    }

    /// <summary>Rigenera se manca o è più vecchio della soglia.</summary>
    public static void EnsureAggiornato(SolutionInfo? info, IndiceSimboli? indice, CancellationToken ct = default)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return;
        try
        {
            SolutionManualStore.EnsureCmaiDir(info);
            var path = PathFor(info);
            if (File.Exists(path))
            {
                var eta = DateTime.UtcNow - File.GetLastWriteTimeUtc(path);
                if (eta <= SogliaRinnovo)
                    return;
            }
            Scrivi(info, indice, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // best effort
        }
    }

    public static void Scrivi(SolutionInfo info, IndiceSimboli? indice, CancellationToken ct = default)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return;
        SolutionManualStore.EnsureCmaiDir(info);
        var radice = Path.GetFullPath(info.SolutionDirectory);
        var files = FileSorgente.ElencaSorgentiApplicativi(radice, int.MaxValue / 4);
        var simboliPerFile = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (indice != null)
        {
            foreach (var s in indice.Simboli)
            {
                if (s == null || string.IsNullOrWhiteSpace(s.File) || string.IsNullOrWhiteSpace(s.Nome))
                    continue;
                if (string.Equals(s.Tipo, "metodo", StringComparison.OrdinalIgnoreCase))
                    continue;
                string key;
                try { key = Path.GetFullPath(s.File); }
                catch { key = s.File; }
                if (!simboliPerFile.TryGetValue(key, out var list))
                {
                    list = new List<string>();
                    simboliPerFile[key] = list;
                }
                var etichetta = (string.IsNullOrWhiteSpace(s.Tipo) ? "" : s.Tipo + " ") + s.Nome;
                if (!list.Contains(etichetta, StringComparer.OrdinalIgnoreCase))
                    list.Add(etichetta);
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine("# Catalogo sorgenti");
        sb.AppendLine();
        sb.AppendLine("Generato: " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm") + " UTC");
        sb.AppendLine("Radice: " + radice);
        sb.AppendLine("File: " + files.Count);
        sb.AppendLine();
        sb.AppendLine("Indice leggero per scegliere i file da leggere in chat. Non contiene i corpi del codice.");
        sb.AppendLine();
        sb.AppendLine("## File");
        sb.AppendLine();
        foreach (var f in files.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            string rel;
            try
            {
                var full = Path.GetFullPath(f);
                rel = full.StartsWith(radice, StringComparison.OrdinalIgnoreCase)
                    ? full.Substring(radice.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    : full;
            }
            catch
            {
                rel = f;
            }
            rel = rel.Replace('\\', '/');
            string? tipi = null;
            try
            {
                var fullKey = Path.GetFullPath(f);
                if (simboliPerFile.TryGetValue(fullKey, out var list) && list.Count > 0)
                    tipi = string.Join("; ", list);
            }
            catch { /* ignore */ }
            if (string.IsNullOrWhiteSpace(tipi))
                sb.AppendLine("- `" + rel + "`");
            else
                sb.AppendLine("- `" + rel + "` | " + tipi);
        }
        File.WriteAllText(PathFor(info), sb.ToString(), Encoding.UTF8);
    }

    public static string? TryLoad(SolutionInfo? info)
    {
        if (info == null) return null;
        try
        {
            var path = PathFor(info);
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path);
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Catalogo intero da mettere in contesto (nessun taglio).</summary>
    public static string? TryLoadForChat(SolutionInfo? info, int maxChars = 0)
    {
        // maxChars ignorato: regola host = nessuna limitazione artificiale.
        return TryLoad(info);
    }

    /// <summary>
    /// Path assoluti dei sorgenti più pertinenti alla domanda secondo il catalogo
    /// (nome file, path relativo, tipi elencati).
    /// </summary>
    public static IReadOnlyList<string> TrovaFilePerDomanda(
        SolutionInfo? info, IReadOnlyList<string>? termini, int max = 80)
    {
        var vuoto = (IReadOnlyList<string>)Array.Empty<string>();
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return vuoto;
        var utili = (termini ?? Array.Empty<string>())
            .Where(t => !string.IsNullOrWhiteSpace(t) && t.Trim().Length >= 3)
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (utili.Count == 0)
            return vuoto;

        var testo = TryLoad(info);
        if (string.IsNullOrWhiteSpace(testo))
            return vuoto;

        string radice;
        try { radice = Path.GetFullPath(info.SolutionDirectory); }
        catch { return vuoto; }

        var punti = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in testo!.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var m = RigaFile.Match(line.Trim());
            if (!m.Success) continue;
            var rel = (m.Groups[1].Value ?? "").Trim().Replace('/', Path.DirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(rel)) continue;
            var meta = m.Groups.Count > 2 ? (m.Groups[2].Value ?? "") : "";
            string full;
            try { full = Path.GetFullPath(Path.Combine(radice, rel)); }
            catch { continue; }
            if (!File.Exists(full)) continue;

            var nome = Path.GetFileNameWithoutExtension(full) ?? "";
            var score = 0;
            foreach (var t in utili)
            {
                if (string.Equals(nome, t, StringComparison.OrdinalIgnoreCase))
                    score += 25;
                else if (nome.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)
                    score += 15;
                if (rel.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)
                    score += 8;
                if (meta.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)
                    score += 20;
            }
            if (score <= 0) continue;
            punti.TryGetValue(full, out var cur);
            punti[full] = cur + score;
        }

        return punti.OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Take(max > 0 ? max : int.MaxValue)
            .Select(kv => kv.Key)
            .ToList();
    }
}
