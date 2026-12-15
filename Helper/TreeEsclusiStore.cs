using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CodeMasterAI.Helper;

/// <summary>
/// Esclusioni tree (come «Exclude from project» VS), persistite in .cmai/esclusi-tree.txt.
/// Se <see cref="MostraEsclusi"/> è false, gli esclusi sono nascosti in tree e saltati dalla ricerca.
/// </summary>
public sealed class TreeEsclusiStore
{
    public const string NomeFile = "esclusi-tree.txt";

    private readonly HashSet<string> _relativi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Toggle UI: se true, gli esclusi compaiono in tree e entrano nella ricerca.</summary>
    public bool MostraEsclusi { get; set; }

    public int Conteggio => _relativi.Count;

    public void Carica(string? solutionDirectory)
    {
        _relativi.Clear();
        if (string.IsNullOrWhiteSpace(solutionDirectory))
            return;
        try
        {
            var path = PercorsoFile(solutionDirectory!);
            if (!File.Exists(path))
                return;
            foreach (var line in File.ReadAllLines(path))
            {
                var t = (line ?? "").Trim();
                if (t.Length == 0 || t.StartsWith("#", StringComparison.Ordinal))
                    continue;
                _relativi.Add(NormalizzaRelativo(t));
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn("TreeEsclusiStore.Carica: " + ex.Message);
        }
    }

    public void Salva(string? solutionDirectory)
    {
        if (string.IsNullOrWhiteSpace(solutionDirectory))
            return;
        try
        {
            var dirCmai = Path.Combine(solutionDirectory!, SolutionManualStore.CartellaCmai);
            if (!Directory.Exists(dirCmai))
                Directory.CreateDirectory(dirCmai);
            var path = PercorsoFile(solutionDirectory!);
            var sb = new StringBuilder();
            sb.AppendLine("# File/cartelle esclusi dalla tree CodeMasterAI (path relativi alla solution).");
            sb.AppendLine("# Se «Mostra esclusi» è spento non compaiono in tree né nella ricerca contesto.");
            foreach (var r in _relativi.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                sb.AppendLine(r);
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("TreeEsclusiStore.Salva: " + ex.Message);
        }
    }

    public static string PercorsoFile(string solutionDirectory) =>
        Path.Combine(solutionDirectory, SolutionManualStore.CartellaCmai, NomeFile);

    public bool EEscluso(string? fullPath, string? solutionDirectory)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || string.IsNullOrWhiteSpace(solutionDirectory)
            || _relativi.Count == 0)
            return false;
        string full;
        string radice;
        try
        {
            full = Path.GetFullPath(fullPath);
            radice = Path.GetFullPath(solutionDirectory).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch { return false; }
        if (!full.StartsWith(radice, StringComparison.OrdinalIgnoreCase))
            return false;
        var rel = full.Length <= radice.Length
            ? ""
            : full.Substring(radice.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        rel = NormalizzaRelativo(rel);
        if (_relativi.Contains(rel))
            return true;
        // Ancestore escluso ⇒ figlio escluso.
        var parts = rel.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        var acc = "";
        for (var i = 0; i < parts.Length - 1; i++)
        {
            acc = i == 0 ? parts[i] : acc + "/" + parts[i];
            if (_relativi.Contains(acc))
                return true;
        }
        return false;
    }

    /// <summary>True se il path non deve comparire in tree (escluso e toggle spento).</summary>
    public bool NascondiInTree(string? fullPath, string? solutionDirectory) =>
        !MostraEsclusi && EEscluso(fullPath, solutionDirectory);

    /// <summary>True se la ricerca contesto deve saltare il path.</summary>
    public bool EscludiDaRicerca(string? fullPath, string? solutionDirectory) =>
        !MostraEsclusi && EEscluso(fullPath, solutionDirectory);

    public int Escludi(IEnumerable<string>? fullPaths, string? solutionDirectory)
    {
        if (fullPaths == null || string.IsNullOrWhiteSpace(solutionDirectory))
            return 0;
        var n = 0;
        foreach (var p in fullPaths)
        {
            var rel = RelativoDaAssoluto(p, solutionDirectory!);
            if (string.IsNullOrWhiteSpace(rel))
                continue;
            if (_relativi.Add(rel!))
                n++;
        }
        if (n > 0)
            Salva(solutionDirectory);
        return n;
    }

    public int Includi(IEnumerable<string>? fullPaths, string? solutionDirectory)
    {
        if (fullPaths == null || string.IsNullOrWhiteSpace(solutionDirectory))
            return 0;
        var n = 0;
        foreach (var p in fullPaths)
        {
            var rel = RelativoDaAssoluto(p, solutionDirectory!);
            if (string.IsNullOrWhiteSpace(rel))
                continue;
            if (_relativi.Remove(rel!))
                n++;
            try
            {
                var full = Path.GetFullPath(p);
                if (_relativi.Remove(NormalizzaRelativo(full)))
                    n++;
            }
            catch { /* ignore */ }
        }
        if (n > 0)
            Salva(solutionDirectory);
        return n;
    }

    public IReadOnlyList<string> ElencaAssoluti(string? solutionDirectory)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(solutionDirectory))
            return list;
        string radice;
        try { radice = Path.GetFullPath(solutionDirectory); }
        catch { return list; }
        foreach (var rel in _relativi.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var full = Path.GetFullPath(Path.Combine(radice, rel.Replace('/', Path.DirectorySeparatorChar)));
                list.Add(full);
            }
            catch { /* skip */ }
        }
        return list;
    }

    private static string? RelativoDaAssoluto(string? fullPath, string solutionDirectory)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return null;
        try
        {
            var full = Path.GetFullPath(fullPath);
            var radice = Path.GetFullPath(solutionDirectory).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!full.StartsWith(radice, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(
                    full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    radice.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase))
                return null;
            var rel = full.Length <= radice.Length - 1
                ? Path.GetFileName(full)
                : full.Substring(radice.Length);
            return NormalizzaRelativo(rel);
        }
        catch { return null; }
    }

    private static string NormalizzaRelativo(string rel) =>
        (rel ?? "").Trim().Replace('\\', '/').Trim('/');
}
