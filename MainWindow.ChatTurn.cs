using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CodeMasterAI.Helper;
using CodeMasterAI.Helper.ChatProfilo;
using ChatTurnOrchestration = CodeMasterAI.Helper.ChatTurnOrchestration;

namespace CodeMasterAI;

public partial class MainWindow : IChatTurnHost
{
    private ChatTurnServizio? _chatTurn;

    private ChatTurnServizio AssicuraChatTurn()
        => _chatTurn ??= new ChatTurnServizio(this);

    /// <summary>Punto di ingresso per invio domanda da UI (chat, pulsanti, scorciatoie).</summary>
    private Task InviaDomandaAsync(
        string? domanda,
        string? testoVisibileUi = null,
        bool senzaBollaUtente = false,
        bool confermaDaPulsante = false)
        => AssicuraChatTurn().InviaDomandaAsync(domanda, testoVisibileUi, senzaBollaUtente, confermaDaPulsante);

    /// <summary>Implementazione IChatTurnHost: delega al metodo privato.</summary>
    Task IChatTurnHost.EseguiInvioDomandaAsync(
        string? domanda,
        string? testoVisibileUi,
        bool senzaBollaUtente,
        bool confermaDaPulsante)
        => EseguiInvioDomandaAsync(domanda, testoVisibileUi, senzaBollaUtente, confermaDaPulsante);

    /// <summary>
    /// Orchestra il turno di chat: validazione, transazioni patch, contesto Roslyn, esecuzione AI, risposta.
    /// Delega la logica di business a ChatTurnOrchestration; qui restano solo chiamate UI e gestione messaggi persistiti.
    /// </summary>
    private async Task EseguiInvioDomandaAsync(
        string? domanda,
        string? testoVisibileUi = null,
        bool senzaBollaUtente = false,
        bool confermaDaPulsante = false)
    {
        var testoDomanda = (domanda ?? "").Trim();
        if (string.IsNullOrWhiteSpace(testoDomanda))
            return;

        // 1) Validazione input e comandi speciali
        var profiloChat = ChatProfiloServizio.DaPreferenze();
        var validazione = ChatTurnOrchestration.ValidaInput(testoDomanda, _messaggiPersistiti, profiloChat);
        if (!validazione.Ok)
        {
            if (validazione.ÈComandoRegoleChat)
            {
                _invioInCorso = false;
                if (!AvvioSessioneHost.AppBloccataSenzaLicenza)
                    ImpostaBottoniInvioAbilitati(true);
                FocusCasellaInput();
                return; // Già gestito dentro ValidaInput (chiama ProvaGestisciComandoRegoleChat)
            }

            if (!string.IsNullOrWhiteSpace(validazione.MessaggioErrore))
            {
                MessageBox.Show(
                    validazione.MessaggioErrore,
                    "Regola non ammessa",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                FocusCasellaInput();
            }

            _invioInCorso = false;
            if (!AvvioSessioneHost.AppBloccataSenzaLicenza)
                ImpostaBottoniInvioAbilitati(true);
            FocusCasellaInput();
            return;
        }

        if (validazione.ÈComandoLibreria)
        {
            var esito = await CreaProgettoConConfermaAsync(libreria: true, nomeIniziale: validazione.NomeLibreria!, dallaChat: true);
            await MostraRispostaSempliceAsync(testoDomanda, testoVisibileUi, senzaBollaUtente, esito).ConfigureAwait(true);

            _invioInCorso = false;
            if (!AvvioSessioneHost.AppBloccataSenzaLicenza)
                ImpostaBottoniInvioAbilitati(true);
            FocusCasellaInput();
            return;
        }

        // 2) Controllo transazione patch in sospeso
        if (ChatTurnOrchestration.ControllaTransazioneInAttesa(_messaggiPersistiti, _solutionInfo, out var messaggioBlocco))
        {
            ImpostaStatus(messaggioBlocco!, busy: false);
            FocusCasellaInput();

            _invioInCorso = false;
            if (!AvvioSessioneHost.AppBloccataSenzaLicenza)
                ImpostaBottoniInvioAbilitati(true);
            return;
        }

        // 3) Se utente ha premuto Conferma e c'è test da registrare
        var azioneConferma = _azioneConfermaInAttesa;
        var confermaTestSuperato = confermaDaPulsante && azioneConferma == AzioneConfermaChat.TestSuperato;
        if (confermaTestSuperato)
        {
            var transazioneInAttesa = _messaggiPersistiti.LastOrDefault(m =>
                m.Tipo == "patch_transazione" || m.Tipo == "patch_transazione_recupero");

            if (transazioneInAttesa != null && !string.IsNullOrWhiteSpace(transazioneInAttesa.FileCandidati))
            {
                if (_solutionInfo?.SolutionDirectory != null)
                {
                    var ok = ChatTurnOrchestration.RegistraTestSuperato(_solutionInfo, transazioneInAttesa.FileCandidati, out var erroreTest);
                    if (!ok)
                    {
                        ImpostaStatus("Non posso registrare l'esito del test: " + (erroreTest ?? "solution non disponibile"), busy: false);
                        FocusCasellaInput();

                        _invioInCorso = false;
                        if (!AvvioSessioneHost.AppBloccataSenzaLicenza)
                            ImpostaBottoniInvioAbilitati(true);
                        return;
                    }
                }

                transazioneInAttesa.Tipo = "patch_transazione_verificata";
                SalvaConversazioneCorrente();
            }
        }

        ImpostaAzioneConfermaChat(AzioneConfermaChat.Nessuna);

        // 4) Setup turno
        if (!_invioInCorso)
        {
            _invioInCorso = true;
            ImpostaBottoniInvioAbilitati(false);
        }

        // 5) Config AI
        var config = SessioneAiRuntime.OttieniOPrepara(out var erroreConfig);
        if (config == null)
        {
            var msg = string.IsNullOrWhiteSpace(erroreConfig)
                ? "Servizio AI non configurato. Apri Impostazioni AI."
                : erroreConfig!;
            await MostraRispostaSempliceAsync(testoDomanda, testoVisibileUi, senzaBollaUtente, msg).ConfigureAwait(true);
            return;
        }

        // 6) Prepara messaggio utente per chat
        var idUser = Guid.NewGuid().ToString("N");
        var testoBolla = TestoBollaUtenteVisibile(testoDomanda, testoVisibileUi);
        var markerContinua = confermaDaPulsante || string.Equals(testoBolla, "Continua", StringComparison.OrdinalIgnoreCase);

        if (!senzaBollaUtente)
        {
            _messaggiPersistiti.Add(new MessaggioChatDto
            {
                Id = idUser,
                Autore = "utente",
                Testo = testoBolla,
                IsUser = true,
                Tipo = confermaDaPulsante ? "conferma_pulsante" : ""
            });
            // Cronologia subito (in testa), non a fine turno.
            List<string>? allegatiOra = null;
            if (_allegatiModuliPerScambio.TryGetValue(idUser, out var amOra))
                allegatiOra = amOra;
            _chatCronologiaManager?.AggiungiDomandaSubito(idUser, testoBolla, allegatiOra);
            SalvaConversazioneCorrente();
        }

        // Pulisce l'input dopo aver preso il testo
        TxtInput.Clear();
        AggiornaPlaceholderInput();

        ImpostaStatus(StatoFooterUtente.Connetto, busy: true, allowCancel: true);
        AggiungiLogServizio("Turno: inizio · solution=" + (_solutionInfo?.SolutionName ?? "(nessuna)") + " · domanda=" + Math.Min(testoDomanda.Length, 200) + "c");
        await PreparaScambioPerStreamAsync(idUser, testoBolla, null, markerContinua).ConfigureAwait(true);

        // 7) Applicazione patch confermata (solo da pulsante Conferma)
        var testoAiConPatch = confermaDaPulsante || SessioneModoChat.EFraseRifiutoPatch(testoDomanda)
            ? ApplicazionePatchDaChat.TrovaUltimoTestoAiConPatch(_messaggiPersistiti)
            : null;

        if (confermaDaPulsante && !string.IsNullOrWhiteSpace(testoAiConPatch))
        {
            await GestisciApplicazionePatchConfermataAsync(idUser, testoAiConPatch, testoDomanda, ct: _cts?.Token ?? CancellationToken.None);
            return;
        }

        // 8) Rifiuto patch da testo utente
        if (!confermaDaPulsante && !string.IsNullOrWhiteSpace(testoAiConPatch) && SessioneModoChat.EFraseRifiutoPatch(testoDomanda))
        {
            await GestisciRifiutoPatchAsync(idUser);
            return;
        }

        // 8b) Solo grafico/diagramma: fence inventario host, senza tool/LLM
        if (!confermaDaPulsante
            && !confermaTestSuperato
            && await ProvaCompletaDiagrammaLocaleAsync(
                    idUser,
                    testoDomanda,
                    _cts?.Token ?? CancellationToken.None).ConfigureAwait(true))
            return;

        // 9) Preparazione contesto Roslyn / evidenza
        MostraPassoProcessoInChat("Connetto al servizio AI…");
        await Dispatcher.Yield(DispatcherPriority.Background);

        var sceltaOpzioneBreve = SessioneModoChat.ESceltaOpzioneBreve(testoDomanda);
        var allegati = _allegati.PercorsiPath();
        var domandaPerEvidenza = sceltaOpzioneBreve
            ? testoDomanda
            : ArricchisciDomandaConFiloChat(testoDomanda, _messaggiPersistiti);

        var richiedeWorkspace = !sceltaOpzioneBreve
            && _solutionInfo != null
            && ContestoRoslynPerAgente.RichiedeWorkspaceMsBuild(domandaPerEvidenza);

        ImpostaStatus(
            sceltaOpzioneBreve
                ? "Applico la scelta…"
                : richiedeWorkspace
                    ? "Cerco i file rilevanti (filesystem + Roslyn)…"
                    : "Preparo il contesto della solution…",
            busy: true,
            allowCancel: true);

        if (!sceltaOpzioneBreve)
            MostraPassoProcessoInChat(richiedeWorkspace ? "Cerco i file rilevanti…" : "Preparo il contesto della solution…");
        else
            MostraPassoProcessoInChat("Applico la scelta…");

        await Dispatcher.Yield(DispatcherPriority.Background);

        ContestoRoslynPerAgente.Esito contestoRoslyn;
        if (richiedeWorkspace)
        {
            try
            {
                await HostWorkspaceSession.AssicuraAsync(
                    _solutionInfo!,
                    riga =>
                    {
                        if (!string.IsNullOrWhiteSpace(riga))
                            AggiungiLogServizio(riga);
                    },
                    _cts?.Token ?? CancellationToken.None).ConfigureAwait(true);
            }
            catch (OperationCanceledException) when ((_cts?.Token.IsCancellationRequested ?? false))
            {
                throw;
            }
            catch (Exception ex)
            {
                AggiungiLogServizio("Workspace Roslyn non disponibile; continuo con l'analisi dei file: " + ex.Message);
            }
        }

        contestoRoslyn = await ChatTurnOrchestration.CostruisciContestoRoslynAsync(
            _solutionInfo!,
            domandaPerEvidenza,
            allegati,
            riga => AggiungiLogServizio(riga),
            MostraPassoProcessoInChat,
            _cts?.Token ?? CancellationToken.None).ConfigureAwait(true);

        AggiungiLogServizio(contestoRoslyn.RiepilogoLog);
        var umanoFine = UmanizzaPassoHostPerChat(contestoRoslyn.RiepilogoLog);
        if (!string.IsNullOrWhiteSpace(umanoFine))
            MostraPassoProcessoInChat(umanoFine);

        // 10) Costruzione messaggi per LLM
        const int maxStoria = 12;
        var domandaPerLlm = sceltaOpzioneBreve
            ? SessioneModoChat.HintSceltaOpzionePerLlm(testoDomanda)
            : testoDomanda;

        if (confermaTestSuperato)
        {
            domandaPerLlm = "Il test della correzione appena applicata è stato superato. "
                + "Continua l'analisi richiesta nella conversazione e presenta soltanto il prossimo errore, "
                + "oppure chiudi se l'obiettivo è già soddisfatto. Non ripetere la correzione già verificata.";
        }

        var messaggiAi = ChatTurnOrchestration.CostruisciMessaggiAi(_messaggiPersistiti, domandaPerLlm, contestoRoslyn, maxStoria);
        AggiungiLogServizio(AgenteMicrosoft.RiepilogoMessaggiPerLog(messaggiAi));

        // 11) Esecuzione AI con streaming
        ImpostaStatus(StatoFooterUtente.ScrivoRisposta, busy: true, allowCancel: true);
        MostraPassoProcessoInChat("Invio all'assistente…");
        await Dispatcher.Yield(DispatcherPriority.Background);

        var datiInvocazione = new ChatTurnOrchestration.AiInvocazioneDati
        {
            Config = config,
            Messaggi = messaggiAi,
            DomandaPerPolicy = testoDomanda,
            Ct = _cts?.Token ?? CancellationToken.None,
            Solution = _solutionInfo,
            Modalita = _contestoUtente?.Modalita ?? ModalitaLavoroPolicy.Attuale()
        };

        var turnoEsito = await ChatTurnOrchestration.EseguiTurnoAiAsync(
            datiInvocazione,
            onToken: AccodaStreamRispostaConPrefissoProcesso,
            onLog: riga => AggiungiLogServizio(riga),
            onStatus: s =>
            {
                ImpostaStatus(s, busy: true, allowCancel: true);
                // Stesso testo della status bar → elenco puntato grigio in chat.
                var inChat = UmanizzaPassoHostPerChat(s)
                             ?? PassoChatUmano.SintesiFaseBreve(s);
                if (!string.IsNullOrWhiteSpace(inChat))
                    MostraPassoProcessoInChat(inChat);
                else if (!string.IsNullOrWhiteSpace(s)
                         && !EPassoSoloLogRumore(s)
                         && s!.Length < 120
                         && !s.StartsWith("Agente:", StringComparison.OrdinalIgnoreCase))
                    MostraPassoProcessoInChat(s.Trim());
            },
            onProcessStep: MostraPassoProcessoInChat).ConfigureAwait(true);

        // 12) Gestione esito turno
        if (turnoEsito.Annullato)
        {
            var riepilogo = turnoEsito.RiepilogoTool;
            if (!string.IsNullOrWhiteSpace(riepilogo))
                AggiungiLogServizio(riepilogo);

            ImpostaAzioneConfermaChat(AzioneConfermaChat.Nessuna);
            AggiungiLogServizio("Turno: annullato dall'utente");
            await FinalizzaTurnoInterrottoAsync(
                idUser,
                testoDomanda,
                "Operazione annullata.",
                riepilogo,
                statoFooter: StatoFooterUtente.Annullato).ConfigureAwait(true);
            return;
        }

        if (turnoEsito.Eccezione != null)
        {
            await GestisciErroreTurnoAsync(idUser, testoDomanda, turnoEsito.Eccezione, turnoEsito.RiepilogoTool)
                .ConfigureAwait(true);
            return;
        }

        // 13) Composizione risposta finale e azione conferma (processo grigio + risposta)
        NascondiFasiPreparazioneDopoRisposta();

        // Garanzia host: se l'utente ha chiesto un grafico e l'AI non ha emesso ```mermaid,
        // appendi il fence dall'inventario locale (stesso FATTO del prompt).
        var rispostaAi = AssicuraFenceMermaidSeRichiesto(testoDomanda, turnoEsito.Risposta);

        var azioneConfermaOrchestration = ChatTurnOrchestration.DeterminaAzioneConferma(rispostaAi, _contestoUtente);
        var azioneConfermaFinale = ConverteAzioneConferma(azioneConfermaOrchestration);
        ImpostaAzioneConfermaChat(azioneConfermaFinale);

        var testoChat = ComponiTestoFinaleConProcesso(rispostaAi);
        if (!string.IsNullOrWhiteSpace(turnoEsito.RiepilogoTool))
            testoChat = (testoChat ?? "").TrimEnd() + "\n\n" + turnoEsito.RiepilogoTool.Trim();

        _messaggiPersistiti.Add(new MessaggioChatDto
        {
            Id = Guid.NewGuid().ToString("N"),
            Autore = "assistente",
            Testo = testoChat,
            IsUser = false
        });

        SalvaConversazioneCorrente();

        // Aggiunge lo scambio alla cronologia per navigazione ▲/▼
        List<string>? allegatiModuli = null;
        if (_allegatiModuliPerScambio.TryGetValue(idUser, out var am))
            allegatiModuli = am;
        _chatCronologiaManager?.AggiungiScambio(idUser, testoDomanda, testoChat, allegatiModuli);

        AccodaAggiornamentoStream(testoChat);
        await CompletaTracciaChatAsync().ConfigureAwait(true);
        // Solo #ai-body corrente: niente rebuild transcript (fallback Naviga è in Finalizza).
        await FinalizzaUltimoScambioInChatAsync(idUser).ConfigureAwait(true);

        AggiungiLogServizio("Turno: completato · risposta=" + rispostaAi.Length + "c" + (testoChat.Length != rispostaAi.Length ? " · con processo" : ""));
        ImpostaStatus(StatoFooterUtente.Completata, busy: false);

        _invioInCorso = false;
        if (!AvvioSessioneHost.AppBloccataSenzaLicenza)
            ImpostaBottoniInvioAbilitati(true);
        FocusCasellaInput();
    }

    /// <summary>Gestisce applicazione patch confermata da pulsante Conferma.</summary>
    private async Task GestisciApplicazionePatchConfermataAsync(string idUser, string testoAiConPatch, string testoDomanda, CancellationToken ct)
    {
        MostraPassoProcessoInChat("Salvo le modifiche…");
        await Dispatcher.Yield(DispatcherPriority.Background);
        ImpostaStatus("Salvo le modifiche…", busy: true, allowCancel: true);

        var esitoPatch = await ChatTurnOrchestration.ApplicaPatchConfermataAsync(testoAiConPatch, _solutionInfo, _contestoUtente, ct).ConfigureAwait(true);

        if (esitoPatch.Ok)
            SchedaSessioneRuntime.AggiungiDecisione(_solutionInfo, esitoPatch.MessaggioChat);

        AggiungiLogServizio(esitoPatch.Ok
            ? "Modifiche salvate · file=" + esitoPatch.FileModificati.Count
            : "Modifiche non salvate · " + esitoPatch.MessaggioChat);

        _messaggiPersistiti.Add(new MessaggioChatDto
        {
            Id = idUser + "_ai",
            Autore = "assistente",
            Testo = esitoPatch.MessaggioChat,
            IsUser = false,
            Tipo = string.IsNullOrWhiteSpace(esitoPatch.IdTransazione)
                ? ""
                : esitoPatch.Ok ? "patch_transazione" : "patch_transazione_recupero",
            FileCandidati = esitoPatch.IdTransazione
        });

        SalvaConversazioneCorrente();

        // Aggiunge lo scambio alla cronologia per navigazione ▲/▼
        List<string>? allegatiModuli = null;
        if (_allegatiModuliPerScambio.TryGetValue(idUser, out var am))
            allegatiModuli = am;
        _chatCronologiaManager?.AggiungiScambio(idUser, testoDomanda, esitoPatch.MessaggioChat, allegatiModuli);

        AccodaAggiornamentoStream(esitoPatch.MessaggioChat);
        await CompletaTracciaChatAsync().ConfigureAwait(true);
        await FinalizzaUltimoScambioInChatAsync(idUser).ConfigureAwait(true);

        ImpostaAzioneConfermaChat(esitoPatch.Ok ? AzioneConfermaChat.TestSuperato : AzioneConfermaChat.Nessuna);
        ImpostaStatus(esitoPatch.Ok ? "Modifiche salvate." : "Modifiche non salvate.", busy: false);

        _invioInCorso = false;
        if (!AvvioSessioneHost.AppBloccataSenzaLicenza)
            ImpostaBottoniInvioAbilitati(true);
        FocusCasellaInput();
    }

    /// <summary>Gestisce rifiuto patch da testo utente (es. "no", "annulla").</summary>
    private async Task GestisciRifiutoPatchAsync(string idUser)
    {
        const string msgRifiuto = "Va bene, non cambio nulla. Dimmi pure come vuoi procedere.";
        AggiungiLogServizio("Modifiche: rifiutate dall'utente");

        _messaggiPersistiti.Add(new MessaggioChatDto
        {
            Id = Guid.NewGuid().ToString("N"),
            Autore = "assistente",
            Testo = msgRifiuto,
            IsUser = false
        });

        SalvaConversazioneCorrente();

        // Recupera la domanda originale per la cronologia
        string? domandaOriginale = null;
        var msgUser = _messaggiPersistiti.FirstOrDefault(m => m != null && m.IsUser && string.Equals(m.Id, idUser, StringComparison.Ordinal));
        if (msgUser != null)
            domandaOriginale = msgUser.Testo;

        // Aggiunge lo scambio alla cronologia per navigazione ▲/▼
        List<string>? allegatiModuli = null;
        if (_allegatiModuliPerScambio.TryGetValue(idUser, out var am))
            allegatiModuli = am;
        _chatCronologiaManager?.AggiungiScambio(idUser, domandaOriginale ?? "", msgRifiuto, allegatiModuli);

        AccodaAggiornamentoStream(msgRifiuto);
        await CompletaTracciaChatAsync().ConfigureAwait(true);
        await FinalizzaUltimoScambioInChatAsync(idUser).ConfigureAwait(true);
        ImpostaStatus("Nessuna modifica salvata.", busy: false);

        _invioInCorso = false;
        if (!AvvioSessioneHost.AppBloccataSenzaLicenza)
            ImpostaBottoniInvioAbilitati(true);
        FocusCasellaInput();
    }

    /// <summary>
    /// Errore/timeout AI: conserva bozza già in chat (processo + testo ricevuto) e accoda l’errore.
    /// Non sostituisce/cancella ciò che era già formattato e mostrato.
    /// </summary>
    private async Task GestisciErroreTurnoAsync(string idUser, string testoDomanda, Exception ex, string riepilogoTool)
    {
        var msgErrore = (ex.Message ?? "Errore servizio AI.").Trim();

        ImpostaAzioneConfermaChat(
            ChatLayerAI.Llm.ServizioAiAvvisi.ETimeout(msgErrore)
                ? AzioneConfermaChat.Riprova
                : AzioneConfermaChat.Nessuna);

        AggiungiLogServizio(AgenteMicrosoft.FormattaErroreAgente(ex));
        AppLogger.Error("Turno chat fallito", ex);

        await FinalizzaTurnoInterrottoAsync(
            idUser,
            testoDomanda,
            msgErrore,
            riepilogoTool,
            statoFooter: PrimoRigoStato(msgErrore)).ConfigureAwait(true);
    }

    /// <summary>Chiude un turno interrotto tenendo la bozza streammata e accodando codaErrore.</summary>
    private async Task FinalizzaTurnoInterrottoAsync(
        string idUser,
        string testoDomanda,
        string codaErrore,
        string? riepilogoTool,
        string? statoFooter)
    {
        NascondiFasiPreparazioneDopoRisposta();

        var bozza = ComponiTestoFinaleConProcesso(_streamAgenteAccumulo);
        var coda = (codaErrore ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(riepilogoTool))
            coda = (coda.Length == 0 ? "" : coda + "\n\n")
                   + "Attività svolte prima dell'interruzione: " + riepilogoTool.Trim();

        var testoChat = string.IsNullOrWhiteSpace(bozza)
            ? coda
            : (string.IsNullOrWhiteSpace(coda) ? bozza : bozza.TrimEnd() + "\n\n" + coda);
        if (string.IsNullOrWhiteSpace(testoChat))
            testoChat = "Operazione interrotta.";

        _messaggiPersistiti.Add(new MessaggioChatDto
        {
            Id = Guid.NewGuid().ToString("N"),
            Autore = "assistente",
            Testo = testoChat,
            IsUser = false
        });

        SalvaConversazioneCorrente();

        string? domandaOriginale = null;
        var msgUser = _messaggiPersistiti.FirstOrDefault(m =>
            m != null && m.IsUser && string.Equals(m.Id, idUser, StringComparison.Ordinal));
        if (msgUser != null)
            domandaOriginale = msgUser.Testo;
        if (string.IsNullOrWhiteSpace(domandaOriginale))
            domandaOriginale = testoDomanda;

        List<string>? allegatiModuli = null;
        if (_allegatiModuliPerScambio.TryGetValue(idUser, out var am))
            allegatiModuli = am;
        _chatCronologiaManager?.AggiungiScambio(idUser, domandaOriginale ?? "", testoChat, allegatiModuli);

        AccodaAggiornamentoStream(testoChat);
        await CompletaTracciaChatAsync().ConfigureAwait(true);
        await FinalizzaUltimoScambioInChatAsync(idUser).ConfigureAwait(true);

        ImpostaStatus(string.IsNullOrWhiteSpace(statoFooter) ? StatoFooterUtente.Pronto : statoFooter, busy: false);

        _invioInCorso = false;
        if (!AvvioSessioneHost.AppBloccataSenzaLicenza)
            ImpostaBottoniInvioAbilitati(true);
        FocusCasellaInput();
    }

    /// <summary>Mostra risposta semplice (comandi libreria, errori config) senza streaming.</summary>
    async Task MostraRispostaSempliceAsync(
        string testoDomanda,
        string? testoVisibileUi,
        bool senzaBollaUtente,
        string rispostaAssistente)
    {
        try
        {
            ImpostaAzioneConfermaChat(AzioneConfermaChat.Nessuna);
            TxtInput.Clear();

            if (!senzaBollaUtente)
            {
                _messaggiPersistiti.Add(new MessaggioChatDto
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Autore = "utente",
                    Testo = TestoBollaUtenteVisibile(testoDomanda, testoVisibileUi),
                    IsUser = true
                });
            }

            _messaggiPersistiti.Add(new MessaggioChatDto
            {
                Id = Guid.NewGuid().ToString("N"),
                Autore = "assistente",
                Testo = rispostaAssistente,
                IsUser = false
            });

            SalvaConversazioneCorrente();

            // Aggiunge lo scambio alla cronologia per navigazione ▲/▼
            List<string>? allegatiModuli = null;
            var idUser = _messaggiPersistiti.LastOrDefault(m => m != null && m.IsUser)?.Id;
            if (idUser != null && _allegatiModuliPerScambio.TryGetValue(idUser, out var am))
                allegatiModuli = am;
            if (idUser != null)
                _chatCronologiaManager?.AggiungiScambio(idUser, testoDomanda, rispostaAssistente, allegatiModuli);

            NavigaConversazioneInFondo();
            ImpostaStatus(StatoFooterUtente.Pronto, busy: false);
            await Task.CompletedTask.ConfigureAwait(true);
        }
        finally
        {
            _invioInCorso = false;
            if (!AvvioSessioneHost.AppBloccataSenzaLicenza)
                ImpostaBottoniInvioAbilitati(true);
            FocusCasellaInput();
        }
    }

    /// <summary>Testo visibile bolla utente: usa testoVisibileUi se presente, altrimenti domanda trimmata.</summary>
    static string TestoBollaUtenteVisibile(string testoDomanda, string? testoVisibileUi)
    {
        if (!string.IsNullOrWhiteSpace(testoVisibileUi))
            return testoVisibileUi.Trim();

        return (testoDomanda ?? "").Trim();
    }

    /// <summary>
    /// True se la domanda di grafico impone filtri/perimetro: meglio domande AI che fence automatico.
    /// </summary>
    static bool DomandaGraficoHaVincoliPerimetro(string? domanda)
    {
        var d = (domanda ?? "").Trim().ToLowerInvariant();
        if (d.Length == 0)
            return false;
        return d.Contains("solo ", StringComparison.Ordinal)
               || d.Contains(" soltanto", StringComparison.Ordinal)
               || d.Contains("senza ", StringComparison.Ordinal)
               || d.Contains("esclud", StringComparison.Ordinal)
               || d.Contains("elimina", StringComparison.Ordinal)
               || d.Contains("togli", StringComparison.Ordinal)
               || d.Contains("tranne", StringComparison.Ordinal)
               || d.Contains("eccetto", StringComparison.Ordinal)
               || d.Contains("classi", StringComparison.Ordinal)
               || d.Contains("metodi", StringComparison.Ordinal)
               || d.Contains("amministrativ", StringComparison.Ordinal)
               || d.Contains("gestional", StringComparison.Ordinal)
               || d.Contains("filtra", StringComparison.Ordinal)
               || d.Contains("filtro", StringComparison.Ordinal);
    }

    /// <summary>
    /// Domanda solo-visualizzazione con inventario pronto: una riga + fence Mermaid, senza AI/tool.
    /// </summary>
    /// <returns>True se il turno è già chiuso in chat; false per continuare con il percorso AI.</returns>
    async Task<bool> ProvaCompletaDiagrammaLocaleAsync(
        string idUser,
        string testoDomanda,
        CancellationToken ct)
    {
        if (SessioneModoChat.ESceltaOpzioneBreve(testoDomanda))
            return false;
        if (!ChatLayerAI.Prompt.PromptComposer.ERichiestaSoloVisualizzazione(testoDomanda))
            return false;
        // Con filtri/perimetro («solo moduli X», «senza classi») lascia all'AI le domande.
        if (DomandaGraficoHaVincoliPerimetro(testoDomanda))
            return false;
        if (_solutionInfo == null || string.IsNullOrWhiteSpace(_solutionInfo.SolutionDirectory))
            return false;

        ImpostaStatus("Preparo il diagramma…", busy: true, allowCancel: true);
        MostraPassoProcessoInChat("Preparo il diagramma…");
        await Dispatcher.Yield(DispatcherPriority.Background);

        ContestoSolutionSessione.Bundle? bundle;
        try
        {
            bundle = await ContestoSolutionSessione.AssicuraAsync(
                    _solutionInfo,
                    ct,
                    riga =>
                    {
                        if (!string.IsNullOrWhiteSpace(riga))
                            AggiungiLogServizio(riga);
                    })
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AggiungiLogServizio("Diagramma locale: inventario non disponibile — " + ex.Message);
            return false;
        }

        if (bundle == null || bundle.Voci.Count == 0)
            return false;

        var fence = InventarioProgettiSolution.FormatoMermaidFenceDaVoci(
            bundle.Voci, testoDomanda, nomeSoluzione: null);
        if (string.IsNullOrWhiteSpace(fence))
            return false;

        NascondiFasiPreparazioneDopoRisposta();
        ImpostaAzioneConfermaChat(AzioneConfermaChat.Nessuna);

        // Un solo contenuto finale (niente diario tool da «azzerare» al finalize).
        var rispostaAi = "Relazioni tra i moduli della solution:\n\n" + fence.Trim();

        _messaggiPersistiti.Add(new MessaggioChatDto
        {
            Id = Guid.NewGuid().ToString("N"),
            Autore = "assistente",
            Testo = rispostaAi,
            IsUser = false
        });

        SalvaConversazioneCorrente();

        List<string>? allegatiModuli = null;
        if (_allegatiModuliPerScambio.TryGetValue(idUser, out var am))
            allegatiModuli = am;
        _chatCronologiaManager?.AggiungiScambio(idUser, testoDomanda, rispostaAi, allegatiModuli);

        await CompletaTracciaChatAsync().ConfigureAwait(true);
        await FinalizzaUltimoScambioInChatAsync(idUser).ConfigureAwait(true);

        AggiungiLogServizio("Turno: diagramma locale · risposta=" + rispostaAi.Length + "c");
        ImpostaStatus(StatoFooterUtente.Completata, busy: false);

        _invioInCorso = false;
        if (!AvvioSessioneHost.AppBloccataSenzaLicenza)
            ImpostaBottoniInvioAbilitati(true);
        FocusCasellaInput();
        return true;
    }

    /// <summary>
    /// Se la domanda chiede un grafico e la risposta AI non ha ```mermaid, appende il fence
    /// dall'inventario solution (stesso contenuto già in prompt come FATTO).
    /// </summary>
    string AssicuraFenceMermaidSeRichiesto(string? domanda, string? rispostaAi)
    {
        var risposta = (rispostaAi ?? "").TrimEnd();
        if (!ContestoSolutionSessione.DomandaVuoleMermaid(domanda)
            && !ChatLayerAI.Prompt.PromptComposer.VuoleDiagrammaOGrafico(domanda))
            return risposta;

        if (risposta.IndexOf("```mermaid", StringComparison.OrdinalIgnoreCase) >= 0)
            return risposta.Length > 0 ? risposta : (rispostaAi ?? "");

        if (_solutionInfo == null || string.IsNullOrWhiteSpace(_solutionInfo.SolutionDirectory))
            return risposta.Length > 0 ? risposta : (rispostaAi ?? "");

        try
        {
            var bundle = ContestoSolutionSessione.ProvaGet(_solutionInfo);
            if (bundle == null || bundle.Voci.Count == 0)
                return risposta.Length > 0 ? risposta : (rispostaAi ?? "");

            var fence = InventarioProgettiSolution.FormatoMermaidFenceDaVoci(
                bundle.Voci, domanda, nomeSoluzione: null);
            if (string.IsNullOrWhiteSpace(fence))
                return risposta.Length > 0 ? risposta : (rispostaAi ?? "");

            AggiungiLogServizio("Mermaid: fence locale aggiunto (l'assistente non l'aveva emesso)");
            if (risposta.Length == 0)
                return "Relazioni tra i moduli della solution:\n\n" + fence.Trim();

            return risposta + "\n\n" + fence.Trim();
        }
        catch (Exception ex)
        {
            AggiungiLogServizio("Mermaid: impossibile aggiungere fence locale — " + ex.Message);
            return risposta.Length > 0 ? risposta : (rispostaAi ?? "");
        }
    }

    /// <summary>
    /// Arricchisce domanda breve con contesto dalle ultime bolle utente (stack trace, exception, messaggi lunghi).
    /// </summary>
    static string ArricchisciDomandaConFiloChat(
        string domandaCorrente,
        IReadOnlyList<MessaggioChatDto>? cronologia)
    {
        var d = (domandaCorrente ?? "").Trim();
        if (d.Length >= 500 || cronologia == null || cronologia.Count == 0)
            return d;

        var pezzi = new System.Text.StringBuilder();
        var presi = 0;

        for (var i = cronologia.Count - 1; i >= 0 && presi < 2; i--)
        {
            var m = cronologia[i];
            if (m == null || !m.IsUser)
                continue;

            var t = (m.Testo ?? "").Trim();
            if (t.Length == 0)
                continue;

            if (string.Equals(t, d, StringComparison.Ordinal))
                continue;

            var utile = t.IndexOf("StackTrace", StringComparison.OrdinalIgnoreCase) >= 0
                        || t.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0
                        || t.IndexOf("Messaggio", StringComparison.OrdinalIgnoreCase) >= 0
                        || t.Length >= 180;

            if (!utile)
                continue;

            if (pezzi.Length > 0)
                pezzi.Insert(0, "\n\n");

            pezzi.Insert(0, t.Length > 6000 ? t.Substring(0, 6000) : t);
            presi++;
        }

        if (pezzi.Length == 0)
            return d;

        return pezzi + "\n\nDomanda corrente: " + d;
    }

    /// <summary>Gestisce eventi dal servizio chat (primo token, log, ecc.).</summary>
    private void OnEventChatServizio(string evento)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => OnEventChatServizio(evento)));
            return;
        }

        if (!_primoTokenUiSegnalato
            && evento != null
            && evento.IndexOf("Primo token", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            _primoTokenUiSegnalato = true;
            FermaTimerAttesa();
            AggiungiLogServizio("Primo token ricevuto");
            FlushLeggoBatchInChat();
            ImpostaStatus(StatoFooterUtente.ScrivoRisposta, busy: true, allowCancel: true);
            PassoElaborazione(StatoFooterUtente.ScrivoRisposta);
            return;
        }

        if (!string.IsNullOrWhiteSpace(evento))
            AggiungiLogServizio(evento!);
    }

    /// <summary>Converte enum AzioneConferma (orchestration) in AzioneConfermaChat (MainWindow).</summary>
    private static AzioneConfermaChat ConverteAzioneConferma(ChatTurnOrchestration.AzioneConferma azione)
        => azione switch
        {
            ChatTurnOrchestration.AzioneConferma.ConfermaModifiche => AzioneConfermaChat.ConfermaModifiche,
            ChatTurnOrchestration.AzioneConferma.Continua => AzioneConfermaChat.Continua,
            ChatTurnOrchestration.AzioneConferma.Riprova => AzioneConfermaChat.Riprova,
            ChatTurnOrchestration.AzioneConferma.TestSuperato => AzioneConfermaChat.TestSuperato,
            _ => AzioneConfermaChat.Nessuna
        };
}