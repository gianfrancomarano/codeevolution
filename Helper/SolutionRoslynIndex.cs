using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.VisualBasic;
using Cs = Microsoft.CodeAnalysis.CSharp.Syntax;
using Vb = Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace CodeMasterAI.Helper;

/// <summary>
/// Indice struttura soluzione via Roslyn (C# + VB): tipi/metodi da SyntaxTree.
/// In memoria, per comprensione chat; niente Compilation/SemanticModel.
/// </summary>
public sealed class SolutionRoslynIndex
{
    private static readonly int MaxFileScan = int.MaxValue / 4;
    private static SolutionRoslynIndex? _cache;
    private static string? _cacheRadice;
    private static DateTime _cacheQuando;
    private static readonly object Sync = new object();

    private const int VersioneCache = 1;

    /// <summary>Snapshot serializzabile dell'indice (per cache persistente in .cmai).</summary>
    public sealed class CacheRoslyn
    {
        public CacheRoslyn() { }
        public int Versione { get; set; }
        public string Radice { get; set; } = "";
        public int FileCs { get; set; }
        public int FileVb { get; set; }
        public int ErroriParse { get; set; }
        public List<SimboloCodice> Simboli { get; set; } = new List<SimboloCodice>();
        public Dictionary<string, string> Fingerprint { get; set; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    private readonly List<SimboloCodice> _simboli = new List<SimboloCodice>();
    private IndiceSimboli? _vistaIndice;
    private int _vistaSimboli = -1;
    private int _vistaFile = -1;
    private readonly Dictionary<string, HashSet<string>> _identPerFile =
        new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _tipiPerLingua =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private int _fileCs;
    private int _fileVb;
    private int _erroriParse;

    public int FileCs => _fileCs;
    public int FileVb => _fileVb;
    public int NumeroSimboli => _simboli.Count;
    public int ErroriParse => _erroriParse;

    public static void InvalidaCache()
    {
        lock (Sync)
        {
            _cache = null;
            _cacheRadice = null;
        }
    }

    public static Task PreriscaldaAsync(SolutionInfo? info, CancellationToken ct = default)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return Task.CompletedTask;
        return Task.Run(() => OttieniOCostruisci(info, ct), ct);
    }

    /// <summary>Solo cache RAM già calda (niente parse/disco). Null se non pronta.</summary>
    public static SolutionRoslynIndex? ProvaCache(SolutionInfo? info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return null;
        var radice = info.SolutionDirectory;
        lock (Sync)
        {
            if (_cache != null
                && string.Equals(_cacheRadice, radice, StringComparison.OrdinalIgnoreCase)
                && (DateTime.UtcNow - _cacheQuando).TotalMinutes < 30)
                return _cache;
        }
        return null;
    }

    /// <summary>
    /// Avvio soft: RAM o disco già valido. Non fa rebuild completo (niente Costruisci).
    /// </summary>
    public static SolutionRoslynIndex? ProvaCacheODisco(SolutionInfo? info, CancellationToken ct = default)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return null;
        var ram = ProvaCache(info);
        if (ram != null)
            return ram;
        ct.ThrowIfCancellationRequested();
        var radice = info.SolutionDirectory;
        var idx = CaricaODaDisco(radice, ct);
        if (idx == null)
            return null;
        lock (Sync)
        {
            _cache = idx;
            _cacheRadice = radice;
            _cacheQuando = DateTime.UtcNow;
        }
        return idx;
    }

    public static SolutionRoslynIndex? OttieniOCostruisci(SolutionInfo info, CancellationToken ct)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return null;
        var radice = info.SolutionDirectory;
        lock (Sync)
        {
            if (_cache != null
                && string.Equals(_cacheRadice, radice, StringComparison.OrdinalIgnoreCase)
                && (DateTime.UtcNow - _cacheQuando).TotalMinutes < 30)
                return _cache;
        }
        // Cache persistente in .cmai: riusa se i sorgenti non sono cambiati (fingerprint mtime+lunghezza),
        // altrimenti re-parsa solo i file cambiati/aggiunti e scarta i rimossi.
        var idx = CaricaODaDisco(radice, ct);
        if (idx == null)
        {
            idx = Costruisci(radice, ct);
            SalvaSuDisco(idx, radice);
        }
        lock (Sync)
        {
            _cache = idx;
            _cacheRadice = radice;
            _cacheQuando = DateTime.UtcNow;
        }
        return idx;
    }

    public IndiceSimboli ComeIndiceSimboli()
    {
        if (_vistaIndice != null
            && _vistaSimboli == _simboli.Count
            && _vistaFile == _identPerFile.Count)
            return _vistaIndice;
        _vistaIndice = IndiceSimboli.DaRaccolta(_simboli, _identPerFile);
        _vistaSimboli = _simboli.Count;
        _vistaFile = _identPerFile.Count;
        return _vistaIndice;
    }

    public string RiepilogoPerChat(string? radice, int maxChars)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Indice Roslyn (solo sintassi AST, C# + VB.NET):");
        sb.AppendLine("- File .cs: " + _fileCs + " · File .vb: " + _fileVb
                      + " · Simboli: " + _simboli.Count
                      + (_erroriParse > 0 ? " · parse falliti: " + _erroriParse : ""));
        if (_tipiPerLingua.Count > 0)
        {
            var lingue = _tipiPerLingua.OrderByDescending(kv => kv.Value)
                .Select(kv => kv.Key + "=" + kv.Value);
            sb.AppendLine("- Tipi per linguaggio: " + string.Join(", ", lingue));
        }
        var entry = _simboli
            .Where(s => s.Tipo != "metodo")
            .Where(s =>
            {
                var n = s.Nome;
                return n.Equals("Program", StringComparison.OrdinalIgnoreCase)
                       || n.Equals("App", StringComparison.OrdinalIgnoreCase)
                       || n.Equals("Startup", StringComparison.OrdinalIgnoreCase)
                       || n.Equals("MainWindow", StringComparison.OrdinalIgnoreCase)
                       || n.IndexOf("MainForm", StringComparison.OrdinalIgnoreCase) >= 0
                       || n.IndexOf("Module1", StringComparison.OrdinalIgnoreCase) >= 0;
            })
            .Take(20)
            .ToList();
        if (entry.Count > 0)
        {
            sb.AppendLine("- Entry / UI tipici:");
            foreach (var s in entry)
                sb.AppendLine("  - " + s.Tipo + " " + s.Nome + " @ " + Relativo(radice, s.File) + ":" + s.Riga);
        }
        var topNs = ContaPrefissiPath(radice, 12);
        if (topNs.Count > 0)
        {
            sb.AppendLine("- Aree cartella (per densità tipi):");
            foreach (var kv in topNs)
                sb.AppendLine("  - " + kv.Key + " (" + kv.Value + " tipi)");
        }
        return sb.ToString().TrimEnd();
    }

    public string RiepilogoTipi(string? radice, int maxRighe = 400) =>
        ComeIndiceSimboli().RiepilogoTipi(radice, maxRighe);

    public string RiepilogoTipiDeduplicato(string? radice, int maxRighe = 300) =>
        ComeIndiceSimboli().RiepilogoTipiDeduplicato(radice, maxRighe);

    public IReadOnlyList<(string File, int Punteggio)> TrovaFileRilevanti(
        IReadOnlyList<string> termini, int max) =>
        ComeIndiceSimboli().TrovaFileRilevanti(termini, max);

    /// <summary>Assicura che il file sia nell'indice (parse on-demand se fuori cache soluzione).</summary>
    public void AssicuraFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;
        if (_identPerFile.ContainsKey(path))
            return;
        var eCs = path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
        var eVb = path.EndsWith(".vb", StringComparison.OrdinalIgnoreCase);
        if (!eCs && !eVb)
            return;
        if (FileSorgente.EDesigner(path) || SecretRedactor.EFileSensibile(path))
            return;
        string testo;
        try { testo = File.ReadAllText(path); }
        catch { return; }
        try
        {
            if (eCs)
            {
                _fileCs++;
                IndicizzaCSharp(path, testo);
            }
            else
            {
                _fileVb++;
                IndicizzaVb(path, testo);
            }
        }
        catch
        {
            _erroriParse++;
        }
    }

    public IReadOnlyList<SimboloCodice> SimboliDiFile(string path)
    {
        AssicuraFile(path);
        return _simboli
            .Where(s => string.Equals(s.File, path, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.Riga)
            .ToList();
    }

    /// <summary>Scheda strutturale compatta di un file (niente corpo), markdown leggibile.</summary>
    public string SchedaFile(string path, string? radice, int maxCaratteri = 3500)
    {
        AssicuraFile(path);
        var simboli = SimboliDiFile(path);
        var sb = new StringBuilder();
        var rel = Relativo(radice, path);
        var nome = Path.GetFileName(path) ?? rel;
        var lang = path.EndsWith(".vb", StringComparison.OrdinalIgnoreCase) ? "VB.NET" : "C#";
        sb.AppendLine("#### `" + nome + "` (" + lang + ")");
        if (!string.Equals(nome, rel, StringComparison.OrdinalIgnoreCase))
            sb.AppendLine("Percorso: `" + rel + "`");
        var tipi = simboli.Where(s => s.Tipo != "metodo").ToList();
        var metodi = simboli.Where(s => s.Tipo == "metodo").ToList();
        if (tipi.Count == 0 && metodi.Count == 0)
        {
            sb.AppendLine("- (nessun tipo o metodo indicizzato)");
            return TroncaScheda(sb.ToString().TrimEnd(), maxCaratteri);
        }
        if (tipi.Count > 0)
        {
            sb.AppendLine("**Tipi**");
            foreach (var t in tipi)
            {
                var range = t.RigaFine > t.Riga
                    ? "righe " + t.Riga + "–" + t.RigaFine
                    : "riga " + t.Riga;
                sb.AppendLine("- **" + EtichettaTipo(t.Tipo) + "** `" + t.Nome + "` — " + range);
            }
        }
        if (metodi.Count > 0)
        {
            sb.AppendLine("**Metodi** (primi " + Math.Min(40, metodi.Count) + ")");
            foreach (var m in metodi.Take(40))
            {
                var firma = string.IsNullOrWhiteSpace(m.Firma) ? m.Nome : m.Firma;
                if (firma.Length > 100)
                    firma = firma.Substring(0, 97) + "…";
                sb.AppendLine("- `" + firma + "` — riga " + m.Riga);
            }
            if (metodi.Count > 40)
                sb.AppendLine("- … altri " + (metodi.Count - 40) + " metodi");
        }
        return TroncaScheda(sb.ToString().TrimEnd(), maxCaratteri);
    }

    /// <summary>Schede di più file; rispetta un tetto totale caratteri senza omettere file (scheda più corta).</summary>
    public string SchedePerFile(IEnumerable<string> paths, string? radice, int maxTotaleCaratteri = 120000)
    {
        var lista = paths?
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList() ?? new List<string>();
        if (lista.Count == 0)
            return "";
        var perFile = Math.Max(400, Math.Min(3500, maxTotaleCaratteri / Math.Max(1, lista.Count)));
        var sb = new StringBuilder();
        sb.AppendLine("### Schede strutturali (campioni)");
        sb.AppendLine();
        sb.AppendLine(lista.Count + " file — solo struttura (tipi/metodi), senza corpo sorgente.");
        sb.AppendLine();
        for (var i = 0; i < lista.Count; i++)
        {
            if (sb.Length > maxTotaleCaratteri)
            {
                sb.AppendLine();
                sb.AppendLine("… limite schede: restano " + (lista.Count - i) + " file (vedi copertura).");
                break;
            }
            sb.AppendLine(SchedaFile(lista[i], radice, perFile));
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    static string EtichettaTipo(string? tipo)
    {
        if (string.IsNullOrWhiteSpace(tipo)) return "tipo";
        switch (tipo.Trim().ToLowerInvariant())
        {
            case "class": return "classe";
            case "module": return "modulo";
            case "interface": return "interfaccia";
            case "struct": return "struct";
            case "enum": return "enum";
            case "record": return "record";
            default: return tipo.Trim();
        }
    }

    /// <summary>Membri il cui nome matcha i termini (per estratti mirati).</summary>
    public IReadOnlyList<SimboloCodice> MembriPerTermini(string path, IReadOnlyList<string> termini)
    {
        AssicuraFile(path);
        if (termini == null || termini.Count == 0)
            return new List<SimboloCodice>();
        var utili = termini
            .Where(t => !string.IsNullOrWhiteSpace(t) && t.Trim().Length >= 3)
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (utili.Count == 0)
            return new List<SimboloCodice>();
        return SimboliDiFile(path)
            .Where(s =>
            {
                foreach (var t in utili)
                {
                    if (s.Nome.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                    if (!string.IsNullOrEmpty(s.Firma)
                        && s.Firma.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
                return false;
            })
            .OrderBy(s => s.Riga)
            .ToList();
    }

    private static string TroncaScheda(string testo, int max)
    {
        if (max <= 0 || testo.Length <= max)
            return testo;
        return testo.Substring(0, Math.Max(0, max - 20)).TrimEnd() + "\n  …(scheda troncata)";
    }

    private static SolutionRoslynIndex Costruisci(string radice, CancellationToken ct)
    {
        var idx = new SolutionRoslynIndex();
        var files = ElencaFileSorgente(radice);
        var contati = 0;
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            contati++;
            if ((contati % 40) == 0)
                Thread.Yield();
            string testo;
            try
            {
                testo = File.ReadAllText(f);
            }
            catch
            {
                continue;
            }
            try
            {
                if (f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    idx._fileCs++;
                    idx.IndicizzaCSharp(f, testo);
                }
                else
                {
                    idx._fileVb++;
                    idx.IndicizzaVb(f, testo);
                }
            }
            catch
            {
                idx._erroriParse++;
            }
        }
        idx.RicostruisciIdentETipi();
        return idx;
    }

    // ---- Cache persistente (.cmai/roslyn-index.json) ----

    private static string PercorsoCache(string radice) =>
        Path.Combine(radice, SolutionManualStore.CartellaCmai, "roslyn-index.json");

    private static List<string> ElencaFileSorgente(string radice)
    {
        var lista = new List<string>();
        foreach (var f in FileSorgente.Elenca(radice, MaxFileScan))
        {
            if (DeveIndicizzare(f))
                lista.Add(f);
        }
        return lista;
    }

    private static bool DeveIndicizzare(string f)
    {
        var eCs = f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
        var eVb = f.EndsWith(".vb", StringComparison.OrdinalIgnoreCase);
        if (!eCs && !eVb)
            return false;
        return !PercorsoDaSaltare(f)
               && !f.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
               && !f.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
               && !f.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
               && !f.EndsWith(".Designer.vb", StringComparison.OrdinalIgnoreCase)
               && !SecretRedactor.EFileSensibile(f);
    }

    private static string FingerprintFile(string path)
    {
        var fi = new FileInfo(path);
        return fi.Length + ":" + fi.LastWriteTimeUtc.Ticks;
    }

    private static Dictionary<string, string> FingerprintFiles(IEnumerable<string> files)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
        {
            try { map[f] = FingerprintFile(f); }
            catch { /* file sparito nel frattempo */ }
        }
        return map;
    }

    private static bool FingerprintUguali(Dictionary<string, string> a, Dictionary<string, string> b)
    {
        if (a.Count != b.Count)
            return false;
        foreach (var kv in a)
        {
            if (!b.TryGetValue(kv.Key, out var v) || !string.Equals(kv.Value, v, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    private static SolutionRoslynIndex? CaricaODaDisco(string radice, CancellationToken ct)
    {
        try
        {
            var path = PercorsoCache(radice);
            if (!File.Exists(path))
                return null;
            var cache = JsonSerializer.Deserialize<CacheRoslyn>(File.ReadAllText(path));
            if (cache == null || cache.Versione != VersioneCache || cache.Simboli == null)
                return null;
            if (!string.Equals(cache.Radice, radice, StringComparison.OrdinalIgnoreCase))
                return null;
            cache.Fingerprint = new Dictionary<string, string>(cache.Fingerprint, StringComparer.OrdinalIgnoreCase);
            var correnti = FingerprintFiles(ElencaFileSorgente(radice));
            if (FingerprintUguali(cache.Fingerprint, correnti))
                return Ripristina(cache);
            return RipristinaIncrementale(cache, correnti, ct);
        }
        catch
        {
            return null;
        }
    }

    private static SolutionRoslynIndex Ripristina(CacheRoslyn cache)
    {
        var idx = new SolutionRoslynIndex();
        idx._fileCs = cache.FileCs;
        idx._fileVb = cache.FileVb;
        idx._erroriParse = cache.ErroriParse;
        foreach (var s in cache.Simboli)
        {
            if (s != null)
                idx._simboli.Add(s);
        }
        idx.RicostruisciIdentETipi();
        return idx;
    }

    private static SolutionRoslynIndex RipristinaIncrementale(
        CacheRoslyn cache, Dictionary<string, string> correnti, CancellationToken ct)
    {
        var idx = new SolutionRoslynIndex();
        idx._erroriParse = cache.ErroriParse;

        var rimossi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in cache.Fingerprint)
        {
            if (!correnti.ContainsKey(kv.Key))
                rimossi.Add(kv.Key);
        }
        var daRiparsare = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in correnti)
        {
            if (!cache.Fingerprint.TryGetValue(kv.Key, out var prev)
                || !string.Equals(prev, kv.Value, StringComparison.Ordinal))
                daRiparsare.Add(kv.Key);
        }

        // Conserva i simboli dei file invariati; scarta rimossi e cambiati (li re-parserà sotto).
        foreach (var s in cache.Simboli)
        {
            if (s == null || string.IsNullOrWhiteSpace(s.File))
                continue;
            if (rimossi.Contains(s.File) || daRiparsare.Contains(s.File))
                continue;
            idx._simboli.Add(s);
        }

        foreach (var f in daRiparsare)
        {
            ct.ThrowIfCancellationRequested();
            if (!File.Exists(f))
                continue;
            string testo;
            try { testo = File.ReadAllText(f); }
            catch { idx._erroriParse++; continue; }
            try
            {
                if (f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                    idx.IndicizzaCSharp(f, testo);
                else
                    idx.IndicizzaVb(f, testo);
            }
            catch { idx._erroriParse++; }
        }

        idx._fileCs = correnti.Keys.Count(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase));
        idx._fileVb = correnti.Keys.Count(f => f.EndsWith(".vb", StringComparison.OrdinalIgnoreCase));
        idx.RicostruisciIdentETipi();
        return idx;
    }

    private void RicostruisciIdentETipi()
    {
        _identPerFile.Clear();
        foreach (var s in _simboli)
        {
            if (string.IsNullOrWhiteSpace(s.Nome) || string.IsNullOrWhiteSpace(s.File))
                continue;
            if (!_identPerFile.TryGetValue(s.File, out var set))
            {
                set = new HashSet<string>(
                    s.File.EndsWith(".vb", StringComparison.OrdinalIgnoreCase)
                        ? StringComparer.OrdinalIgnoreCase
                        : StringComparer.Ordinal);
                _identPerFile[s.File] = set;
            }
            set.Add(s.Nome);
        }
        _tipiPerLingua.Clear();
        foreach (var s in _simboli)
        {
            if (s.Tipo == "metodo")
                continue;
            var lang = s.File.EndsWith(".vb", StringComparison.OrdinalIgnoreCase) ? "VB.NET" : "C#";
            _tipiPerLingua.TryGetValue(lang, out var n);
            _tipiPerLingua[lang] = n + 1;
        }
    }

    private static void SalvaSuDisco(SolutionRoslynIndex idx, string radice)
    {
        try
        {
            var path = PercorsoCache(radice);
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var cache = new CacheRoslyn
            {
                Versione = VersioneCache,
                Radice = radice,
                FileCs = idx._fileCs,
                FileVb = idx._fileVb,
                ErroriParse = idx._erroriParse,
                Simboli = idx._simboli.ToList(),
                Fingerprint = FingerprintFiles(ElencaFileSorgente(radice))
            };
            File.WriteAllText(path, JsonSerializer.Serialize(cache));
        }
        catch
        {
            // cache non critica: si ricostruisce al prossimo avvio
        }
    }

    private void IndicizzaCSharp(string file, string testo)
    {
        var tree = CSharpSyntaxTree.ParseText(testo);
        var root = (Cs.CompilationUnitSyntax)tree.GetRoot();
        var idents = new HashSet<string>(StringComparer.Ordinal);
        foreach (var nodo in root.DescendantNodes())
        {
            if (nodo is Cs.TypeDeclarationSyntax t)
            {
                AggiungiSimbolo(t.Identifier.Text, KindTipoCs(t), file, SpanRighe(t), PrimaRiga(t));
                idents.Add(t.Identifier.Text);
            }
            else if (nodo is Cs.EnumDeclarationSyntax en)
            {
                AggiungiSimbolo(en.Identifier.Text, "enum", file, SpanRighe(en), PrimaRiga(en));
                idents.Add(en.Identifier.Text);
            }
            else if (nodo is Cs.DelegateDeclarationSyntax del)
            {
                AggiungiSimbolo(del.Identifier.Text, "delegate", file, SpanRighe(del), PrimaRiga(del));
                idents.Add(del.Identifier.Text);
            }
            else if (nodo is Cs.MethodDeclarationSyntax m)
            {
                AggiungiSimbolo(m.Identifier.Text, "metodo", file, SpanRighe(m), PrimaRiga(m));
                idents.Add(m.Identifier.Text);
            }
            // Niente IdentifierName: su soluzioni grandi satura CPU/RAM e blocca l'avvio percepito.
        }
        _identPerFile[file] = idents;
    }

    private void IndicizzaVb(string file, string testo)
    {
        var tree = VisualBasicSyntaxTree.ParseText(testo);
        var root = (Vb.CompilationUnitSyntax)tree.GetRoot();
        var idents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var nodo in root.DescendantNodes())
        {
            if (nodo is Vb.ClassBlockSyntax cb)
            {
                var nome = cb.ClassStatement.Identifier.Text;
                AggiungiSimbolo(nome, "class", file, SpanRighe(cb), PrimaRiga(cb.ClassStatement));
                idents.Add(nome);
            }
            else if (nodo is Vb.ModuleBlockSyntax mb)
            {
                var nome = mb.ModuleStatement.Identifier.Text;
                AggiungiSimbolo(nome, "module", file, SpanRighe(mb), PrimaRiga(mb.ModuleStatement));
                idents.Add(nome);
            }
            else if (nodo is Vb.StructureBlockSyntax sb)
            {
                var nome = sb.StructureStatement.Identifier.Text;
                AggiungiSimbolo(nome, "structure", file, SpanRighe(sb), PrimaRiga(sb.StructureStatement));
                idents.Add(nome);
            }
            else if (nodo is Vb.InterfaceBlockSyntax ib)
            {
                var nome = ib.InterfaceStatement.Identifier.Text;
                AggiungiSimbolo(nome, "interface", file, SpanRighe(ib), PrimaRiga(ib.InterfaceStatement));
                idents.Add(nome);
            }
            else if (nodo is Vb.EnumBlockSyntax eb)
            {
                var nome = eb.EnumStatement.Identifier.Text;
                AggiungiSimbolo(nome, "enum", file, SpanRighe(eb), PrimaRiga(eb.EnumStatement));
                idents.Add(nome);
            }
            else if (nodo is Vb.MethodBlockSyntax meth)
            {
                var st = meth.BlockStatement as Vb.MethodStatementSyntax;
                if (st != null)
                {
                    AggiungiSimbolo(st.Identifier.Text, "metodo", file, SpanRighe(meth), PrimaRiga(st));
                    idents.Add(st.Identifier.Text);
                }
            }
            else if (nodo is Vb.PropertyBlockSyntax prop)
            {
                var nome = prop.PropertyStatement.Identifier.Text;
                AggiungiSimbolo(nome, "proprieta", file, SpanRighe(prop), PrimaRiga(prop.PropertyStatement));
                idents.Add(nome);
            }
        }
        _identPerFile[file] = idents;
    }

    private static bool PercorsoDaSaltare(string path)
    {
        var p = path.Replace('/', '\\');
        string[] junk =
        {
            "\\publish\\", "\\OLD\\", "\\Appoggio\\", "\\BUTTA\\", "\\packages\\",
            "\\TestResults\\", "\\node_modules\\"
        };
        foreach (var j in junk)
        {
            if (p.IndexOf(j, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    private void AggiungiSimbolo(string nome, string tipo, string file, (int Inizio, int Fine) righe, string firma)
    {
        if (string.IsNullOrWhiteSpace(nome))
            return;
        _simboli.Add(new SimboloCodice
        {
            Nome = nome,
            Tipo = tipo,
            File = file,
            Riga = righe.Inizio,
            RigaFine = righe.Fine,
            Firma = firma ?? ""
        });
    }

    private static string KindTipoCs(Cs.TypeDeclarationSyntax t)
    {
        if (t is Cs.ClassDeclarationSyntax) return "class";
        if (t is Cs.InterfaceDeclarationSyntax) return "interface";
        if (t is Cs.StructDeclarationSyntax) return "struct";
        if (t is Cs.RecordDeclarationSyntax) return "record";
        return "type";
    }

    private static (int Inizio, int Fine) SpanRighe(SyntaxNode nodo)
    {
        var span = nodo.GetLocation().GetLineSpan();
        return (span.StartLinePosition.Line + 1, span.EndLinePosition.Line + 1);
    }

    private static string PrimaRiga(SyntaxNode nodo)
    {
        try
        {
            var t = nodo.ToString();
            var nl = t.IndexOfAny(new[] { '\r', '\n' });
            if (nl > 0)
                t = t.Substring(0, nl);
            return t.Trim();
        }
        catch
        {
            return "";
        }
    }

    private static string Relativo(string? radice, string path)
    {
        if (string.IsNullOrWhiteSpace(radice))
            return path;
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetFullPath(radice);
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return full.Substring(root.Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Replace('\\', '/');
        }
        catch { /* resta assoluto */ }
        return path.Replace('\\', '/');
    }

    private List<KeyValuePair<string, int>> ContaPrefissiPath(string? radice, int max)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in _simboli)
        {
            if (s.Tipo == "metodo")
                continue;
            var rel = Relativo(radice, s.File);
            var slash = rel.IndexOf('/');
            var key = slash > 0 ? rel.Substring(0, slash) : "(radice)";
            map.TryGetValue(key, out var n);
            map[key] = n + 1;
        }
        return map.OrderByDescending(kv => kv.Value).Take(max).ToList();
    }
}
