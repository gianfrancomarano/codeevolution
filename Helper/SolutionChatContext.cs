using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CodeMasterAI.Helper;

public static class SolutionChatContext
{
    public static string AnalizzaProfiloStack(SolutionInfo info, IList<string>? fileFocusUi = null)
    {
        var linguaggi = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var indizi = new List<string>();
        var root = info.SolutionDirectory;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return "Impossibile analizzare: directory assente.";

        void AddLang(string nome, int peso = 1)
        {
            if (linguaggi.ContainsKey(nome))
                linguaggi[nome] += peso;
            else
                linguaggi[nome] = peso;
        }

        var wpfProj = 0;
        var winFormsProj = 0;
        foreach (var proj in info.ProjectPaths)
        {
            var ext = Path.GetExtension(proj);
            if (ext.Equals(".csproj", StringComparison.OrdinalIgnoreCase))
                AddLang("C#", 5);
            else if (ext.Equals(".vbproj", StringComparison.OrdinalIgnoreCase))
                AddLang("VB.NET", 5);
            else if (ext.Equals(".fsproj", StringComparison.OrdinalIgnoreCase))
                AddLang("F#", 5);

            try
            {
                var xml = File.ReadAllText(proj);
                var isWpf = xml.IndexOf("UseWPF", StringComparison.OrdinalIgnoreCase) >= 0
                            || xml.IndexOf("PresentationCore", StringComparison.OrdinalIgnoreCase) >= 0
                            || xml.IndexOf("PresentationFramework", StringComparison.OrdinalIgnoreCase) >= 0;
                var isWf = xml.IndexOf("UseWindowsForms", StringComparison.OrdinalIgnoreCase) >= 0
                           || xml.IndexOf("System.Windows.Forms", StringComparison.OrdinalIgnoreCase) >= 0
                           || xml.IndexOf("WindowsForms", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isWpf)
                {
                    indizi.Add("WPF");
                    wpfProj++;
                }
                if (isWf)
                {
                    indizi.Add("WinForms");
                    winFormsProj++;
                }
                if (xml.IndexOf("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase) >= 0
                    || xml.IndexOf("Sdk=\"Microsoft.NET.Sdk.Web\"", StringComparison.OrdinalIgnoreCase) >= 0)
                    indizi.Add("ASP.NET");
                if (xml.IndexOf("net48", StringComparison.OrdinalIgnoreCase) >= 0
                    || xml.IndexOf("net481", StringComparison.OrdinalIgnoreCase) >= 0)
                    indizi.Add("Target: net48");
                if (xml.IndexOf("net8.0", StringComparison.OrdinalIgnoreCase) >= 0)
                    indizi.Add("Target: net8");
                if (xml.IndexOf("net6.0", StringComparison.OrdinalIgnoreCase) >= 0)
                    indizi.Add("Target: net6");
            }
            catch
            {
                // ignora progetto illeggibile
            }
        }

        ContaEstensioni(root, linguaggi, int.MaxValue / 4);

        if (File.Exists(Path.Combine(root, "package.json")))
        {
            AddLang("JavaScript/TypeScript", 3);
            indizi.Add("Node/npm");
        }
        if (File.Exists(Path.Combine(root, "Cargo.toml")))
            AddLang("Rust", 4);
        if (File.Exists(Path.Combine(root, "go.mod")))
            AddLang("Go", 4);
        if (File.Exists(Path.Combine(root, "pom.xml")) || File.Exists(Path.Combine(root, "build.gradle")))
            AddLang("Java", 4);
        if (Directory.GetFiles(root, "*.py", SearchOption.TopDirectoryOnly).Length > 0)
            AddLang("Python", 2);

        var uiFocus = RilevaUiDaFile(fileFocusUi);
        var sb = new StringBuilder();
        if (linguaggi.Count == 0)
        {
            sb.AppendLine("Linguaggi: non determinati dai metadati. Dedurre dalla logica dei file in contesto.");
        }
        else
        {
            var ordinati = linguaggi.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + " (" + kv.Value + ")");
            sb.AppendLine("Linguaggi (peso): " + string.Join(", ", ordinati));
        }
        var indiziUnici = indizi.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (indiziUnici.Count > 0)
            sb.AppendLine("Framework/indizi solution: " + string.Join(", ", indiziUnici));
        else
            sb.AppendLine("Framework/indizi solution: nessuno esplicito.");
        if (wpfProj > 0 && winFormsProj > 0)
            sb.AppendLine("Nota: solution mista WPF+WinForms — non generalizzare un solo UI toolkit.");
        if (!string.IsNullOrWhiteSpace(uiFocus))
        {
            sb.AppendLine("UI dei Moduli del contesto / focus (priorità): " + uiFocus);
            sb.AppendLine("Calibra idiomi su " + uiFocus + " salvo richiesta diversa.");
        }
        else
        {
            sb.AppendLine("Calibra linguaggio e UI sul profilo sopra e sui file in contesto.");
        }
        var langTop = linguaggi.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(langTop))
            sb.AppendLine("Linguaggio prevalente: " + langTop + ".");
        sb.AppendLine("Profilo obbligatorio in TUTTE le modalità (analisi, debug, creazione, ottimizzazione, refactor):");
        sb.AppendLine("interpreta i linguaggi moderni presenti; non inventare uno stack diverso; non chiedere all'utente quale linguaggio usare.");
        return sb.ToString().TrimEnd();
    }

    public static string RilevaUiDaFile(IList<string>? percorsi)
    {
        if (percorsi == null || percorsi.Count == 0)
            return "";
        var win = false;
        var wpf = false;
        foreach (var p in percorsi)
        {
            if (string.IsNullOrWhiteSpace(p) || !File.Exists(p))
                continue;
            string testo;
            try
            {
                var fi = new FileInfo(p);
                if (fi.Length > 400 * 1024)
                    continue;
                testo = File.ReadAllText(p);
            }
            catch { continue; }
            if (testo.IndexOf("System.Windows.Forms", StringComparison.OrdinalIgnoreCase) >= 0
                || testo.IndexOf("Inherits System.Windows.Forms", StringComparison.OrdinalIgnoreCase) >= 0
                || testo.IndexOf("Inherits Form", StringComparison.OrdinalIgnoreCase) >= 0
                || testo.IndexOf(": Form", StringComparison.Ordinal) >= 0
                || testo.IndexOf("Windows.Forms", StringComparison.OrdinalIgnoreCase) >= 0)
                win = true;
            if ((testo.IndexOf("System.Windows", StringComparison.OrdinalIgnoreCase) >= 0
                 && testo.IndexOf("System.Windows.Forms", StringComparison.OrdinalIgnoreCase) < 0)
                || testo.IndexOf("PresentationFramework", StringComparison.OrdinalIgnoreCase) >= 0
                || testo.IndexOf("Inherits Window", StringComparison.OrdinalIgnoreCase) >= 0)
                wpf = true;
            var ext = Path.GetExtension(p);
            if (ext.Equals(".xaml", StringComparison.OrdinalIgnoreCase))
                wpf = true;
            if (p.EndsWith(".Designer.vb", StringComparison.OrdinalIgnoreCase)
                || p.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase))
                win = true;
        }
        if (win && wpf)
            return "WinForms+WPF";
        if (win)
            return "WinForms";
        if (wpf)
            return "WPF";
        return "";
    }

    private static readonly HashSet<string> CartelleSkip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", "bin", "obj", "node_modules", "packages", ".idea", "TestResults", "Pubblicato"
    };

    private static void ContaEstensioni(string root, Dictionary<string, int> linguaggi, int maxFiles)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".cs"] = "C#",
            [".xaml"] = "C#/WPF XAML",
            [".vb"] = "VB.NET",
            [".fs"] = "F#",
            [".js"] = "JavaScript",
            [".mjs"] = "JavaScript",
            [".cjs"] = "JavaScript",
            [".ts"] = "TypeScript",
            [".tsx"] = "TypeScript",
            [".jsx"] = "JavaScript",
            [".py"] = "Python",
            [".pyw"] = "Python",
            [".java"] = "Java",
            [".go"] = "Go",
            [".rs"] = "Rust",
            [".php"] = "PHP",
            [".rb"] = "Ruby",
            [".swift"] = "Swift",
            [".scala"] = "Scala",
            [".kt"] = "Kotlin",
            [".kts"] = "Kotlin",
            [".dart"] = "Dart",
            [".cpp"] = "C++",
            [".cc"] = "C++",
            [".cxx"] = "C++",
            [".h"] = "C/C++",
            [".hpp"] = "C++",
            [".c"] = "C",
            [".hs"] = "Haskell",
            [".html"] = "HTML",
            [".htm"] = "HTML",
            [".css"] = "CSS",
            [".razor"] = "C# Razor",
            [".cshtml"] = "C# Razor",
            [".sh"] = "Shell",
            [".bash"] = "Shell"
        };
        var n = 0;
        foreach (var file in EnumeraFileSaltandoSkip(root))
        {
            if (n >= maxFiles)
                break;
            var ext = Path.GetExtension(file);
            if (string.IsNullOrWhiteSpace(ext) || ext.Length > 12)
                continue;
            if (!map.TryGetValue(ext, out var lang) || lang == null)
            {
                // Linguaggio moderno non mappato: segnala comunque l'estensione
                if (!EEstensioneSorgenteAperta(ext))
                    continue;
                lang = "altro (" + ext.ToLowerInvariant() + ")";
            }
            n++;
            if (linguaggi.ContainsKey(lang))
                linguaggi[lang]++;
            else
                linguaggi[lang] = 1;
        }
    }

    private static bool EEstensioneSorgenteAperta(string ext)
    {
        if (string.IsNullOrWhiteSpace(ext) || ext[0] != '.')
            return false;
        // Evita binari/documenti: solo lettere (es. .vue .svelte .zig)
        for (var i = 1; i < ext.Length; i++)
        {
            var c = ext[i];
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')))
                return false;
        }
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".dll", ".pdb", ".png", ".jpg", ".jpeg", ".gif", ".ico", ".svg", ".pdf",
            ".zip", ".nupkg", ".db", ".sqlite", ".suo", ".user", ".cache", ".log"
        };
        return !skip.Contains(ext);
    }

    private static IEnumerable<string> EnumeraFileSaltandoSkip(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            yield break;
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir);
            }
            catch
            {
                continue;
            }
            foreach (var f in files)
                yield return f;
            IEnumerable<string> sub;
            try
            {
                sub = Directory.EnumerateDirectories(dir);
            }
            catch
            {
                continue;
            }
            foreach (var d in sub)
            {
                var name = Path.GetFileName(d);
                if (CartelleSkip.Contains(name))
                    continue;
                stack.Push(d);
            }
        }
    }
}
