using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TreeSitter;

namespace CodeMasterAI.Helper;

/// <summary>
/// Indice strutturale multi-lingua via Tree-sitter (AST) per linguaggi moderni
/// oltre a C#/VB (gestiti da <see cref="SolutionRoslynIndex"/>).
/// </summary>
public sealed class SolutionMultiLangIndex
{
    private static SolutionMultiLangIndex? _cache;
    private static string? _cacheRadice;
    private static DateTime _cacheQuando;
    private static readonly object Sync = new object();

    private static readonly HashSet<string> CartelleSkip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", "bin", "obj", "node_modules", "packages", ".idea", "TestResults",
        "Pubblicato", ".cmai", "publish", "dist", "build", "target", "__pycache__", ".venv", "venv"
    };

    /// <summary>Estensione → id grammar TreeSitter.DotNet (suffisso tree-sitter-*.dll).</summary>
    private static readonly Dictionary<string, string> ExtToGrammar =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".js"] = "javascript",
            [".jsx"] = "javascript",
            [".mjs"] = "javascript",
            [".cjs"] = "javascript",
            [".ts"] = "typescript",
            [".tsx"] = "tsx",
            [".py"] = "python",
            [".pyw"] = "python",
            [".go"] = "go",
            [".rs"] = "rust",
            [".java"] = "java",
            [".php"] = "php",
            [".rb"] = "ruby",
            [".swift"] = "swift",
            [".scala"] = "scala",
            [".html"] = "html",
            [".htm"] = "html",
            [".css"] = "css",
            [".json"] = "json",
            [".toml"] = "toml",
            [".bash"] = "bash",
            [".sh"] = "bash",
            [".razor"] = "razor",
            [".cshtml"] = "razor",
            [".cpp"] = "cpp",
            [".cc"] = "cpp",
            [".cxx"] = "cpp",
            [".h"] = "c",
            [".hpp"] = "cpp",
            [".c"] = "c",
            [".hs"] = "haskell"
        };

    private static readonly HashSet<string> TipiSimbolo = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "function_declaration", "function_definition", "method_definition", "method_declaration",
        "class_declaration", "class_definition", "interface_declaration", "struct_declaration",
        "enum_declaration", "type_alias_declaration", "export_statement",
        "lexical_declaration", "variable_declaration",
        "module", "namespace_definition", "impl_item", "trait_item",
        "function_item", "struct_item", "enum_item", "mod_item",
        "type_declaration", "method_declaration", "constructor_declaration",
        "arrow_function", "generator_function_declaration"
    };

    private readonly Dictionary<string, int> _filePerLingua =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private readonly List<VoceSimbolo> _simboli = new List<VoceSimbolo>();
    private int _erroriParse;
    private int _fileAnalizzati;

    public int FileAnalizzati => _fileAnalizzati;
    public int NumeroSimboli => _simboli.Count;
    public int ErroriParse => _erroriParse;
    public IReadOnlyDictionary<string, int> FilePerLingua => _filePerLingua;

    private sealed class VoceSimbolo
    {
        public string File { get; set; } = "";
        public string Linguaggio { get; set; } = "";
        public string TipoNodo { get; set; } = "";
        public string Nome { get; set; } = "";
        public int Riga { get; set; }
    }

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

    public static SolutionMultiLangIndex? ProvaCache(SolutionInfo? info)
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

    public static SolutionMultiLangIndex? OttieniOCostruisci(SolutionInfo info, CancellationToken ct)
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
        var daDisco = CaricaDaDisco(radice, ct);
        var idx = daDisco ?? Costruisci(radice, ct);
        if (daDisco == null)
            SalvaSuDisco(radice, idx);
        lock (Sync)
        {
            _cache = idx;
            _cacheRadice = radice;
            _cacheQuando = DateTime.UtcNow;
        }
        return idx;
    }

    /// <summary>Schede strutturali top-level per path (Tree-sitter; niente semantica).</summary>
    public string SchedePerFile(IEnumerable<string> paths, string? radice, int maxTotaleCaratteri = 80000)
    {
        var lista = paths?
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList() ?? new List<string>();
        if (lista.Count == 0)
            return "";
        var perFile = Math.Max(300, Math.Min(2500, maxTotaleCaratteri / Math.Max(1, lista.Count)));
        var sb = new StringBuilder();
        sb.AppendLine("Schede strutturali Tree-sitter (" + lista.Count + " file; simboli top-level):");
        for (var i = 0; i < lista.Count; i++)
        {
            if (sb.Length > maxTotaleCaratteri)
            {
                sb.AppendLine("… tetto schede raggiunto; restano " + (lista.Count - i) + " file.");
                break;
            }
            sb.AppendLine(SchedaFile(lista[i], radice, perFile));
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    private string SchedaFile(string path, string? radice, int maxCaratteri)
    {
        string rel;
        try
        {
            rel = string.IsNullOrWhiteSpace(radice) ? path : Relativo(radice!, path);
        }
        catch { rel = Path.GetFileName(path); }
        var voci = _simboli
            .Where(s => string.Equals(s.File, rel, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(s.File, path.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)
                        || string.Equals(Path.GetFileName(s.File), Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))
            .Take(40)
            .ToList();
        var sb = new StringBuilder();
        sb.AppendLine("### " + rel);
        if (voci.Count == 0)
        {
            sb.AppendLine("(nessun simbolo top-level in indice)");
            return sb.ToString().TrimEnd();
        }
        foreach (var v in voci)
            sb.AppendLine("- [" + v.TipoNodo + "] " + v.Nome + " @" + v.Riga + " (" + v.Linguaggio + ")");
        var t = sb.ToString().TrimEnd();
        if (t.Length > maxCaratteri)
            return t.Substring(0, maxCaratteri - 12) + "\n…(troncato)";
        return t;
    }

    public static bool SupportaEstensione(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext))
            return false;
        return ExtToGrammar.ContainsKey(ext!);
    }

    public static string? GrammarPerEstensione(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext))
            return null;
        return ExtToGrammar.TryGetValue(ext!, out var g) ? g : null;
    }

    public string RiepilogoPerChat(string? radice, int maxChars)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Indice Tree-sitter (AST multi-lingua, esclusi C#/VB gestiti da Roslyn):");
        sb.AppendLine("- File analizzati: " + _fileAnalizzati
                      + " · Simboli: " + _simboli.Count
                      + (_erroriParse > 0 ? " · parse falliti: " + _erroriParse : ""));
        if (_filePerLingua.Count > 0)
        {
            var lingue = _filePerLingua.OrderByDescending(kv => kv.Value)
                .Select(kv => kv.Key + "=" + kv.Value);
            sb.AppendLine("- File per grammar: " + string.Join(", ", lingue));
        }
        var top = _simboli
            .Where(s => !string.IsNullOrWhiteSpace(s.Nome) && s.Nome.Length < 80)
            .GroupBy(s => s.Linguaggio, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Take(8);
        foreach (var g in top)
        {
            var nomi = g.Select(x => x.Nome).Distinct(StringComparer.OrdinalIgnoreCase).Take(12);
            sb.AppendLine("- " + g.Key + ": " + string.Join(", ", nomi));
        }
        var testo = sb.ToString().TrimEnd();
        if (maxChars > 200 && testo.Length > maxChars)
            return testo.Substring(0, maxChars - 20) + "\n…(troncato)";
        return testo;
    }

    private static SolutionMultiLangIndex Costruisci(string radice, CancellationToken ct)
    {
        var idx = new SolutionMultiLangIndex();
        var parsers = new Dictionary<string, Parser>(StringComparer.OrdinalIgnoreCase);
        var languages = new Dictionary<string, Language>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var file in EnumeraFile(radice))
            {
                ct.ThrowIfCancellationRequested();
                var ext = Path.GetExtension(file);
                if (!ExtToGrammar.TryGetValue(ext, out var grammarId))
                    continue;
                // C#/VB restano a Roslyn; skip .cs/.vb anche se grammar c-sharp esiste
                if (ext.Equals(".cs", StringComparison.OrdinalIgnoreCase)
                    || ext.Equals(".vb", StringComparison.OrdinalIgnoreCase))
                    continue;
                string testo;
                try
                {
                    var fi = new FileInfo(file);
                    if (fi.Length > 1_500_000)
                        continue;
                    testo = File.ReadAllText(file);
                }
                catch
                {
                    idx._erroriParse++;
                    continue;
                }
                if (string.IsNullOrWhiteSpace(testo))
                    continue;
                try
                {
                    if (!languages.TryGetValue(grammarId, out var lang))
                    {
                        lang = new Language(grammarId);
                        languages[grammarId] = lang;
                    }
                    if (!parsers.TryGetValue(grammarId, out var parser))
                    {
                        parser = new Parser(lang);
                        parsers[grammarId] = parser;
                    }
                    else
                        parser.Language = lang;

                    using var tree = parser.Parse(testo);
                    if (tree == null)
                    {
                        idx._erroriParse++;
                        continue;
                    }
                    idx._fileAnalizzati++;
                    if (idx._filePerLingua.ContainsKey(grammarId))
                        idx._filePerLingua[grammarId]++;
                    else
                        idx._filePerLingua[grammarId] = 1;
                    var rel = Relativo(radice, file);
                    RaccogliSimboli(tree.RootNode, testo, grammarId, rel, idx._simboli, 80);
                }
                catch
                {
                    idx._erroriParse++;
                }
            }
        }
        finally
        {
            foreach (var p in parsers.Values)
            {
                try { p.Dispose(); } catch { /* ignore */ }
            }
            foreach (var l in languages.Values)
            {
                try { l.Dispose(); } catch { /* ignore */ }
            }
        }
        return idx;
    }

    private const int VersioneCache = 1;

    private sealed class CacheMultiLang
    {
        public int Versione { get; set; }
        public string Radice { get; set; } = "";
        public Dictionary<string, string> Fingerprint { get; set; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public int FileAnalizzati { get; set; }
        public int ErroriParse { get; set; }
        public Dictionary<string, int> FilePerLingua { get; set; } =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public List<VoceSimboloDto> Simboli { get; set; } = new List<VoceSimboloDto>();
    }

    private sealed class VoceSimboloDto
    {
        public string File { get; set; } = "";
        public string Linguaggio { get; set; } = "";
        public string TipoNodo { get; set; } = "";
        public string Nome { get; set; } = "";
        public int Riga { get; set; }
    }

    private static string PercorsoCache(string radice) =>
        Path.Combine(radice, SolutionManualStore.CartellaCmai, "multilang-index.json");

    private static string FingerprintFile(string path)
    {
        var fi = new FileInfo(path);
        return fi.Length + ":" + fi.LastWriteTimeUtc.Ticks;
    }

    private static Dictionary<string, string> FingerprintFiles(string radice)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in EnumeraFile(radice))
        {
            var ext = Path.GetExtension(f);
            if (!ExtToGrammar.ContainsKey(ext))
                continue;
            if (ext.Equals(".cs", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".vb", StringComparison.OrdinalIgnoreCase))
                continue;
            try { map[f] = FingerprintFile(f); }
            catch { /* ignore */ }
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

    private static SolutionMultiLangIndex? CaricaDaDisco(string radice, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            var path = PercorsoCache(radice);
            if (!File.Exists(path))
                return null;
            var cache = JsonSerializer.Deserialize<CacheMultiLang>(File.ReadAllText(path));
            if (cache == null || cache.Versione != VersioneCache || cache.Simboli == null)
                return null;
            if (!string.Equals(cache.Radice, radice, StringComparison.OrdinalIgnoreCase))
                return null;
            cache.Fingerprint = new Dictionary<string, string>(cache.Fingerprint ?? new Dictionary<string, string>(),
                StringComparer.OrdinalIgnoreCase);
            var correnti = FingerprintFiles(radice);
            if (!FingerprintUguali(cache.Fingerprint, correnti))
                return null;
            var idx = new SolutionMultiLangIndex();
            idx._fileAnalizzati = cache.FileAnalizzati;
            idx._erroriParse = cache.ErroriParse;
            if (cache.FilePerLingua != null)
            {
                foreach (var kv in cache.FilePerLingua)
                    idx._filePerLingua[kv.Key] = kv.Value;
            }
            foreach (var s in cache.Simboli)
            {
                if (s == null) continue;
                idx._simboli.Add(new VoceSimbolo
                {
                    File = s.File ?? "",
                    Linguaggio = s.Linguaggio ?? "",
                    TipoNodo = s.TipoNodo ?? "",
                    Nome = s.Nome ?? "",
                    Riga = s.Riga
                });
            }
            return idx;
        }
        catch
        {
            return null;
        }
    }

    private static void SalvaSuDisco(string radice, SolutionMultiLangIndex idx)
    {
        try
        {
            var dir = Path.Combine(radice, SolutionManualStore.CartellaCmai);
            Directory.CreateDirectory(dir);
            var cache = new CacheMultiLang
            {
                Versione = VersioneCache,
                Radice = radice,
                Fingerprint = FingerprintFiles(radice),
                FileAnalizzati = idx._fileAnalizzati,
                ErroriParse = idx._erroriParse,
                FilePerLingua = new Dictionary<string, int>(idx._filePerLingua, StringComparer.OrdinalIgnoreCase),
                Simboli = idx._simboli.Select(s => new VoceSimboloDto
                {
                    File = s.File,
                    Linguaggio = s.Linguaggio,
                    TipoNodo = s.TipoNodo,
                    Nome = s.Nome,
                    Riga = s.Riga
                }).ToList()
            };
            File.WriteAllText(PercorsoCache(radice),
                JsonSerializer.Serialize(cache, new JsonSerializerOptions { WriteIndented = false }));
        }
        catch
        {
            // non critico
        }
    }

    private static void RaccogliSimboli(
        Node root, string source, string grammar, string relFile, List<VoceSimbolo> dest, int maxPerFile)
    {
        var n = 0;
        var stack = new Stack<Node>();
        stack.Push(root);
        while (stack.Count > 0 && n < maxPerFile)
        {
            var node = stack.Pop();
            var tipo = node.Type ?? "";
            if (TipiSimbolo.Contains(tipo))
            {
                var nome = EstraiNome(node, source);
                if (!string.IsNullOrWhiteSpace(nome))
                {
                    dest.Add(new VoceSimbolo
                    {
                        File = relFile,
                        Linguaggio = grammar,
                        TipoNodo = tipo,
                        Nome = nome.Trim(),
                        Riga = node.StartPosition.Row + 1
                    });
                    n++;
                }
            }
            var children = node.Children;
            if (children == null) continue;
            for (var i = children.Count - 1; i >= 0; i--)
                stack.Push(children[i]);
        }
    }

    private static string EstraiNome(Node node, string source)
    {
        try
        {
            var nameNode = node.GetChildForField("name");
            if (nameNode != null && !string.IsNullOrEmpty(nameNode.Type))
                return TestoNodo(nameNode, source);
            var children = node.NamedChildren ?? node.Children;
            if (children == null) return "";
            foreach (var c in children)
            {
                var t = c.Type ?? "";
                if (t.Equals("identifier", StringComparison.OrdinalIgnoreCase)
                    || t.Equals("type_identifier", StringComparison.OrdinalIgnoreCase)
                    || t.Equals("property_identifier", StringComparison.OrdinalIgnoreCase)
                    || t.Equals("name", StringComparison.OrdinalIgnoreCase))
                    return TestoNodo(c, source);
            }
        }
        catch { /* ignore */ }
        return "";
    }

    private static string TestoNodo(Node node, string source)
    {
        try
        {
            var txt = node.Text;
            if (!string.IsNullOrEmpty(txt))
                return txt;
            var start = node.StartIndex;
            var end = node.EndIndex;
            if (start < 0 || end <= start || end > source.Length)
                return "";
            return source.Substring(start, end - start);
        }
        catch
        {
            return "";
        }
    }

    private static string Relativo(string radice, string full)
    {
        try
        {
            var root = Path.GetFullPath(radice).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            var f = Path.GetFullPath(full);
            if (f.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return f.Substring(root.Length).Replace('\\', '/');
        }
        catch { /* ignore */ }
        return Path.GetFileName(full);
    }

    private static IEnumerable<string> EnumeraFile(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            yield break;
        var stack = new Stack<string>();
        stack.Push(root);
        var max = 4000;
        var n = 0;
        while (stack.Count > 0 && n < max)
        {
            var dir = stack.Pop();
            string[] files;
            try { files = Directory.GetFiles(dir); }
            catch { continue; }
            foreach (var f in files)
            {
                yield return f;
                n++;
                if (n >= max) yield break;
            }
            string[] subs;
            try { subs = Directory.GetDirectories(dir); }
            catch { continue; }
            foreach (var sub in subs)
            {
                var name = Path.GetFileName(sub) ?? "";
                if (CartelleSkip.Contains(name))
                    continue;
                stack.Push(sub);
            }
        }
    }
}
