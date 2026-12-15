using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CheckUpdate;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;
using CodeMasterAI.Pages;
using AgentAiHelper;
using AgentAiHelper.Models;
using AgentAiHelper.Wpf;
using SolutionInfo = CodeMasterAI.Helper.SolutionInfo;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace CodeMasterAI;

public partial class MainWindow
{
    private void RipetiVoceCronologia_OnClick(object sender, RoutedEventArgs e)
    {
        if (ListaCronologia.SelectedItem is not ChatCronologiaVoce voce)
        {
            ImpostaStatus("Seleziona una voce in cronologia da ripetere.");
            return;
        }
        _chatCronologiaManager?.RipetiVoceCronologia(voce.Id);
    }

    private void EliminaVoceCronologia_OnClick(object sender, RoutedEventArgs e)
    {
        if (ListaCronologia.SelectedItem is not ChatCronologiaVoce voce)
        {
            ImpostaStatus("Seleziona una voce in cronologia da eliminare.");
            return;
        }
        _chatCronologiaManager?.EliminaVoceCronologia(voce.Id);
    }

    private void RimuoviMessaggiCollegatiAllaVoce(string idUser)
    {
        if (string.IsNullOrWhiteSpace(idUser))
            return;
        var idAi = idUser + "_ai";
        _messaggiPersistiti.RemoveAll(m =>
            m != null
            && (string.Equals(m.Id, idUser, StringComparison.Ordinal)
                || string.Equals(m.Id, idAi, StringComparison.Ordinal)
                || string.Equals(m.Id, idAi + "_conferma", StringComparison.Ordinal)));
        _elencoFileContesto.Remove(idUser);
        _focusConfermaPerScambio.Remove(idUser);
        if (string.Equals(IdScambioVisibile, idUser, StringComparison.Ordinal))
            IdScambioVisibile = null;
    }

    /// <summary>Mostra tutta la conversazione; opzionale scroll all'ultimo scambio.</summary>
    private void MostraUltimoScambio()
    {
        string? id = null;
        if (_cronologia.Count > 0)
            id = _cronologia[0].Id;
        else
        {
            for (var i = _messaggiPersistiti.Count - 1; i >= 0; i--)
            {
                if (_messaggiPersistiti[i] != null && _messaggiPersistiti[i].IsUser)
                {
                    id = _messaggiPersistiti[i].Id;
                    break;
                }
            }
        }
        if (string.IsNullOrWhiteSpace(id) && _messaggiPersistiti.Count == 0)
        {
            IdScambioVisibile = null;
            NavigaChatHtml(ChatTranscriptHtml.DocumentoVuoto());
            return;
        }
        IdScambioVisibile = id;
        NavigaConversazioneInFondo();
    }

    /// <summary>Click cronologia: scorre a quella domanda nella conversazione intera.</summary>
    private void VaiASegnapostoCronologia(string idUser)
    {
        if (string.IsNullOrWhiteSpace(idUser))
            return;
        IdScambioVisibile = idUser;
        _ = _chatCronologiaManager?.VaiASegnapostoCronologiaAsync(idUser);
    }

    /// <summary>
    /// Ricarica la conversazione e resta in fondo: uso operativo (invio, stream, conferme).
    /// Non usare per navigazione manuale cronologia / ▲▼ domanda.
    /// </summary>
    private void NavigaConversazioneInFondo()
    {
        NavigaConversazioneCompleta(scrollAId: null, scrollInFondoSeNullo: true);
    }

    /// <summary>Naviga alla conversazione completa con opzionale scroll a ID o in fondo.</summary>
    internal void NavigaConversazioneCompleta(string? scrollAId = null, bool scrollInFondoSeNullo = false)
    {
        var html = CostruisciHtmlConversazione();
        string? scrollId;
        if (!string.IsNullOrWhiteSpace(scrollAId))
            scrollId = scrollAId;
        else if (scrollInFondoSeNullo)
            scrollId = "__fondo__";
        else
            scrollId = null;
        // Legacy path + ChatHtmlRenderer (NavigationCompleted legge lo scroll sul renderer).
        _scrollDopoNavigateId = scrollId;
        _chatHtmlRenderer?.ImpostaScrollDopoNavigate(scrollId);
        NavigaChatHtml(html);
    }

    /// <summary>Ricostruisce la chat mostrando le notifiche di recupero come schede autonome.</summary>
    private string CostruisciHtmlConversazione(
        string? idTroncata = null,
        string? avvisoTroncamento = null)
    {
        var scambi = new List<ChatTranscriptHtml.VoceScambioHtml>();
        var patchInAttesa = ApplicazionePatchDaChat.TrovaUltimoTestoAiConPatch(_messaggiPersistiti);
        string? domandaCorrente = null;
        string? idUserCorrente = null;
        foreach (var m in _messaggiPersistiti)
        {
            if (m == null)
                continue;
            if (string.Equals(m.Tipo, "backup", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(idUserCorrente))
                {
                    scambi.Add(new ChatTranscriptHtml.VoceScambioHtml
                    {
                        IdUser = idUserCorrente!,
                        TestoUser = domandaCorrente ?? "",
                        TestoAi = "",
                        AiFormattato = false,
                        AllegatiModuli = AllegatiModuliPer(idUserCorrente!)
                    });
                    idUserCorrente = null;
                    domandaCorrente = null;
                }
                scambi.Add(new ChatTranscriptHtml.VoceScambioHtml
                {
                    IdUser = string.IsNullOrWhiteSpace(m.Id) ? Guid.NewGuid().ToString("N") : m.Id,
                    NotaBackupEseguito = string.IsNullOrWhiteSpace(m.Testo)
                        ? "Backup eseguito"
                        : m.Testo
                });
                continue;
            }
            if (m.IsUser)
            {
                if (!string.IsNullOrWhiteSpace(idUserCorrente))
                {
                    scambi.Add(new ChatTranscriptHtml.VoceScambioHtml
                    {
                        IdUser = idUserCorrente!,
                        TestoUser = domandaCorrente ?? "",
                        TestoAi = "",
                        AiFormattato = false,
                        AllegatiModuli = AllegatiModuliPer(idUserCorrente!)
                    });
                }
                idUserCorrente = string.IsNullOrWhiteSpace(m.Id) ? Guid.NewGuid().ToString("N") : m.Id;
                domandaCorrente = m.Testo ?? "";
                continue;
            }
            var recuperoAutomatico = string.Equals(m.Id, "recupero_" + m.FileCandidati, StringComparison.OrdinalIgnoreCase);
            var schedaPatch = m.Tipo.StartsWith("patch_transazione", StringComparison.Ordinal)
                ? CreaVoceTransazionePatch(m.FileCandidati, recuperoAutomatico || m.Tipo == "patch_transazione_recupero")
                : null;
            if (string.IsNullOrWhiteSpace(idUserCorrente) || recuperoAutomatico)
            {
                if (schedaPatch != null)
                {
                    scambi.Add(new ChatTranscriptHtml.VoceScambioHtml
                    {
                        IdUser = m.Id,
                        TestoAi = recuperoAutomatico ? "" : m.Testo ?? "",
                        PatchApplicate = schedaPatch
                    });
                }
                continue;
            }
            var testoAi = m.Testo ?? "";
            var formattato = !string.IsNullOrWhiteSpace(testoAi)
                             && testoAi != "···"
                             && !testoAi.StartsWith("Elaborazione analisi", StringComparison.Ordinal)
                             && !testoAi.StartsWith("Errore:", StringComparison.Ordinal)
                             && testoAi != "(annullato)";
            var troncata = string.Equals(idUserCorrente, idTroncata, StringComparison.Ordinal);
            var elenco = ElencoFilePer(idUserCorrente!);
            scambi.Add(new ChatTranscriptHtml.VoceScambioHtml
            {
                IdUser = idUserCorrente!,
                TestoUser = domandaCorrente ?? "",
                TestoAi = testoAi,
                AiFormattato = formattato,
                Troncata = troncata,
                AvvisoTroncamento = troncata ? avvisoTroncamento : null,
                AvvisoBackup = string.Equals(patchInAttesa, testoAi, StringComparison.Ordinal)
                               && !_backupFattoPerChatCorrente
                    ? WorkspaceBackupStore.MessaggioAvvisoPrimaConferma
                    : null,
                AvvisoConfermaPatch = string.Equals(patchInAttesa, testoAi, StringComparison.Ordinal)
                    ? SessioneModoChat.MessaggioRichiestaConfermaPatch
                    : null,
                ElencoFile = elenco,
                PatchApplicate = schedaPatch,
                AllegatiModuli = AllegatiModuliPer(idUserCorrente!),
                HtmlFocusProposta = HtmlFocusPropostaPer(idUserCorrente!),
                HtmlFocusConferma = HtmlFocusConfermaPer(idUserCorrente!),
                MarkerContinua = string.Equals((domandaCorrente ?? "").Trim(), "Continua", StringComparison.OrdinalIgnoreCase)
                                 || MessaggioDiConfermaPulsante(idUserCorrente)
            });
            idUserCorrente = null;
            domandaCorrente = null;
        }
        if (!string.IsNullOrWhiteSpace(idUserCorrente))
        {
            scambi.Add(new ChatTranscriptHtml.VoceScambioHtml
            {
                IdUser = idUserCorrente!,
                TestoUser = domandaCorrente ?? "",
                TestoAi = "",
                AiFormattato = false,
                AllegatiModuli = AllegatiModuliPer(idUserCorrente!)
            });
        }
        // Vista intera (stile Cursor): tutti gli scambi, non solo l'ultimo.
        return ChatTranscriptHtml.DocumentoConversazione(scambi);
    }

    private List<string>? AllegatiModuliPer(string idVoce)
    {
        if (string.IsNullOrWhiteSpace(idVoce))
            return null;
        if (!_allegatiModuliPerScambio.TryGetValue(idVoce, out var list) || list == null || list.Count == 0)
            return null;
        return list;
    }

    private bool MessaggioDiConfermaPulsante(string idMessaggio)
    {
        for (var i = 0; i < _messaggiPersistiti.Count; i++)
        {
            var messaggio = _messaggiPersistiti[i];
            if (messaggio != null
                && string.Equals(messaggio.Id, idMessaggio, StringComparison.Ordinal)
                && string.Equals(messaggio.Tipo, "conferma_pulsante", StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private ChatTranscriptHtml.RigaElencoFileContesto? ElencoFilePer(string idVoce)
    {
        if (string.IsNullOrWhiteSpace(idVoce)
            || !_elencoFileContesto.TryGetValue(idVoce, out var file)
            || file.Count == 0)
            return null;
        var inContesto = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nomiInContesto = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in PercorsiFileContestoCorrenti())
        {
            if (string.IsNullOrWhiteSpace(x))
                continue;
            try { inContesto.Add(Path.GetFullPath(x)); }
            catch { inContesto.Add(x); }
            var nx = Path.GetFileName(x);
            if (!string.IsNullOrWhiteSpace(nx))
                nomiInContesto.Add(nx!);
        }
        var riga = new ChatTranscriptHtml.RigaElencoFileContesto();
        var vistiPath = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var vistiNome = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in file)
        {
            if (string.IsNullOrWhiteSpace(p))
                continue;
            string full;
            try { full = Path.GetFullPath(p); }
            catch { full = p; }
            if (!vistiPath.Add(full))
                continue;
            var nome = Path.GetFileName(full) ?? "";
            if (nome.Length > 0 && !vistiNome.Add(nome))
                continue;
            // Già allegato alla domanda (path o stesso nome file): non riproporre.
            if (inContesto.Contains(full) || (nome.Length > 0 && nomiInContesto.Contains(nome)))
                continue;
            riga.Voci.Add(new ChatTranscriptHtml.VoceFileSuggerito
            {
                Nome = nome,
                Percorso = full,
                Selezionato = false
            });
        }
        return riga.Voci.Count == 0 ? null : riga;
    }

    private void RicostruisciStoricoApiDaPersistiti()
    {
        _storicoApi.Clear();
        string? domanda = null;
        foreach (var m in _messaggiPersistiti)
        {
            if (m == null)
                continue;
            if (m.IsUser)
            {
                domanda = m.Testo;
                continue;
            }
            if (string.IsNullOrWhiteSpace(domanda))
                continue;
            _storicoApi.Add(new ComunicazioneConsultaAi(domanda!, m.Testo ?? ""));
            domanda = null;
        }
        while (_storicoApi.Count > StoricoApiMax)
            _storicoApi.RemoveAt(0);
    }

    /// <summary>Apre il file secondo Preferenze (sistema o editor interno).</summary>
    private void ApriHitInVisualStudio(string percorso, int riga)
    {
        ApriSorgenteHost.Apri(this, percorso, riga, _solutionInfo);
        AggiungiLogServizio("Aperto: " + percorso + ":" + Math.Max(1, riga));
    }

    /// <summary>Apre un file o la soluzione selezionata nel Visual Studio configurato.</summary>
    private async Task ApriEsplicitoInVisualStudioAsync(string? percorso)
    {
        if (!PuoUsareComandiProgetto() || string.IsNullOrWhiteSpace(percorso))
            return;
        try
        {
            if (!File.Exists(percorso) && !Directory.Exists(percorso))
                throw new FileNotFoundException("Percorso non trovato.", percorso);
            await IdeAmbienteHelper.ApriInVisualStudioAsync(percorso);
            ImpostaStatus("Apertura in Visual Studio: " + percorso);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Apri con Visual Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Apre in Visual Studio la soluzione o cartella attiva.</summary>
    private async void ApriInVisualStudio_OnClick(object sender, RoutedEventArgs e)
        => await ApriEsplicitoInVisualStudioAsync(_solutionInfo?.SolutionPath);

    private void AggiungiMessaggioPersistito(
        string id, string autore, string testo, bool isUser,
        string? tipo = null, IReadOnlyList<string>? fileCandidati = null)
    {
        var dto = new MessaggioChatDto
        {
            Id = id,
            Autore = autore ?? "",
            Testo = testo ?? "",
            IsUser = isUser,
            Tipo = tipo ?? "",
            FileCandidati = fileCandidati == null || fileCandidati.Count == 0
                ? ""
                : string.Join("\n", fileCandidati)
        };
        _messaggiPersistiti.Add(dto);
        if (_solutionInfo == null || string.IsNullOrWhiteSpace(_solutionInfo.SolutionPath))
            return;
        // Upsert singolo: evita DELETE+reINSERT di tutta la chat a ogni messaggio.
        SessioneChatStore.UpsertMessaggio(
            _solutionInfo.SolutionPath, dto, _messaggiPersistiti.Count - 1);
    }

    private void AggiornaTestoMessaggioPersistito(string id, string testo)
    {
        for (var i = 0; i < _messaggiPersistiti.Count; i++)
        {
            if (!string.Equals(_messaggiPersistiti[i].Id, id, StringComparison.Ordinal))
                continue;
            _messaggiPersistiti[i].Testo = testo ?? "";
            if (_solutionInfo != null && !string.IsNullOrWhiteSpace(_solutionInfo.SolutionPath))
                SessioneChatStore.AggiornaTestoMessaggio(
                    _solutionInfo.SolutionPath, id, testo ?? "");
            return;
        }
    }

    /// <summary>Mostra il percorso della solution aperta; senza percorso nasconde il riquadro.</summary>
    private void ImpostaSoluzioneSelezionata(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            if (PannelloSoluzioneSelezionata != null)
                PannelloSoluzioneSelezionata.Visibility = Visibility.Collapsed;
            TxtSoluzioneHeader.Text = "";
            if (BtnApriInVs != null)
                BtnApriInVs.IsEnabled = false;
            if (BtnCompila != null)
                BtnCompila.IsEnabled = false;
            if (BtnApriIdeDebug != null)
                BtnApriIdeDebug.IsEnabled = false;
            AggiornaEtichettaApriIde();
            if (BtnBackupWorkspace != null)
                BtnBackupWorkspace.IsEnabled = false;
            if (BtnRipristinaVersioneBarra != null)
                BtnRipristinaVersioneBarra.IsEnabled = false;
            AggiornaAvvisoBackupHeader();
            return;
        }
        if (PannelloSoluzioneSelezionata != null)
            PannelloSoluzioneSelezionata.Visibility = Visibility.Visible;
        TxtSoluzioneHeader.Text = path;
        if (BtnApriInVs != null)
            BtnApriInVs.IsEnabled = true;
        if (BtnCompila != null)
            BtnCompila.IsEnabled = true;
        if (BtnApriIdeDebug != null)
            BtnApriIdeDebug.IsEnabled = true;
        AggiornaEtichettaApriIde();
        if (BtnBackupWorkspace != null)
            BtnBackupWorkspace.IsEnabled = !_backupWorkspaceInCorso;
        AggiornaAvvisoBackupHeader();
        AggiornaVisibilitaEsporta();
    }

    /// <summary>Etichetta «Apri Visual Studio» / «Apri Visual Studio Code» da Preferenze.</summary>
    private void AggiornaEtichettaApriIde()
    {
        var etichetta = IdeAmbienteHelper.EtichettaPulsanteApri();
        if (TxtApriIdeDebug != null)
            TxtApriIdeDebug.Text = etichetta;
        if (BtnApriIdeDebug != null)
            BtnApriIdeDebug.ToolTip = "Apre la solution in " + IdeAmbienteHelper.EtichettaAmbiente()
                                     + " (Preferenze → Ambiente IDE)";
    }

    /// <summary>Compila la soluzione (dialogo interno / smoke test).</summary>
    internal void CompilaSoluzione_OnClick(object sender, RoutedEventArgs e)
    {
        if (_solutionInfo == null)
        {
            MessageBox.Show(this, "Apri prima una soluzione o una cartella.",
                "Compila ed esegui", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dlg = new CompilaSoluzioneWindow(_solutionInfo) { Owner = this };
        dlg.ShowDialog();
    }

    /// <summary>Apre la solution nell’IDE impostato in Preferenze → Ambiente IDE.</summary>
    private async void ApriIdeDebug_OnClick(object sender, RoutedEventArgs e)
    {
        if (_solutionInfo == null || string.IsNullOrWhiteSpace(_solutionInfo.SolutionPath))
        {
            MessageBox.Show(this, "Apri prima una soluzione o una cartella.",
                IdeAmbienteHelper.EtichettaPulsanteApri(), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            var avvio = ProgettoAvvioStore.Carica();
            await IdeAmbienteHelper.ApriAmbienteAsync(_solutionInfo.SolutionPath, avvio).ConfigureAwait(true);
            ImpostaStatus("Aperto in " + IdeAmbienteHelper.EtichettaAmbiente() + ".");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, IdeAmbienteHelper.EtichettaPulsanteApri(),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void AggiornaStatusDopoApertura()
    {
        if (_solutionInfo == null)
        {
            ImpostaStatus("Apri una soluzione o una cartella per iniziare.");
            AggiornaAvvisoBackupHeader();
            return;
        }
        ImpostaStatus("Soluzione aperta. Pronto.", busy: false);
        AggiornaAvvisoBackupHeader();
    }

    private void AggiornaAvvisoBackupHeader()
    {
        var haBackup = _solutionInfo != null && WorkspaceBackupStore.EsisteAlmenoUnBackup(_solutionInfo);
        // Alert rosso se questa chat non ha ancora un Backup (un ZIP = un click).
        var mancaBackupChat = _solutionInfo != null && !_backupFattoPerChatCorrente;
        if (BtnRipristinaVersioneBarra != null)
            BtnRipristinaVersioneBarra.IsEnabled = haBackup && !_backupWorkspaceInCorso;
        ApplicaStileBottoneBackup(mancaBackupChat);
    }

    private void ApplicaStileBottoneBackup(bool mancaBackupChat)
    {
        if (BtnBackupWorkspace == null)
            return;
        BtnBackupWorkspace.Style = TryFindResource("Theme.AccentButton") as Style;
        BtnBackupWorkspace.Padding = new Thickness(10, 4, 10, 4);
        BtnBackupWorkspace.Cursor = Cursors.Hand;
        if (mancaBackupChat)
        {
            BtnBackupWorkspace.Foreground = Brushes.White;
            BtnBackupWorkspace.BorderBrush = new SolidColorBrush(Color.FromRgb(0x8B, 0x00, 0x00));
            BtnBackupWorkspace.Background = new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26));
            BtnBackupWorkspace.ToolTip =
                "Manca il Backup di questa chat. Un click = ZIP della soluzione.";
            AvviaLampeggioBackupAlert();
        }
        else
        {
            FermaLampeggioBackupAlert();
            BtnBackupWorkspace.Opacity = 1;
            BtnBackupWorkspace.ClearValue(Control.BackgroundProperty);
            BtnBackupWorkspace.ClearValue(Control.ForegroundProperty);
            BtnBackupWorkspace.ClearValue(Control.BorderBrushProperty);
            BtnBackupWorkspace.ToolTip =
                "Backup già fatto per questa chat. Per un altro ZIP: nuova chat (copia automatica).";
        }
    }

    private void AvviaLampeggioBackupAlert()
    {
        if (_timerBackupAlert != null)
            return;
        _backupAlertLampeggioAlto = true;
        _timerBackupAlert = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timerBackupAlert.Tick += (_, __) =>
        {
            if (BtnBackupWorkspace == null)
                return;
            _backupAlertLampeggioAlto = !_backupAlertLampeggioAlto;
            // Alterna rosso acceso / rosso scuro (sfondo rosso, testo bianco).
            BtnBackupWorkspace.Background = new SolidColorBrush(
                _backupAlertLampeggioAlto
                    ? Color.FromRgb(0xDC, 0x26, 0x26)
                    : Color.FromRgb(0x9B, 0x1C, 0x1C));
            BtnBackupWorkspace.Foreground = Brushes.White;
        };
        _timerBackupAlert.Start();
    }

    private void FermaLampeggioBackupAlert()
    {
        if (_timerBackupAlert == null)
            return;
        _timerBackupAlert.Stop();
        _timerBackupAlert = null;
        _backupAlertLampeggioAlto = false;
        if (BtnBackupWorkspace != null)
            BtnBackupWorkspace.Opacity = 1;
    }

    private async void BackupWorkspace_OnClick(object sender, RoutedEventArgs e)
    {
        if (_solutionInfo == null)
        {
            ImpostaStatus("Apri prima una soluzione o una cartella.");
            return;
        }
        if (_backupFattoPerChatCorrente)
        {
            var scelta = MessageBox.Show(this,
                "C’è già un Backup per questa chat (un solo ZIP per chat).\n\n"
                + "Creare una nuova chat? I messaggi vengono copiati così puoi fare un altro Backup e continuare senza rifare tutto.",
                "Nuova chat per un altro Backup",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (scelta != MessageBoxResult.Yes)
                return;
            NuovaChatConCopiaMessaggi();
            return;
        }
        await EseguiBackupWorkspaceAsync(apriCartellaAlTermine: true).ConfigureAwait(true);
    }

    /// <summary>Archivia la chat, ne apre una nuova con gli stessi messaggi (senza backup) per un nuovo ZIP.</summary>
    private void NuovaChatConCopiaMessaggi()
    {
        var copia = new List<MessaggioChatDto>();
        foreach (var m in _messaggiPersistiti)
        {
            if (m == null || string.IsNullOrWhiteSpace(m.Testo))
                continue;
            // Non portare il banner backup nella nuova chat: sarà rifatto al prossimo ZIP.
            if (string.Equals(m.Tipo, "backup", StringComparison.OrdinalIgnoreCase))
                continue;
            copia.Add(new MessaggioChatDto
            {
                Id = Guid.NewGuid().ToString("N"),
                Autore = m.Autore ?? "",
                Testo = m.Testo ?? "",
                IsUser = m.IsUser,
                Tipo = m.Tipo ?? "",
                FileCandidati = m.FileCandidati ?? "",
                PercorsiAllegati = m.PercorsiAllegati ?? ""
            });
        }
        EseguiSvuotaGenerale(archiviaInStorico: true, riapriSessioneArchivio: true, conservaModuli: true, pulisciLog: false);
        foreach (var m in copia)
        {
            _messaggiPersistiti.Add(m);
            if (m.IsUser && !string.IsNullOrWhiteSpace(m.Testo) && !EDomandaSyncSistema(m.Testo))
            {
                _cronologia.Insert(0, new ChatCronologiaVoce
                {
                    Id = m.Id,
                    Domanda = m.Testo
                });
            }
        }
        if (_solutionInfo != null && !string.IsNullOrWhiteSpace(_solutionInfo.SolutionPath))
        {
            SessioneChatStore.AzzeraBackup(_solutionInfo.SolutionPath);
            SalvaConversazioneCorrente();
        }
        _backupFattoPerChatCorrente = false;
        _pathBackupChatCorrente = null;
        NavigaConversazioneCompleta(scrollAId: null, scrollInFondoSeNullo: true);
        AggiornaAvvisoBackupHeader();
        ImpostaStatus("Nuova chat pronta (messaggi copiati). Un click su Backup = ZIP.", busy: false);
    }

    private void RipristinaVersione_OnClick(object sender, RoutedEventArgs e)
    {
        if (_solutionInfo == null)
        {
            ImpostaStatus("Apri prima una soluzione o una cartella.");
            return;
        }
        var win = new RipristinaBackupWindow(_solutionInfo, _messaggiPersistiti) { Owner = this };
        if (win.ShowDialog() == true && win.RipristinoEseguito)
        {
            AggiornaAvvisoBackupHeader();
            try { AggiornaSoluzioneTree(); }
            catch { /* tree refresh best-effort */ }
            if (win.SessioneRipristinata != null)
            {
                AttivaConversazioneDaArchivio(win.SessioneRipristinata);
                ImpostaStatus("Versione e chat ripristinate (conversazione attiva).");
            }
            else
                ImpostaStatus("Versione ripristinata. Controlla i file nell'area di lavoro.");
        }
    }

    private string? TitoloChatCorrente()
    {
        // Prima domanda “vera” (non Continua/sync): nome file Esporta più utile.
        foreach (var c in _cronologia)
        {
            if (c == null || string.IsNullOrWhiteSpace(c.Domanda))
                continue;
            if (EDomandaSyncSistema(c.Domanda)
                || string.Equals((c.Domanda ?? "").Trim(), "Continua", StringComparison.OrdinalIgnoreCase))
                continue;
            return c.Domanda;
        }
        foreach (var m in _messaggiPersistiti)
        {
            if (m == null || !m.IsUser || string.IsNullOrWhiteSpace(m.Testo))
                continue;
            if (EDomandaSyncSistema(m.Testo)
                || string.Equals((m.Testo ?? "").Trim(), "Continua", StringComparison.OrdinalIgnoreCase))
                continue;
            return m.Testo;
        }
        return null;
    }

    /// <summary>Archivia la chat corrente e carica una sessione storica come conversazione attiva.</summary>
    private void AttivaConversazioneDaArchivio(SessioneArchivioDto sessione)
    {
        if (sessione == null)
            return;
        if (_solutionInfo != null && _messaggiPersistiti.Count > 0)
        {
            string? titolo = null;
            foreach (var c in _cronologia)
            {
                if (c != null && !string.IsNullOrWhiteSpace(c.Domanda))
                {
                    titolo = c.Domanda;
                    break;
                }
            }
            try
            {
                ChatSessioneArchivioStore.ChiudiESalva(
                    _solutionInfo.SolutionPath ?? _solutionInfo.SolutionDirectory,
                    _messaggiPersistiti,
                    titolo);
            }
            catch (Exception ex)
            {
                AggiungiLogServizio("Archivio pre-ripristino chat: " + ex.Message);
            }
        }
        var full = sessione.Id > 0
            ? (ChatSessioneArchivioStore.CaricaCompleta(sessione.Id) ?? sessione)
            : sessione;
        _messaggiPersistiti.Clear();
        _cronologia.Clear();
        _elencoFileContesto.Clear();
        _focusConfermaPerScambio.Clear();
        _allegati.Pulisci();
        AggiornaUiAllegati();
        _storicoApi.Clear();
        _dialogoScope.Azzera();
        IdScambioVisibile = null;
        _pathBackupChatCorrente = null;
        // Chat ripristinata da archivio: non è un inizio chat vuota → niente alert Backup.
        _backupFattoPerChatCorrente = true;
        foreach (var m in full.Messaggi ?? new List<MessaggioChatDto>())
        {
            if (m == null || string.IsNullOrWhiteSpace(m.Testo))
                continue;
            _messaggiPersistiti.Add(new MessaggioChatDto
            {
                Id = string.IsNullOrWhiteSpace(m.Id) ? Guid.NewGuid().ToString("N") : m.Id,
                Autore = m.Autore ?? "",
                Testo = m.Testo ?? "",
                IsUser = m.IsUser
            });
        }
        foreach (var m in _messaggiPersistiti)
        {
            if (m == null || !m.IsUser || string.IsNullOrWhiteSpace(m.Testo) || EDomandaSyncSistema(m.Testo))
                continue;
            _cronologia.Insert(0, new ChatCronologiaVoce
            {
                Id = string.IsNullOrWhiteSpace(m.Id) ? Guid.NewGuid().ToString("N") : m.Id,
                Domanda = m.Testo
            });
        }
        RicostruisciStoricoApiDaPersistiti();
        RicostruisciScopeDialogoDaCronologia();
        SalvaConversazioneCorrente();
        if (_solutionInfo != null)
            ChatSessioneArchivioStore.AssicuraSessioneAperta(
                _solutionInfo.SolutionPath ?? _solutionInfo.SolutionDirectory);
        MostraUltimoScambio();
        AggiungiLogServizio("Chat attiva da archivio id=" + full.Id + " (" + _messaggiPersistiti.Count + " msg)");
    }

    private void StoricoChat_OnClick(object sender, RoutedEventArgs e)
    {
        if (_solutionInfo == null || string.IsNullOrWhiteSpace(_solutionInfo.SolutionPath))
        {
            ImpostaStatus("Apri prima una soluzione o una cartella.");
            return;
        }
        var win = new StoricoChatWindow(_solutionInfo.SolutionPath) { Owner = this };
        win.ShowDialog();
    }

    private async void EsportaChat_OnClick(object sender, RoutedEventArgs e)
    {
        if (_messaggiPersistiti.Count == 0)
        {
            MessageBox.Show(this, "La conversazione è vuota: niente da esportare.",
                "Esporta chat", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var cursorePrima = Cursor;
        try
        {
            Cursor = Cursors.Wait;
            var html = await OttieniHtmlChatAsync().ConfigureAwait(true);
            var nome = ChatEsportaStampa.NomeSuggeritoDaTitolo(TitoloChatCorrente());
            if (ChatEsportaStampa.EsportaHtml(this, html, nome))
                ImpostaStatus("Chat esportata.");
        }
        finally
        {
            Cursor = cursorePrima;
        }
    }

    private async void StampaChat_OnClick(object sender, RoutedEventArgs e)
    {
        if (_messaggiPersistiti.Count == 0)
        {
            MessageBox.Show(this, "La conversazione è vuota: niente da stampare.",
                "Stampa chat", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            if (_chatWebViewPronto && ChatTranscript?.CoreWebView2 != null)
            {
                ChatTranscript.CoreWebView2.ShowPrintUI(CoreWebView2PrintDialogKind.System);
                return;
            }
        }
        catch
        {
            // fallback sotto
        }
        var html = await OttieniHtmlChatAsync().ConfigureAwait(true);
        ChatEsportaStampa.StampaHtml(this, html);
    }

    /// <summary>
    /// HTML già in chat: preferisce il DOM live, poi la cache di NavigaChatHtml, poi transcript.html.
    /// Nessuna ricostruzione via FormatoRispostaDocumento.
    /// </summary>
    private async Task<string> OttieniHtmlChatAsync()
    {
        try
        {
            if (_chatWebViewPronto && ChatTranscript.CoreWebView2 != null)
            {
                var raw = await ChatTranscript.CoreWebView2
                    .ExecuteScriptAsync("document.documentElement.outerHTML")
                    .ConfigureAwait(true);
                if (!string.IsNullOrWhiteSpace(raw) && raw != "null")
                {
                    var html = System.Text.Json.JsonSerializer.Deserialize<string>(raw);
                    if (!string.IsNullOrWhiteSpace(html)
                        && html!.IndexOf("cmai-wrap", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (html.StartsWith("<html", StringComparison.OrdinalIgnoreCase))
                            html = "<!DOCTYPE html>" + html;
                        _htmlChatCorrente = html;
                        return html;
                    }
                }
            }
        }
        catch { /* fallback sotto */ }
        if (!string.IsNullOrWhiteSpace(_htmlChatCorrente))
            return _htmlChatCorrente!;
        try
        {
            var path = ChatTranscriptHtml.PercorsoTranscript();
            if (File.Exists(path))
            {
                var daFile = File.ReadAllText(path);
                if (!string.IsNullOrWhiteSpace(daFile))
                {
                    _htmlChatCorrente = daFile;
                    return daFile;
                }
            }
        }
        catch { /* ultimo fallback */ }
        return ChatTranscriptHtml.DocumentoVuoto();
    }

    /// <summary>Usato dall’editor interno (dopo MessageBox Sì) per riusare lo stesso flusso barra.</summary>
    internal Task<bool> CreaBackupWorkspaceDaUiAsync() => EseguiBackupWorkspaceAsync(apriCartellaAlTermine: false);

    private async Task<bool> EseguiBackupWorkspaceAsync(bool apriCartellaAlTermine)
    {
        if (_solutionInfo == null)
        {
            ImpostaStatus("Apri prima una soluzione o una cartella.");
            return false;
        }
        if (_backupFattoPerChatCorrente)
        {
            ImpostaStatus("Backup già fatto per questa chat. Usa Nuova chat (dal bottone Backup) per un altro ZIP.");
            return false;
        }
        if (_backupWorkspaceInCorso)
            return false;
        _backupWorkspaceInCorso = true;
        if (BtnBackupWorkspace != null)
            BtnBackupWorkspace.IsEnabled = false;
        if (BtnRipristinaVersioneBarra != null)
            BtnRipristinaVersioneBarra.IsEnabled = false;
        ImpostaStatus("Copia di sicurezza in corso…", busy: true);
        try
        {
            var path = await WorkspaceBackupStore.CreaAsync(
                _solutionInfo, default, CreaProgressoUi("Backup…")).ConfigureAwait(true);
            var percorsoSol = _solutionInfo.SolutionPath ?? _solutionInfo.SolutionDirectory;
            var titolo = TitoloChatCorrente();
            var idArchivio = ChatSessioneArchivioStore.CreaSnapshotChiuso(
                percorsoSol, _messaggiPersistiti, titolo);
            var testoBanner = idArchivio > 0
                ? "Backup eseguito (n. " + idArchivio + ") — ZIP della soluzione"
                : "Backup eseguito — ZIP della soluzione";
            AggiungiMessaggioPersistito(
                "backup-" + Guid.NewGuid().ToString("N"),
                "Sistema",
                testoBanner,
                isUser: false,
                tipo: "backup");
            ChatSessioneArchivioStore.ScriviMetaBackup(
                path, percorsoSol, _messaggiPersistiti, titolo, idArchivio);
            if (!string.IsNullOrWhiteSpace(_solutionInfo.SolutionPath))
                SessioneChatStore.ImpostaBackup(_solutionInfo.SolutionPath, idArchivio, path);
            AggiungiLogServizio("Backup workspace: " + path
                + (idArchivio > 0 ? " (chat n. " + idArchivio + ")" : ""));
            _backupFattoPerChatCorrente = true;
            _pathBackupChatCorrente = path;
            NavigaConversazioneCompleta(scrollAId: null, scrollInFondoSeNullo: true);
            ImpostaStatus("Backup creato: " + Path.GetFileName(path)
                + (idArchivio > 0 ? " (n. " + idArchivio + ")" : ""), busy: false);
            AggiornaAvvisoBackupHeader();
            if (!apriCartellaAlTermine)
                return true;
            var cartella = Path.GetDirectoryName(path) ?? path;
            var msg = "Backup creato (ZIP della soluzione).\n\n" + path
                      + (idArchivio > 0 ? "\nChat collegata n. " + idArchivio : "")
                      + "\n\nVuoi aprire la cartella?";
            var apri = MessageBox.Show(this, msg, "Backup",
                MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (apri != MessageBoxResult.Yes)
                return true;
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = cartella,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                ImpostaStatus("Cartella non aperta: " + ex.Message);
            }
            return true;
        }
        catch (OperationCanceledException)
        {
            ImpostaStatus("Copia di sicurezza annullata.", busy: false);
            return false;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Non è stato possibile creare la copia di sicurezza.\n" + ex.Message,
                "Copia di sicurezza",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            ImpostaStatus("Copia di sicurezza non riuscita.", busy: false);
            AggiungiLogServizio("Backup workspace errore: " + ex.Message);
            return false;
        }
        finally
        {
            _backupWorkspaceInCorso = false;
            if (BtnBackupWorkspace != null && _solutionInfo != null)
                BtnBackupWorkspace.IsEnabled = true;
            AggiornaAvvisoBackupHeader();
        }
    }

    /// <summary>Disattivato: PROGETTO.md non è di CMAI (solo Cursor). Chat valuta i sorgenti VS.</summary>
    private Task AvviaAggiornamentoManualeAutomaticoAsync()
    {
        ImpostaStatus("Soluzione aperta. Pronto.");
        return Task.CompletedTask;
    }

    private void PubblicaRispostaInConversazione(string domanda, string risposta, bool aiFormattato)
    {
        var testoDomanda = domanda ?? "";
        if (EDomandaSyncSistema(testoDomanda))
        {
            AggiungiLogServizio("Sync sistema (non in cronologia): " + DomandaSyncProgetto);
            return;
        }
        var voce = new ChatCronologiaVoce { Domanda = testoDomanda };
        _cronologia.Insert(0, voce);
        var idAi = voce.Id + "_ai";
        IdScambioVisibile = voce.Id;
        AggiungiMessaggioPersistito(voce.Id, "Tu", testoDomanda, isUser: true);
        AggiungiMessaggioPersistito(idAi, "CodeMasterAI", risposta, isUser: false);
        NavigaConversazioneInFondo();
    }

    private static string CostruisciTestoRispostaAnalisi(EsitoManualeSoluzione esito)
    {
        var md = esito.Markdown ?? "";
        const int max = 120000;
        if (md.Length > max)
            md = md.Substring(0, max) + "\n\n…[anteprima troncata in chat; file completo in .cmai]";
        var header = "PROGETTO.md aggiornato";
        if (!string.IsNullOrWhiteSpace(esito.Path))
            header += "\nFile: " + esito.Path;
        return header + "\n\n" + md.Trim();
    }

    private async Task<EsitoManualeSoluzione?> EseguiAggiornamentoManualeAsync(
        ManualeGenerazioneMotivo motivo,
        bool silenzioso,
        IList<ComunicazioneConsultaAi>? storicoChat,
        string? domandaUtente)
    {
        if (_solutionInfo == null)
            return null;
        if (_manualeInCorso)
        {
            ImpostaStatus("Elaborazione analisi già in corso…", busy: true, allowCancel: true);
            AggiungiLogServizio("Analisi .cmai: richiesta ignorata (già in corso)");
            return null;
        }
        _manualeInCorso = true;
        _ctsManuale?.Cancel();
        _ctsManuale = new CancellationTokenSource();
        var ct = _ctsManuale.Token;
        ImpostaStatus(silenzioso
                ? "Soluzione aperta. Sync .cmai/PROGETTO.md…"
                : "Elaborazione analisi soluzione…",
            busy: true, allowCancel: !silenzioso);
        AggiungiLogServizio("Analisi .cmai: avvio (" + motivo + (silenzioso ? ", silenzioso" : "") + ")");
        try
        {
            var ultimoLogAnalisi = "";
            var progressAnalisi = new Progress<(int Pct, string Msg)>(p =>
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
                {
                    var testo = silenzioso
                        ? ("Sync PROGETTO.md: " + (p.Msg ?? ""))
                        : (p.Msg ?? "Analisi…");
                    ImpostaProgresso(p.Pct, 100, testo);
                    var msg = p.Msg ?? "";
                    // Evita flood log sui delta token; logga passi e ogni 10%.
                    if (string.IsNullOrWhiteSpace(msg))
                        return;
                    if (msg.StartsWith("Risposta AI", StringComparison.Ordinal)
                        && (p.Pct % 10) != 0 && p.Pct < 94)
                        return;
                    if (string.Equals(msg, ultimoLogAnalisi, StringComparison.Ordinal))
                        return;
                    ultimoLogAnalisi = msg;
                    AggiungiLogServizio("Analisi: " + msg);
                }));
            });
            var esito = await SolutionManualService.GeneraESalvaAsync(
                _solutionInfo,
                motivo,
                progressAnalisi,
                ct,
                storicoChat,
                domandaUtente).ConfigureAwait(true);
            ImpostaStatus(silenzioso ? "Soluzione aperta. Pronto." : "Analisi soluzione aggiornata.", busy: false);
            AggiungiLogServizio("Analisi .cmai aggiornata: " + esito.Path);
            return esito;
        }
        catch (OperationCanceledException)
        {
            ImpostaStatus(silenzioso ? "Soluzione aperta. Pronto." : "Elaborazione analisi annullata.", busy: false);
            AggiungiLogServizio("Analisi .cmai: annullata");
            return null;
        }
        catch (Exception ex)
        {
            ImpostaStatus(silenzioso
                ? "Analisi .cmai non aggiornata."
                : "Elaborazione analisi fallita.", busy: false);
            AggiungiLogServizio("Analisi .cmai errore: " + ex.Message);
            if (!silenzioso)
                throw;
            return new EsitoManualeSoluzione
            {
                Ok = false,
                Markdown = "Errore aggiornamento analisi: " + ex.Message
            };
        }
        finally
        {
            _manualeInCorso = false;
        }
    }

}
