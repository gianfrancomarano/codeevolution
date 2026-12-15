using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AgentAiHelper.Models;

namespace CodeMasterAI.Helper;

public enum ManualeGenerazioneMotivo
{
    /// <summary>Bottone o apertura soluzione: rilettura completa per modifiche esterne.</summary>
    AggiornamentoCompleto,
    /// <summary>Richiesta esplicita in chat di aggiornare il manuale.</summary>
    RichiestaChat,
    /// <summary>Chiusura step giornaliero: integra il lavoro della sessione nel manuale.</summary>
    ChiudiStepGiornaliero
}

public sealed class EsitoManualeSoluzione
{
    public bool Ok { get; set; }
    public string Path { get; set; } = "";
    public string Markdown { get; set; } = "";
}

public static class SolutionManualService
{
    private static readonly int NessunTetto = int.MaxValue / 4;

    public static string PromptPerMotivo(ManualeGenerazioneMotivo motivo)
    {
        var baseSezioni = string.Join("\n", new[]
        {
            "Scrivi SOLO .cmai/PROGETTO.md in Markdown italiano, compatto (niente enciclopedia).",
            "Sezioni obbligatorie (titoli esatti):",
            "## Meta",
            "  (data ultimo sync + 1 riga esito)",
            "## Identità",
            "  (nome, tipo host/web/lib/tool, TFM, portable vs installabile se noto)",
            "## Struttura",
            "  (sotto-cartelle e .sln / entry point, poche righe)",
            "## Dipendenze",
            "  (librerie/path rilevanti dallo scan, senza copiare regole esterne)",
            "## Storage / config",
            "  (.db host, sezioni config note, eccezioni — niente segreti)",
            "## Decisioni attive",
            "  (bullet locali)",
            "## Debito / WIP",
            "## Path caldi",
            "  (5–15 file chiave di QUESTA soluzione)",
            "",
            "Regole (come mappa di stato di progetto, non system prompt):",
            "- solo evidenza dallo scan; non inventare file; se incerto «Ipotesi:»;",
            "- se il codice reale e il MD discordano, aggiorna il MD (il codice vince);",
            "- niente elenco di altri prodotti; niente chiavi/password/URL riservati;",
            "- compatto; solo Markdown completo (non un diff / non patch)."
        });

        switch (motivo)
        {
            case ManualeGenerazioneMotivo.ChiudiStepGiornaliero:
                return string.Join("\n", new[]
                {
                    "Sei CodeMasterAI (analisi/controllo). L'utente chiude lo STEP GIORNALIERO.",
                    "Riscrivi .cmai/PROGETTO.md dallo scan e dalla chat di oggi, senza perdere decisioni ancora valide.",
                    "",
                    baseSezioni,
                    "",
                    "In Meta o Debito/WIP aggiungi una riga sullo step: data, esiti, punti aperti."
                });
            case ManualeGenerazioneMotivo.RichiestaChat:
                return string.Join("\n", new[]
                {
                    "Sei CodeMasterAI (analisi/controllo). Aggiorna .cmai/PROGETTO.md allineato allo scan e al contesto chat.",
                    "Mantieni le decisioni ancora valide; aggiorna Meta e Path caldi.",
                    "",
                    baseSezioni
                });
            default:
                return string.Join("\n", new[]
                {
                    "Sei CodeMasterAI (analisi/controllo). Hai lo scan della soluzione.",
                    "Scrivi/aggiorna .cmai/PROGETTO.md: mappa di stato compatta per non disperdere le chat future.",
                    "Se esiste un PROGETTO.md precedente, aggiornalo rispetto alle modifiche rilevate.",
                    "",
                    baseSezioni
                });
        }
    }

    public static string CostruisciScanPerManuale(
        SolutionInfo info,
        IProgress<(int Pct, string Msg)>? progress = null,
        CancellationToken ct = default)
    {
        void Rep(int pct, string msg) => progress?.Report((pct, msg));
        var sb = new StringBuilder();
        Rep(2, "Metadati soluzione…");
        sb.AppendLine("### Metadati soluzione");
        sb.AppendLine("Path: " + info.SolutionPath);
        sb.AppendLine("Directory: " + info.SolutionDirectory);
        sb.AppendLine("Nome: " + info.SolutionName);
        sb.AppendLine();
        sb.AppendLine("### Profilo stack");
        sb.AppendLine(SolutionChatContext.AnalizzaProfiloStack(info));
        sb.AppendLine();
        sb.AppendLine("### Progetti");
        foreach (var p in info.ProjectPaths)
            sb.AppendLine("- " + p);

        Rep(8, "Elenco sorgenti…");
        ct.ThrowIfCancellationRequested();
        var files = FileSorgente.Elenca(info.SolutionDirectory, NessunTetto);
        sb.AppendLine();
        sb.AppendLine("### Mappa file (" + files.Count + ")");
        AppendMappa(sb, info.SolutionDirectory, files);

        Rep(12, "Indice tipi…");
        try
        {
            var indice = IndiceSimboli.Costruisci(files, ct);
            sb.AppendLine();
            sb.AppendLine("### Indice tipi");
            sb.AppendLine(indice.RiepilogoTipi(info.SolutionDirectory, NessunTetto));
        }
        catch
        {
            sb.AppendLine();
            sb.AppendLine("### Indice tipi");
            sb.AppendLine("(non disponibile)");
        }

        var precedente = SolutionManualStore.TryLoad(info);
        if (!string.IsNullOrWhiteSpace(precedente))
        {
            sb.AppendLine();
            sb.AppendLine("### PROGETTO.md precedente da aggiornare");
            sb.AppendLine(precedente!);
        }

        sb.AppendLine();
        sb.AppendLine("### Corpi sorgente");
        var campioni = CampionaFile(files, NessunTetto).ToList();
        var totCorpi = Math.Max(1, campioni.Count);
        var n = 0;
        var lastPct = -1;
        for (var i = 0; i < campioni.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var path = campioni[i];
            if (!File.Exists(path) || SecretRedactor.EFileSensibile(path))
                continue;
            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch
            {
                continue;
            }
            sb.Append("\n### File: ").Append(Relativo(info.SolutionDirectory, path))
                .Append("\n```\n").Append(text).Append("\n```\n");
            n++;
            // Scan locale: 15% → 70%
            var pct = 15 + ((i + 1) * 55) / totCorpi;
            if (pct != lastPct)
            {
                lastPct = pct;
                Rep(pct, "Lettura sorgenti " + (i + 1) + "/" + totCorpi);
            }
        }
        sb.AppendLine();
        sb.AppendLine("### Fine scan (" + n + " file con corpo)");
        Rep(70, "Scan completato (" + n + " file)");
        return sb.ToString();
    }

    public static async Task<EsitoManualeSoluzione> GeneraESalvaAsync(
        SolutionInfo info,
        ManualeGenerazioneMotivo motivo,
        IProgress<(int Pct, string Msg)>? progress,
        CancellationToken cancellationToken,
        IList<ComunicazioneConsultaAi>? storicoChat = null,
        string? domandaUtente = null)
    {
        if (info == null)
            throw new ArgumentNullException(nameof(info));
        _ = progress;
        _ = cancellationToken;
        _ = storicoChat;
        _ = domandaUtente;
        _ = motivo;
        await Task.CompletedTask.ConfigureAwait(false);
        throw new InvalidOperationException(
            "Generazione PROJETTO.md non disponibile: agente in rifacimento.");
    }

    private static void AppendMappa(StringBuilder sb, string radice, List<string> files)
    {
        foreach (var f in files)
        {
            var rel = Relativo(radice, f).Replace('\\', '/');
            sb.Append("- ").Append(rel).Append('\n');
        }
    }

    private static string Relativo(string radice, string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetFullPath(radice);
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return full.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch { /* resta assoluto */ }
        return path;
    }

    private static bool SembraErroreConfig(string testo)
    {
        var t = testo.TrimStart();
        if (t.StartsWith("Configurazione", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.IndexOf("chiave API", StringComparison.OrdinalIgnoreCase) >= 0 && t.Length < 800)
            return true;
        if (t.IndexOf("Configura un servizio AI", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        return false;
    }

    private static IEnumerable<string> CampionaFile(IReadOnlyList<string> files, int max)
    {
        return files
            .Where(f =>
            {
                var ext = Path.GetExtension(f);
                return ext.Equals(".cs", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".xaml", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".vb", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".fs", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".js", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".ts", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".tsx", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".py", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".java", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".go", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".rs", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".razor", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".cshtml", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".csproj", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".json", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".md", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".config", StringComparison.OrdinalIgnoreCase);
            })
            .OrderBy(Score)
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Take(max);
    }

    private static int Score(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (name.Equals("Program", StringComparison.OrdinalIgnoreCase)) return 0;
        if (name.Equals("App", StringComparison.OrdinalIgnoreCase)) return 1;
        if (name.Equals("main", StringComparison.OrdinalIgnoreCase)) return 1;
        if (name.Equals("Startup", StringComparison.OrdinalIgnoreCase)) return 2;
        if (name.Equals("MainWindow", StringComparison.OrdinalIgnoreCase)) return 3;
        if (name.Equals("README", StringComparison.OrdinalIgnoreCase)) return 4;
        if (name.Equals("index", StringComparison.OrdinalIgnoreCase)) return 4;
        if (path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("package.json", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("Cargo.toml", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("go.mod", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("pyproject.toml", StringComparison.OrdinalIgnoreCase))
            return 5;
        return 10;
    }
}
