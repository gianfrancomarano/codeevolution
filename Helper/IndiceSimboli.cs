using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CodeMasterAI.Helper;

public sealed class SimboloCodice
{
    public string Nome { get; set; } = "";
    public string Tipo { get; set; } = ""; // class, interface, enum, struct, record, metodo
    public string File { get; set; } = "";
    public int Riga { get; set; }
    /// <summary>Ultima riga del membro (0 = sconosciuta, tipico indice regex).</summary>
    public int RigaFine { get; set; }
    /// <summary>Firma compatta (prima riga / signature), opzionale.</summary>
    public string Firma { get; set; } = "";
}

/// <summary>
/// Indice leggero dei simboli (C# / VB / XAML) basato su regex: nessuna dipendenza da Roslyn,
/// l'exe portatile resta piccolo. Serve a scegliere i file pertinenti a una domanda.
/// </summary>
public sealed class IndiceSimboli
{
    private static readonly Regex TipoCs = new(
        @"^[ \t]*(?:\[[^\]]+\]\s*)*(?:(?:public|internal|private|protected|static|sealed|abstract|partial|unsafe|readonly|ref)\s+)*(?<t>class|interface|enum|struct|record)\s+(?<n>[A-Za-z_]\w*)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex MetodoCs = new(
        @"^[ \t]*(?:\[[^\]]+\]\s*)*(?:(?:public|internal|private|protected|static|async|override|virtual|sealed|abstract|extern|unsafe|new|partial)\s+)+[\w<>\[\],\.\?]+(?:\s*<[^>]+>)?\s+(?<n>[A-Za-z_]\w*)\s*(?:<[^>]+>)?\s*\(",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex TipoVb = new(
        @"^[ \t]*(?:(?:Public|Private|Friend|Protected|Partial|Shadows|MustInherit|NotInheritable)\s+)*(?<t>Class|Module|Interface|Structure|Enum)\s+(?<n>[A-Za-z_]\w*)",
        RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.IgnoreCase);

    private static readonly Regex MetodoVb = new(
        @"^[ \t]*(?:(?:Public|Private|Protected|Friend|Shared|Overrides|Overridable|MustOverride|NotOverridable|Shadows|Overloads|Partial|Async|Iterator|Static)\s+)*(?:Sub|Function)\s+(?<n>[A-Za-z_]\w*)\s*\(",
        RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.IgnoreCase);

    private static readonly Regex Identificatore = new(@"[A-Za-z_][A-Za-z0-9_]{2,}", RegexOptions.Compiled);

    private static readonly HashSet<string> ParoleComuni = new(StringComparer.OrdinalIgnoreCase)
    {
        "the","and","for","che","per","con","non","una","uno","del","della","delle","dei","degli","come","cosa",
        "dove","quando","perché","perche","sono","essere","sei","fare","fatto","questo","questa","questi","queste",
        "file","codice","classe","metodo","funzione","progetto","soluzione","errore","problema","bug","analizza",
        "ottimizza","proponi","spiega","controlla","cerca","trova","come","può","puo","viene","nella","nel","sul",
        "sulla","dalla","dal","alla","allo","agli","tutto","tutti","ogni","anche","ancora","molto","poco","cosi","così",
        "ciao","ok","grazie","thanks","hello","ping","test","string","int","bool","void","null","true","false",
        "var","new","public","private","static","using","return"
    };

    private readonly List<SimboloCodice> _simboli = new List<SimboloCodice>();
    private readonly Dictionary<string, HashSet<string>> _identPerFile =
        new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

    public int FileIndicizzati => _identPerFile.Count;
    public int NumeroSimboli => _simboli.Count;
    public IReadOnlyList<SimboloCodice> Simboli => _simboli;

    /// <summary>Costruisce un indice da dati già estratti (es. Roslyn).</summary>
    public static IndiceSimboli DaRaccolta(
        IReadOnlyList<SimboloCodice> simboli,
        IReadOnlyDictionary<string, HashSet<string>> identPerFile)
    {
        var idx = new IndiceSimboli();
        if (simboli != null)
        {
            foreach (var s in simboli)
            {
                if (s != null)
                    idx._simboli.Add(s);
            }
        }
        if (identPerFile != null)
        {
            foreach (var kv in identPerFile)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null)
                    continue;
                idx._identPerFile[kv.Key] = kv.Value;
            }
        }
        return idx;
    }

    public static IndiceSimboli Costruisci(IEnumerable<string> files, CancellationToken ct)
    {
        var idx = new IndiceSimboli();
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            if (!f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                && !f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)
                && !f.EndsWith(".vb", StringComparison.OrdinalIgnoreCase))
                continue;
            if (SecretRedactor.EFileSensibile(f))
                continue;
            string testo;
            try
            {
                testo = File.ReadAllText(f);
            }
            catch
            {
                continue;
            }
            idx.IndicizzaFile(f, testo);
        }
        return idx;
    }

    private void IndicizzaFile(string file, string testo)
    {
        var eVb = file.EndsWith(".vb", StringComparison.OrdinalIgnoreCase);
        Regex? tipi = eVb ? TipoVb : TipoCs;
        Regex? metodi = eVb ? MetodoVb : MetodoCs;
        if (!eVb && !file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            // XAML / altri: solo identificatori
            tipi = null;
            metodi = null;
        }
        if (tipi != null)
        {
            foreach (Match m in tipi.Matches(testo))
            {
                _simboli.Add(new SimboloCodice
                {
                    Nome = m.Groups["n"].Value,
                    Tipo = m.Groups["t"].Value,
                    File = file,
                    Riga = Riga(testo, m.Index)
                });
            }
        }
        if (metodi != null)
        {
            foreach (Match m in metodi.Matches(testo))
            {
                var n = m.Groups["n"].Value;
                if (n == "if" || n == "for" || n == "while" || n == "switch" || n == "foreach")
                    continue;
                _simboli.Add(new SimboloCodice
                {
                    Nome = n,
                    Tipo = "metodo",
                    File = file,
                    Riga = Riga(testo, m.Index)
                });
            }
        }
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in Identificatore.Matches(testo))
            set.Add(m.Value);
        _identPerFile[file] = set;
    }

    private static int Riga(string testo, int offset)
    {
        var n = 1;
        for (var i = 0; i < offset && i < testo.Length; i++)
        {
            if (testo[i] == '\n')
                n++;
        }
        return n;
    }

    public static IReadOnlyList<string> EstraiTermini(string domanda)
    {
        var termini = new List<string>();
        if (string.IsNullOrWhiteSpace(domanda))
            return termini;
        foreach (Match m in Identificatore.Matches(domanda))
        {
            var t = m.Value;
            if (ParoleComuni.Contains(t))
                continue;
            if (!termini.Contains(t, StringComparer.OrdinalIgnoreCase))
                termini.Add(t);
        }
        return termini;
    }

    /// <summary>
    /// File ordinati per pertinenza rispetto ai termini (nome file, simboli definiti, menzioni).
    /// Se <paramref name="max"/> ≤ 0 restituisce tutti i file con punteggio &gt; 0.
    /// </summary>
    public IReadOnlyList<(string File, int Punteggio)> TrovaFileRilevanti(IReadOnlyList<string> termini, int max)
    {
        var punti = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Aggiungi(string file, int p)
        {
            if (string.IsNullOrWhiteSpace(file) || p <= 0) return;
            punti.TryGetValue(file, out var cur);
            punti[file] = cur + p;
        }

        foreach (var t in termini)
        {
            if (string.IsNullOrWhiteSpace(t)) continue;
            foreach (var s in _simboli)
            {
                if (string.Equals(s.Nome, t, StringComparison.OrdinalIgnoreCase))
                    Aggiungi(s.File, s.Tipo == "metodo" ? 8 : 12);
                else if (t.Length >= 4 && s.Nome.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)
                    Aggiungi(s.File, 3);
            }
            foreach (var kv in _identPerFile)
            {
                var nomeFile = Path.GetFileNameWithoutExtension(kv.Key) ?? "";
                // Es. "PianificatoreProduzione.Designer" corrisponde a "PianificatoreProduzione"
                var nomeBase = nomeFile;
                if (nomeBase.EndsWith(".Designer", StringComparison.OrdinalIgnoreCase))
                    nomeBase = nomeBase.Substring(0, nomeBase.Length - ".Designer".Length);
                if (nomeFile.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0
                    || nomeBase.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0
                    || string.Equals(nomeBase, t, StringComparison.OrdinalIgnoreCase))
                    Aggiungi(kv.Key, 15);
                if (kv.Value != null && kv.Value.Contains(t))
                    Aggiungi(kv.Key, 1);
            }
        }
        var ordinati = punti.Where(kv => kv.Value > 0)
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => (kv.Key, kv.Value));
        if (max > 0)
            ordinati = ordinati.Take(max);
        return ordinati.ToList();
    }

    /// <summary>Elenco tipi (class/interface/…) con percorso relativo: mappa della soluzione per l'AI.</summary>
    public string RiepilogoTipi(string? radice, int maxRighe = 250)
    {
        var sb = new StringBuilder();
        var tipi = _simboli.Where(s => s.Tipo != "metodo")
            .OrderBy(s => s.Tipo, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Nome, StringComparer.OrdinalIgnoreCase)
            .Take(maxRighe)
            .ToList();
        sb.AppendLine("Tipi indicizzati: " + tipi.Count + " (su " + _simboli.Count + " simboli, "
                      + _identPerFile.Count + " file).");
        foreach (var s in tipi)
            sb.AppendLine("- " + s.Tipo + " " + s.Nome + " @ " + Relativo(radice, s.File) + ":" + s.Riga);
        if (_simboli.Count(s => s.Tipo != "metodo") > maxRighe)
            sb.AppendLine("…[altri tipi omessi]");
        return sb.ToString().TrimEnd();
    }

    /// <summary>Tipi unici per nome+kind; path secondari collassati; markdown leggibile.</summary>
    public string RiepilogoTipiDeduplicato(string? radice, int maxRighe = 300)
    {
        var gruppi = _simboli
            .Where(s => s.Tipo != "metodo")
            .GroupBy(s => (s.Tipo ?? "") + "\0" + (s.Nome ?? ""), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var ordinati = g
                    .OrderBy(s => PrioritaFileTipo(s.File))
                    .ThenBy(s => s.File, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                return new { Primario = ordinati[0], Altri = ordinati.Count - 1 };
            })
            .OrderBy(x => x.Primario.Tipo, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Primario.Nome, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var sb = new StringBuilder();
        sb.AppendLine("### Indice tipi (senza ripetizioni)");
        sb.AppendLine();
        sb.AppendLine(gruppi.Count + " tipi unici in " + _identPerFile.Count + " file.");
        sb.AppendLine();
        string? tipoCorrente = null;
        var scritti = 0;
        foreach (var x in gruppi)
        {
            if (scritti >= maxRighe)
            {
                sb.AppendLine();
                sb.AppendLine("… altri " + (gruppi.Count - scritti) + " tipi non elencati qui.");
                break;
            }
            var s = x.Primario;
            var kind = EtichettaTipoIt(s.Tipo);
            if (!string.Equals(tipoCorrente, kind, StringComparison.OrdinalIgnoreCase))
            {
                tipoCorrente = kind;
                sb.AppendLine();
                sb.AppendLine("**" + kind + "**");
            }
            var file = Path.GetFileName(s.File) ?? Relativo(radice, s.File);
            var riga = "- `" + s.Nome + "` — `" + file + "` (riga " + s.Riga + ")";
            if (x.Altri > 0)
                riga += " · anche in " + x.Altri + " altri file";
            sb.AppendLine(riga);
            scritti++;
        }
        return sb.ToString().TrimEnd();
    }

    static string EtichettaTipoIt(string? tipo)
    {
        if (string.IsNullOrWhiteSpace(tipo)) return "Altri";
        switch (tipo.Trim().ToLowerInvariant())
        {
            case "class": return "Classi";
            case "module": return "Moduli";
            case "interface": return "Interfacce";
            case "struct": return "Struct";
            case "enum": return "Enum";
            case "record": return "Record";
            default: return tipo.Trim();
        }
    }

    static string Relativo(string? radice, string file)
    {
        if (string.IsNullOrWhiteSpace(radice) || string.IsNullOrWhiteSpace(file))
            return file ?? "";
        try
        {
            var full = Path.GetFullPath(file);
            var root = Path.GetFullPath(radice);
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return full.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch { /* resta assoluto */ }
        return file;
    }

    static int PrioritaFileTipo(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return 99;
        if (path.IndexOf("Designer", StringComparison.OrdinalIgnoreCase) >= 0) return 80;
        var name = Path.GetFileNameWithoutExtension(path) ?? "";
        if (name.IndexOf(" - Copia", StringComparison.OrdinalIgnoreCase) >= 0
            || name.EndsWith(" Copia", StringComparison.OrdinalIgnoreCase))
            return 90;
        return 0;
    }

    /// <summary>File che usano i tipi definiti in <paramref name="file"/> (chiamanti diretti) e viceversa.</summary>
    public IReadOnlyList<string> Correlati(string file, int max)
    {
        var tipiDefiniti = _simboli.Where(s => s.Tipo != "metodo"
                                                && string.Equals(s.File, file, StringComparison.OrdinalIgnoreCase))
            .Select(s => s.Nome).Distinct().ToList();
        var risultato = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in _identPerFile)
        {
            if (string.Equals(kv.Key, file, StringComparison.OrdinalIgnoreCase))
                continue;
            var p = 0;
            foreach (var t in tipiDefiniti)
            {
                if (kv.Value.Contains(t))
                    p += 2;
            }
            if (p > 0)
                risultato[kv.Key] = p;
        }
        if (_identPerFile.TryGetValue(file, out var mieIdent))
        {
            foreach (var s in _simboli.Where(s => s.Tipo != "metodo"))
            {
                if (string.Equals(s.File, file, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (mieIdent.Contains(s.Nome))
                {
                    risultato.TryGetValue(s.File, out var cur);
                    risultato[s.File] = cur + 1;
                }
            }
        }
        return risultato.OrderByDescending(kv => kv.Value).Take(max).Select(kv => kv.Key).ToList();
    }
}
