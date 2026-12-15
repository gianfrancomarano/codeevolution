using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeMasterAI.Helper;

/// <summary>
/// Specchio struttuale: 1–2 file UI «sorelle» già presenti, da imitare in creazione/modifica.
/// </summary>
public static class SoluzioneSpecchioStrutturale
{
    static readonly string[] CartelleSkip =
    {
        ".git", ".vs", "bin", "obj", "node_modules", "packages", ".idea", "TestResults", "Pubblicato", ".cmai"
    };

    static readonly Regex RxNamespace = new Regex(
        @"^\s*namespace\s+([\w.]+)",
        RegexOptions.Multiline | RegexOptions.Compiled);

    static readonly Regex RxClassBase = new Regex(
        @"(?:partial\s+)?class\s+(\w+)\s*:\s*([\w.]+)",
        RegexOptions.Compiled);

    public static string Costruisci(SolutionInfo info, IList<string>? focusPercorsi, string ui, string lang)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return "";

        var rootProj = RisolviRootProgetto(info, focusPercorsi);
        if (string.IsNullOrWhiteSpace(rootProj) || !Directory.Exists(rootProj))
            return "";

        var sorelle = TrovaSorelle(rootProj, ui, lang, max: 2);
        if (sorelle.Count == 0)
            return "Specchio struttuale: nessun file UI di esempio nel progetto — "
                   + "usa ScaffoldHints e le convenzioni .cmai/istruzioni.md se presenti.";

        var sb = new StringBuilder();
        sb.AppendLine("## Specchio struttuale (obbligatorio in creazione/modifica UI)");
        sb.AppendLine("Copia cartella, suffisso nome, namespace e stile di questi file già presenti:");
        foreach (var f in sorelle)
        {
            var rel = Relativo(info.SolutionDirectory, f);
            sb.AppendLine("- " + rel);
            var meta = LeggiMetaBreve(f);
            if (!string.IsNullOrWhiteSpace(meta))
                sb.AppendLine("  " + meta);
        }
        sb.AppendLine("VIETATO inventare cartelle/suffissi diversi se lo Specchio mostra un pattern chiaro "
                      + "(es. Pages/*Window.xaml). Allinea Theme.* solo se già usato negli esempi.");
        return sb.ToString().TrimEnd();
    }

    static List<string> TrovaSorelle(string rootProj, string ui, string lang, int max)
    {
        var res = new List<string>();
        var preferisciVb = lang.IndexOf("VB", StringComparison.OrdinalIgnoreCase) >= 0;
        var wpf = ui.IndexOf("WPF", StringComparison.OrdinalIgnoreCase) >= 0
                  && ui.IndexOf("WinForms+WPF", StringComparison.OrdinalIgnoreCase) < 0;
        var wf = ui.IndexOf("WinForms", StringComparison.OrdinalIgnoreCase) >= 0
                 && !wpf;

        try
        {
            foreach (var f in EnumeraSorgenti(rootProj))
            {
                var nome = Path.GetFileName(f) ?? "";
                var ext = Path.GetExtension(f) ?? "";
                if (wpf)
                {
                    if (!ext.Equals(".xaml", StringComparison.OrdinalIgnoreCase))
                        continue;
                    // Preferisci Window; evita App.xaml
                    if (nome.Equals("App.xaml", StringComparison.OrdinalIgnoreCase))
                        continue;
                }
                else if (wf)
                {
                    if (preferisciVb)
                    {
                        if (!ext.Equals(".vb", StringComparison.OrdinalIgnoreCase))
                            continue;
                    }
                    else if (!ext.Equals(".cs", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (nome.IndexOf(".Designer.", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                    var baseName = Path.GetFileNameWithoutExtension(nome) ?? "";
                    if (baseName.IndexOf("Form", StringComparison.OrdinalIgnoreCase) < 0
                        && !baseName.Equals("Form1", StringComparison.OrdinalIgnoreCase)
                        && !baseName.Equals("MainForm", StringComparison.OrdinalIgnoreCase))
                        continue;
                }
                else
                {
                    continue;
                }

                res.Add(f);
                if (res.Count >= max)
                    break;
            }
        }
        catch { /* ignore */ }

        // Preferisci MainWindow / Form1 per primo esempio se presenti
        return res
            .OrderByDescending(f => Punteggio(f))
            .Take(max)
            .ToList();
    }

    static int Punteggio(string path)
    {
        var n = Path.GetFileName(path) ?? "";
        if (n.StartsWith("MainWindow", StringComparison.OrdinalIgnoreCase)) return 100;
        if (n.StartsWith("Form1", StringComparison.OrdinalIgnoreCase)) return 100;
        if (n.IndexOf("Window", StringComparison.OrdinalIgnoreCase) >= 0) return 50;
        if (n.IndexOf("Form", StringComparison.OrdinalIgnoreCase) >= 0) return 50;
        return 10;
    }

    static string LeggiMetaBreve(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length > 200 * 1024)
                return "";
            var testo = File.ReadAllText(path);
            if (testo.Length > 8000)
                testo = testo.Substring(0, 8000);
            var parti = new List<string>();
            var cartella = Path.GetFileName(Path.GetDirectoryName(path) ?? "") ?? "";
            if (!string.IsNullOrWhiteSpace(cartella))
                parti.Add("cartella=" + cartella);
            var ns = RxNamespace.Match(testo);
            if (ns.Success)
                parti.Add("namespace=" + ns.Groups[1].Value);
            var cls = RxClassBase.Match(testo);
            if (cls.Success)
                parti.Add("tipo=" + cls.Groups[1].Value + ":" + cls.Groups[2].Value);
            if (testo.IndexOf("Theme.", StringComparison.OrdinalIgnoreCase) >= 0
                || testo.IndexOf("ThemedWindow", StringComparison.OrdinalIgnoreCase) >= 0)
                parti.Add("Theme/CWT=sì");
            return parti.Count == 0 ? "" : string.Join("; ", parti);
        }
        catch
        {
            return "";
        }
    }

    static string RisolviRootProgetto(SolutionInfo info, IList<string>? focus)
    {
        var projs = info.ProjectPaths ?? new List<string>();
        if (focus != null)
        {
            foreach (var f in focus)
            {
                if (string.IsNullOrWhiteSpace(f)) continue;
                string full;
                try { full = Path.GetFullPath(f.Trim()); }
                catch { continue; }
                foreach (var p in projs)
                {
                    if (string.IsNullOrWhiteSpace(p) || !File.Exists(p)) continue;
                    var root = Path.GetDirectoryName(p);
                    if (string.IsNullOrWhiteSpace(root)) continue;
                    try
                    {
                        var fr = Path.GetFullPath(root);
                        if (full.StartsWith(fr, StringComparison.OrdinalIgnoreCase))
                            return fr;
                    }
                    catch { /* ignore */ }
                }
            }
        }
        foreach (var p in projs)
        {
            if (string.IsNullOrWhiteSpace(p) || !File.Exists(p)) continue;
            var root = Path.GetDirectoryName(p);
            if (!string.IsNullOrWhiteSpace(root))
                return Path.GetFullPath(root);
        }
        return info.SolutionDirectory;
    }

    static string Relativo(string solutionDir, string full)
    {
        try
        {
            var root = Path.GetFullPath(solutionDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            var f = Path.GetFullPath(full);
            if (f.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return f.Substring(root.Length).Replace('\\', '/');
        }
        catch { /* ignore */ }
        return Path.GetFileName(full);
    }

    static IEnumerable<string> EnumeraSorgenti(string root)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            string[] files;
            try { files = Directory.GetFiles(dir); }
            catch { continue; }
            foreach (var f in files)
                yield return f;
            string[] subs;
            try { subs = Directory.GetDirectories(dir); }
            catch { continue; }
            foreach (var sub in subs)
            {
                var name = Path.GetFileName(sub) ?? "";
                if (CartelleSkip.Any(s => s.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    continue;
                stack.Push(sub);
            }
        }
    }
}
