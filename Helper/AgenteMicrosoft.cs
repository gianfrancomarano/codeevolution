using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AgentAiHelper.Chat;
using AgentAiHelper.Models;
using AnalysisLayerAI.Core;
using AnalysisLayerAI.Index;
using AnalysisLayerAI.Roslyn;
using AnalysisLayerAI.Safety;
using AnalysisLayerAI.Tools;
using AnalysisLayerAI.Tools.Builtin;
using AnalysisLayerAI.Workspace;
using ChatLayerAI;
using ChatLayerAI.Llm;
using ChatLayerAI.Prompt;
using Microsoft.Extensions.AI;

namespace CodeMasterAI.Helper;

/// <summary>
/// Collega il contesto WPF al motore e alle regole comuni di ChatLayerAI.
/// Flusso codice: SymbolLocator inietta i file → Agent con tool sola lettura.
/// </summary>
public static class AgenteMicrosoft
{
    /// <summary>Sicurezza anti-overflow API (il SymbolLocator già manda pochi file interi).</summary>
    const int MaxCaratteriPerMessaggio = 200_000;

    /// <summary>Limita il testo dei singoli strumenti; i file lunghi restano consultabili a finestre.</summary>
    const int MaxCaratteriRisultatoTool = 18_000;

    /// <summary>Esegue la panoramica condivisa o interroga il modello con il contesto dell’host WPF.</summary>
    /// <param name="solution">Se presente e la domanda richiede codice → tool search/read/goto attivi.</param>
    public static async Task<string> EseguiAsync(
        ConsultaAiConfig config,
        IReadOnlyList<ChatLlmMessage> messaggi,
        Action<string>? onDelta,
        CancellationToken ct,
        Action<string>? onLog = null,
        SolutionInfo? solution = null,
        string? domandaPerPolicy = null,
        ModalitaLavoro? modalita = null)
    {
        if (config == null)
            throw new ArgumentNullException(nameof(config));
        if (messaggi == null || messaggi.Count == 0)
            return "";

        var ruolo = modalita ?? ModalitaLavoroPolicy.Attuale();
        var workMode = ruolo switch
        {
            ModalitaLavoro.Manutenzione => WorkMode.Manutenzione,
            ModalitaLavoro.Sviluppo => WorkMode.Sviluppo,
            _ => WorkMode.Analisi
        };

        void Log(string s)
        {
            onLog?.Invoke(s);
            AppLogger.Info(s);
        }

        Log("Agente: avvio · modalita=" + ModalitaLavoroPolicy.Etichetta(ruolo)
            + " · provider=" + (config.ProviderType ?? "")
            + " · model=" + (config.ModelId ?? "")
            + " · baseUrl=" + TroncaUrl(config.BaseUrl));
        Log(RiepilogoMessaggiPerLog(messaggi));

        var messaggiConStile = new List<ChatLlmMessage>
        {
            new ChatLlmMessage
            {
                Role = "system",
                Content = PromptSistemaCodeMaster.TestoCompleto(ruolo)
            }
        };
        messaggiConStile.AddRange(messaggi);

        var stimaToken = StimaToken(messaggi);
        if (stimaToken > 900_000)
        {
            Log("Agente: ATTENZIONE contesto stimato ~" + stimaToken
                + " token (rischio HTTP 400 / overflow).");
        }

        // Soggetto = Explorer: con solution aperta i tool di lettura sono sempre disponibili.
        var auditEsplorativo = PromptComposer.VuoleAuditEsplorativo(domandaPerPolicy);
        var panoramica = PromptComposer.VuolePanoramicaSolution(domandaPerPolicy);
        var vuoleCodice = solution != null
                          && !string.IsNullOrWhiteSpace(solution.SolutionDirectory);

        try
        {
            var llm = AiConfigFactory.CreateLlm(config);
            if (panoramica && vuoleCodice && llm is MicrosoftAgentsChatLlm agentePanoramica)
            {
                // Cache sessione: niente secondo Elenca/FormatoMarkdown.
                string? inventario = null;
                string? riepilogoIdx = null;
                string? mappaCached = null;
                try
                {
                    var bundle = ContestoSolutionSessione.ProvaGet(solution)
                                 ?? await ContestoSolutionSessione.AssicuraAsync(solution, ct)
                                     .ConfigureAwait(false);
                    if (bundle != null)
                    {
                        inventario = ContestoSolutionSessione.InventarioPerTurno(
                            bundle, domandaPerPolicy, maxProj: 48);
                        riepilogoIdx = bundle.RiepilogoIndice;
                        mappaCached = bundle.MappaCompatta;
                    }
                }
                catch { /* mappa compatta basta */ }

                return await PanoramicaSolutionAgent.EseguiAsync(
                        agentePanoramica,
                        solution!.SolutionDirectory,
                        solution.ProjectPaths,
                        Log,
                        onDelta,
                        ct,
                        inventarioLocale: inventario,
                        riepilogoIndice: riepilogoIdx,
                        mappaLocale: mappaCached)
                    .ConfigureAwait(false);
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();

            if (vuoleCodice && llm is MicrosoftAgentsChatLlm agents)
            {
                // Il turno ha già caricato MSBuild solo se serve localizzare il codice.
                // Qui si riprova al massimo 8s se quel caricamento è fallito.
                var roslynPronto = HostWorkspaceSession.Roslyn?.Solution != null;
                if (!roslynPronto && ContestoRoslynPerAgente.RichiedeWorkspaceMsBuild(domandaPerPolicy))
                {
                    try
                    {
                        using var ctsWarm = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        ctsWarm.CancelAfter(TimeSpan.FromSeconds(8));
                        await HostWorkspaceSession.AssicuraAsync(solution!, null, ctsWarm.Token)
                            .ConfigureAwait(false);
                    }
                    catch
                    {
                        /* FS/search_text restano disponibili */
                    }
                }

                var tools = CreaToolLettura(
                    solution!,
                    HostWorkspaceSession.Roslyn,
                    HostWorkspaceSession.Corrente?.Index,
                    ct,
                    Log,
                    workMode);
                Log("Agente programmatore: tool lettura (" + tools.Count + ") · roslyn="
                    + (HostWorkspaceSession.Roslyn?.Solution != null)
                    + (auditEsplorativo ? " · audit esplorativo" : "")
                    + (panoramica ? " · panoramica" : "")
                    + " · soggetto=Explorer · ruolo=" + ModalitaLavoroPolicy.Etichetta(ruolo));
                Log("Agente: avvio analisi con strumenti e risposta in streaming…");

                var tonoRuolo = ModalitaLavoroPolicy.LinguaggioSemplice(ruolo)
                    ? "Tono non tecnico (Analisi/Manutenzione): moduli «Gestione …», niente classi/metodi nei grafici se parla di moduli gestionali. "
                    : "Tono tecnico (Sviluppo): se chiede dettagli da programmatore usa classi/metodi/path; «moduli gestionali» restano solo gestioni. ";
                var regoleFisse =
                    "Regole fisse (agente stile Cursor): "
                    + "(1) Esplora con i tool PRIMA di rispondere. Non indovinare il codice. "
                    + "Usa search_text / read_file / go_to_definition via function calling; "
                    + "MAI scrivere tool nel testo (niente @@@ read_file, niente JSON tipo "
                    + "{\"tool\":\"searchtext\",\"arguments\":…}, niente {'queries'}/{\"reads\"}). "
                    + "I tool si invocano SOLO via function calling API. "
                    + "(2) Lingua di sistema = italiano: rispondi SEMPRE solo in italiano "
                    + "(anche se domanda/file sono in inglese). Titoli, elenchi, percorsi verificati. "
                    + tonoRuolo
                    + "Non essere sintetico se la domanda chiede analisi: struttura la risposta come un agente Cursor. "
                    + "Spiega i termini tecnici in una frase quando servono. "
                    + "Distingui fatti letti da ipotesi; segnala i limiti. "
                    + "Niente frasi o aperture in inglese: le fasi tool sono già in app. "
                    + "(3) Non applicare mai modifiche da solo: proponi solo blocchi @@@ FILE/SEARCH/REPLACE/END "
                    + "e attendi Conferma in UI. Un sì in chat non autorizza la scrittura. "
                    + "Prima della conferma: scopo, file, verifiche. Non dire «ho modificato» prima dell'applicazione. "
                    + "Per gli errori: una correzione logica per volta, test concreto, poi attendi conferma. "
                    + "VIETATO creare/modificare .sln .slnx .csproj .vbproj .fsproj .vcxproj (e analoghi): "
                    + "solo lettura; per cambi struttura indica i passi in Visual Studio, senza patch su quei file. "
                    + "(4) Codice (fence e REPLACE): stile e indentazione del file toccato "
                    + "(su .NET VS: TAB; TS/Python/Java/…: come nel progetto). "
                    + "(5) Simboli nuovi o modificati: una nota breve in italiano sopra (stile del linguaggio). "
                    + "(6) Continua l'esplorazione finché il contesto è verificato; "
                    + "non concludere dopo una sola lettura se mancano pezzi. "
                    + "Se la richiesta è ambigua: fai qualsiasi domanda di chiarimento utile prima di agire. "
                    + "(7) go_to_definition è per C#/VB (Roslyn); sugli altri linguaggi usa search_text + read_file. "
                    + "(8) Se chiede grafico/diagramma/mappa/flusso: se il perimetro è chiaro, "
                    + "nella stessa risposta un fence ```mermaid (non chiedere conferma su Mermaid). "
                    + "Se manca il perimetro (quali moduli, cosa escludere), chiedi prima; "
                    + "poi il fence. Se nel contesto c'è ## Mermaid (FATTO) e il perimetro coincide, "
                    + "copia quel fence subito senza altri tool.";
                var obbligo = panoramica
                    ? "Obbligo operativo: " + regoleFisse + " "
                      + "Il workspace è aperto in Explorer. Parti dalla mappa, leggi i progetti/moduli e i punti di ingresso, "
                      + "poi i flussi principali. Se la mappa è vuota cerca progetti sotto la Root "
                      + "(*.csproj/*.vbproj, package.json, pyproject.toml, pom.xml, go.mod, …). "
                      + "Non chiedere di allegare nulla."
                    : auditEsplorativo
                        ? "Obbligo operativo: " + regoleFisse + " "
                          + "Usa subito i tool (search_text / read_file; go_to_definition se C#/VB) in più passaggi. "
                          + "Non chiedere stack trace. Riporta fatti con path:riga."
                        : "Obbligo operativo: " + regoleFisse + " "
                          + "Soggetto = workspace aperto in Explorer. "
                          + "Per qualsiasi domanda sul codice: leggi prima con i tool, poi rispondi. "
                          + "Non chiedere di allegare/incollare solution o documenti.";
                var ultimoContestoUtente = messaggi.LastOrDefault(m =>
                    string.Equals(m?.Role, "user", StringComparison.OrdinalIgnoreCase));
                var mappaGiaPresente = ultimoContestoUtente?.Content?.Contains(
                    "## Mappa solution", StringComparison.OrdinalIgnoreCase) == true;
                string inventario;
                string? fattiIndice = null;
                try
                {
                    var bundle = ContestoSolutionSessione.ProvaGet(solution)
                                 ?? await ContestoSolutionSessione.AssicuraAsync(solution, ct)
                                     .ConfigureAwait(false);
                    if (mappaGiaPresente)
                    {
                        inventario =
                            "La mappa della solution è già nel contesto: non rileggere tutti i .csproj.";
                    }
                    else if (bundle != null && !string.IsNullOrWhiteSpace(bundle.MappaCompatta))
                    {
                        inventario = "Mappa progetti (cache sessione):\n" + bundle.MappaCompatta;
                    }
                    else
                    {
                        inventario =
                            "Mappa progetti (elenco limitato; per gli altri usa search_text mirato):\n"
                            + PromptComposer.MappaCompatta(
                                solution!.SolutionDirectory, solution.ProjectPaths, maxElenco: 48);
                    }
                    if (bundle != null && !string.IsNullOrWhiteSpace(bundle.RiepilogoIndice))
                    {
                        fattiIndice = bundle.RiepilogoIndice.Length > 2800
                            ? bundle.RiepilogoIndice.Substring(0, 2800) + "…"
                            : bundle.RiepilogoIndice;
                    }
                }
                catch
                {
                    inventario = mappaGiaPresente
                        ? "La mappa della solution è già nel contesto: non rileggere tutti i .csproj."
                        : "Mappa progetti (elenco limitato; per gli altri usa search_text mirato):\n"
                          + PromptComposer.MappaCompatta(
                              solution!.SolutionDirectory, solution.ProjectPaths, maxElenco: 48);
                }
                var istruzioniCopertura = obbligo
                    + "\n\n" + inventario
                    + (string.IsNullOrWhiteSpace(fattiIndice) ? "" : "\n\n" + fattiIndice)
                    + "\nFlusso enterprise: (a) parti da inventario/indice; "
                    + "(b) tool solo per verificare i punti critici (non cercare pattern generici su tutta la Root); "
                    + "(c) path relativi ..\\ fuori dalla Root sono validi se in mappa; "
                    + "(d) file lunghi: read_file a finestre from/to; "
                    + "(e) poi rispondi completo in italiano. "
                    + "Non chiedere permesso di cercare sorgenti già aperti.";
                var messaggiTools = CreaMessaggiConBudget(
                    messaggiConStile,
                    new ChatLlmMessage { Role = "user", Content = istruzioniCopertura },
                    config,
                    Log);
                Log(RiepilogoMessaggiPerLog(messaggiTools));

                // Non streamare markup tool grezzo in chat: sanifica i delta.
                Action<string>? onDeltaPulito = onDelta == null
                    ? null
                    : (s =>
                    {
                        var p = ChatOutputPostProcess.PulisciTestoPerChat(s);
                        if (!string.IsNullOrWhiteSpace(p))
                            onDelta(p);
                    });
                Log("Agente: attesa risposta dal servizio AI esterno…");
                // 12 round tipici (enterprise): abbastanza per verificare, non per rastrellare.
                var turn = await agents.CompleteWithToolsAsync(
                        messaggiTools, tools, ct, onDeltaPulito, maxPassaggiTool: 12)
                    .ConfigureAwait(false);
                var testoTools = PulisciRispostaAgente(turn.AssistantText);
                if (ChatOutputPostProcess.ContieneMarkupChiamateTool(turn.AssistantText)
                    && string.IsNullOrWhiteSpace(testoTools))
                {
                    Log("Agente: risposta era solo markup/tool JSON → retry senza dump");
                    var retryMsgs = new List<ChatLlmMessage>(messaggiTools)
                    {
                        new ChatLlmMessage
                        {
                            Role = "user",
                            Content =
                                "Non scrivere markup tool (DSML/invoke/parameter), né JSON tipo "
                                + "{\"tool\":\"searchtext\",\"arguments\":…} / {'queries':[...]} / {\"reads\":[...]}, "
                                + "né @@@ read_file(...) @@@ nel testo. "
                                + "Usa solo il function calling dell'API; poi rispondi in italiano "
                                + "con analisi completa, causa, file:riga e correzione concreta."
                        }
                    };
                    Log("Agente: nuovo invio al servizio AI esterno…");
                    var turn2 = await agents.CompleteWithToolsAsync(
                            retryMsgs, tools, ct, onDeltaPulito, maxPassaggiTool: 12)
                        .ConfigureAwait(false);
                    testoTools = PulisciRispostaAgente(turn2.AssistantText);
                }

                sw.Stop();
                Log("Agente: ok in " + sw.ElapsedMilliseconds + " ms · "
                    + testoTools.Length + "c");
                return testoTools;
            }

            Log("Agente: chiamata LLM in corso…");
            Action<string>? onDeltaPlain = onDelta == null
                ? null
                : (s =>
                {
                    var p = ChatOutputPostProcess.PulisciTestoPerChat(s);
                    if (!string.IsNullOrWhiteSpace(p))
                        onDelta(p);
                });
            var messaggiPlain = CreaMessaggiConBudget(messaggiConStile, null, config, Log);
            Log(RiepilogoMessaggiPerLog(messaggiPlain));
            Log("Agente: invio richiesta al servizio AI esterno…");
            var turnPlain = await llm.CompleteAsync(
                    messaggiPlain,
                    Array.Empty<ToolDescriptor>(),
                    ct,
                    onDeltaPlain)
                .ConfigureAwait(false);
            var testo = PulisciRispostaAgente(turnPlain.AssistantText);
            if (ChatOutputPostProcess.ContieneMarkupChiamateTool(turnPlain.AssistantText)
                && string.IsNullOrWhiteSpace(testo))
            {
                Log("Agente: risposta era solo markup/tool JSON → retry risposta diretta");
                var retryPlain = new List<ChatLlmMessage>(messaggiPlain)
                {
                    new ChatLlmMessage
                    {
                        Role = "user",
                        Content =
                            "Non scrivere JSON tipo {\"tool\":\"searchtext\",\"arguments\":…} "
                            + "né {'queries':[...]} / {\"reads\":[...]} "
                            + "né @@@ read_file(...) @@@ né markup tool nel testo. "
                            + "Rispondi direttamente in italiano con un'analisi completa e concreta."
                    }
                };
                Log("Agente: nuovo invio al servizio AI esterno…");
                var turnPlain2 = await llm.CompleteAsync(
                        retryPlain,
                        Array.Empty<ToolDescriptor>(),
                        ct,
                        onDeltaPlain)
                    .ConfigureAwait(false);
                testo = PulisciRispostaAgente(turnPlain2.AssistantText);
            }
            sw.Stop();
            Log("Agente: LLM ok in " + sw.ElapsedMilliseconds + " ms · risposta "
                + testo.Length + " caratteri");
            return testo;
        }
        catch (Exception ex)
        {
            Log(FormattaErroreAgente(ex, messaggi));
            throw;
        }
    }

    /// <summary>
    /// Cronologia precedente + messaggio finale con domanda e file Roslyn.
    /// Il contesto codice resta l’ultimo user message (massima attenzione del modello).
    /// </summary>
    public static List<ChatLlmMessage> CostruisciMessaggiConEvidenza(
        IReadOnlyList<MessaggioChatDto> cronologia,
        string domandaCorrente,
        string contestoRoslyn,
        int maxMessaggiPrecedenti = 12)
    {
        var lista = new List<ChatLlmMessage>();
        var domanda = (domandaCorrente ?? "").Trim();

        if (cronologia != null && cronologia.Count > 0 && maxMessaggiPrecedenti > 0)
        {
            // Escludi l’ultima bolla utente se è la domanda corrente (già nel contesto Roslyn).
            var fine = cronologia.Count;
            if (fine > 0
                && cronologia[fine - 1] != null
                && cronologia[fine - 1].IsUser
                && string.Equals(
                    (cronologia[fine - 1].Testo ?? "").Trim(),
                    domanda,
                    StringComparison.Ordinal))
            {
                fine--;
            }

            var start = Math.Max(0, fine - maxMessaggiPrecedenti);
            for (var i = start; i < fine; i++)
            {
                var m = cronologia[i];
                if (m == null || string.IsNullOrWhiteSpace(m.Testo))
                    continue;
                lista.Add(new ChatLlmMessage
                {
                    Role = m.IsUser ? "user" : "assistant",
                    Content = TroncaPerLlm(m.Testo.Trim())
                });
            }
        }

        if (!string.IsNullOrWhiteSpace(contestoRoslyn))
        {
            lista.Add(new ChatLlmMessage
            {
                Role = "user",
                Content = TroncaPerLlm(contestoRoslyn.Trim())
            });
        }
        else if (!string.IsNullOrWhiteSpace(domanda))
        {
            lista.Add(new ChatLlmMessage
            {
                Role = "user",
                Content = TroncaPerLlm(domanda)
            });
        }

        return lista;
    }

    /// <summary>Cronologia + contesto + domanda (path generico senza evidenza codice).</summary>
    public static List<ChatLlmMessage> CostruisciMessaggiDaCronologia(
        IReadOnlyList<MessaggioChatDto> cronologia,
        string domandaCorrente,
        string? contestoRoslyn = null,
        int maxMessaggiPrecedenti = 20)
    {
        if (!string.IsNullOrWhiteSpace(contestoRoslyn))
            return CostruisciMessaggiConEvidenza(
                cronologia, domandaCorrente, contestoRoslyn, maxMessaggiPrecedenti);

        var lista = new List<ChatLlmMessage>();
        if (cronologia != null && cronologia.Count > 0 && maxMessaggiPrecedenti > 0)
        {
            var start = Math.Max(0, cronologia.Count - maxMessaggiPrecedenti);
            for (var i = start; i < cronologia.Count; i++)
            {
                var m = cronologia[i];
                if (m == null || string.IsNullOrWhiteSpace(m.Testo))
                    continue;
                lista.Add(new ChatLlmMessage
                {
                    Role = m.IsUser ? "user" : "assistant",
                    Content = TroncaPerLlm(m.Testo.Trim())
                });
            }
        }

        if (!string.IsNullOrWhiteSpace(domandaCorrente))
            lista.Add(new ChatLlmMessage { Role = "user", Content = TroncaPerLlm(domandaCorrente.Trim()) });

        return lista;
    }

    public static string RiepilogoMessaggiPerLog(IReadOnlyList<ChatLlmMessage> messaggi)
    {
        if (messaggi == null || messaggi.Count == 0)
            return "Agente: pacchetto messaggi vuoto";

        long tot = 0;
        var sb = new StringBuilder();
        sb.Append("Agente: pacchetto ").Append(messaggi.Count).Append(" messaggi ·");
        for (var i = 0; i < messaggi.Count; i++)
        {
            var m = messaggi[i];
            var len = m?.Content?.Length ?? 0;
            tot += len;
            if (i < 8 || len > 20_000)
            {
                sb.Append(" [").Append(i).Append(']')
                    .Append(m?.Role ?? "?")
                    .Append('=')
                    .Append(len)
                    .Append("c");
            }
        }

        if (messaggi.Count > 8)
            sb.Append(" …");
        sb.Append(" · tot=").Append(tot).Append(" caratteri")
            .Append(" · stimaToken≈").Append(Math.Max(1, tot / 4));
        return sb.ToString();
    }

    public static string FormattaErroreAgente(Exception ex, IReadOnlyList<ChatLlmMessage>? messaggi = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Agente: ERRORE " + ex.GetType().Name);
        sb.AppendLine("  dove: AgenteMicrosoft.EseguiAsync");
        sb.AppendLine("  messaggio: " + (ex.Message ?? "").Trim());
        if (ex.InnerException != null)
            sb.AppendLine("  inner: " + ex.InnerException.GetType().Name + " — " + ex.InnerException.Message);
        if (messaggi != null)
            sb.AppendLine("  " + RiepilogoMessaggiPerLog(messaggi));
        var stack = (ex.StackTrace ?? "").Trim();
        if (stack.Length > 0)
        {
            var linee = stack.Replace("\r\n", "\n").Split('\n');
            var n = Math.Min(6, linee.Length);
            sb.AppendLine("  stack:");
            for (var i = 0; i < n; i++)
                sb.AppendLine("    " + linee[i].Trim());
        }

        return sb.ToString().TrimEnd();
    }

    static IList<AITool> CreaToolLettura(
        SolutionInfo info,
        SolutionWorkspaceHost? roslyn,
        SolutionIndexStore? index,
        CancellationToken ct,
        Action<string>? onToolLog = null,
        WorkMode workMode = WorkMode.Analisi)
    {
        var root = Path.GetFullPath(info.SolutionDirectory);
        var registry = new ToolRegistry();
        var contatoreTool = new ContatoreTool();
        var search = new ToolConTempi(new SearchTextTool(), onToolLog, contatoreTool);
        var read = new ToolConTempi(new ReadFileTool(), onToolLog, contatoreTool);
        var gotoDef = new ToolConTempi(new GoToDefinitionTool(), onToolLog, contatoreTool);
        registry.Register(search);
        registry.Register(read);
        registry.Register(gotoDef);

        var scope = new WorkspaceScope();
        scope.Add(root);
        if (!string.IsNullOrWhiteSpace(info.SolutionPath) && File.Exists(info.SolutionPath))
        {
            try { scope.Add(info.SolutionPath); }
            catch { /* root già montata */ }
        }

        var ctx = new AnalysisToolContext
        {
            Scope = scope,
            Modalita = workMode,
            MaxResultChars = MaxCaratteriRisultatoTool,
            Safety = new SafetyPolicy(),
            Roslyn = roslyn,
            Index = index,
            ConfirmWriteAsync = _ => Task.FromResult(false),
            CancellationToken = ct
        };

        // Budget condiviso: evita rastrellamento su solution enterprise (~100 progetti).
        var budget = new BudgetLetture(
            () => onToolLog?.Invoke("Agente: limite letture tool raggiunto per questo turno"),
            massimeRichieste: 24);

        return new List<AITool>
        {
            new AnalysisToolAiFunction(registry, search, ctx, budget),
            new AnalysisToolAiFunction(registry, read, ctx, budget),
            new AnalysisToolAiFunction(registry, gotoDef, ctx, budget)
        };
    }

    /// <summary>Registra durata ed esito dei singoli strumenti senza salvare query o codice letto.</summary>
    /// <summary>Misura ogni strumento e registra oggetto, esito e quantità realmente inviata al modello.</summary>
    sealed class ToolConTempi : IAnalysisTool
    {
        readonly IAnalysisTool _inner;
        readonly Action<string>? _log;
        readonly ContatoreTool _contatore;

        public ToolConTempi(IAnalysisTool inner, Action<string>? log, ContatoreTool contatore)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _log = log;
            _contatore = contatore ?? throw new ArgumentNullException(nameof(contatore));
        }

        public string Name => _inner.Name;
        public string Description => _inner.Description;
        public ToolCapability Capability => _inner.Capability;
        public string ParametersJsonSchema => _inner.ParametersJsonSchema;

        /// <summary>Esegue uno strumento, limita il risultato e registra gli errori senza salvare il codice letto.</summary>
        public async Task<string> ExecuteAsync(System.Text.Json.JsonElement args, AnalysisToolContext ctx)
        {
            var statoChiamata = _contatore.Inizia();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var oggetto = IdentificaOggetto(args, ctx);
            LogSicuro("Agente: tool lettura avviato · chiamata=" + statoChiamata.Numero
                      + " · attivi=" + statoChiamata.Attivi + " · nome=" + Name);
            try
            {
                var result = await _inner.ExecuteAsync(args, ctx).ConfigureAwait(false);
                timer.Stop();
                var attivi = _contatore.Finito();
                var erroreRisultato = result?.TrimStart().StartsWith("ERRORE", StringComparison.OrdinalIgnoreCase) == true
                                      || result?.TrimStart().StartsWith("RIFIUTATO", StringComparison.OrdinalIgnoreCase) == true;
                var caratteriOriginali = result?.Length ?? 0;
                var risultatoLimitato = LimitaRisultato(result ?? "", ctx.MaxResultChars);
                var caratteriInviati = risultatoLimitato.Length;
                var contenutoParziale = risultatoLimitato.IndexOf("CONTENUTO PARZIALE", StringComparison.OrdinalIgnoreCase) >= 0
                                        || risultatoLimitato.IndexOf("RIGA ABBREVIATA", StringComparison.OrdinalIgnoreCase) >= 0
                                        || risultatoLimitato.IndexOf("CONTENUTO RIDOTTO", StringComparison.OrdinalIgnoreCase) >= 0
                                        || caratteriOriginali > caratteriInviati;
                LogSicuro("Agente: tool lettura completato · chiamata=" + statoChiamata.Numero
                          + " · attivi=" + attivi + " · nome=" + Name
                          + " · " + timer.ElapsedMilliseconds + " ms"
                          + " · risultato_tool=" + caratteriOriginali + "c · inviato_al_modello=" + caratteriInviati + "c"
                          + " · contenuto=" + (contenutoParziale ? "parziale" : "completo")
                          + (erroreRisultato ? " · esito=errore · oggetto=" + oggetto
                              + " · motivo=" + MotivoErrore(result ?? "") : " · esito=ok"));
                return risultatoLimitato;
            }
            catch (Exception ex)
            {
                timer.Stop();
                var attivi = _contatore.Finito();
                LogSicuro("Agente: tool lettura fallito · chiamata=" + statoChiamata.Numero
                          + " · attivi=" + attivi + " · nome=" + Name
                          + " · " + timer.ElapsedMilliseconds + " ms"
                          + " · esito=errore · oggetto=" + oggetto
                          + " · tipo=" + ex.GetType().Name
                          + " · motivo=" + PulisciDettaglio(ex.Message));
                throw;
            }
        }

        /// <summary>Converte il percorso richiesto nel riferimento relativo mostrato nel log.</summary>
        static string IdentificaOggetto(System.Text.Json.JsonElement args, AnalysisToolContext ctx)
        {
            if (args.ValueKind != System.Text.Json.JsonValueKind.Object
                || !args.TryGetProperty("path", out var pathEl)
                || pathEl.ValueKind != System.Text.Json.JsonValueKind.String)
                return "non specificato";
            try
            {
                var path = pathEl.GetString() ?? "";
                return ctx.Scope.Display(ctx.Scope.Resolve(path));
            }
            catch { return "percorso richiesto"; }
        }

        /// <summary>Estrae una causa breve dal risultato di errore dello strumento.</summary>
        static string MotivoErrore(string result)
        {
            var testo = result.Trim();
            const string fileMancante = "ERRORE: file inesistente:";
            if (testo.StartsWith(fileMancante, StringComparison.OrdinalIgnoreCase))
                return "file inesistente";
            const string errore = "ERRORE:";
            if (testo.StartsWith(errore, StringComparison.OrdinalIgnoreCase))
                testo = testo.Substring(errore.Length).Trim();
            return PulisciDettaglio(testo);
        }

        /// <summary>Rende il dettaglio dell'errore leggibile su una singola riga.</summary>
        static string PulisciDettaglio(string? testo)
        {
            var pulito = (testo ?? "errore senza dettaglio")
                .Replace('\r', ' ').Replace('\n', ' ').Trim();
            return pulito.Length <= 180 ? pulito : pulito.Substring(0, 180) + "…";
        }

        /// <summary>Riduce i risultati troppo lunghi rispettando i confini delle righe quando possibile.</summary>
        static string LimitaRisultato(string risultato, int limite)
        {
            if (limite <= 0 || risultato.Length <= limite)
                return risultato;
            const string nota = "\n[CONTENUTO RIDOTTO: altri dettagli non inviati al modello. Richiedi una finestra from/to o una ricerca più mirata.]";
            var spazio = Math.Max(0, limite - nota.Length);
            var fine = risultato.LastIndexOf('\n', Math.Min(spazio, risultato.Length - 1));
            if (fine <= 0)
                fine = spazio;
            return risultato.Substring(0, fine).TrimEnd() + nota;
        }

        void LogSicuro(string testo)
        {
            try { _log?.Invoke(testo); }
            catch { /* Il logging non deve bloccare la lettura del codice. */ }
        }
    }

    /// <summary>Ordina le invocazioni simultanee degli strumenti nel log del turno.</summary>
    /// <summary>Conta invocazioni e strumenti attivi anche quando più letture si sovrappongono.</summary>
    sealed class ContatoreTool
    {
        int _chiamate;
        int _attivi;

        /// <summary>Registra l'avvio e restituisce identificativo e numero di attività concorrenti.</summary>
        public (int Numero, int Attivi) Inizia() =>
            (System.Threading.Interlocked.Increment(ref _chiamate),
                System.Threading.Interlocked.Increment(ref _attivi));

        /// <summary>Registra il termine e restituisce quanti strumenti restano attivi.</summary>
        public int Finito() => Math.Max(0, System.Threading.Interlocked.Decrement(ref _attivi));
    }

    static long StimaToken(IReadOnlyList<ChatLlmMessage> messaggi)
    {
        long tot = 0;
        foreach (var m in messaggi)
            tot += m?.Content?.Length ?? 0;
        return Math.Max(1, tot / 4);
    }

    /// <summary>Limita la cronologia inviata lasciando intatti il turno corrente e le istruzioni.</summary>
    static List<ChatLlmMessage> CreaMessaggiConBudget(
        IReadOnlyList<ChatLlmMessage> messaggi,
        ChatLlmMessage? istruzioniFinali,
        ConsultaAiConfig config,
        Action<string> log)
    {
        var finestra = config.ContextWindowTokens is > 0
            ? config.ContextWindowTokens.Value
            : FinestraContesto.TokenFinestra;
        finestra = Math.Clamp(finestra, 2_048, 1_000_000);
        var riservaRisposta = Math.Clamp(
            config.MaxTokens ?? 4_096,
            1_024,
            Math.Max(1_024, finestra / 3));
        var riservaStrumenti = (int)Math.Ceiling(finestra * 0.35d);
        var budgetToken = Math.Max(1_024, finestra - Math.Max(riservaRisposta, riservaStrumenti));

        var fissi = (messaggi ?? Array.Empty<ChatLlmMessage>())
            .Where(m => string.Equals(m?.Role, "system", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (istruzioniFinali != null)
            fissi.Add(istruzioniFinali);

        var gruppi = new List<List<ChatLlmMessage>>();
        foreach (var messaggio in (messaggi ?? Array.Empty<ChatLlmMessage>())
                     .Where(m => !string.Equals(m?.Role, "system", StringComparison.OrdinalIgnoreCase)))
        {
            if (messaggio == null)
                continue;
            var ultimoRuoloGruppo = gruppi.Count == 0
                ? null
                : gruppi[^1].LastOrDefault()?.Role;
            if (gruppi.Count == 0
                || (string.Equals(messaggio.Role, "user", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(ultimoRuoloGruppo, "assistant", StringComparison.OrdinalIgnoreCase)))
                gruppi.Add(new List<ChatLlmMessage>());
            gruppi[^1].Add(messaggio);
        }

        var caratteriFissi = fissi.Sum(m => m?.Content?.Length ?? 0);
        var tokenFissi = StimaTokenDaCaratteri(caratteriFissi);
        var tokenDisponibili = budgetToken - tokenFissi;
        var inclusi = new List<List<ChatLlmMessage>>();
        var omessi = 0;

        if (gruppi.Count > 0)
        {
            var ultimo = gruppi[^1];
            var tokenTurnoCorrente = StimaTokenDaCaratteri(
                ultimo.Sum(m => m?.Content?.Length ?? 0));
            inclusi.Add(ultimo);
            tokenDisponibili -= tokenTurnoCorrente;

            for (var i = gruppi.Count - 2; i >= 0; i--)
            {
                var gruppo = gruppi[i];
                var tokenGruppo = StimaTokenDaCaratteri(
                    gruppo.Sum(m => m?.Content?.Length ?? 0));
                if (tokenGruppo > tokenDisponibili)
                {
                    omessi = i + 1;
                    break;
                }
                inclusi.Add(gruppo);
                tokenDisponibili -= tokenGruppo;
            }
        }

        inclusi.Reverse();
        var risultato = new List<ChatLlmMessage>(fissi.Count + inclusi.Sum(g => g.Count));
        risultato.AddRange(fissi.Where(m => string.Equals(
            m?.Role, "system", StringComparison.OrdinalIgnoreCase)));
        foreach (var gruppo in inclusi)
            risultato.AddRange(gruppo);
        if (istruzioniFinali != null)
            risultato.Add(istruzioniFinali);

        var tokenCorrenti = StimaTokenDaCaratteri(risultato.Sum(m => m?.Content?.Length ?? 0));
        if (tokenCorrenti > budgetToken)
            log("Agente: il turno corrente e le istruzioni superano il budget prudenziale; li invio integri senza tagli.");
        if (omessi > 0)
            log("Agente: cronologia ridotta per il contesto AI · turni precedenti omessi=" + omessi);
        log("Agente: contesto preparato · stima≈" + tokenCorrenti
            + " token · budget=" + budgetToken + " · finestra=" + finestra);
        return risultato;
    }

    static int StimaTokenDaCaratteri(int caratteri) =>
        caratteri <= 0 ? 0 : (int)Math.Min(int.MaxValue, Math.Ceiling(caratteri / 3d));

    static string TroncaPerLlm(string testo)
    {
        // Policy: nessun tetto su file/contenuto inviato all'Agent.
        if (MaxCaratteriPerMessaggio <= 0 || string.IsNullOrEmpty(testo)
            || testo.Length <= MaxCaratteriPerMessaggio)
            return testo;
        return testo.Substring(0, MaxCaratteriPerMessaggio)
               + "\n… (testo troncato: troppo lungo per il contesto LLM)";
    }

    /// <summary>Mai restituire DSML/invoke grezzi alla chat.</summary>
    static string PulisciRispostaAgente(string? grezzo) =>
        ChatOutputPostProcess.PulisciTestoPerChat(grezzo ?? "");

    static string TroncaUrl(string? url)
    {
        var u = (url ?? "").Trim();
        if (u.Length <= 80)
            return u;
        return u.Substring(0, 80) + "…";
    }
}
