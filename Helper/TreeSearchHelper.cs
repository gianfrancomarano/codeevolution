using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CodeMasterAI.Helper;

public sealed class HitRicercaContenuto
{
    public string Percorso { get; set; } = "";
    public int Riga { get; set; }
    public string Estratto { get; set; } = "";
    public string Anteprima =>
        Path.GetFileName(Percorso) + ":" + Riga + " — " + Estratto;
}

/// <summary>Ricerca file per nome e/o contenuto sotto la radice soluzione/cartella.</summary>
public static class TreeSearchHelper
{
    private const int MaxRisultati = 120;
    private const int MaxBytesContenuto = 1024 * 1024;
    private static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", ".git", ".vs", "node_modules", "packages", ".idea", "publish", "OLD", "Appoggio", "BUTTA"
    };
    private static readonly HashSet<string> ExtTesto = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".xaml", ".xml", ".json", ".csproj", ".vbproj", ".fsproj", ".props", ".targets",
        ".config", ".resx", ".md", ".txt", ".razor", ".cshtml", ".html", ".css", ".js", ".ts",
        ".yml", ".yaml", ".sql", ".sln", ".slnx", ".gitignore", ".editorconfig", ".vb"
    };

    /// <summary>Solo nome file (match parziale case-insensitive).</summary>
    public static IReadOnlyList<string> CercaPerNome(string radice, string query, GitIgnoreFilter? gitIgnore)
    {
        var q = (query ?? "").Trim();
        if (string.IsNullOrEmpty(q) || string.IsNullOrWhiteSpace(radice) || !Directory.Exists(radice))
            return Array.Empty<string>();
        radice = Path.GetFullPath(radice);
        var res = new List<string>();
        foreach (var file in EnumeraFile(radice, gitIgnore))
        {
            if (!FileSorgente.EAmmessoInAnalisi(file))
                continue;
            var nome = Path.GetFileName(file);
            if (nome.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            res.Add(file);
            if (res.Count >= MaxRisultati)
                break;
        }
        return res;
    }

    /// <summary>
    /// Risolve un nome file citato in domanda (es. «ChatService.cs» o «ChatService») nel primo
    /// match esatto sotto la radice. Null se non esiste o è ambiguo senza match esatto.
    /// </summary>
    public static string? RisolviNomeFile(string radice, string nome, GitIgnoreFilter? gitIgnore)
    {
        var q = (nome ?? "").Trim().Trim('"', '\'', '`');
        if (q.Length == 0 || string.IsNullOrWhiteSpace(radice) || !Directory.Exists(radice))
            return null;
        var haExt = Path.GetExtension(q).Length > 0;
        var senzaExt = haExt ? Path.GetFileNameWithoutExtension(q) : q;
        if (string.IsNullOrEmpty(senzaExt) || senzaExt.Length < 3)
            return null;
        radice = Path.GetFullPath(radice);
        string? esatto = null;
        foreach (var file in EnumeraFile(radice, gitIgnore))
        {
            if (!FileSorgente.EAmmessoInAnalisi(file))
                continue;
            var nomeFile = Path.GetFileName(file);
            if (string.Equals(nomeFile, q, StringComparison.OrdinalIgnoreCase))
                return file;
            if (esatto == null && !haExt
                && string.Equals(Path.GetFileNameWithoutExtension(file), senzaExt,
                    StringComparison.OrdinalIgnoreCase))
                esatto = file;
        }
        return esatto;
    }

    /// <summary>Ricerca testo nel contenuto; restituisce path + riga + estratto.</summary>
    public static IReadOnlyList<HitRicercaContenuto> CercaPerContenuto(
        string radice, string query, GitIgnoreFilter? gitIgnore)
    {
        var q = (query ?? "").Trim();
        if (string.IsNullOrEmpty(q) || string.IsNullOrWhiteSpace(radice) || !Directory.Exists(radice))
            return Array.Empty<HitRicercaContenuto>();
        radice = Path.GetFullPath(radice);
        var res = new List<HitRicercaContenuto>();
        foreach (var file in EnumeraFile(radice, gitIgnore))
        {
            if (!ExtTesto.Contains(Path.GetExtension(file)))
                continue;
            foreach (var hit in TrovaHitInFile(file, q))
            {
                res.Add(hit);
                if (res.Count >= MaxRisultati)
                    return res;
            }
        }
        return res;
    }

    /// <summary>Compat: nome prima, poi contenuto (solo path).</summary>
    public static IReadOnlyList<string> Cerca(string radice, string query, GitIgnoreFilter? gitIgnore)
    {
        var nomi = CercaPerNome(radice, query, gitIgnore).ToList();
        if (nomi.Count >= MaxRisultati)
            return nomi;
        var visti = new HashSet<string>(nomi, StringComparer.OrdinalIgnoreCase);
        foreach (var h in CercaPerContenuto(radice, query, gitIgnore))
        {
            if (!visti.Add(h.Percorso))
                continue;
            nomi.Add(h.Percorso);
            if (nomi.Count >= MaxRisultati)
                break;
        }
        return nomi;
    }

    private static IEnumerable<HitRicercaContenuto> TrovaHitInFile(string path, string query)
    {
        string testo;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0 || info.Length > MaxBytesContenuto)
                yield break;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                testo = sr.ReadToEnd();
        }
        catch
        {
            yield break;
        }
        var linee = testo.Replace("\r\n", "\n").Split('\n');
        var maxPerFile = 8;
        var n = 0;
        for (var i = 0; i < linee.Length; i++)
        {
            if (linee[i].IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            var estratto = linee[i].Trim();
            if (estratto.Length > 120)
                estratto = estratto.Substring(0, 117) + "…";
            yield return new HitRicercaContenuto
            {
                Percorso = path,
                Riga = i + 1,
                Estratto = estratto
            };
            n++;
            if (n >= maxPerFile)
                yield break;
        }
    }

    private static IEnumerable<string> EnumeraFile(string radice, GitIgnoreFilter? gitIgnore)
    {
        var stack = new Stack<string>();
        stack.Push(radice);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            IEnumerable<string> subDirs;
            try { subDirs = Directory.EnumerateDirectories(dir); }
            catch { continue; }
            foreach (var sub in subDirs)
            {
                var name = Path.GetFileName(sub);
                if (SkipDirs.Contains(name))
                    continue;
                if (gitIgnore != null && gitIgnore.IsIgnored(sub))
                    continue;
                stack.Push(sub);
            }
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir); }
            catch { continue; }
            foreach (var f in files)
            {
                if (gitIgnore != null && gitIgnore.IsIgnored(f))
                    continue;
                yield return f;
            }
        }
    }
}
