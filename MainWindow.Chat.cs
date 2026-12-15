using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CheckUpdate;
using AgentAiHelper.Profile;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;
using CodeMasterAI.Helper.ChatProfilo;
using CodeMasterAI.Pages;
using AgentAiHelper;
using AgentAiHelper.Models;
using AgentAiHelper.Wpf;
using SolutionInfo = CodeMasterAI.Helper.SolutionInfo;
using Microsoft.Web.WebView2.Core;

namespace CodeMasterAI;

/// <summary>Gestisce i comandi della chat e le finestre richiamate dal menu.</summary>
public partial class MainWindow
{
    private bool _sospendiEventoStatoComunicazione;

    private bool HaDatiDropAllegato(IDataObject data)
    {
        if (data == null)
            return false;
        return data.GetDataPresent(TreePathListFormat)
            || data.GetDataPresent(TreePathFormat)
            || data.GetDataPresent(DataFormats.FileDrop);
    }

    private void ZonaInput_OnPreviewDragOver(object sender, DragEventArgs e)
    {
        if (HaDatiDropAllegato(e.Data))
        {
            e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            return;
        }
        e.Effects = DragDropEffects.None;
            e.Handled = true;
    }

    private void ZonaInput_OnDragOver(object sender, DragEventArgs e)
    {
        ZonaInput_OnPreviewDragOver(sender, e);
    }

    private void ZonaInput_OnPreviewDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        ElaboraDropAllegati(e.Data);
    }

    private void ZonaInput_OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        ElaboraDropAllegati(e.Data);
    }

    private void ElaboraDropAllegati(IDataObject data)
    {
        var paths = EstraiPercorsiDaDrop(data);
        foreach (var path in paths)
            AggiungiPathSoloSeContestoSoluzione(path);
    }

    private static List<string> EstraiPercorsiDaDrop(IDataObject data)
    {
        var paths = new List<string>();
        if (data == null)
            return paths;

        if (data.GetDataPresent(TreePathListFormat) && data.GetData(TreePathListFormat) is string[] lista) 
            paths.AddRange(lista.Where(f => !string.IsNullOrWhiteSpace(f)));

        else if (data.GetDataPresent(TreePathFormat))
        {
            var p = data.GetData(TreePathFormat) as string;

            if (!string.IsNullOrWhiteSpace(p))
                paths.Add(p!);
        }
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files)
            paths.AddRange(files.Where(f => !string.IsNullOrWhiteSpace(f)));

        return paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void TxtInput_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Ctrl+V / Shift+Ins: gestiti da ApplicationCommands.Paste (testo in casella; immagini/file → allegati).
        if (e.Key == Key.Enter || e.Key == Key.Return)
        {
            // Invio = invia; Shift+Invio = nuova riga.
            if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
                return;
            e.Handled = true;
            if (BtnInvia.IsEnabled)
                Invia_OnClick(BtnInvia, new RoutedEventArgs());
        }
    }

    private void TxtInput_Paste_OnExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        e.Handled = true;
        IncollaDaAppunti(testoNellaCasella: true);
    }

    private void TxtInput_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        AggiornaPlaceholderInput();
    }

    private void AggiornaPlaceholderInput()
    {
        if (TxtInputPlaceholder == null || TxtInput == null)
            return;
        TxtInputPlaceholder.Text = PlaceholderPerStatoChat();
        TxtInputPlaceholder.Visibility = string.IsNullOrEmpty(TxtInput.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private string PlaceholderPerStatoChat()
    {
        if (_contestoUtente == null)
            return "Scrivi la domanda…";
        return _contestoUtente.Stato switch
        {
            StatoComunicazione.Obiettivo => "Scrivi l’obiettivo della sessione…",
            StatoComunicazione.Decisioni => "Aggiungi una decisione…",
            StatoComunicazione.Vincoli => "Aggiungi un vincolo…",
            StatoComunicazione.PuntiAperti => "Aggiungi un punto aperto…",
            StatoComunicazione.FileInLavoro => "Aggiungi un file in lavoro…",
            _ => "Scrivi la domanda…"
        };
    }

    /// <summary>Pulsante Incolla / Ctrl+V: testo nella casella; immagini e file leggibili come allegati.</summary>
    private void IncollaTestoNellInput_OnClick(object sender, RoutedEventArgs e)
        => IncollaDaAppunti(testoNellaCasella: true);

    /// <summary>Menu «Incolla come allegato»: testo → file .txt allegato; immagini/file come allegati.</summary>
    private void IncollaComeAllegato_OnClick(object sender, RoutedEventArgs e)
        => IncollaDaAppunti(testoNellaCasella: false);

    /// <param name="testoNellaCasella">true = testo nell'input; false = testo salvato come allegato .txt.</param>
    private void IncollaDaAppunti(bool testoNellaCasella)
    {
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var drop = Clipboard.GetFileDropList();
                var paths = new List<string>();
                if (drop != null)
                {
                    foreach (string? p in drop)
                    {
                        if (!string.IsNullOrWhiteSpace(p))
                            paths.Add(p);
                    }
                }

                if (paths.Count > 0)
                {
                    var n = _allegati.AggiungiPercorsi(paths, p => Path.GetFileName(p) ?? p);
                    AggiornaUiAllegati();
                    ImpostaStatus(n > 0
                        ? (n == 1 ? "File allegato alla domanda." : n + " file allegati alla domanda.")
                        : "Nessun file nuovo da allegare (già presenti o non leggibili).");
                    return;
                }
            }

            if (Clipboard.ContainsImage())
            {
                if (_allegati.ProvaIncollaAppunti(out var errImg, out var gestito) && gestito)
                {
                    AggiornaUiAllegati();
                    ImpostaStatus("Immagine allegata alla domanda.");
                    return;
                }
                if (!string.IsNullOrWhiteSpace(errImg))
                    ImpostaStatus(errImg!);
                return;
            }

            if (!Clipboard.ContainsText())
            {
                ImpostaStatus("Nessun testo, immagine o file negli appunti.");
                return;
            }

            var testo = Clipboard.GetText() ?? "";
            if (testo.Length == 0)
            {
                ImpostaStatus("Nessun testo negli appunti.");
                return;
            }

            if (testoNellaCasella)
            {
                InserisciTestoNellInput(testo);
                ImpostaStatus("Testo incollato nella casella.");
                return;
            }

            var cartella = CartellaAllegatiInputIncolla();
            if (!_allegati.AggiungiTestoIncollato(testo, cartella, out var errTxt, out _))
            {
                ImpostaStatus(string.IsNullOrWhiteSpace(errTxt) ? "Allegato testo non riuscito." : errTxt!);
                return;
            }

            AggiornaUiAllegati();
            ImpostaStatus("Testo allegato alla domanda (file .txt).");
        }
        catch (Exception ex)
        {
            ImpostaStatus("Incolla non riuscita: " + ex.Message);
        }
    }

    private void InserisciTestoNellInput(string testo)
    {
        if (TxtInput == null)
            return;
        var attuale = TxtInput.Text ?? "";
        var start = TxtInput.SelectionStart;
        if (start < 0)
            start = attuale.Length;
        if (start > attuale.Length)
            start = attuale.Length;
        var len = TxtInput.SelectionLength;
        if (len < 0)
            len = 0;
        if (start + len > attuale.Length)
            len = attuale.Length - start;

        TxtInput.Text = attuale.Substring(0, start) + testo + attuale.Substring(start + len);
        TxtInput.CaretIndex = start + testo.Length;
        TxtInput.Focus();
        AggiornaPlaceholderInput();
    }

    /// <summary>`.cmai/allegati-input` sulla solution aperta (file testo da Incolla).</summary>
    private string? CartellaAllegatiInputIncolla()
    {
        var root = _solutionInfo?.SolutionDirectory;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return null;
        return Path.Combine(root, ".cmai", "allegati-input");
    }

    private void RimuoviAllegato_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ChatAllegato a })
        {
            _allegati.Rimuovi(a);
            AggiornaUiAllegati();
        }
    }

    private void RimuoviTuttiAllegati_OnClick(object sender, RoutedEventArgs e)
    {
        if (!_allegati.HaAllegati)
            return;
        _allegati.Pulisci();
        AggiornaUiAllegati();
        ImpostaStatus("Allegati rimossi.");
    }

    private void AggiornaUiAllegati()
    {
        ListaAllegatiInput.ItemsSource = _allegati.Voci;
        // Collapsed: senza chip lo spazio va al TextBox; con allegati i chip stanno sopra.
        PannelloAllegatiInput.Visibility = _allegati.HaAllegati ? Visibility.Visible : Visibility.Collapsed;
        BtnRimuoviTuttiAllegati.Visibility = _allegati.HaAllegati ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PreferenzeHost_OnClick(object sender, RoutedEventArgs e)
    {
        var dlg = new ImpostazioniHostWindow { Owner = this };
        var ok = dlg.ShowDialog() == true;
        if (dlg.ApriWizardProduzioneDopoChiusura)
        {
            ProvaGateProduzioneERuolo(obbligatorio: false, PreferenzeHostStore.CaricaProduzionePercorso());
            return;
        }
        if (!ok)
            return;
        _contestoUtente.ImpostaDefaultDopoSceltaModalita();
        _defaultStatoUtenteApplicato = true;
        if (dlg.ResetDbECacheEseguito)
            DopoResetDbECacheSolution();
        AggiornaSystemPromptBootstrap();
        ApplicaProfiloChatAlWebView();
        AssicuraSceltaRuoloAllAvvio();
        AggiornaVisibilitaEsporta();
        AggiornaEtichettaApriIde();
        RicaricaComboComandi();
    }

    /// <summary>Dopo Reset DB/cache in Preferenze: svuota UI e richiede modalità.</summary>
    private void DopoResetDbECacheSolution()
    {
        try
        {
            EseguiSvuotaGenerale(archiviaInStorico: false, riapriSessioneArchivio: false, conservaModuli: false, pulisciLog: true);
            CaricaLogServizioPersistito();
            ApplicaLayoutSplitPersistito();
            if (_solutionInfo != null)
            {
                SchedaSessioneRuntime.Carica(_solutionInfo);
                if (!PreferenzeHostStore.EModalitaLavoroScelta())
                    ProvaGateProduzioneERuolo(obbligatorio: true, PreferenzeHostStore.CaricaProduzionePercorso());
            }
            AggiungiLogServizio("Reset DB e cache .cmai completato.");
        }
        catch (System.Exception ex)
        {
            AggiungiLogServizio("Reset .cmai: " + ex.Message);
        }
    }

    private async void ApplicaProfiloChatAlWebView()
    {
        if (!_chatWebViewPronto || ChatTranscript.CoreWebView2 == null)
            return;
        try
        {
            var prog = PreferenzeHostStore.CaricaLivelloOutputChat() == ChatOutputLevel.Programmatore;
            await ChatTranscript.CoreWebView2
                .ExecuteScriptAsync(ChatTranscriptHtml.ScriptImpostaProfiloProgrammatore(prog))
                .ConfigureAwait(true);
        }
        catch { /* ignore */ }
    }

    private void SchedaSessione_OnClick(object sender, RoutedEventArgs e)
    {
        if (_solutionInfo == null)
        {
            MessageBox.Show(this, "Apri prima una soluzione o una cartella.",
                "Sessione attiva", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dlg = new SchedaSessioneWindow(_solutionInfo) { Owner = this };
        dlg.ShowDialog();
    }

    private void Ai_OnClick(object sender, RoutedEventArgs e)
        => ApriImpostazioniAi(apriTabPrompt: false);

    private void ApriImpostazioniAiPromptSoluzione()
        => ApriImpostazioniAi(apriTabPrompt: true);

    private void ApriImpostazioniAi(bool apriTabPrompt)
    {
        try
        {
            var callbacks = new ConsultaAiPreferenzeHostCallbacks
            {
                Carica = PreferenzeAiStore.Carica,
                Salva = dto =>
                {
                    PreferenzeAiStore.Salva(dto);
                    PreferenzeAiStore.ApplicaABootstrap();
                    SessioneAiRuntime.Invalida();
                    SessioneAiRuntime.Prepara();
                    AggiornaIntestazioneServizioAi();
                },
                CaricaPromptUtente = () => PromptUtenteStore.Carica(_solutionInfo),
                SalvaPromptUtente = testo =>
                {
                    if (_solutionInfo == null)
                        return;
                    PromptUtenteStore.Salva(_solutionInfo, testo);
                    AggiornaSystemPromptBootstrap();
                },
                PromptUtenteModificabile = () => _solutionInfo != null,
                MessaggioPromptUtente = _solutionInfo == null
                    ? "Apri una soluzione per modificare le istruzioni in Prompt soluzione."
                    : "Scrivi qui le istruzioni per questa soluzione, poi Salva. Vale per le nuove domande.",
                EsempioPromptUtente = () => PromptUtenteEsempio.Testo
            };
            Pages.ImpostazioniAiWindow.MostraDialogo(this, callbacks, soloCloud: true, apriTabPrompt: apriTabPrompt);
            PreferenzeAiStore.ApplicaABootstrap();
            SessioneAiRuntime.Invalida();
            SessioneAiRuntime.Prepara();
            AggiornaSystemPromptBootstrap();
            AggiornaIntestazioneServizioAi();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Impossibile aprire Impostazioni AI.\n\n" + (ex.Message ?? ""),
                "Impostazioni AI",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            AggiungiLogServizio("Impostazioni AI: " + (ex.Message ?? ex.GetType().Name));
        }
    }

    /// <summary>Apre la gestione SoftStore dal menu o dalla barra e aggiorna lo stato al ritorno.</summary>
    private void AttivaLicenza_OnClick(object sender, RoutedEventArgs e)
    {
        HostLicenza.MostraStatoLicenza(this);
        if (!Dispatcher.HasShutdownStarted && IsLoaded)
            AggiornaUiLicenzaTrial();
    }

    private void LicenzaAttivata_OnClick(object sender, RoutedEventArgs e) =>
        AttivaLicenza_OnClick(sender, e);

    private void Help_OnClick(object sender, RoutedEventArgs e)
    {
        var opt = new CustomHelpGenerate.HelpOpzioni { TitoloFinestra = "Manuale CodeMasterAI" };
        var baseDir = AppDomain.CurrentDomain.BaseDirectory ?? "";
        var path = Path.Combine(baseDir, "Help", "manuale-operativo.html");
        if (File.Exists(path))
            CustomHelpGenerate.HelpEngine.ApriDaFile(this, path, opt);
        else
            CustomHelpGenerate.HelpEngine.ApriDaEmbedded(
                this, Assembly.GetExecutingAssembly(), "manuale-operativo.html", opt);
    }

    private void Aggiornamenti_OnClick(object sender, RoutedEventArgs e)
    {
        if (CheckUpdateClient.ForzaAggiornamento(Assembly.GetExecutingAssembly(), this, HostConfig.CodiceApp))
            System.Windows.Application.Current.Shutdown();
    }

    private void ToggleCronologia_OnClick(object sender, RoutedEventArgs e)
    {
        _cronologiaVisibile = !_cronologiaVisibile;
        if (_cronologiaVisibile)
        {
            ColCronologia.Width = _cronologiaWidth.Value > 0 ? _cronologiaWidth : new GridLength(260);
            PannelloCronologia.Visibility = Visibility.Visible;
            SplitCronologia.Visibility = Visibility.Visible;
            IcoToggleCronologia.Text = "\uE8A0"; // ClosePane
        }
        else
        {
            if (ColCronologia.Width.Value > 0)
                _cronologiaWidth = ColCronologia.Width;
            ColCronologia.Width = new GridLength(0);
            PannelloCronologia.Visibility = Visibility.Collapsed;
            SplitCronologia.Visibility = Visibility.Collapsed;
            IcoToggleCronologia.Text = "\uE89F"; // OpenPane
        }
        SalvaLayoutSplit();
    }

    private void PassoElaborazione(string passo)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => PassoElaborazione(passo)));
            return;
        }
        _elaborazione.AggiungiPasso(passo);
        AggiornaUiElaborazione();
        if (_busyAttivo && !string.IsNullOrWhiteSpace(passo))
            SegnaAttivitaDaLog(passo);
    }

    private void RegistraFileElaborato(string? percorsoRelativo)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal,
                new Action(() => RegistraFileElaborato(percorsoRelativo)));
            return;
        }
        _elaborazione.AggiungiFile(percorsoRelativo);
        AggiornaUiElaborazione();
    }

    private void AggiornaUiElaborazione()
    {
        // Sezione «File elaborati» rimossa: i passi restano solo nel log / traccia chat.
    }

    private void ToggleTree_OnClick(object sender, RoutedEventArgs e)
    {
        _treeVisibile = !_treeVisibile;
        if (_treeVisibile)
        {
            ColTree.Width = _treeWidth.Value > 0 ? _treeWidth : new GridLength(420);
            PannelloTree.Visibility = Visibility.Visible;
            SplitTree.Visibility = Visibility.Visible;
            IcoToggleTree.Text = "\uE8A0"; // ClosePane
            AggiornaMinLarghezzaTree();
        }
        else
        {
            if (ColTree.Width.Value > 0)
                _treeWidth = ColTree.Width;
            ColTree.Width = new GridLength(0);
            ColTree.MinWidth = 0;
            PannelloTree.Visibility = Visibility.Collapsed;
            SplitTree.Visibility = Visibility.Collapsed;
            IcoToggleTree.Text = "\uE89F"; // OpenPane
        }
        SalvaLayoutSplit();
    }

    private bool BloccaSeOfflineSolaLettura()
    {
        if (!_offlineSolaLettura)
            return false;
        ImpostaStatus("Offline: sola lettura. Serve internet per usare l'assistente AI.", busy: false);
        return true;
    }

    private void Invia_OnClick(object sender, RoutedEventArgs e)
    {
        if (_invioInCorso)
            return;

        var testo = DomandaChatNormalizza.ConvertiGraficoInMermaidFlowchart((TxtInput.Text ?? "").Trim());
        if (TxtInput != null && !string.Equals(TxtInput.Text ?? "", testo, StringComparison.Ordinal))
            TxtInput.Text = testo;

        if (testo.Length == 0)
        {
            ImpostaStatus(_contestoUtente.EStatoScheda
                ? "Scrivi il testo da aggiungere alla scheda."
                : "Scrivi la domanda.", busy: false);
            FocusCasellaInput();
            return;
        }

        if (_solutionInfo == null || !SolutionDatabase.IsBound)
        {
            ImpostaStatus("Apri una soluzione o una cartella per usare la chat.", busy: false);
            FocusCasellaInput();
            return;
        }

        // Stati scheda: solo append locale, niente AI / rete.
        if (_contestoUtente.EStatoScheda)
        {
            if (ProvaGestisciInputScheda(testo))
                return;
            ImpostaStatus("Impossibile aggiornare la sessione attiva.", busy: false);
            return;
        }

        if (BloccaSeOfflineSolaLettura())
            return;

        var rifiuto = _contestoUtente.MessaggioRifiutoDomanda(testo);
        if (!string.IsNullOrWhiteSpace(rifiuto))
        {
            AggiungiLogServizio("Policy: " + rifiuto);
            ImpostaStatus(rifiuto, busy: false);
            _ = MostraRispostaFissaHostAsync("Limite modalità", rifiuto);
            return;
        }

        _invioInCorso = true;
        ImpostaBottoniInvioAbilitati(false);
        _ = InviaDomandaAsync(testo, testoVisibileUi: null);
    }

    /// <summary>Stato Obiettivo/Decisioni/…: aggiunge alla scheda e mostra bolle locali (niente LLM).</summary>
    private bool ProvaGestisciInputScheda(string testo)
    {
        var conferma = SchedaSessioneRuntime.ApplicaDaStatoChat(_solutionInfo, _contestoUtente.Stato, testo);
        if (string.IsNullOrWhiteSpace(conferma))
            return false;

        TxtInput?.Clear();
        AggiornaPlaceholderInput();
        AggiungiLogServizio("Scheda: " + conferma);
        ImpostaStatus(conferma, busy: false);
        _ = MostraRispostaFissaHostAsync(
            "[" + _contestoUtente.EtichettaStato + "] " + testo.Trim(),
            conferma);
        FocusCasellaInput();
        return true;
    }

    /// <summary>Dopo cambio modalità/preferenze: aggiorna placeholder e stato utente.</summary>
    internal void RicaricaComboComandi()
    {
        AggiornaPlaceholderInput();
        AggiornaUiStatoComunicazione();
    }

    private async Task MostraRispostaFissaHostAsync(string titoloComando, string risposta)
    {
        _messaggiPersistiti.Add(new MessaggioChatDto
        {
            Id = Guid.NewGuid().ToString("N"),
            Autore = "utente",
            Testo = titoloComando,
            IsUser = true
        });
        _messaggiPersistiti.Add(new MessaggioChatDto
        {
            Id = Guid.NewGuid().ToString("N"),
            Autore = "assistente",
            Testo = risposta ?? "",
            IsUser = false
        });
        SalvaConversazioneCorrente();
        NavigaConversazioneInFondo();
        ImpostaStatus(StatoFooterUtente.Pronto, busy: false);
        await Task.CompletedTask.ConfigureAwait(true);
    }

    private bool ProvaAvviaFocusDaInput(string testo)
    {
        _ = testo;
        return false;
    }

    private string? HtmlFocusPropostaPer(string idUser)
    {
        _ = idUser;
        return null;
    }

    private string? HtmlFocusConfermaPer(string idUser)
    {
        if (string.IsNullOrWhiteSpace(idUser))
            return null;
        return _focusConfermaPerScambio.TryGetValue(idUser, out var html) && !string.IsNullOrWhiteSpace(html)
            ? html
            : null;
    }

    private void Conferma_OnClick(object sender, RoutedEventArgs e)
    {
        if (_invioInCorso || !_richiestaUtenteInAttesa
            || _azioneConfermaInAttesa == AzioneConfermaChat.Nessuna
            || BloccaSeOfflineSolaLettura())
            return;

        // Se l'azione è conferma modifiche ma lo stato non è Modifica, avvisa
        if (_azioneConfermaInAttesa == AzioneConfermaChat.ConfermaModifiche
            && _contestoUtente.Stato != StatoComunicazione.Modifica)
        {
            MessageBox.Show(this,
                "Lo stato è «" + _contestoUtente.EtichettaStato
                + "». Per applicare modifiche seleziona «Modifica» nella tendina Stato e poi conferma.",
                "Stato non corretto",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _invioInCorso = true;
        ImpostaBottoniInvioAbilitati(false);
        var testSuperato = _azioneConfermaInAttesa == AzioneConfermaChat.TestSuperato;
        var etichetta = testSuperato ? "Test superato" : "Conferma";
        _ = InviaDomandaAsync(testSuperato ? "test superato" : "Continua",
            testoVisibileUi: etichetta,
            confermaDaPulsante: true);
    }

    /// <summary>Gestisce focus selezione (non disponibile in rifacimento).</summary>
    internal Task GestisciFocusSelezioneAsync(string azione, List<string> ids)
    {
        _ = azione;
        _ = ids;
        ImpostaStatus("Focus non disponibile (agente in rifacimento)", busy: false);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Vecchi comandi «Regola:» / «Annulla regole»: messaggio verso Impostazioni AI (nessun agente).
    /// </summary>
    private bool ProvaGestisciComandoRegoleChat(string testoDomanda)
    {
        if (!RegoleUtenteChatStore.ProvaGestisciMessaggio(testoDomanda, out var msgRegole))
            return false;
        try
        {
            TxtInput.Clear();
            _messaggiPersistiti.Add(new MessaggioChatDto
            {
                Id = Guid.NewGuid().ToString("N"),
                Autore = "utente",
                Testo = testoDomanda.Trim(),
                IsUser = true
            });
            _messaggiPersistiti.Add(new MessaggioChatDto
            {
                Id = Guid.NewGuid().ToString("N"),
                Autore = "assistente",
                Testo = msgRegole,
                IsUser = false
            });
            SalvaConversazioneCorrente();
            AggiornaSystemPromptBootstrap();
            NavigaConversazioneInFondo();
            ImpostaStatus(StatoFooterUtente.Pronto, busy: false);
        }
        finally
        {
            _invioInCorso = false;
            if (!AvvioSessioneHost.AppBloccataSenzaLicenza)
                ImpostaBottoniInvioAbilitati(true);
            FocusCasellaInput();
        }
        return true;
    }


    private async Task InitChatWebViewAsync()
    {
        PrereqHostAvviso.ControllaWebView2AllAvvio(this);

        try
        {
            var env = await WebView2HostCache.OttieniOCreaAsync().ConfigureAwait(true);
            await ChatTranscript.EnsureCoreWebView2Async(env).ConfigureAwait(true);
            var core = ChatTranscript.CoreWebView2;
            if (core == null)
                return;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;

            // Delega a ChatHtmlRenderer
            if (_chatHtmlRenderer != null)
            {
                await _chatHtmlRenderer.InizializzaAsync().ConfigureAwait(true);
                // InizializzaAsync allinea già _chatWebViewPronto; carica transcript se non c’era pending.
                if (_messaggiPersistiti.Count == 0)
                    NavigaChatHtml(ChatTranscriptHtml.DocumentoVuoto());
                else
                    NavigaConversazioneInFondo();
            }
            else
            {
                core.NavigationStarting -= ChatTranscript_NavigationStarting;
                core.NavigationStarting += ChatTranscript_NavigationStarting;
                core.WebMessageReceived -= ChatTranscript_WebMessageReceived;
                core.WebMessageReceived += ChatTranscript_WebMessageReceived;
                _chatWebViewPronto = true;
                if (!string.IsNullOrEmpty(_htmlChatPending))
                {
                    var pending = _htmlChatPending;
                    _htmlChatPending = null;
                    NavigaChatHtml(pending!);
                }
                else if (_messaggiPersistiti.Count == 0)
                    NavigaChatHtml(ChatTranscriptHtml.DocumentoVuoto());
                else
                    NavigaConversazioneInFondo();
            }
        }
        catch (Exception ex)
        {
            AggiungiLogServizio("WebView2 chat non disponibile: " + ex.Message);
            ImpostaStatus("WebView2 non disponibile: installa SoftStore Runtime o WebView2, poi riavvia.");
            PrereqHostAvviso.MostraDopoErroreInizializzazione(this, ex);
        }
        finally
        {
            FocusCasellaInput();
        }
    }

    private void NavigaChatHtml(string html)
    {
        if (_chatHtmlRenderer != null)
            _chatHtmlRenderer.NavigaChatHtml(html);
        else
            NavigaChatHtmlLegacy(html);
    }

    // Legacy fallback se helper non inizializzato
    private void NavigaChatHtmlLegacy(string html)
    {
        var doc = html ?? ChatTranscriptHtml.DocumentoVuoto();
        _htmlChatCorrente = doc;
        if (!_chatWebViewPronto || ChatTranscript.CoreWebView2 == null)
        {
            _htmlChatPending = doc;
            return;
        }
        if (_chatNavigazioneInCorso)
        {
            _htmlChatInCoda = doc;
            return;
        }
        _chatNavigazioneInCorso = true;
        EseguiNavigateChatLegacy(doc);
    }

    private void EseguiNavigateChatLegacy(string doc)
    {
        _htmlChatCorrente = doc;
        var core = ChatTranscript.CoreWebView2!;
        core.NavigationCompleted -= ChatTranscript_NavigationCompleted;
        core.NavigationCompleted += ChatTranscript_NavigationCompleted;
        try
        {
            var path = ChatTranscriptHtml.ScriviTranscriptSuDisco(doc);
            var uri = new Uri(path).AbsoluteUri + "?v=" + DateTime.UtcNow.Ticks.ToString();
            core.Navigate(uri);
        }
        catch (Exception ex)
        {
            AggiungiLogServizio("Chat Navigate file: " + ex.Message);
            try
            {
                ChatTranscript.NavigateToString(doc);
            }
            catch (Exception ex2)
            {
                AggiungiLogServizio("Chat NavigateToString: " + ex2.Message);
                core.NavigationCompleted -= ChatTranscript_NavigationCompleted;
                _chatNavigazioneInCorso = false;
            }
        }
    }

    private void ChatTranscript_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (ChatTranscript.CoreWebView2 != null)
            ChatTranscript.CoreWebView2.NavigationCompleted -= ChatTranscript_NavigationCompleted;
        _chatNavigazioneInCorso = false;
        if (!e.IsSuccess)
        {
            if (e.WebErrorStatus != CoreWebView2WebErrorStatus.ConnectionAborted)
                AggiungiLogServizio("Chat navigazione fallita: " + e.WebErrorStatus);
        }
        AvviaNavigazioneInCoda();
        if (e.IsSuccess)
            _ = EseguiScrollDopoNavigateAsync();
        FocusCasellaInput();
    }

    private void AvviaNavigazioneInCoda()
    {
        if (_htmlChatInCoda == null || _chatNavigazioneInCorso)
            return;
        var prossima = _htmlChatInCoda;
        _htmlChatInCoda = null;
        _chatNavigazioneInCorso = true;
        EseguiNavigateChatLegacy(prossima);
    }

    private async Task EseguiScrollDopoNavigateAsync()
    {
        var id = _scrollDopoNavigateId;
        _scrollDopoNavigateId = null;
        if (string.IsNullOrWhiteSpace(id))
            return;
        try
        {
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            if (string.Equals(id, "__fondo__", StringComparison.Ordinal))
                await ScrollChatInFondoAsync().ConfigureAwait(true);
            else
                await ScrollASegnapostoAsync(id!).ConfigureAwait(true);
        }
        catch
        {
            /* ignora */
        }
        finally
        {
            FocusCasellaInput();
        }
    }

    private void ChatTranscript_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        var uri = e.Uri ?? "";
        if (uri.StartsWith(ChatTranscriptHtml.PrefissoFile, StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            var path = Uri.UnescapeDataString(uri.Substring(ChatTranscriptHtml.PrefissoFile.Length));
            Dispatcher.BeginInvoke(new Action(() => ApriFileDaRiferimento(path)));
            return;
        }
    }

    /// <summary>Toggle checkbox «file suggerito → allegato domanda» dalla chat WebView2.</summary>
    private void ChatTranscript_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.TryGetWebMessageAsString() ?? "");
            if (!doc.RootElement.TryGetProperty("t", out var t))
                return;
            var tipo = t.GetString();
            if (tipo == "mermaid_preview")
            {
                var src = doc.RootElement.TryGetProperty("src", out var srcEl) ? srcEl.GetString() : null;
                var tipoGrafico = doc.RootElement.TryGetProperty("tipo", out var tipoEl) ? tipoEl.GetString() : null;
                Dispatcher.BeginInvoke(new Action(() => AnteprimaMermaidWindow.ApriDaSorgente(this, src, tipoGrafico)));
                return;
            }
            if (tipo == "mermaid_h")
            {
                double h = 0;
                if (doc.RootElement.TryGetProperty("h", out var hEl))
                {
                    if (hEl.ValueKind == JsonValueKind.Number)
                        h = hEl.GetDouble();
                    else
                        double.TryParse(hEl.GetString(), out h);
                }
                h = SessioneLayoutStore.NormalizzaMermaidAltezza(h);
                if (h < SessioneLayoutStore.MermaidAltezzaMin)
                    return;
                ChatTranscriptHtml.MermaidAltezzaPx = h;
                Dispatcher.BeginInvoke(new Action(SalvaLayoutSplit));
                return;
            }
            if (tipo == "patch_ripristina")
            {
                var idTransazione = doc.RootElement.TryGetProperty("id", out var idElement)
                    ? idElement.GetString()
                    : null;
                if (!string.IsNullOrWhiteSpace(idTransazione))
                    _ = RipristinaTransazionePatchAsync(idTransazione!);
                else
                    ImpostaStatus("Non riesco a identificare questa correzione da ripristinare.", busy: false);
                return;
            }
            if (tipo == "patch_test")
            {
                var idTransazione = doc.RootElement.TryGetProperty("id", out var idElement)
                    ? idElement.GetString()
                    : null;
                if (string.IsNullOrWhiteSpace(idTransazione)
                    || GitPatchTransactionStore.LeggiDettagli(_solutionInfo?.SolutionDirectory ?? "", idTransazione!) == null)
                {
                    ImpostaStatus("Non riesco a identificare la correzione da testare.", busy: false);
                    return;
                }
                CompilaSoluzione_OnClick(this, new RoutedEventArgs());
                return;
            }
            if (tipo == "contesto_tutti")
            {
                var paths = new List<string>();
                if (doc.RootElement.TryGetProperty("paths", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray())
                    {
                        var s = el.GetString();
                        if (!string.IsNullOrWhiteSpace(s))
                            paths.Add(s!);
                    }
                }
                var n = AggiungiFileDiContesto(paths, eAllegato: false);
                ImpostaStatus("Allegati alla domanda: " + n + ".");
                return;
            }
            if (tipo == "proponi_correzione")
            {
                ImpostaStatus("Proposta correzione non disponibile (agente in rifacimento).", busy: false);
                return;
            }
            if (tipo == "focus_selezione")
            {
                Dispatcher.BeginInvoke(new Action(() => _ = GestisciFocusSelezioneAsync("", new List<string>())));
                return;
            }
            if (tipo != "contesto" && tipo != "allegato")
                return;
            var path = doc.RootElement.TryGetProperty("p", out var p) ? p.GetString() : null;
            if (string.IsNullOrWhiteSpace(path))
                return;
            var aggiungi = doc.RootElement.TryGetProperty("a", out var a) && a.ValueKind == JsonValueKind.True;
            if (aggiungi)
            {
                if (AggiungiFileDiContesto(new[] { path! }, eAllegato: false) > 0)
                    ImpostaStatus("Allegato alla domanda: " + Path.GetFileName(path!));
                else
                    ImpostaStatus("Già allegato: " + Path.GetFileName(path!));
            }
            else if (RimuoviFileDiContesto(path!))
                ImpostaStatus("Rimosso dagli allegati: " + Path.GetFileName(path!));
        }
        catch (Exception ex)
        {
            AggiungiLogServizio("Chat checkbox contesto: " + ex.Message);
        }
    }

    /// <summary>Chiede conferma e ripristina in modo transazionale i file della correzione selezionata.</summary>
    /// <summary>Verifica il permesso di scrittura, chiede conferma e aggiorna la scheda dopo il ripristino.</summary>
    internal async Task RipristinaTransazionePatchAsync(string idTransazione)
    {
        if (!_contestoUtente.PuoApplicareModifiche)
        {
            ImpostaStatus(_contestoUtente.MessaggioSeNonPuoApplicare() ?? "Ripristino non consentito.", busy: false);
            return;
        }

        var root = _solutionInfo?.SolutionDirectory;
        if (string.IsNullOrWhiteSpace(root))
        {
            ImpostaStatus("Apri la solution interessata prima di ripristinare la correzione.", busy: false);
            return;
        }

        var dettagli = GitPatchTransactionStore.LeggiDettagli(root, idTransazione);
        if (dettagli == null)
        {
            ImpostaStatus("Non trovo il punto di ripristino di questa correzione.", busy: false);
            return;
        }

        var elenco = string.Join(Environment.NewLine, dettagli.File.Select(f => "• " + f));
        var conferma = MessageBox.Show(this,
            "Vuoi annullare questa correzione e ripristinare insieme tutti i file elencati?\n\n"
            + elenco + "\n\nCMAI interromperà il ripristino se rileva modifiche successive ai file.",
            "Ripristina correzione",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (conferma != MessageBoxResult.Yes)
            return;

        ImpostaStatus("Ripristino della correzione in corso…", busy: true, allowCancel: false);
        var risultato = await Task.Run(() => GitPatchTransactionStore.Ripristina(root, idTransazione))
            .ConfigureAwait(true);
        AggiungiLogServizio("Transazione patch " + idTransazione + " · " + risultato.Messaggio);
        if (risultato.Ok)
        {
            foreach (var messaggio in _messaggiPersistiti.Where(m =>
                         string.Equals(m.FileCandidati, idTransazione, StringComparison.OrdinalIgnoreCase)
                         && (m.Tipo == "patch_transazione" || m.Tipo == "patch_transazione_recupero")))
                messaggio.Tipo = "patch_transazione_ripristinata";
            SalvaConversazioneCorrente();
            NavigaConversazioneInFondo();
            ImpostaStatus("Correzione ripristinata.", busy: false);
        }
        else
        {
            ImpostaStatus(risultato.Messaggio, busy: false);
        }
    }

    private static bool EMessaggioRateLimit(string? msg)
    {
        if (string.IsNullOrWhiteSpace(msg))
            return false;
        var m = msg!;
        return m.IndexOf("429", StringComparison.OrdinalIgnoreCase) >= 0
               || m.IndexOf("rate limit", StringComparison.OrdinalIgnoreCase) >= 0
               || m.IndexOf("Troppe richieste", StringComparison.OrdinalIgnoreCase) >= 0
               || m.IndexOf("quota", StringComparison.OrdinalIgnoreCase) >= 0
               || m.IndexOf("RESOURCE_EXHAUSTED", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string PrimoRigoStato(string? motivo)
    {
        var t = (motivo ?? "").Replace("\r\n", "\n").Trim();
        if (t.Length == 0)
            return "AI non ha risposto.";
        var nl = t.IndexOf('\n');
        if (nl > 0)
            t = t.Substring(0, nl).Trim();
        if (t.Length > 120)
            t = t.Substring(0, 117) + "…";
        return "AI: " + t;
    }

    private void MostraAvvisoErroreAiSeUtile(string? motivo)
    {
        var m = (motivo ?? "").Trim();
        if (m.Length == 0)
            m = "Motivo non disponibile.";
        var titolo = EMessaggioRateLimit(m) ? "Limite richieste AI" : "Problema AI";
        var coda = EMessaggioRateLimit(m)
            ? "\n\nAttendi qualche minuto, poi riprova. Se persiste, verifica il piano del servizio AI."
            : "\n\nVerifica rete, firewall/proxy e Impostazioni AI (URL, modello, chiave), poi riprova.";
        MessageBox.Show(this, m + coda, titolo, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>Apre un file referenziato dalla chat in anteprima interna (sola lettura).</summary>
    internal void ApriFileDaRiferimento(string relativoOAssoluto)
    {
        if (string.IsNullOrWhiteSpace(relativoOAssoluto))
            return;
        if (_solutionInfo == null || string.IsNullOrWhiteSpace(_solutionInfo.SolutionDirectory))
        {
            ImpostaStatus("Apri prima una soluzione o una cartella per aprire i file.");
            return;
        }
        try
        {
            var raw = relativoOAssoluto.Trim();
            var full = Path.IsPathRooted(raw)
                ? Path.GetFullPath(raw)
                : Path.GetFullPath(Path.Combine(_solutionInfo.SolutionDirectory, raw.Replace('/', Path.DirectorySeparatorChar)));
            if (!File.Exists(full))
            {
                ImpostaStatus("File non trovato: " + full);
                return;
            }
            // Link in chat → sempre Anteprima interna (sola lettura), non editor esterno.
            Pages.SourceEditorWindow.ApriAnteprima(this, full, _solutionInfo);
            ImpostaStatus("Anteprima: " + full);
        }
        catch (Exception ex)
        {
            ImpostaStatus(ex.Message);
        }
    }

    /// <summary>Costruisce la scheda della transazione e distingue le correzioni da recuperare.</summary>
    private List<ChatTranscriptHtml.VocePatchApplicata>? CreaVoceTransazionePatch(string? idTransazione, bool recupero = false)
    {
        var root = _solutionInfo?.SolutionDirectory;
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(idTransazione))
            return null;
        var dettagli = GitPatchTransactionStore.LeggiDettagli(root, idTransazione);
        if (dettagli == null)
            return null;
        return new List<ChatTranscriptHtml.VocePatchApplicata>
        {
            new()
            {
                IdTransazione = dettagli.Id,
                File = dettagli.File,
                Stato = dettagli.Stato,
                Recupero = recupero
            }
        };
    }

    /// <summary>Finalizza il messaggio AI e la scheda transazionale associata alla correzione.</summary>
    private async Task FinalizzaUltimoScambioInChatAsync(
        string idUser, string? idTroncata = null, string? avvisoTroncamento = null)
    {
        if (!_chatWebViewPronto || ChatTranscript.CoreWebView2 == null)
        {
            NavigaConversazioneInFondo();
            return;
        }
        string? testoAi = null;
        string? idTransazionePatch = null;
        foreach (var m in _messaggiPersistiti)
        {
            if (m == null || m.IsUser)
                continue;
            if (string.Equals(m.Id, idUser + "_ai", StringComparison.Ordinal)
                || (!string.IsNullOrWhiteSpace(IdScambioVisibile)
                    && string.Equals(m.Id, IdScambioVisibile + "_ai", StringComparison.Ordinal)))
            {
                testoAi = m.Testo;
                if (m.Tipo.StartsWith("patch_transazione", StringComparison.Ordinal))
                    idTransazionePatch = m.FileCandidati;
                break;
            }
        }
        if (testoAi == null)
        {
            for (var i = _messaggiPersistiti.Count - 1; i >= 0; i--)
            {
                var m = _messaggiPersistiti[i];
                if (m != null && !m.IsUser)
                {
                    testoAi = m.Testo;
                    if (m.Tipo.StartsWith("patch_transazione", StringComparison.Ordinal))
                        idTransazionePatch = m.FileCandidati;
                    break;
                }
            }
        }
        var ta = testoAi ?? "";
        var patchInAttesa = ApplicazionePatchDaChat.TrovaUltimoTestoAiConPatch(_messaggiPersistiti);
        var formattato = ta.Length > 0
                         && ta != "···"
                         && !ta.StartsWith("Elaborazione analisi", StringComparison.Ordinal)
                         && !ta.StartsWith("Errore:", StringComparison.Ordinal)
                         && ta != "(annullato)";
        var voce = new ChatTranscriptHtml.VoceScambioHtml
        {
            IdUser = idUser,
            TestoAi = testoAi ?? "",
            AiFormattato = formattato,
            Troncata = string.Equals(idUser, idTroncata, StringComparison.Ordinal),
            AvvisoTroncamento = string.Equals(idUser, idTroncata, StringComparison.Ordinal)
                ? avvisoTroncamento
                : null,
            AvvisoBackup = string.Equals(patchInAttesa, ta, StringComparison.Ordinal)
                           && !_backupFattoPerChatCorrente
                ? WorkspaceBackupStore.MessaggioAvvisoPrimaConferma
                : null,
            AvvisoConfermaPatch = string.Equals(patchInAttesa, ta, StringComparison.Ordinal)
                ? SessioneModoChat.MessaggioRichiestaConfermaPatch
                : null,
            ElencoFile = ElencoFilePer(idUser),
            PatchApplicate = CreaVoceTransazionePatch(idTransazionePatch),
            HtmlFocusProposta = HtmlFocusPropostaPer(idUser),
            // Conferma già nel DOM (sostituisce la proposta); non riduplicare in coda.
            HtmlFocusConferma = null
        };
        // Sempre documento pieno a fine turno: Mermaid PNG, TOOL separati, highlight.
        // (Lo stream è snello; saltare il replace lasciava corpo incompleto / step amalgamati.)
        var aggiornaCorpo = true;
        var htmlCorpo = formattato
            ? FormatoRispostaDocumento.InHtmlDocumento(voce.TestoAi, streamLeggero: false)
            : "<pre class=\"cmai-stream\">"
              + System.Net.WebUtility.HtmlEncode(voce.TestoAi ?? "")
              + "</pre>";
        var htmlCoda = ChatTranscriptHtml.CostruisciHtmlCodaScambio(voce);
        try
        {
            var ok = await ChatTranscript.CoreWebView2
                .ExecuteScriptAsync(ChatTranscriptHtml.ScriptFinalizzaScambioAi(htmlCorpo, htmlCoda, aggiornaCorpo))
                .ConfigureAwait(true);
            if (string.Equals((ok ?? "").Trim().Trim('"'), "true", StringComparison.OrdinalIgnoreCase))
            {
                _streamLenApplicato = 0;
                _streamTestoGiaInUi = "";
                _streamTestoPendente = voce.TestoAi;
                await CompletaTracciaChatAsync().ConfigureAwait(true);
                await ScrollChatInFondoAsync().ConfigureAwait(true);
                return;
            }
        }
        catch (Exception ex)
        {
            AggiungiLogServizio("Chat finalize DOM: " + ex.Message);
        }
        NavigaConversazioneInFondo();
    }

    /// <summary>Mostra nella chat la traccia dei passi di analisi (spinner sul passo attivo).</summary>
    private async Task AggiornaTracciaChatAsync(params string[] passi)
    {
        if (!Dispatcher.CheckAccess())
        {
            var op = Dispatcher.InvokeAsync(() => AggiornaTracciaChatAsync(passi));
            await op.Task.ConfigureAwait(true);
            await op.Result.ConfigureAwait(true);
            return;
        }
        if (!_chatWebViewPronto || ChatTranscript.CoreWebView2 == null)
            return;
        try
        {
            await ChatTranscript.CoreWebView2
                .ExecuteScriptAsync(ChatTranscriptHtml.ScriptImpostaTraccia(passi))
                .ConfigureAwait(true);
            await ScrollChatInFondoAsync().ConfigureAwait(true);
        }
        catch
        {
            /* pagina non pronta */
        }
    }

    /// <summary>Traccia in grigio chiaro a fine turno (non si cancella).</summary>
    private async Task CompletaTracciaChatAsync()
    {
        if (!_chatWebViewPronto || ChatTranscript.CoreWebView2 == null)
            return;
        try
        {
            await ChatTranscript.CoreWebView2
                .ExecuteScriptAsync(ChatTranscriptHtml.ScriptCompletaTraccia())
                .ConfigureAwait(true);
        }
        catch
        {
            /* ignora */
        }
    }

    /// <summary>Legacy: completa la traccia invece di nasconderla.</summary>
    private Task NascondiTracciaChatAsync() => CompletaTracciaChatAsync();

    private async Task ScrollChatInFondoAsync()
    {
        if (_chatHtmlRenderer != null)
            await _chatHtmlRenderer.ScrollChatInFondoAsync().ConfigureAwait(true);
    }

    /// <summary>Scrolla al segnaposto dello scambio specificato in chat (delegato a ChatHtmlRenderer).</summary>
    internal async Task<bool> ScrollASegnapostoAsync(string idUser)
    {
        if (_chatHtmlRenderer != null)
            return await _chatHtmlRenderer.ScrollASegnapostoAsync(idUser).ConfigureAwait(true);
        return false;
    }

    private static bool ScriptJsHaTrovatoElemento(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            return false;
        var t = rawJson.Trim();
        return string.Equals(t, "true", StringComparison.OrdinalIgnoreCase)
               || string.Equals(t, "\"true\"", StringComparison.OrdinalIgnoreCase);
    }

    private void InizioRisposta_OnClick(object sender, RoutedEventArgs e) =>
        _ = _chatNavigazione?.NavigaDomandaRispostaAsync(versoAltoElenco: true) ?? Task.CompletedTask;

    private void FineRisposta_OnClick(object sender, RoutedEventArgs e) =>
        _ = _chatNavigazione?.NavigaDomandaRispostaAsync(versoAltoElenco: false) ?? Task.CompletedTask;

    /// <summary>Sincronizza selezione cronologia (delegato a ChatNavigazione).</summary>
    public void SyncSelezioneCronologia(string idUser)
        => _chatNavigazione?.SyncSelezioneCronologia(idUser);

    /// <summary>ID scambio visibile (delegato a ChatNavigazione).</summary>
    public string? IdScambioVisibile
    {
        get => _chatNavigazione?.IdScambioVisibile;
        set
        {
            if (_chatNavigazione != null)
                _chatNavigazione.IdScambioVisibile = value;
        }
    }

    /// <summary>Flag sopprimi selezione cronologia (delegato a ChatNavigazione).</summary>
    public bool SopprimiSelezioneCronologia
    {
        get => _chatNavigazione?.SopprimiSelezioneCronologia ?? false;
        set
        {
            if (_chatNavigazione != null)
                _chatNavigazione.SopprimiSelezioneCronologia = value;
        }
    }

    private void ListaCronologia_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_chatNavigazione?.SopprimiSelezioneCronologia ?? false)
            return;
        if (ListaCronologia.SelectedItem is ChatCronologiaVoce voce)
            _chatNavigazione?.VaiASegnapostoCronologiaAsync(voce.Id);
    }

    private void ListaCronologia_OnMouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ListaCronologia.SelectedItem is ChatCronologiaVoce voce)
            _chatNavigazione?.VaiASegnapostoCronologiaAsync(voce.Id);
    }

    // --- Tree delegation to TreeManager ---
    private void TreeSoluzione_OnExpanded(object sender, RoutedEventArgs e)
        => _treeManager?.TreeSoluzione_OnExpanded(sender, e);

    private void TreeSoluzione_OnCollapsed(object sender, RoutedEventArgs e)
        => _treeManager?.TreeSoluzione_OnCollapsed(sender, e);

    private void TreeSoluzione_OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        => _treeManager?.TreeSoluzione_OnSelectedItemChanged(sender, e);

    private void TreeSoluzione_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
        => _treeManager?.TreeSoluzione_OnMouseDoubleClick(sender, e);

    private void TreeSoluzione_OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        => _treeManager?.TreeSoluzione_OnPreviewMouseRightButtonDown(sender, e);

    private void TreeMenu_OnOpening(object sender, ContextMenuEventArgs e)
        => _treeManager?.TreeMenu_OnOpening(sender, e);

    private void TreeMenu_Allega_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_Allega_OnClick(sender, e);

    private void TreeMenu_Escludi_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_Escludi_OnClick(sender, e);

    private void TreeMenu_MostraEsclusi_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_MostraEsclusi_OnClick(sender, e);

    private void TreeMenu_GestisciEsclusi_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_GestisciEsclusi_OnClick(sender, e);

    private void TreeMenu_Aggiorna_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_Aggiorna_OnClick(sender, e);

    private void TreeMenu_Comprimi_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_Comprimi_OnClick(sender, e);

    private void TreeMenu_Esplodi_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_Esplodi_OnClick(sender, e);

    private void TreeMenu_ProgettoAvvio_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_ProgettoAvvio_OnClick(sender, e);

    private void TreeMenu_Anteprima_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_Anteprima_OnClick(sender, e);

    private void TreeMenu_ApriExplorer_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_ApriExplorer_OnClick(sender, e);

    private void TreeMenu_CopiaPercorso_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_CopiaPercorso_OnClick(sender, e);

    private void TreeMenu_CopiaNome_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_CopiaNome_OnClick(sender, e);

    private void TreeMenu_Rinomina_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_Rinomina_OnClick(sender, e);

    private void TreeMenu_Elimina_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_Elimina_OnClick(sender, e);

    private void TreeMenu_Proprieta_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_Proprieta_OnClick(sender, e);

    private void MainWindow_OnPreviewKeyDown(object sender, KeyEventArgs e)
        => _treeManager?.MainWindow_OnPreviewKeyDown(sender, e);

    private void RicercaTree_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.RicercaTree_OnClick(sender, e);

    private void RicercaContenuto_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.RicercaContenuto_OnClick(sender, e);

    private void AggiornaTree_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.AggiornaTree_OnClick(sender, e);

    private void TreeSoluzione_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => _treeManager?.TreeSoluzione_OnPreviewMouseLeftButtonDown(sender, e);

    private void TreeSoluzione_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        => _treeManager?.TreeSoluzione_OnPreviewMouseLeftButtonUp(sender, e);

    private void TreeSoluzione_OnPreviewMouseMove(object sender, MouseEventArgs e)
        => _treeManager?.TreeSoluzione_OnPreviewMouseMove(sender, e);

    private void TreeMenu_ApriVs_OnClick(object sender, RoutedEventArgs e)
        => _treeManager?.TreeMenu_ApriVs_OnClick(sender, e);

    private void AggiornaSoluzioneTree()
        => _treeManager?.AggiornaSoluzioneTree();

    private bool EspandiESelezionaInTree(string pathCompleto)
        => _treeManager?.EspandiESelezionaInTree(pathCompleto) ?? false;

    /// <summary>Primario a sinistra (grassetto); dettaglio opzionale a destra (muted).
    /// «OPERAZIONE COMPLETATA» in rosso Theme.Error.</summary>
    internal void ImpostaStatus(string? testo, bool? busy = null, bool? allowCancel = null, string? dettaglio = null)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal,
                new Action(() => ImpostaStatus(testo, busy, allowCancel, dettaglio)));
            return;
        }
        var grezzo = (testo ?? "").Trim();
        var umano = string.IsNullOrEmpty(grezzo)
            ? ""
            : (grezzo.StartsWith("OPERAZIONE COMPLETATA", StringComparison.OrdinalIgnoreCase)
                ? StatoFooterUtente.Completata
                : StatoFooterUtente.PerFaseChat(grezzo));
        ApplicaTestoStatusFooter(umano);
        var completata = string.Equals(umano, StatoFooterUtente.Completata, StringComparison.Ordinal);
        if (TxtStatus != null)
        {
            TxtStatus.Foreground = completata
                ? (System.Windows.Media.Brush)FindResource("Theme.Error")
                : (System.Windows.Media.Brush)FindResource("Theme.Foreground");
        }
        if (TxtChatStatus != null)
            TxtChatStatus.Text = string.IsNullOrWhiteSpace(dettaglio) ? "" : dettaglio!.Trim();
        if (busy.HasValue)
        {
            var nuovoTesto = busy.Value && !string.IsNullOrWhiteSpace(umano)
                && !string.Equals((_etichettaBusy ?? "").Trim(), umano, StringComparison.Ordinal);
            if (busy.Value && !string.IsNullOrEmpty(umano))
                _etichettaBusy = umano;
            ImpostaBusy(busy.Value, allowCancel);
            if (nuovoTesto)
            {
                AggiornaModalitaProgressBar();
                SegnaStepBusy(_etichettaBusy);
            }
        }
    }

    /// <summary>Avanzamento (canale fs di default).</summary>
    internal void ImpostaProgresso(int fatto, int totale, string? testo = null) =>
        ImpostaProgressoCanale("fs", fatto, totale, testo);

    /// <summary>Registra il lavoro misurato senza azzerare l'avanzamento complessivo.</summary>
    internal void ImpostaProgressoCanale(string canale, int fatto, int totale, string? testo = null)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal,
                new Action(() => ImpostaProgressoCanale(canale, fatto, totale, testo)));
            return;
        }
        var chiave = NormalizzaCanaleBusy(canale);
        var faseCambiata = CambioFaseSeDiversa(chiave, testo);
        if (chiave == "ai")
        {
            _totaleAi = Math.Max(_totaleAi, Math.Max(1, totale));
            _fattoAi = Math.Max(_fattoAi, Math.Min(Math.Max(0, fatto), _totaleAi));
        }
        else
        {
            _totaleFs = Math.Max(_totaleFs, Math.Max(1, totale));
            _fattoFs = Math.Max(_fattoFs, Math.Min(Math.Max(0, fatto), _totaleFs));
        }
        if (!string.IsNullOrEmpty(testo))
            _etichettaBusy = testo!;
        DotBusy.Opacity = 1.0;
        AvviaCronometroInvio();
        _busyAttivo = true;
        AggiornaModalitaProgressBar();
        if (faseCambiata || !string.IsNullOrWhiteSpace(testo))
        {
            SegnaStepBusy(_etichettaBusy);
        }
    }

    private static string NormalizzaCanaleBusy(string canale)
    {
        var c = (canale ?? "fs").Trim().ToLowerInvariant();
        return (c == "ai" || c == "fs") ? c : "fs";
    }

    /// <summary>Registra il passaggio a una nuova fase. True se la fase è cambiata.</summary>
    private bool CambioFaseSeDiversa(string chiave, string? testo)
    {
        var cambiata = !string.Equals(_faseBusy, chiave, StringComparison.OrdinalIgnoreCase);
        if (cambiata)
            _faseBusy = chiave ?? "";
        if (!string.IsNullOrEmpty(testo))
            _etichettaBusy = testo!;
        return cambiata;
    }

    /// <summary>Durata dell'animazione breve tra due percentuali successive.</summary>
    private const int CicloBarraMs = 240;
    /// <summary>Una fase nuova aumenta lentamente l'avanzamento complessivo, senza ripartire da zero.</summary>
    private void SegnaStepBusy(string? testo)
    {
        if (!_busyAttivo)
            return;
        var fase = (testo ?? _etichettaBusy ?? "").Trim();
        if (fase.Length > 0 && !string.Equals(fase, _ultimaFaseProgressione, StringComparison.OrdinalIgnoreCase))
        {
            _ultimaFaseProgressione = fase;
            if (!EAttesaRispostaAi(fase))
                _pctBusy = Math.Min(70, _pctBusy + 3);
        }
        AggiornaVisualizzazioneProgressBar();
    }

    private static bool EAttesaRispostaAi(string? fase)
    {
        var testo = (fase ?? "").Trim();
        return testo.StartsWith("Attendo", StringComparison.OrdinalIgnoreCase)
               || testo.StartsWith("Ricevo", StringComparison.OrdinalIgnoreCase);
    }

    private void AggiornaModalitaProgressBar()
    {
        if (BarBusy == null)
            return;
        var attesaAi = _busyAttivo && EAttesaRispostaAi(_etichettaBusy);
        var cambioModalita = BarBusy.IsIndeterminate != attesaAi;
        BarBusy.Visibility = _busyAttivo ? Visibility.Visible : Visibility.Collapsed;
        if (cambioModalita)
        {
            BarBusy.BeginAnimation(RangeBase.ValueProperty, null);
            BarBusy.Value = _pctBusy;
            BarBusy.IsIndeterminate = attesaAi;
        }
        AggiornaVisualizzazioneProgressBar();
    }

    private void AggiornaVisualizzazioneProgressBar()
    {
        if (BarBusy == null)
            return;
        var visibile = _busyAttivo || BarBusy.Visibility == Visibility.Visible;
        if (TxtBusyPercentuale != null)
        {
            TxtBusyPercentuale.Text = visibile ? ((int)Math.Floor(_pctBusy)).ToString() + "%" : "";
            TxtBusyPercentuale.Visibility = visibile ? Visibility.Visible : Visibility.Collapsed;
        }
        BarBusy.Visibility = visibile ? Visibility.Visible : Visibility.Collapsed;
        if (BarBusy.IsIndeterminate)
            return;
        BarBusy.Minimum = 0;
        BarBusy.Maximum = 100;
        AnimaValoreBarra(_pctBusy, CicloBarraMs);
    }

    /// <summary>Animazione breve e monotona fra percentuali complessive.</summary>
    private void AnimaValoreBarra(double target, int durataMs = CicloBarraMs)
    {
        if (BarBusy == null)
            return;
        var corrente = BarBusy.Value;
        if (durataMs <= 0 || Math.Abs(target - corrente) < 0.3)
        {
            BarBusy.BeginAnimation(RangeBase.ValueProperty, null);
            BarBusy.Value = target;
            return;
        }
        var anim = new DoubleAnimation(corrente, target, TimeSpan.FromMilliseconds(durataMs))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd
        };
        BarBusy.BeginAnimation(RangeBase.ValueProperty, anim);
    }

    /// <summary>Testo footer = solo la fase; i secondi stanno a sinistra della progress bar.</summary>
    private void AggiornaTestoStatusBusy(string? testo)
    {
        var primario = string.IsNullOrWhiteSpace(testo) ? _etichettaBusy : testo!.Trim();
        primario = StatoFooterUtente.PerFaseChat(
            string.IsNullOrWhiteSpace(primario) ? StatoFooterUtente.AspettoRisposta : primario);
        _etichettaBusy = primario;
        AggiornaModalitaProgressBar();
        var nuovo = StatoFooterUtente.ConTempo(primario, 0);
        ApplicaTestoStatusFooter(nuovo);
        TxtStatus.Foreground = (System.Windows.Media.Brush)FindResource("Theme.Foreground");
        AggiornaBusySecondi();
    }

    /// <summary>Footer: Tipo in grassetto + ": " + descrizione quando il testo è «Tipo: …».</summary>
    void ApplicaTestoStatusFooter(string? testo)
    {
        if (TxtStatus == null) return;
        var t = (testo ?? "").Trim();
        var sep = t.IndexOf(": ", StringComparison.Ordinal);
        if (sep > 0 && sep <= 24 && !t.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            var tipo = t.Substring(0, sep).Trim();
            var desc = t.Substring(sep + 2).Trim();
            TxtStatus.Inlines.Clear();
            TxtStatus.Inlines.Add(new System.Windows.Documents.Run(tipo) { FontWeight = FontWeights.Bold });
            TxtStatus.Inlines.Add(new System.Windows.Documents.Run(": " + desc));
            return;
        }
        TxtStatus.Text = t;
    }

    private void AggiornaBusySecondi()
    {
        if (TxtBusySecondi == null)
            return;
        if (!_busyAttivo || _swInvio == null)
        {
            TxtBusySecondi.Text = "";
            TxtBusySecondi.Visibility = Visibility.Collapsed;
            TxtBusySecondi.ToolTip = "Secondi trascorsi";
            return;
        }
        var sec = _swInvio.Elapsed.TotalSeconds;
        var testo = StatoFooterUtente.FormatSecondi(sec);
        if (string.IsNullOrEmpty(testo))
        {
            TxtBusySecondi.Text = "";
            TxtBusySecondi.Visibility = Visibility.Collapsed;
            return;
        }
        TxtBusySecondi.Text = testo;
        TxtBusySecondi.Visibility = Visibility.Visible;
        TxtBusySecondi.ToolTip = sec >= StatoFooterUtente.SogliaLentoSecondi
            ? (EAttesaRispostaAi(_etichettaBusy)
                ? StatoFooterUtente.Lento
                : StatoFooterUtente.LentoLocale)
            : "Secondi totali dall'avvio dell'operazione";
    }

    /// <summary>Avvio busy senza dettagli: mostra fase e avanzamento complessivo.</summary>
    private void MostraBarraBusyIniziale() =>
        AggiornaTestoStatusBusy(null);

    /// <summary>Solo passi di fase utili: il log tecnico non deve riscrivere il footer.</summary>
    private void SegnaAttivitaDaLog(string evento)
    {
        if (!_busyAttivo || string.IsNullOrWhiteSpace(evento))
            return;
        if (StatoFooterUtente.ERumoreLog(evento))
            return;
        var t = StatoFooterUtente.PerFaseChat(evento.Trim());
        if (string.Equals((_etichettaBusy ?? "").Trim(), t, StringComparison.Ordinal))
        {
            AvviaCronometroInvio();
            return;
        }
        _etichettaBusy = t;
        var canale = ContieneParolaAi(evento) ? "ai" : "fs";
        CambioFaseSeDiversa(canale, t);
        AvviaCronometroInvio();
        AggiornaModalitaProgressBar();
        SegnaStepBusy(t);
    }

    private static bool ContieneParolaAi(string t)
    {
        if (string.IsNullOrEmpty(t))
            return false;
        string[] chiavi =
        {
            " AI", "AI ", "AI:", "API", "agente", "Connetto", "Ricevo", "Formatto",
            "stream", "model", "Groq", "OpenAI", "llm", "token"
        };
        foreach (var k in chiavi)
        {
            if (t.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    internal IProgress<(int Fatto, int Totale, string Msg)> CreaProgressoUi(string prefisso)
    {
        return new Progress<(int Fatto, int Totale, string Msg)>(p =>
        {
            var msg = string.IsNullOrWhiteSpace(p.Msg) ? prefisso : p.Msg;
            ImpostaProgresso(p.Fatto, p.Totale, msg);
        });
    }

    /// <summary>Progresso elaborazione: canali fs/ai → fasi distinte sulla stessa barra.</summary>
    internal ProgressoElaborazione CreaProgressoElaborazione()
    {
        var ui = new Progress<(string Canale, int Fatto, int Totale, string Msg)>(p =>
            ImpostaProgressoCanale(p.Canale, p.Fatto, p.Totale,
                string.IsNullOrWhiteSpace(p.Msg) ? null : p.Msg));
        return new ProgressoElaborazione(ui);
    }

    private void ImpostaBusy(bool busy, bool? allowCancel = null)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal,
                new Action(() => ImpostaBusy(busy, allowCancel)));
            return;
        }
        if (busy)
        {
            if (allowCancel.HasValue && BtnAnnullaOperazione != null)
            {
                BtnAnnullaOperazione.Visibility = allowCancel.Value ? Visibility.Visible : Visibility.Collapsed;
                if (allowCancel.Value)
                    BtnAnnullaOperazione.IsEnabled = true;
            }
            if (!_busyAttivo)
            {
                _faseBusy = "";
                _fattoFs = 0;
                _totaleFs = 0;
                _fattoAi = 0;
                _totaleAi = 0;
                _pctBusy = 0;
                _ultimaFaseProgressione = "";
                if (string.IsNullOrEmpty(_etichettaBusy))
                    _etichettaBusy = StatoFooterUtente.AspettoRisposta;
                AvviaCronometroInvio();
                _busyAttivo = true;
                AvviaTimerAttesa();
                AggiornaModalitaProgressBar();
                SegnaStepBusy(_etichettaBusy);
                AggiornaBusySecondi();
                DotBusy.Opacity = 1.0;
                return;
            }
            MostraBarraBusyIniziale();
            AvviaCronometroInvio();
            AvviaTimerAttesa();
            AggiornaBusySecondi();
            DotBusy.Opacity = 1.0;
            _busyAttivo = true;
            return;
        }
        if (!_busyAttivo)
            return;
        // Il 100% compare solo quando l'intera richiesta è terminata.
        FermaCronometroInvio();
        _busyAttivo = false;
        AggiornaBusySecondi();
        if (BarBusy != null && BarBusy.Visibility == Visibility.Visible)
        {
            var completata = string.Equals(TxtStatus?.Text?.Trim(), StatoFooterUtente.Completata,
                StringComparison.OrdinalIgnoreCase);
            if (completata)
                _pctBusy = 100;
            BarBusy.IsIndeterminate = false;
            AnimaValoreBarra(_pctBusy, 240);
            AggiornaVisualizzazioneProgressBar();
        }
        _faseBusy = "";
        _fattoFs = 0;
        _totaleFs = 0;
        _fattoAi = 0;
        _totaleAi = 0;
        _ultimaFaseProgressione = "";
        FermaTimerAttesa();
        if (BtnAnnullaOperazione != null)
            BtnAnnullaOperazione.Visibility = Visibility.Collapsed;
        var barraDaNascondere = BarBusy;
        if (barraDaNascondere != null)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
            timer.Tick += (_, __) =>
            {
                timer.Stop();
                if (_busyAttivo)
                    return;
                barraDaNascondere.BeginAnimation(RangeBase.ValueProperty, null);
                barraDaNascondere.Minimum = 0;
                barraDaNascondere.Maximum = 100;
                barraDaNascondere.Value = 0;
                barraDaNascondere.Visibility = Visibility.Collapsed;
                _pctBusy = 0;
                if (TxtBusyPercentuale != null)
                {
                    TxtBusyPercentuale.Text = "";
                    TxtBusyPercentuale.Visibility = Visibility.Collapsed;
                }
            };
            timer.Start();
        }
        DotBusy.Opacity = 0.35;
    }

    /// <summary>Avvia una sola volta il cronometro complessivo del turno.</summary>
    private void AvviaCronometroInvio()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(AvviaCronometroInvio));
            return;
        }
        if (_swInvio == null || !_swInvio.IsRunning)
            _swInvio = Stopwatch.StartNew();
    }

    /// <summary>Ferma e azzera il cronometro quando il turno termina.</summary>
    private void FermaCronometroInvio()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(FermaCronometroInvio));
            return;
        }
        _swInvio?.Stop();
        _swInvio = null;
    }

    private void AvviaTimerAttesa()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(AvviaTimerAttesa));
            return;
        }
        FermaTimerAttesa();
        _timerAttesa = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timerAttesa.Tick += TimerAttesa_Tick;
        _timerAttesa.Start();
    }

    private void FermaTimerAttesa()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(FermaTimerAttesa));
            return;
        }
        if (_timerAttesa == null)
            return;
        _timerAttesa.Stop();
        _timerAttesa.Tick -= TimerAttesa_Tick;
        _timerAttesa = null;
    }

    private void TimerAttesa_Tick(object? sender, EventArgs e)
    {
        if (_swInvio == null || !_busyAttivo)
            return;
        PulsarDotBusy();
        AggiornaBusySecondi();
        if (TxtChatStatus != null)
            TxtChatStatus.Text = "";

        // Fallback se lo stream processo non è ancora partito (casi rari).
        if (!_placeholderInCorsoChatFatto
            && _swInvio.Elapsed.TotalSeconds >= 1.2
            && string.IsNullOrWhiteSpace(_streamTestoPendente)
            && string.IsNullOrWhiteSpace(_streamAgenteAccumulo)
            && string.IsNullOrWhiteSpace(_streamPrefissoTurno))
        {
            _placeholderInCorsoChatFatto = true;
            MostraPassoProcessoInChat("In corso…");
        }
    }

    void PulsarDotBusy()
    {
        if (DotBusy == null || !_busyAttivo)
            return;
        _dotBusyAlto = !_dotBusyAlto;
        DotBusy.Opacity = _dotBusyAlto ? 1.0 : 0.45;
    }

    private void AggiornaStatusDuranteStream(int caratteri)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(() => AggiornaStatusDuranteStream(caratteri)));
            return;
        }
        var ora = DateTime.UtcNow;
        if ((ora - _ultimoStatusStreamUtc).TotalMilliseconds < 500
            && caratteri - _ultimoCaratteriLogStatus < 400)
            return;
        _ultimoStatusStreamUtc = ora;
        _ultimoCaratteriLogStatus = caratteri;
        // Niente FlushLeggoBatch qui: solo footer, lo stream resta snello.
        var faseStream = StatoFooterUtente.RicevoRispostaConConteggio(caratteri);
        _etichettaBusy = faseStream;
        if (_busyAttivo)
        {
            AggiornaModalitaProgressBar();
            AggiornaVisualizzazioneProgressBar();
            AggiornaTestoStatusBusy(faseStream);
        }
        if (TxtChatStatus != null)
            TxtChatStatus.Text = "";
    }

    /// <summary>Log nel Registro (SQLite + Vedi Log): data/ora + Tipo; niente ripetizioni consecutive.</summary>
    internal void AggiungiLogServizio(string? evento, bool aggiornaBarraChat = false)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(() => AggiungiLogServizio(evento, aggiornaBarraChat)));
            return;
        }

        if (LogServizioSintesi.ERumoreDaOmettere(evento))
            return;

        var sintesi = LogServizioSintesi.Analizza(evento);
        if (sintesi.Nascondi)
            return;

        var corpo = sintesi.TestoUi;
        if (string.Equals(corpo, _ultimaRigaLogCorpo, StringComparison.Ordinal))
            return;

        _ultimaRigaLogCorpo = corpo;
        var riga = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + corpo;
        _logServizio.Add(riga);
        LogServizioStore.Appendi(riga);

        if (aggiornaBarraChat && _busyAttivo)
            ImpostaStatus(corpo, busy: true, allowCancel: true);

        if (_logWindow == null || _logServizio.Count == 0)
            return;

        var ora = DateTime.UtcNow;
        if ((ora - _ultimoScrollLogUtc).TotalMilliseconds < 400)
            return;

        _ultimoScrollLogUtc = ora;
        _logWindow.ScrollInFondo();
    }

    /// <summary>Log DEBUG/avvio SoftStore: restano nello storico interno, non in barra chat.</summary>
    private static bool ELogTecnicoNonMostrareInBarra(string? evento)
    {
        if (string.IsNullOrWhiteSpace(evento))
            return true;
        var t = evento!.Trim();
        if (t.IndexOf("Sviluppo (DEBUG)", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (t.IndexOf("licenza non valutata", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (t.StartsWith("Sessione DEBUG:", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("DEBUG:", StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    private void PulisciLogServizio()
    {
        _logServizio.Clear();
        _ultimaRigaLogCorpo = "";
        LogServizioStore.Svuota();
        if (TxtStatus != null)
            TxtStatus.Text = StatoFooterUtente.Pronto;
        if (TxtChatStatus != null)
            TxtChatStatus.Text = "";
    }

    private void CaricaLogServizioPersistito()
    {
        try
        {
            var righe = LogServizioStore.Carica();
            if (righe == null || righe.Count == 0)
                return;
            foreach (var r in righe)
            {
                if (!string.IsNullOrEmpty(r))
                    _logServizio.Add(r);
            }
        }
        catch { /* ignore */ }
    }
}
