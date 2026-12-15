using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AgentAiHelper.Models;
using CodeMasterAI.Helper.ChatProfilo;
using AnalysisLayerAI.Text;
using ChatLayerAI;
using ChatLayerAI.Prompt;

namespace CodeMasterAI.Helper;

/// <summary>
/// Orchestrazione del turno di chat: validazione, preparazione contesto, esecuzione AI, gestione patch.
/// Separa la logica di business dall'interfaccia UI (MainWindow).
/// </summary>
public static class ChatTurnOrchestration
{
    // --- Modelli dati ---

    /// <summary>Risultato validazione input utente.</summary>
    public sealed class ValidazioneEsito
    {
        /// <summary>True se input valido e turno può procedere.</summary>
        public bool Ok { get; set; }

        /// <summary>Messaggio errore se validazione fallita (non per comandi speciali).</summary>
        public string? MessaggioErrore { get; set; }

        /// <summary>True se input è un comando regole chat (/regole, /reset, /aiuta).</summary>
        public bool ÈComandoRegoleChat { get; set; }

        /// <summary>True se input è un comando creazione libreria.</summary>
        public bool ÈComandoLibreria { get; set; }

        /// <summary>Nome libreria se comando libreria.</summary>
        public string? NomeLibreria { get; set; }
    }

    /// <summary>Dati preparati per l'invocazione AI.</summary>
    public sealed class AiInvocazioneDati
    {
        /// <summary>Config AI risolta (ConsultaAiConfig).</summary>
        public required ConsultaAiConfig Config { get; init; }

        /// <summary>Messaggi per LLM (ChatLlmMessage).</summary>
        public required IReadOnlyList<ChatLlmMessage> Messaggi { get; init; }

        /// <summary>Domanda originale per policy (logging, blocchi).</summary>
        public required string DomandaPerPolicy { get; init; }

        /// <summary>Token annullamento.</summary>
        public required CancellationToken Ct { get; init; }

        /// <summary>Solution aperta in Explorer (attiva i tool di lettura).</summary>
        public SolutionInfo? Solution { get; init; }

        /// <summary>Ruolo corrente (tono e permessi). Se null → preferenze host.</summary>
        public ModalitaLavoro? Modalita { get; init; }
    }

    /// <summary>Risultato esecuzione turno AI.</summary>
    public sealed class TurnoEsito
    {
        /// <summary>Testo risposta AI (già trimmato, mai null).</summary>
        public required string Risposta { get; set; }

        /// <summary>Riepilogo attività tool (letture, ricerche, errori).</summary>
        public required string RiepilogoTool { get; set; }

        /// <summary>True se risposta contiene proposta patch (@@@ FILE).</summary>
        public required bool ContienePatch { get; set; }

        /// <summary>True se risposta chiede conferma/scelta utente.</summary>
        public required bool RichiedeRispostaUtente { get; set; }

        /// <summary>Eccezione se turno fallito (timeout, rete, ecc.).</summary>
        public Exception? Eccezione { get; set; }

        /// <summary>True se turno annullato da utente (CancellationToken).</summary>
        public bool Annullato { get; set; }
    }

    // --- Validazione input ---

    /// <summary>
    /// Valida la domanda utente contro regole profilo e comandi speciali.
    /// </summary>
    public static ValidazioneEsito ValidaInput(
        string domanda,
        IReadOnlyList<MessaggioChatDto>? messaggiPersistiti,
        IChatProfiloServizio profiloChat)
    {
        var testo = (domanda ?? "").Trim();
        var esito = new ValidazioneEsito { Ok = true };

        if (string.IsNullOrWhiteSpace(testo))
        {
            esito.Ok = false;
            return esito;
        }

        // Comando regole chat (es. "/regole", "/reset")
        if (ProvaGestisciComandoRegoleChatStatico(testo))
        {
            esito.Ok = false;
            esito.ÈComandoRegoleChat = true;
            return esito;
        }

        // Validazione profilo (lunghezza, caratteri, ecc.)
        var checkPrompt = profiloChat.ValidaPromptUtente(testo);
        if (!checkPrompt.Ok)
        {
            esito.Ok = false;
            esito.MessaggioErrore = checkPrompt.Messaggio;
            return esito;
        }

        // Comando libreria (es. "libreria NomeProgetto")
        if (ProvaComandoLibreriaStatico(testo, out var nomeLib))
        {
            esito.ÈComandoLibreria = true;
            esito.NomeLibreria = nomeLib;
        }

        return esito;
    }

    /// <summary>Verifica comandi regole chat (statico per testabilità).</summary>
    private static bool ProvaGestisciComandoRegoleChatStatico(string testo)
    {
        var t = testo.Trim().ToLowerInvariant();
        return t.StartsWith("/regole") || t.StartsWith("/reset") || t.StartsWith("/aiuta");
    }

    /// <summary>Verifica comando creazione libreria (statico per testabilità).</summary>
    private static bool ProvaComandoLibreriaStatico(string testo, out string? nomeLibreria)
    {
        nomeLibreria = null;
        var t = testo.Trim();
        if (!t.StartsWith("libreria ", StringComparison.OrdinalIgnoreCase))
            return false;

        var resto = t.Substring("libreria ".Length).Trim();
        if (string.IsNullOrWhiteSpace(resto))
            return false;

        nomeLibreria = resto;
        return true;
    }

    // --- Gestione patch in sospeso ---

    /// <summary>
    /// Controlla se c'è una transazione patch in attesa che richiede verifica test.
    /// Restituisce true se il turno deve bloccarsi in attesa di conferma test.
    /// </summary>
    public static bool ControllaTransazioneInAttesa(
        IReadOnlyList<MessaggioChatDto> messaggiPersistiti,
        SolutionInfo? solutionInfo,
        out string? messaggioBlocco)
    {
        messaggioBlocco = null;

        var transazione = messaggiPersistiti.LastOrDefault(m =>
            m.Tipo == "patch_transazione" || m.Tipo == "patch_transazione_recupero");

        if (transazione == null || string.IsNullOrWhiteSpace(transazione.FileCandidati))
            return false;

        if (solutionInfo?.SolutionDirectory == null)
        {
            messaggioBlocco = "Solution non disponibile per verificare la transazione.";
            return true;
        }

        var dettagli = GitPatchTransactionStore.LeggiDettagli(solutionInfo.SolutionDirectory, transazione.FileCandidati);
        var ripristinoObbligatorio = transazione.Tipo == "patch_transazione_recupero"
            || dettagli?.Stato is "Preparata" or "Ripristino necessario"
                or "Ripristino in corso" or "Ripristino incompleto" or "Ripristinata";

        if (ripristinoObbligatorio)
        {
            messaggioBlocco = "La correzione non è in uno stato verificato. Usa «Ripristina questa correzione» prima di continuare.";
            return true;
        }

        var testGiaRegistrato = string.Equals(dettagli?.Stato, "Test superato", StringComparison.OrdinalIgnoreCase);
        if (!testGiaRegistrato)
        {
            messaggioBlocco = "Prima di passare ad altro, prova questa correzione. Se funziona premi Conferma; se non funziona usa «Ripristina questa correzione».";
            return true;
        }

        return false;
    }

    /// <summary>
    /// Registra esito test superato per transazione in attesa.
    /// </summary>
    public static bool RegistraTestSuperato(
        SolutionInfo solutionInfo,
        string fileCandidati,
        out string? errore)
    {
        errore = null;
        return GitPatchTransactionStore.SegnaTestSuperato(solutionInfo.SolutionDirectory, fileCandidati, out errore);
    }

    // --- Preparazione contesto Roslyn ---

    /// <summary>
    /// Determina se la domanda richiede workspace Roslyn completo.
    /// </summary>
    public static bool RichiedeWorkspaceRoslyn(string domanda, SolutionInfo? solutionInfo)
        => solutionInfo != null && ContestoRoslynPerAgente.RichiedeWorkspaceMsBuild(domanda);

    /// <summary>
    /// Costruisce il contesto Roslyn mirato per la domanda.
    /// </summary>
    public static async Task<ContestoRoslynPerAgente.Esito> CostruisciContestoRoslynAsync(
        SolutionInfo solutionInfo,
        string domanda,
        IReadOnlyList<string> allegati,
        Action<string>? logCallback,
        Action<string>? statusCallback,
        CancellationToken ct)
    {
        return await ExplorerDumpPerAgente.CostruisciMiratoAsync(
            solutionInfo,
            domanda,
            allegati,
            roslyn: HostWorkspaceSession.Roslyn,
            status: riga =>
            {
                if (string.IsNullOrWhiteSpace(riga))
                    return;

                logCallback?.Invoke(riga);
                var umano = UmanizzaPassoHostPerChatStatico(riga);
                if (!string.IsNullOrWhiteSpace(umano))
                    statusCallback?.Invoke(umano);
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Contesto Roslyn vuoto per scelta opzione breve (salto localizzazione).</summary>
    public static ContestoRoslynPerAgente.Esito ContestoRoslynPerSceltaBreve(string scelta)
        => new()
        {
            RiepilogoLog = "Scelta opzione breve («" + scelta.Trim() + "»): salto localizzazione codice",
            VuoleCodice = false
        };

    // --- Composizione messaggi per AI ---

    /// <summary>
    /// Costruisce la lista messaggi per invocazione AI (con o senza evidenza Roslyn).
    /// </summary>
    public static IReadOnlyList<ChatLlmMessage> CostruisciMessaggiAi(
        IReadOnlyList<MessaggioChatDto> messaggiPersistiti,
        string domandaPerLlm,
        ContestoRoslynPerAgente.Esito? contestoRoslyn,
        int maxStoria = 12)
    {
        if (string.IsNullOrWhiteSpace(contestoRoslyn?.TestoPerLlm))
            return AgenteMicrosoft.CostruisciMessaggiDaCronologia(messaggiPersistiti, domandaPerLlm, null, maxStoria);

        return AgenteMicrosoft.CostruisciMessaggiConEvidenza(messaggiPersistiti, domandaPerLlm, contestoRoslyn.TestoPerLlm, maxStoria);
    }

    // --- Esecuzione AI ---

    /// <summary>
    /// Esegue il turno AI con streaming e logging tool.
    /// </summary>
    public static async Task<TurnoEsito> EseguiTurnoAiAsync(
        AiInvocazioneDati dati,
        Action<string>? onToken,
        Action<string>? onLog,
        Action<string>? onStatus,
        Action<string>? onProcessStep)
    {
        var riepilogoTool = new RiepilogoToolTurnoInterno();
        var esito = new TurnoEsito
        {
            Risposta = "",
            RiepilogoTool = "",
            ContienePatch = false,
            RichiedeRispostaUtente = false
        };

        try
        {
            var risposta = await AgenteMicrosoft.EseguiAsync(
                dati.Config,
                dati.Messaggi,
                testoCumulativo => onToken?.Invoke(testoCumulativo),
                dati.Ct,
                onLog: riga =>
                {
                    onLog?.Invoke(riga);
                    ProcessaLogTool(riga, riepilogoTool, onStatus, onProcessStep);
                },
                solution: dati.Solution,
                domandaPerPolicy: dati.DomandaPerPolicy,
                modalita: dati.Modalita).ConfigureAwait(true);

            esito.Risposta = string.IsNullOrWhiteSpace(risposta) ? "(Nessuna risposta dal servizio AI.)" : risposta;
            esito.RiepilogoTool = riepilogoTool.CreaSintesiFinale();
            esito.ContienePatch = SessioneModoChat.ContienePropostaPatch(esito.Risposta);
            esito.RichiedeRispostaUtente = SessioneModoChat.ERichiestaRispostaUtente(esito.Risposta);
        }
        catch (OperationCanceledException)
        {
            esito.Annullato = true;
            esito.RiepilogoTool = riepilogoTool.CreaSintesiFinale();
        }
        catch (Exception ex)
        {
            esito.Eccezione = ex;
            esito.RiepilogoTool = riepilogoTool.CreaSintesiFinale();
        }

        return esito;
    }

    // --- Composizione risposta finale ---

    /// <summary>
    /// Compose il testo finale per la chat: processo (grigio) + risposta AI + riepilogo tool.
    /// </summary>
    public static string ComponiRispostaFinale(
        string rispostaAi,
        string riepilogoTool,
        string? diarioElaborazione = null)
    {
        var testo = ComponiTestoFinaleConProcessoStatico(rispostaAi, diarioElaborazione);
        if (!string.IsNullOrWhiteSpace(riepilogoTool))
            testo += "\n\n" + riepilogoTool;
        return testo;
    }

    // --- Determinazione azione conferma ---

    /// <summary>
    /// Determina quale azione conferma attivare in base a risposta AI e stato utente.
    /// Usa enum locale per evitare dipendenza da MainWindow.
    /// </summary>
    public static AzioneConferma DeterminaAzioneConferma(
        string rispostaAi,
        ContestoUtenteHost contestoUtente)
    {
        if (SessioneModoChat.ContienePropostaPatch(rispostaAi))
        {
            if (contestoUtente.Stato != StatoComunicazione.Modifica)
                return AzioneConferma.Nessuna; // Bloccato: serve stato Modifica

            return AzioneConferma.ConfermaModifiche;
        }

        if (SessioneModoChat.ERichiestaRispostaUtente(rispostaAi))
            return AzioneConferma.Continua;

        return AzioneConferma.Nessuna;
    }

    /// <summary>Azioni conferma locali (mirror di MainWindow.AzioneConfermaChat).</summary>
    public enum AzioneConferma
    {
        Nessuna = 0,
        ConfermaModifiche = 1,
        Continua = 2,
        Riprova = 3,
        TestSuperato = 4
    }

    // --- Applicazione patch confermata ---

    /// <summary>
    /// Applica la patch confermata dall'utente (pulsante Conferma).
    /// </summary>
    public static async Task<ApplicazionePatchDaChat.Esito> ApplicaPatchConfermataAsync(
        string testoAiConPatch,
        SolutionInfo? solutionInfo,
        ContestoUtenteHost contestoUtente,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(testoAiConPatch))
        {
            return new ApplicazionePatchDaChat.Esito
            {
                Ok = false,
                MessaggioChat = "Non ho trovato modifiche da salvare."
            };
        }

        return await ApplicazionePatchDaChat.ApplicaDaTestoAiAsync(
            testoAiConPatch,
            solutionInfo,
            contestoUtente,
            ct).ConfigureAwait(true);
    }

    /// <summary>
    /// Messaggio standard per rifiuto patch da parte utente.
    /// </summary>
    public static string MessaggioRifiutoPatch()
        => "Va bene, non cambio nulla. Dimmi pure come vuoi procedere.";

    // --- Helper interni ---

    private static void ProcessaLogTool(
        string riga,
        RiepilogoToolTurnoInterno riepilogo,
        Action<string>? onStatus,
        Action<string>? onProcessStep)
    {
        if (riga.StartsWith("Agente: tool lettura avviato", StringComparison.OrdinalIgnoreCase))
        {
            var fase = riepilogo.RegistraAvvio(riga);
            var dettaglio = SintesiAvvioToolLetturaStatico(riga);
            if (!string.IsNullOrWhiteSpace(dettaglio))
                onStatus?.Invoke(dettaglio);
            if (!string.IsNullOrWhiteSpace(fase))
                onProcessStep?.Invoke(fase);
            return;
        }

        if (riga.StartsWith("Agente: tool lettura completato", StringComparison.OrdinalIgnoreCase)
            || riga.StartsWith("Agente: tool lettura fallito", StringComparison.OrdinalIgnoreCase))
        {
            riepilogo.RegistraEsito(riga);
            if (RiepilogoToolTurnoInterno.AttiviDalLogStatico(riga) == 0)
            {
                onStatus?.Invoke(StatoFooterUtente.AspettoRisposta);
                onProcessStep?.Invoke("Invio i riscontri al servizio AI…");
            }
            return;
        }

        if (riga.IndexOf("attesa risposta dal servizio AI esterno", StringComparison.OrdinalIgnoreCase) >= 0
            || riga.IndexOf("invio richiesta al servizio AI esterno", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            onStatus?.Invoke(StatoFooterUtente.AspettoRisposta);
            onProcessStep?.Invoke("Attendo la risposta del servizio AI…");
            return;
        }

        var umano = UmanizzaPassoHostPerChatStatico(riga);
        if (!string.IsNullOrWhiteSpace(umano))
            onProcessStep?.Invoke(umano);
        // Niente dump del log grezzo in chat (rumore / macello).
    }

    private static string SintesiAvvioToolLetturaStatico(string riga)
    {
        // Estrae oggetto dal log: "oggetto=..."
        var idx = riga.IndexOf("oggetto=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return "";

        idx += "oggetto=".Length;
        var fine = riga.IndexOf(" · ", idx, StringComparison.Ordinal);
        var oggetto = fine < 0 ? riga.Substring(idx) : riga.Substring(idx, fine - idx);
        return oggetto.Trim();
    }

    private static string UmanizzaPassoHostPerChatStatico(string riga)
    {
        // Mappa log tecnici a messaggi utente-friendly
        if (riga.IndexOf("Carico solution", StringComparison.OrdinalIgnoreCase) >= 0)
            return "Carico la solution…";
        if (riga.IndexOf("Indicizzo", StringComparison.OrdinalIgnoreCase) >= 0)
            return "Indicizzo i file…";
        if (riga.IndexOf("Ricerca", StringComparison.OrdinalIgnoreCase) >= 0)
            return "Cerco i file rilevanti…";
        if (riga.IndexOf("Roslyn", StringComparison.OrdinalIgnoreCase) >= 0)
            return "Analizzo la struttura del codice…";

        return "";
    }

    /// <summary>Processo grigio (@@@TOOL da diario) + risposta AI — allineato a MainWindow.ChatStream.</summary>
    private static string ComponiTestoFinaleConProcessoStatico(
        string risposta,
        string? diarioElaborazione = null)
    {
        var testoRisposta = (risposta ?? "").TrimEnd();
        var sb = new StringBuilder();
        var diario = (diarioElaborazione ?? "").Trim();
        if (diario.Length > 0)
        {
            foreach (var raw in diario.Replace("\r\n", "\n").Split('\n'))
            {
                var riga = (raw ?? "").Trim();
                if (riga.Length == 0)
                    continue;
                sb.AppendLine("@@@TOOL");
                sb.AppendLine(riga);
                sb.AppendLine("@@@");
                sb.AppendLine();
            }
        }

        if (testoRisposta.Length > 0)
            sb.Append(testoRisposta);

        var composto = sb.ToString().TrimEnd();
        return composto.Length > 0 ? composto : testoRisposta;
    }

    // --- Riepilogo tool interno (copia per evitare dipendenza MainWindow) ---

    private sealed class RiepilogoToolTurnoInterno
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, int> _conteggi = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _fasiMostrate = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _dettagliErrori = new();
        private int _passaggi;
        private int _errori;
        private int _risultatiParziali;
        private int _sintesiEmessa;

        public string RegistraAvvio(string riga)
        {
            var nome = NomeToolLetturaStatico(riga);
            var fase = FaseToolLetturaPerChatStatico(riga) ?? "Esplorazione della solution…";
            lock (_gate)
            {
                _passaggi++;
                var categoria = CategoriaStatico(nome);
                _conteggi[categoria] = _conteggi.TryGetValue(categoria, out var n) ? n + 1 : 1;
                return _fasiMostrate.Add(categoria) ? fase : "";
            }
        }

        public void RegistraEsito(string riga)
        {
            var parziale = riga.IndexOf("contenuto=parziale", StringComparison.OrdinalIgnoreCase) >= 0;
            var fallito = riga.IndexOf("esito=errore", StringComparison.OrdinalIgnoreCase) >= 0
                          || riga.StartsWith("Agente: tool lettura fallito", StringComparison.OrdinalIgnoreCase);
            if (!parziale && !fallito)
                return;

            lock (_gate)
            {
                if (parziale)
                    _risultatiParziali++;
                if (!fallito)
                    return;
                _errori++;
                if (_dettagliErrori.Count < 3)
                {
                    var oggetto = CampoLogStatico(riga, "oggetto=");
                    var motivo = CampoLogStatico(riga, "motivo=");
                    var nome = CampoLogStatico(riga, "nome=");
                    var testo = string.IsNullOrWhiteSpace(nome) ? "operazione" : nome;
                    if (!string.IsNullOrWhiteSpace(oggetto) && oggetto != "non specificato")
                        testo += " su " + oggetto;
                    if (!string.IsNullOrWhiteSpace(motivo))
                        testo += ": " + motivo;
                    _dettagliErrori.Add(testo);
                }
            }
        }

        public string CreaSintesiFinale()
        {
            if (Interlocked.Exchange(ref _sintesiEmessa, 1) != 0)
                return "";
            lock (_gate)
            {
                if (_passaggi == 0)
                    return "";
                var dettagli = new List<string>();
                foreach (var voce in _conteggi)
                    dettagli.Add(voce.Value + " " + voce.Key);
                var testo = "Verifiche completate: " + _passaggi + " passaggi (" + string.Join(", ", dettagli) + ").";
                if (_risultatiParziali > 0)
                    testo += " " + _risultatiParziali + (_risultatiParziali == 1 ? " risultato di lettura era parziale" : " risultati di lettura erano parziali")
                             + "; gli intervalli omessi sono indicati nel log.";
                if (_errori == 0)
                    return testo;

                testo += " " + _errori + (_errori == 1 ? " operazione non riuscita" : " operazioni non riuscite");
                if (_dettagliErrori.Count > 0)
                    testo += " (" + string.Join("; ", _dettagliErrori) + (_errori > _dettagliErrori.Count ? "; altri dettagli nel log" : "") + ").";
                if (_dettagliErrori.Exists(x => x.StartsWith("read_file", StringComparison.OrdinalIgnoreCase)))
                    testo += " L'analisi dei file non letti è incompleta.";
                return testo;
            }
        }

        public static int AttiviDalLogStatico(string riga)
        {
            const string chiave = "attivi=";
            var i = riga.IndexOf(chiave, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return -1;
            i += chiave.Length;
            var fine = i;
            while (fine < riga.Length && char.IsDigit(riga[fine])) fine++;
            return int.TryParse(riga.Substring(i, fine - i), out var valore) ? valore : -1;
        }

        private static string CampoLogStatico(string riga, string chiave)
        {
            var inizio = riga.IndexOf(chiave, StringComparison.OrdinalIgnoreCase);
            if (inizio < 0) return "";
            inizio += chiave.Length;
            var fine = riga.IndexOf(" · ", inizio, StringComparison.Ordinal);
            return (fine < 0 ? riga.Substring(inizio) : riga.Substring(inizio, fine - inizio)).Trim();
        }

        private static string NomeToolLetturaStatico(string riga)
        {
            var idx = riga.IndexOf("nome=", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return "";
            idx += "nome=".Length;
            var fine = riga.IndexOf(" · ", idx, StringComparison.Ordinal);
            return (fine < 0 ? riga.Substring(idx) : riga.Substring(idx, fine - idx)).Trim();
        }

        private static string? FaseToolLetturaPerChatStatico(string riga)
        {
            var nome = NomeToolLetturaStatico(riga).ToLowerInvariant();
            return nome switch
            {
                "search_text" => "Ricerca nel codice…",
                "read_file" => "Lettura file…",
                "go_to_definition" => "Verifica collegamenti…",
                _ => "Esplorazione della solution…"
            };
        }

        private static string CategoriaStatico(string nome) => nome.ToLowerInvariant() switch
        {
            "search_text" => "ricerche",
            "read_file" => "letture",
            "go_to_definition" => "verifiche dei collegamenti",
            _ => "controlli"
        };
    }
}