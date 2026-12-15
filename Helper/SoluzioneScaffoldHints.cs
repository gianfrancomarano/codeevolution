using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CodeMasterAI.Helper;

/// <summary>
/// Hint strutturali per creare UI/codice assente (path, linguaggio, entry) — testo per il modello.
/// </summary>
public static class SoluzioneScaffoldHints
{
    public static string Costruisci(SolutionInfo info, IList<string>? focusPercorsi = null)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return "Scaffold: solution assente — non creare file.";

        var projPath = ScegliProgetto(info, focusPercorsi);
        var rootProj = string.IsNullOrWhiteSpace(projPath)
            ? info.SolutionDirectory
            : (Path.GetDirectoryName(projPath) ?? info.SolutionDirectory);
        string rootRel;
        try
        {
            var fullRoot = Path.GetFullPath(rootProj);
            var fullSol = Path.GetFullPath(info.SolutionDirectory);
            rootRel = fullRoot.StartsWith(fullSol, StringComparison.OrdinalIgnoreCase)
                ? fullRoot.Substring(fullSol.Length).TrimStart('\\', '/').Replace('\\', '/')
                : Path.GetFileName(fullRoot);
            if (string.IsNullOrWhiteSpace(rootRel))
                rootRel = ".";
        }
        catch
        {
            rootRel = ".";
        }

        var xml = "";
        try
        {
            if (!string.IsNullOrWhiteSpace(projPath) && File.Exists(projPath))
                xml = File.ReadAllText(projPath);
        }
        catch { /* ignore */ }

        var lang = RilevaLinguaggio(projPath, rootProj);
        var ui = RilevaUi(xml, rootProj, focusPercorsi);
        var sdk = xml.IndexOf("Sdk=", StringComparison.OrdinalIgnoreCase) >= 0;
        var tfm = RilevaTfm(xml);
        var haTema = Directory.Exists(Path.Combine(rootProj, "Theme"));
        var entryFull = TrovaUiAvvioOSimili(rootProj);
        var entryNomi = entryFull
            .Select(f => RelativoA(info.SolutionDirectory, f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();
        var haCanonico = entryFull.Any(f => ENomeCanonicoAvvio(Path.GetFileName(f)));
        var haSimile = entryFull.Count > 0;
        var consiglio = ConsigliaAvvio(ui, lang, rootRel, haCanonico, haSimile, entryNomi, sdk);

        var sb = new StringBuilder();
        sb.AppendLine("## ScaffoldHints (crea file assenti solo se richiesto)");
        sb.AppendLine("UI primaria: " + ui);
        sb.AppendLine("Linguaggio: " + lang);
        sb.AppendLine("TFM: " + (string.IsNullOrWhiteSpace(tfm) ? "(non rilevato)" : tfm));
        sb.AppendLine("Progetto Sdk-style: " + (sdk ? "sì" : "no (eventuale Compile/Page Include nel .proj)"));
        sb.AppendLine("Root progetto target (rel. solution): " + rootRel + "/");
        if (!string.IsNullOrWhiteSpace(projPath))
            sb.AppendLine("File progetto: " + Path.GetFileName(projPath));
        sb.AppendLine("Tema locale: " + (haTema ? "cartella Theme — usare le chiavi Theme.* nel markup" : "assente — Window/Form standard"));
        sb.AppendLine("UI avvio/simili trovate: "
                      + (entryNomi.Count == 0 ? "(nessuna)" : string.Join(", ", entryNomi)));
        sb.AppendLine("OBBLIGO: in analisi/debug/creazione/ottimizzazione usa SOLO linguaggio+UI sopra.");
        sb.AppendLine("VIETATO inventare altro stack (es. Form1/WinForms se UI=WPF; MainWindow se UI=WinForms;");
        sb.AppendLine("  .cs in repo solo Python/TS; .py in solution solo C# WPF senza Python).");
        sb.AppendLine("Utente non programmatore: NON chiedere C# vs Python / Form vs Window — scegli tu dal profilo.");
        sb.AppendLine(consiglio);
        sb.AppendLine("Regola path: crea sotto la root progetto sopra, non sotto la sola cartella .sln se diversa.");
        sb.AppendLine("VIETATO ripetere il nome cartella progetto nel path (es. se root=WpfApp1/ → FILE: Cliente.cs, NON WpfApp1/Cliente.cs).");
        sb.AppendLine("ORDINE CREATE: un colpo — piano breve + @@@ codice completo nuovi file + patch esistenti; una sola conferma host (niente nomi/scheletro separati).");
        sb.AppendLine("Gate host: rifiuta nuovo MainWindow/Form1 se avvio già c’è; rifiuta stack UI sbagliato; rifiuta replace totali UI.");
        var istruzioni = PromptUtenteStore.Carica(info);
        if (!string.IsNullOrWhiteSpace(istruzioni))
            sb.AppendLine("Convenzioni progetto (.cmai/istruzioni.md): CARICATE — vincolanti per creazione/modifica (cartelle, suffissi, Theme, storage).");
        else
            sb.AppendLine("Convenzioni progetto (.cmai/istruzioni.md): assenti — segui Specchio + ScaffoldHints.");
        var specchio = SoluzioneSpecchioStrutturale.Costruisci(info, focusPercorsi, ui, lang);
        if (!string.IsNullOrWhiteSpace(specchio))
        {
            sb.AppendLine();
            sb.AppendLine(specchio);
        }
        return sb.ToString().TrimEnd();
    }

    private static bool ENomeCanonicoAvvio(string? nomeFile)
    {
        if (string.IsNullOrWhiteSpace(nomeFile))
            return false;
        var n = nomeFile.Trim();
        return string.Equals(n, "MainWindow.xaml", StringComparison.OrdinalIgnoreCase)
               || string.Equals(n, "MainWindow.xaml.cs", StringComparison.OrdinalIgnoreCase)
               || string.Equals(n, "MainWindow.xaml.vb", StringComparison.OrdinalIgnoreCase)
               || string.Equals(n, "Form1.cs", StringComparison.OrdinalIgnoreCase)
               || string.Equals(n, "Form1.vb", StringComparison.OrdinalIgnoreCase)
               || string.Equals(n, "Form1.Designer.cs", StringComparison.OrdinalIgnoreCase)
               || string.Equals(n, "Form1.Designer.vb", StringComparison.OrdinalIgnoreCase)
               || string.Equals(n, "MainForm.cs", StringComparison.OrdinalIgnoreCase)
               || string.Equals(n, "MainForm.vb", StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> TrovaUiAvvioOSimili(string rootProj)
    {
        var trovati = new List<string>();
        if (string.IsNullOrWhiteSpace(rootProj) || !Directory.Exists(rootProj))
            return trovati;
        var nomi = new[]
        {
            "MainWindow.xaml", "MainWindow.xaml.cs", "MainWindow.xaml.vb",
            "Form1.cs", "Form1.vb", "Form1.Designer.cs", "Form1.Designer.vb",
            "MainForm.cs", "MainForm.vb", "MainForm.Designer.cs", "MainForm.Designer.vb"
        };
        try
        {
            foreach (var file in FileSorgente.ElencaSe(rootProj, file =>
            {
                var name = Path.GetFileName(file);
                return nomi.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            }))
                trovati.Add(file);
        }
        catch { /* ignore */ }
        return trovati;
    }

    private static string RelativoA(string solutionDir, string full)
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

    private static string ScegliProgetto(SolutionInfo info, IList<string>? focus)
    {
        var projs = info.ProjectPaths ?? new List<string>();
        if (focus != null)
        {
            foreach (var f in focus)
            {
                if (string.IsNullOrWhiteSpace(f))
                    continue;
                string full;
                try { full = Path.GetFullPath(f.Trim()); }
                catch { continue; }
                if (File.Exists(full)
                    && (full.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                        || full.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase)))
                    return full;
                var dir = Directory.Exists(full) ? full : Path.GetDirectoryName(full);
                if (string.IsNullOrWhiteSpace(dir))
                    continue;
                foreach (var p in projs)
                {
                    if (string.IsNullOrWhiteSpace(p) || !File.Exists(p))
                        continue;
                    var root = Path.GetDirectoryName(p);
                    if (string.IsNullOrWhiteSpace(root))
                        continue;
                    try
                    {
                        var fr = Path.GetFullPath(root);
                        if (full.StartsWith(fr, StringComparison.OrdinalIgnoreCase)
                            || dir.StartsWith(fr, StringComparison.OrdinalIgnoreCase))
                            return Path.GetFullPath(p);
                    }
                    catch { /* ignore */ }
                }
            }
        }

        string? bestWpf = null;
        string? bestWf = null;
        string? bestAny = null;
        foreach (var p in projs)
        {
            if (string.IsNullOrWhiteSpace(p) || !File.Exists(p))
                continue;
            string x;
            try { x = File.ReadAllText(p); }
            catch { continue; }
            bestAny = bestAny ?? p;
            var isWpf = x.IndexOf("UseWPF", StringComparison.OrdinalIgnoreCase) >= 0
                        || x.IndexOf("PresentationFramework", StringComparison.OrdinalIgnoreCase) >= 0;
            var isWf = x.IndexOf("UseWindowsForms", StringComparison.OrdinalIgnoreCase) >= 0
                       || x.IndexOf("System.Windows.Forms", StringComparison.OrdinalIgnoreCase) >= 0;
            if (isWpf && bestWpf == null)
                bestWpf = p;
            if (isWf && bestWf == null)
                bestWf = p;
        }
        return bestWpf ?? bestWf ?? bestAny ?? "";
    }

    private static string RilevaLinguaggio(string? projPath, string rootProj)
    {
        if (!string.IsNullOrWhiteSpace(projPath))
        {
            if (projPath.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase))
                return "VB.NET";
            if (projPath.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase))
                return "F#";
            if (projPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                return "C#";
        }
        try
        {
            if (File.Exists(Path.Combine(rootProj, "package.json")))
                return "TypeScript/JavaScript";
            if (File.Exists(Path.Combine(rootProj, "pyproject.toml"))
                || File.Exists(Path.Combine(rootProj, "requirements.txt")))
                return "Python";
            if (File.Exists(Path.Combine(rootProj, "go.mod")))
                return "Go";
            if (File.Exists(Path.Combine(rootProj, "Cargo.toml")))
                return "Rust";
            if (!Directory.Exists(rootProj))
                return "C#";
            var cs = Directory.GetFiles(rootProj, "*.cs", SearchOption.TopDirectoryOnly).Length;
            var vb = Directory.GetFiles(rootProj, "*.vb", SearchOption.TopDirectoryOnly).Length;
            var py = Directory.GetFiles(rootProj, "*.py", SearchOption.TopDirectoryOnly).Length;
            var ts = Directory.GetFiles(rootProj, "*.ts", SearchOption.TopDirectoryOnly).Length
                     + Directory.GetFiles(rootProj, "*.tsx", SearchOption.TopDirectoryOnly).Length;
            var js = Directory.GetFiles(rootProj, "*.js", SearchOption.TopDirectoryOnly).Length;
            if (vb > cs && vb >= py && vb >= ts) return "VB.NET";
            if (py > cs && py >= ts && py >= js) return "Python";
            if (ts + js > cs && ts + js >= py) return "TypeScript/JavaScript";
            if (cs > 0) return "C#";
        }
        catch { /* ignore */ }
        return "C#";
    }

    private static string RilevaUi(string xml, string rootProj, IList<string>? focus)
    {
        var fromFocus = SolutionChatContext.RilevaUiDaFile(focus);
        if (!string.IsNullOrWhiteSpace(fromFocus) && fromFocus != "WinForms+WPF")
            return fromFocus;

        var wpf = xml.IndexOf("UseWPF", StringComparison.OrdinalIgnoreCase) >= 0
                  || xml.IndexOf("PresentationFramework", StringComparison.OrdinalIgnoreCase) >= 0;
        var wf = xml.IndexOf("UseWindowsForms", StringComparison.OrdinalIgnoreCase) >= 0
                 || xml.IndexOf("System.Windows.Forms", StringComparison.OrdinalIgnoreCase) >= 0;
        try
        {
            if (Directory.Exists(rootProj)
                && Directory.GetFiles(rootProj, "*.xaml", SearchOption.TopDirectoryOnly).Length > 0)
                wpf = true;
        }
        catch { /* ignore */ }

        if (wpf && wf)
            return "WinForms+WPF";
        if (wpf)
            return "WPF";
        if (wf)
            return "WinForms";
        if (!string.IsNullOrWhiteSpace(fromFocus))
            return fromFocus;
        return "(non determinato — dedurre dai file in contesto)";
    }

    private static string RilevaTfm(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
            return "";
        var markers = new[] { "net481", "net48", "net8.0-windows", "net8.0", "net6.0-windows", "net6.0", "net7.0" };
        foreach (var m in markers)
        {
            if (xml.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0)
                return m;
        }
        return "";
    }

    private static string ConsigliaAvvio(
        string ui,
        string lang,
        string rootRel,
        bool haCanonico,
        bool haSimile,
        List<string> entryNomi,
        bool sdk)
    {
        var pref = rootRel == "." ? "" : rootRel.TrimEnd('/') + "/";
        var vb = lang.IndexOf("VB", StringComparison.OrdinalIgnoreCase) >= 0;
        var codeExt = vb ? ".vb" : ".cs";
        var elenco = entryNomi.Count == 0 ? "" : " Trovati: " + string.Join(", ", entryNomi) + ".";

        if (haCanonico)
        {
            return "ALERT STOP: maschera di avvio già presente (MainWindow/Form1/MainForm)."
                   + elenco
                   + " NON proporre @@@ in questa risposta. Avvisa in italiano semplice, "
                   + "spiega rischi (doppio avvio / sovrascrittura), chiedi: "
                   + "(1) modificare l'esistente, (2) creare con altro nome "
                   + "(es. " + pref + "FinestraAvvio), (3) annullare. "
                   + "Solo dopo la scelta → patch. Gate host blocca nuovo MainWindow/Form1 e replace totali.";
        }

        var avvisoSimili = haSimile
            ? " ATTENZIONE UI simili già in progetto." + elenco
              + " Se la richiesta riguarda una di queste → STOP e chiedi conferma prima dei @@@."
            : "";

        if (ui.IndexOf("WPF", StringComparison.OrdinalIgnoreCase) >= 0
            && ui.IndexOf("WinForms+WPF", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return "Consiglio avvio WPF (VIETATO Form1/WinForms): creare "
                   + pref + "MainWindow.xaml + "
                   + pref + "MainWindow.xaml" + codeExt
                   + "; aggiornare App.xaml StartupUri (o avvio code-behind)."
                   + (sdk ? "" : " Progetto non-SDK: aggiungere Page/Compile nel .proj.")
                   + " Feature UI → Window/DataGrid/dialoghi Window nello stesso linguaggio ("
                   + lang + ")."
                   + avvisoSimili
                   + " Prima dei @@@: elenca i file che creerai e attendi conferma §5.";
        }

        if (ui.IndexOf("WinForms", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            var form = pref + "Form1" + codeExt;
            var designer = pref + "Form1.Designer" + codeExt;
            return "Consiglio avvio WinForms (VIETATO MainWindow.xaml): creare " + form + " (+ " + designer
                   + " se il progetto usa Designer); collegare Application.Run / StartupObject."
                   + (sdk ? "" : " Progetto non-SDK: Compile Include nel .proj.")
                   + " Feature UI → Form/DataGridView/dialoghi Form (" + lang + ")."
                   + avvisoSimili
                   + " Prima dei @@@: elenca i file e attendi conferma §5.";
        }

        if (lang.IndexOf("TypeScript", StringComparison.OrdinalIgnoreCase) >= 0
            || lang.IndexOf("JavaScript", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return "Consiglio web TS/JS: crea/modifica moduli ed eventuali pagine con le estensioni "
                   + "già nel repo (.ts/.tsx/.js); non introdurre WPF/WinForms. "
                   + avvisoSimili
                   + " Prima dei @@@: elenca i file e conferma §5.";
        }
        if (lang.IndexOf("Python", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return "Consiglio Python: crea/modifica .py allineati alla struttura esistente "
                   + "(script/moduli/app); non introdurre desktop .NET. "
                   + avvisoSimili
                   + " Prima dei @@@: elenca i file e conferma §5.";
        }

        return "Consiglio: UI non chiara — segui linguaggio " + lang
               + " e le estensioni già nel progetto; se esiste UI affine → STOP e chiedi conferma. "
               + avvisoSimili
               + " Se WPF senza MainWindow → MainWindow.xaml; se WinForms senza form → Form1"
               + codeExt + ".";
    }
}
