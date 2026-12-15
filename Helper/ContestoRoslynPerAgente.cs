using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AnalysisLayerAI.Analysis;
using AnalysisLayerAI.Roslyn;
using ChatLayerAI.Prompt;

namespace CodeMasterAI.Helper;

/// <summary>
/// Localizza l'errore con filesystem + Roslyn già caricato, con ripiego Adhoc
/// e prepara l'evidenza da passare all'agente LLM.
/// </summary>
public static class ContestoRoslynPerAgente
{
    public sealed class Esito
    {
        public string TestoPerLlm { get; set; } = "";
        public string RiepilogoLog { get; set; } = "";
        public IReadOnlyList<string> FileScelti { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string> Simboli { get; set; } = Array.Empty<string>();
        public bool RoslynDisponibile { get; set; }
        public bool VuoleCodice { get; set; }
    }

    /// <summary>
    /// MSBuild serve solo per localizzare codice (CodeQuestionProcedure).
    /// Panoramica / audit / domande senza evidenza codice usano indice soft + tool FS.
    /// </summary>
    public static bool RichiedeWorkspaceMsBuild(string? domanda)
    {
        if (string.IsNullOrWhiteSpace(domanda))
            return false;
        if (PromptComposer.VuolePanoramicaSolution(domanda))
            return false;
        if (PromptComposer.VuoleAuditEsplorativo(domanda))
            return false;
        // Grafico/diagramma: inventario locale + Mermaid, senza MSBuild/Adhoc.
        if (PromptComposer.VuoleDiagrammaOGrafico(domanda)
            && !PromptComposer.VuoleCorrezione(domanda)
            && !PromptComposer.VuoleModificaCodice(domanda))
            return false;
        return PromptComposer.VuoleEvidenzaCodice(domanda);
    }

    public static Esito Costruisci(
        SolutionInfo? info,
        string? domanda,
        IReadOnlyList<string>? allegati,
        CancellationToken ct = default)
        => CostruisciAsync(info, domanda, allegati, roslyn: null, status: null, ct)
            .GetAwaiter()
            .GetResult();

    public static async Task<Esito> CostruisciAsync(
        SolutionInfo? info,
        string? domanda,
        IReadOnlyList<string>? allegati,
        SolutionWorkspaceHost? roslyn = null,
        Action<string>? status = null,
        CancellationToken ct = default)
    {
        var vuoleCodice = PromptComposer.VuoleEvidenzaCodice(domanda);
        var auditEsplorativo = PromptComposer.VuoleAuditEsplorativo(domanda);
        var panoramica = PromptComposer.VuolePanoramicaSolution(domanda);
        var vuoleDiagramma = PromptComposer.VuoleDiagrammaOGrafico(domanda)
                             && !PromptComposer.VuoleCorrezione(domanda)
                             && !PromptComposer.VuoleModificaCodice(domanda);
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
        {
            return new Esito
            {
                RiepilogoLog = "Nessuna solution aperta — contesto vuoto",
                VuoleCodice = vuoleCodice || panoramica || vuoleDiagramma
            };
        }

        // Grafico/diagramma o panoramica / senza evidenza codice: inventario + Mermaid FATTO.
        // Evita CodeQuestion «0 file → brief esplorativo» che toglieva il fence Mermaid.
        if (panoramica || vuoleDiagramma || !vuoleCodice)
        {
            status?.Invoke(panoramica
                ? "Panoramica solution (Explorer): mappa progetti…"
                : vuoleDiagramma
                    ? "Preparo il diagramma Mermaid dalla solution…"
                    : "Contesto Explorer: mappa solution aperta…");
            return new Esito
            {
                TestoPerLlm = BriefExplorer(info, domanda, panoramica || vuoleDiagramma, roslyn),
                RiepilogoLog = panoramica
                    ? "Panoramica solution: mappa progetti e sorgenti Roslyn"
                    : vuoleDiagramma
                        ? "Diagramma Mermaid: inventario locale (fence pronto)"
                        : "Turno su Explorer: sorgenti individuate da Roslyn",
                RoslynDisponibile = roslyn?.Solution != null,
                VuoleCodice = true
            };
        }

        // Audit senza stack: niente localizzazione «errore» (evita messaggio vuoto che blocca l’agente).
        if (auditEsplorativo)
        {
            status?.Invoke("Modalità esplorativa (audit / trova errori): brief tool, niente localizzazione stack…");
            return new Esito
            {
                TestoPerLlm = BriefEsplorativo(info, domanda, roslyn),
                RiepilogoLog = "Audit esplorativo: sorgenti Roslyn e tool di lettura",
                VuoleCodice = true
            };
        }

        var focus = new List<string>();
        if (allegati != null)
            focus.AddRange(allegati.Where(a => !string.IsNullOrWhiteSpace(a)));

        SolutionWorkspaceHost? hostCreato = null;
        try
        {
            status?.Invoke("Cerco nei sorgenti (filesystem + Roslyn della solution)…");

            var host = roslyn;
            // Riusa il workspace completo già caricato; Adhoc è il ripiego quando MSBuild non è disponibile.
            if (host?.Solution == null)
            {
                hostCreato = new SolutionWorkspaceHost();
                await hostCreato.LoadFilesystemAdhocAsync(info.SolutionDirectory, ct)
                    .ConfigureAwait(false);
                host = hostCreato;
                foreach (var line in host.LoadErrors)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        status?.Invoke(line);
                }
            }

            var esito = await CodeQuestionProcedure.EseguiAsync(
                    host,
                    index: null,
                    domanda ?? "",
                    stackTrace: null,
                    info.SolutionDirectory,
                    focus,
                    info.ProjectPaths,
                    ct)
                .ConfigureAwait(false);

            status?.Invoke(esito.RiepilogoLog);

            var perAgente = esito.MessaggioAgent;
            var localizzazioneVuota = esito.Files.Count == 0
                || string.IsNullOrWhiteSpace(perAgente)
                || perAgente.Contains("Nessun file individuato", StringComparison.Ordinal)
                || perAgente.Contains("Nessun file precaricato", StringComparison.Ordinal);

            if (localizzazioneVuota)
            {
                // Senza hit: non passare il testo «per questo errore» — spingi l’esplorazione con tool.
                perAgente = BriefEsplorativo(info, domanda, host);
            }
            else if (!string.IsNullOrWhiteSpace(perAgente))
            {
                perAgente = perAgente.TrimEnd()
                    + "\n\n## Cosa fare (agente)\n"
                    + "Rispondi in italiano. Analizza l'evidenza sopra e spiega la causa (fatti dal codice).\n"
                    + "Le modifiche vanno proposte e confermate dall'utente: non applicarle da solo.\n"
                    + AnalysisLayerAI.Text.PatchFormat.IstruzioniPrompt;
            }

            var fileScelti = esito.Files.Select(f => f.Path).ToList();
            if (!localizzazioneVuota && !string.IsNullOrWhiteSpace(perAgente))
            {
                var stile = ControlloStileRoslyn.FormatoPerPrompt(
                    ControlloStileRoslyn.AnalizzaFile(fileScelti, maxFile: 6));
                if (!string.IsNullOrWhiteSpace(stile))
                    perAgente = perAgente.TrimEnd() + "\n\n" + stile;
            }

            return new Esito
            {
                TestoPerLlm = perAgente,
                RiepilogoLog = localizzazioneVuota
                    ? esito.RiepilogoLog + " → brief esplorativo (0 file)"
                    : esito.RiepilogoLog,
                FileScelti = fileScelti,
                Simboli = esito.Simboli,
                RoslynDisponibile = esito.RoslynDisponibile,
                VuoleCodice = true
            };
        }
        catch (Exception ex)
        {
            return new Esito
            {
                RiepilogoLog = "Localizzazione fallita — " + ex.Message,
                TestoPerLlm = BriefEsplorativo(info, domanda, roslyn)
                    + "\n\n(Nota host: localizzazione fallita — " + ex.Message + ")",
                VuoleCodice = true
            };
        }
        finally
        {
            if (hostCreato != null)
            {
                try { await hostCreato.DisposeAsync().ConfigureAwait(false); }
                catch { /* ignore */ }
            }
        }
    }

    /// <summary>
    /// Contesto base: ogni domanda parla della solution aperta in Explorer.
    /// Usa ContestoSolutionSessione (niente Elenca a freddo).
    /// </summary>
    static string BriefExplorer(SolutionInfo info, string? domanda, bool panoramica, SolutionWorkspaceHost? roslyn)
    {
        var bundle = ContestoSolutionSessione.ProvaGet(info)
                     ?? ContestoSolutionSessione.AssicuraAsync(info).GetAwaiter().GetResult();
        var progetti = AssicuraElencoProgetti(info);
        var sb = new StringBuilder();
        sb.AppendLine("# Solution aperta in CodeMasterAI (Explorer)");
        sb.AppendLine();
        sb.AppendLine(
            "Soggetto della domanda = questa solution già caricata nell'IDE. "
            + "Non chiedere all'utente di allegare, incollare o caricare solution/documenti/immagini.");
        sb.AppendLine("Lingua: rispondi SEMPRE in italiano. Non scrivere pensieri o narrazione tool in inglese "
                      + "(niente «I'll analyze…», «let me check…»).");
        sb.AppendLine(
            "Modifiche: solo proposte in formato @@@; l'utente deve confermare in chat prima di qualsiasi scrittura. "
            + "Non applicare e non dire «ho modificato» senza conferma.");
        sb.AppendLine("Nome: " + (string.IsNullOrWhiteSpace(info.SolutionName) ? "(sconosciuto)" : info.SolutionName.Trim()));
        sb.AppendLine("Root: " + info.SolutionDirectory);
        sb.AppendLine();
        sb.AppendLine("## Domanda utente");
        sb.AppendLine(string.IsNullOrWhiteSpace(domanda) ? "(vuota)" : domanda.Trim());
        sb.AppendLine();

        if (bundle != null && !string.IsNullOrWhiteSpace(bundle.MappaCompatta))
            sb.AppendLine(bundle.MappaCompatta);
        else
            sb.AppendLine(PromptComposer.MappaCompatta(info.SolutionDirectory, progetti, maxElenco: 48));
        sb.AppendLine();

        if (bundle != null)
        {
            var inv = ContestoSolutionSessione.InventarioPerTurno(bundle, domanda, maxProj: 48);
            if (!string.IsNullOrWhiteSpace(inv))
            {
                sb.AppendLine(inv);
                sb.AppendLine();
            }
            if (!string.IsNullOrWhiteSpace(bundle.RiepilogoIndice))
            {
                var riep = bundle.RiepilogoIndice;
                if (!panoramica && riep.Length > 2800)
                    riep = riep.Substring(0, 2800) + "…";
                sb.AppendLine(riep);
                sb.AppendLine();
            }
        }

        // Panoramica: niente elenco 80 sorgenti (rumore). Altrimenti elenco limitato.
        if (!panoramica)
        {
            sb.AppendLine(ElencoSorgentiExplorer(info, roslyn));
            sb.AppendLine();
        }

        sb.AppendLine("## Cosa fare (agente)");
        if (panoramica || PromptComposer.VuoleDiagrammaOGrafico(domanda))
        {
            sb.AppendLine(
                "Usa inventario e indice come FATTO. Non rileggere tutti i .csproj. "
                + "Verifica al più 1–2 entry point con i tool, poi rispondi strutturato.");
            sb.AppendLine(
                "Se la mappa è vuota, cerca *.csproj/*.vbproj sotto la Root — non dire che non c'è solution.");
            if (PromptComposer.VuoleDiagrammaOGrafico(domanda))
            {
                sb.AppendLine(
                    "GRAFICO OBBLIGATORIO: se sopra c'è ## Mermaid (FATTO), nella risposta copia "
                    + "subito quel fence ```mermaid … ``` così com'è (una riga di contesto in italiano, poi il fence). "
                    + "Niente altri tool prima del grafico. Non sostituire con sola descrizione testuale.");
                if (ModalitaLavoroPolicy.LinguaggioSemplice(ModalitaLavoroPolicy.Attuale())
                    || InventarioProgettiSolution.DomandaVuoleModuliGestionali(domanda))
                {
                    sb.AppendLine(
                        "Se chiede moduli / gestioni / relazioni tra moduli: solo Gestione clienti/"
                        + "fornitori/tesserati/…; relazioni tra moduli, niente classi/metodi nel diagramma.");
                }
            }
        }
        else
        {
            sb.AppendLine(
                "Rispondi rispetto a questa solution. I file da leggere sono nell'elenco sorgenti: aprili con read_file usando quel percorso.");
            sb.AppendLine(
                "Per simboli usa go_to_definition, poi search_text mirato (niente query generiche tipo 'class' su tutta la Root).");
        }

        sb.AppendLine("Non inventare file e non dichiarare assente un sorgente che è nell'elenco.");
        sb.AppendLine(
            "Non chiedere all'utente il permesso di cercare i file: la solution è già aperta e la ricerca la fai tu.");
        sb.AppendLine(
            "Il percorso è relativo alla Root. Non anteporre di nuovo il nome della cartella del progetto.");
        sb.AppendLine("Non chiedere materiale da allegare. Risposta finale solo in italiano.");
        sb.AppendLine(
            "Codice: fence con tag del linguaggio del file (csharp, vb, typescript, python, java, …); "
            + "indentazione come nel file (su .NET VS: TAB).");
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Se ProjectPaths è vuoto (es. .slnx parziale), recupera i .csproj/.vbproj sotto la root.
    /// </summary>
    static IReadOnlyList<string> AssicuraElencoProgetti(SolutionInfo info)
    {
        if (info.ProjectPaths is { Count: > 0 })
            return info.ProjectPaths;
        var root = info.SolutionDirectory;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return Array.Empty<string>();
        try
        {
            return FileSorgente.ElencaProgettiVs(root);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Contesto per audit senza stack: domanda + mappa progetti + ordine di usare i tool.
    /// </summary>
    static string BriefEsplorativo(SolutionInfo info, string? domanda, SolutionWorkspaceHost? roslyn)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Modalità esplorativa (audit / trova errori)");
        sb.AppendLine();
        var progetti = AssicuraElencoProgetti(info);
        sb.AppendLine(
            "Soggetto = solution già aperta in Explorer. Non chiedere stack/allegati se puoi esplorare con i tool.");
        sb.AppendLine("Lingua: rispondi SEMPRE in italiano (niente narrazione tool in inglese).");
        sb.AppendLine(
            "Modifiche: solo proposte @@@; attendi conferma utente. Non scrivere sui file da solo.");
        sb.AppendLine("Nome: " + (string.IsNullOrWhiteSpace(info.SolutionName) ? "(sconosciuto)" : info.SolutionName.Trim()));
        sb.AppendLine("Root: " + info.SolutionDirectory);
        sb.AppendLine();
        sb.AppendLine("## Domanda utente");
        sb.AppendLine(string.IsNullOrWhiteSpace(domanda) ? "(vuota)" : domanda.Trim());
        sb.AppendLine();
        var bundle = ContestoSolutionSessione.ProvaGet(info)
                     ?? ContestoSolutionSessione.AssicuraAsync(info).GetAwaiter().GetResult();
        if (bundle != null && !string.IsNullOrWhiteSpace(bundle.MappaCompatta))
            sb.AppendLine(bundle.MappaCompatta);
        else
            sb.AppendLine(PromptComposer.MappaCompatta(info.SolutionDirectory, progetti, maxElenco: 48));
        sb.AppendLine();
        if (bundle != null)
        {
            var inv = ContestoSolutionSessione.InventarioPerTurno(bundle, domanda, maxProj: 48);
            if (!string.IsNullOrWhiteSpace(inv))
            {
                sb.AppendLine(inv);
                sb.AppendLine();
            }
        }
        sb.AppendLine(ElencoSorgentiExplorer(info, roslyn));
        sb.AppendLine();
        sb.AppendLine("## Cosa fare (agente)");
        if (PromptComposer.VuoleDiagrammaOGrafico(domanda))
        {
            sb.AppendLine(
                "GRAFICO OBBLIGATORIO: se sopra c'è ## Mermaid (FATTO), copia subito il fence ```mermaid "
                + "nella risposta (una riga in italiano + fence). Niente tool prima del grafico.");
        }
        sb.AppendLine(
            "Comportati come un programmatore: esplora la solution con i tool, non chiedere stack trace all'utente.");
        sb.AppendLine(
            "Non dichiarare assente un file presente nell'elenco e non chiedere il permesso di cercarlo.");
        sb.AppendLine(
            "Usa subito search_text / read_file / go_to_definition (pattern sospetti, TODO/FIXME, catch vuoti, NullReference tipici, path critici).");
        sb.AppendLine("Riporta fatti con path:riga. Se proponi una correzione usa SOLO il formato wire e chiedi conferma:");
        sb.AppendLine(AnalysisLayerAI.Text.PatchFormat.IstruzioniPrompt);
        return sb.ToString().TrimEnd();
    }

    /// <summary>Elenco dei sorgenti che l'Explorer già mostra, da Roslyn oppure dal disco del progetto.</summary>
    static string ElencoSorgentiExplorer(SolutionInfo info, SolutionWorkspaceHost? roslyn)
    {
        var percorsi = new List<string>();
        var solution = roslyn?.Solution;
        if (solution != null)
        {
            foreach (var progetto in solution.Projects)
            {
                foreach (var documento in progetto.Documents)
                {
                    if (!string.IsNullOrWhiteSpace(documento.FilePath))
                        percorsi.Add(documento.FilePath!);
                }
            }
        }

        if (percorsi.Count == 0)
        {
            foreach (var progetto in AssicuraElencoProgetti(info))
            {
                var cartella = Path.GetDirectoryName(progetto);
                if (string.IsNullOrWhiteSpace(cartella))
                    continue;
                percorsi.AddRange(FileSorgente.ElencaSe(cartella, ESorgenteProgetto, 200));
            }
        }

        var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var interni = new List<string>();
        foreach (var pieno in percorsi)
        {
            if (!visti.Add(pieno))
                continue;
            string relativo;
            try { relativo = Path.GetRelativePath(info.SolutionDirectory, pieno); }
            catch { relativo = Path.GetFileName(pieno); }
            if (relativo.StartsWith("..", StringComparison.Ordinal))
                continue;
            interni.Add(relativo);
        }

        interni.Sort(StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder();
        sb.AppendLine("## Sorgenti nell'Explorer");
        if (interni.Count == 0)
        {
            sb.AppendLine("(nessun sorgente letto da Roslyn o dalla cartella dei progetti)");
            return sb.ToString().TrimEnd();
        }

        const int massimo = 80;
        var mostrati = interni.Count <= massimo ? interni : interni.GetRange(0, massimo);
        foreach (var relativo in mostrati)
            sb.AppendLine("- " + relativo);
        if (interni.Count > massimo)
            sb.AppendLine("- … altri " + (interni.Count - massimo) + " file nella stessa solution");
        sb.AppendLine("Questi file esistono. Il percorso da usare è quello scritto qui, relativo alla Root.");
        return sb.ToString().TrimEnd();
    }

    static bool ESorgenteProgetto(string percorso) =>
        FileSorgente.ESorgenteApplicativo(percorso);
}
