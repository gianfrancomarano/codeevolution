using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CodeMasterAI.Helper;

/// <summary>Enumerazione efficiente dei sorgenti: salta bin/obj/.git ecc. SENZA entrarci (niente AllDirectories cieco).</summary>
public static class FileSorgente
{
    private static readonly HashSet<string> SkipFissi = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", "bin", "obj", "node_modules", ".idea", "TestResults", ".cmai", "publish", "packages", ".nuget"
    };
    private static readonly string[] IgnoraDefault = { "OLD", "Appoggio", "BUTTA" };

    private static readonly HashSet<string> Estensioni = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".xaml", ".vb", ".fs", ".csproj", ".vbproj", ".fsproj", ".props", ".targets", ".json", ".md", ".config",
        ".js", ".ts", ".tsx", ".jsx", ".mjs", ".cjs", ".py", ".pyw", ".java", ".go", ".rs", ".php", ".rb", ".swift",
        ".scala", ".kt", ".kts", ".dart", ".html", ".htm", ".css", ".razor", ".cshtml", ".sql", ".xml", ".resx",
        ".toml", ".sh", ".bash", ".cpp", ".cc", ".cxx", ".h", ".hpp", ".c", ".hs"
    };

    /// <summary>Estensioni di codice applicativo (qualsiasi linguaggio supportato), non file di progetto.</summary>
    private static readonly HashSet<string> EstensioniSorgente = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".vb", ".fs", ".xaml", ".razor", ".cshtml",
        ".js", ".ts", ".tsx", ".jsx", ".mjs", ".cjs", ".py", ".pyw", ".java", ".go", ".rs",
        ".php", ".rb", ".swift", ".scala", ".kt", ".kts", ".dart", ".sql",
        ".html", ".htm", ".css", ".cpp", ".cc", ".cxx", ".h", ".hpp", ".c", ".hs", ".sh", ".bash"
    };

    public static bool EFileProgetto(string? ext)
    {
        ext = ext ?? "";
        return ext.Equals(".csproj", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".vbproj", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".fsproj", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".vcxproj", StringComparison.OrdinalIgnoreCase);
    }

    public static bool ESorgenteApplicativo(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (EDesigner(path)) return false;
        var ext = Path.GetExtension(path) ?? "";
        if (!EstensioniSorgente.Contains(ext)) return false;
        var nome = Path.GetFileName(path) ?? "";
        if (ENomeBackupOCopia(nome)) return false;
        if (nome.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || nome.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
            || nome.EndsWith(".g.vb", StringComparison.OrdinalIgnoreCase)
            || nome.Equals("AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase)
            || nome.Equals("AssemblyInfo.vb", StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    private static readonly HashSet<string> ExtAssetORumore = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".bak", ".tmp", ".temp", ".old", ".orig", ".swp",
        ".ico", ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".svg", ".webp", ".tif", ".tiff",
        ".dll", ".exe", ".pdb", ".cache", ".nupkg", ".zip", ".7z", ".rar",
        ".wav", ".mp3", ".mp4", ".avi", ".pdf", ".doc", ".docx", ".xls", ".xlsx",
        ".ttf", ".otf", ".woff", ".woff2", ".eot",
        ".user", ".suo", ".vspscc", ".vssscc"
    };

    /// <summary>
    /// File ammessi in analisi/agente: sorgenti multi-linguaggio, progetti, config.
    /// Esclude asset, backup, binari (es. .bak, .ico).
    /// </summary>
    public static bool EAmmessoInAnalisi(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || Directory.Exists(path))
            return false;
        var full = path!;
        if (!File.Exists(full))
            return false;
        var nome = Path.GetFileName(full) ?? "";
        if (ENomeBackupOCopia(nome) || EExtAssetORumore(full))
            return false;
        var ext = Path.GetExtension(full) ?? "";
        if (EFileProgetto(ext))
            return true;
        if (ext.Equals(".config", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".resx", StringComparison.OrdinalIgnoreCase))
            return true;
        return ESorgenteApplicativo(full);
    }

    public static bool EExtAssetORumore(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return true;
        var full = path!;
        var nome = Path.GetFileName(full) ?? "";
        if (nome.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
            return true;
        var ext = Path.GetExtension(full) ?? "";
        return ExtAssetORumore.Contains(ext);
    }

    public static bool ENomeBackupOCopia(string? nome)
    {
        if (string.IsNullOrWhiteSpace(nome)) return false;
        var n = nome!;
        if (n.IndexOf(" - Copia", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (n.IndexOf(" - Copy", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (n.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    public static List<string> Elenca(string radice, int max)
    {
        return ElencaInterno(radice, max, soloSorgentiApplicativi: false, includiDesigner: false);
    }

    /// <summary>Progetti Visual Studio (.csproj / .vbproj) senza entrare in bin/obj/.git.</summary>
    public static List<string> ElencaProgettiVs(string radice)
    {
        return ElencaSe(radice, EProgettoVs);
    }

    /// <summary>
    /// File sotto la radice, senza entrare in bin/obj/.git e nelle cartelle di ignora.txt.
    /// </summary>
    public static List<string> ElencaSe(string radice, Func<string, bool> accetta, int max = int.MaxValue)
    {
        var lista = new List<string>();
        if (accetta == null || max <= 0 || string.IsNullOrWhiteSpace(radice) || !Directory.Exists(radice))
            return lista;
        var ignora = CaricaNomiIgnora(TrovaRadiceCmai(radice) ?? radice);
        var pila = new Stack<string>();
        pila.Push(radice);
        while (pila.Count > 0 && lista.Count < max)
        {
            var dir = pila.Pop();
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir))
                {
                    if (lista.Count >= max)
                        break;
                    if (accetta(f))
                        lista.Add(f);
                }
                foreach (var d in Directory.EnumerateDirectories(dir))
                {
                    var n = Path.GetFileName(d);
                    if (SkipFissi.Contains(n) || ignora.Contains(n))
                        continue;
                    pila.Push(d);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warn("ElencaSe cartella " + dir + ": " + ex.Message);
            }
        }
        return lista;
    }

    private static bool EProgettoVs(string path)
    {
        var nome = Path.GetFileName(path) ?? "";
        return nome.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
            || nome.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Solo sorgenti applicativi (C#/VB/F#/JS/TS/Python/…). Designer esclusi di default.
    /// </summary>
    public static List<string> ElencaSorgentiApplicativi(string radice, int max, bool includiDesigner = false)
    {
        return ElencaInterno(radice, max, soloSorgentiApplicativi: true, includiDesigner: includiDesigner);
    }

    /// <summary>Registra in copertura le cartelle saltate via ignora.txt (una voce per nome).</summary>
    public static void RegistraCartelleIgnorate(string? radiceSoluzione, RegistroCopertura? copertura)
    {
        if (copertura == null || string.IsNullOrWhiteSpace(radiceSoluzione))
            return;
        foreach (var nome in CaricaNomiIgnora(radiceSoluzione!))
            copertura.Registra(nome, EsitoCopertura.CartellaIgnorata, "elenco ignora");
    }

    public static HashSet<string> CaricaNomiIgnora(string radiceSoluzione)
    {
        var set = new HashSet<string>(IgnoraDefault, StringComparer.OrdinalIgnoreCase);
        try
        {
            var path = Path.Combine(radiceSoluzione, SolutionManualStore.CartellaCmai, "ignora.txt");
            if (!File.Exists(path))
                return set;
            foreach (var line in File.ReadAllLines(path))
            {
                var t = (line ?? "").Trim();
                if (t.Length == 0 || t.StartsWith("#", StringComparison.Ordinal))
                    continue;
                set.Add(t);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn("CaricaNomiIgnora: " + ex.Message);
        }
        return set;
    }

    private static List<string> ElencaInterno(string radice, int max, bool soloSorgentiApplicativi, bool includiDesigner)
    {
        var lista = new List<string>();
        var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(radice) || !Directory.Exists(radice))
            return lista;
        var ignora = CaricaNomiIgnora(TrovaRadiceCmai(radice) ?? radice);
        var pila = new Stack<string>();
        pila.Push(radice);
        while (pila.Count > 0 && lista.Count < max)
        {
            var dir = pila.Pop();
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir))
                {
                    if (lista.Count >= max)
                        break;
                    var ext = Path.GetExtension(f) ?? "";
                    if (soloSorgentiApplicativi)
                    {
                        if (EDesigner(f))
                        {
                            if (!includiDesigner)
                                continue;
                            if (visti.Add(f))
                                lista.Add(f);
                            continue;
                        }
                        if (!ESorgenteApplicativo(f))
                            continue;
                    }
                    else
                    {
                        if (!Estensioni.Contains(ext))
                            continue;
                        var nome = Path.GetFileName(f);
                        if (nome.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
                            || nome.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
                            || nome.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
                            || nome.EndsWith(".Designer.vb", StringComparison.OrdinalIgnoreCase)
                            || nome.EndsWith(".g.vb", StringComparison.OrdinalIgnoreCase)
                            || nome.Equals("AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase)
                            || nome.Equals("AssemblyInfo.vb", StringComparison.OrdinalIgnoreCase))
                            continue;
                    }
                    if (visti.Add(f))
                        lista.Add(f);
                }
                foreach (var d in Directory.EnumerateDirectories(dir))
                {
                    var n = Path.GetFileName(d);
                    if (SkipFissi.Contains(n) || ignora.Contains(n))
                        continue;
                    pila.Push(d);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warn("ElencaInterno cartella " + dir + ": " + ex.Message);
            }
        }
        return lista;
    }

    private static string? TrovaRadiceCmai(string partenza)
    {
        try
        {
            var cur = new DirectoryInfo(partenza);
            for (var i = 0; i < 8 && cur != null; i++)
            {
                if (Directory.Exists(Path.Combine(cur.FullName, SolutionManualStore.CartellaCmai)))
                    return cur.FullName;
                cur = cur.Parent;
            }
        }
        catch
        {
            // ignore
        }
        return null;
    }

    public static bool EDesigner(string path)
    {
        var nome = Path.GetFileName(path) ?? "";
        return nome.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
            || nome.EndsWith(".Designer.vb", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Ammesso nei File di contesto (analisi codice): sorgenti applicativi o Designer.</summary>
    public static bool EAmmessoInFileDiContesto(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return false;
        return ESorgenteApplicativo(path!) || EDesigner(path!);
    }
}
