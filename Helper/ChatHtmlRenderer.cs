using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using CodeMasterAI.Helper.ChatProfilo;
using CodeMasterAI.Pages;

namespace CodeMasterAI.Helper;

/// <summary>
/// Renderizza la chat nel WebView2: gestione HTML, streaming, scroll, navigazione, transazioni patch.
/// Delega la generazione HTML a ChatTranscriptHtml; qui solo orchestrazione WebView2.
/// </summary>
public sealed class ChatHtmlRenderer
{
    private readonly MainWindow _host;
    private readonly ChatCronologiaManager _cronologiaManager;
    private string? _htmlChatCorrente;
    private string? _htmlChatPending;
    private string? _htmlChatInCoda;
    private bool _chatNavigazioneInCorso;
    private bool _chatWebViewPronto;
    private string? _scrollDopoNavigateId;

    /// <summary>Crea il renderer chat.</summary>
    public ChatHtmlRenderer(MainWindow host, ChatCronologiaManager cronologiaManager)
    {
        _host = host;
        _cronologiaManager = cronologiaManager;
    }

    /// <summary>Inizializza WebView2 e carica CSS/JS.</summary>
    public async Task InizializzaAsync()
    {
        try
        {
            await _host.ChatTranscript.EnsureCoreWebView2Async(null).ConfigureAwait(true);
            _chatWebViewPronto = true;
            // Host e renderer devono condividere lo stesso flag: stream/cronologia lo leggono sull'host.
            _host._chatWebViewPronto = true;
            _host.ChatTranscript.CoreWebView2!.NavigationCompleted -= OnNavigationCompleted;
            _host.ChatTranscript.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
            _host.ChatTranscript.CoreWebView2.NavigationStarting -= OnNavigationStarting;
            _host.ChatTranscript.CoreWebView2.NavigationStarting += OnNavigationStarting;
            _host.ChatTranscript.WebMessageReceived -= OnWebMessageReceived;
            _host.ChatTranscript.WebMessageReceived += OnWebMessageReceived;

            // Carica HTML pendente se c'era
            if (_htmlChatPending != null)
            {
                var pending = _htmlChatPending;
                _htmlChatPending = null;
                NavigaChatHtml(pending);
            }
        }
        catch (Exception ex)
        {
            _host.AggiungiLogServizio("WebView2 init: " + ex.Message);
        }
    }

    /// <summary>Naviga alla conversazione completa (ricostruita da cronologia).</summary>
    public void NavigaConversazioneCompleta()
    {
        var scambi = CostruisciVociDaCronologia();
        var html = ChatTranscriptHtml.DocumentoConversazione(scambi);
        NavigaChatHtml(html);
    }

    /// <summary>Naviga a HTML specifico (file:// o NavigateToString fallback).</summary>
    public void NavigaChatHtml(string html)
    {
        var doc = html ?? ChatTranscriptHtml.DocumentoVuoto();
        _htmlChatCorrente = doc;

        if (!_chatWebViewPronto || _host.ChatTranscript.CoreWebView2 == null)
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
        EseguiNavigateChat(doc);
    }

    /// <summary>Aggiorna solo lo stream AI (durante ricezione token).</summary>
    public void AggiornaStream(string htmlFormattato, bool scrollInFondo = true)
    {
        if (!_chatWebViewPronto || _host.ChatTranscript.CoreWebView2 == null)
            return;

        var script = ChatTranscriptHtml.ScriptImpostaHtmlStream(htmlFormattato, scrollInFondo);
        _ = _host.ChatTranscript.ExecuteScriptAsync(script);
    }

    /// <summary>Finalizza lo scambio AI: sostituisce corpo e aggiunge coda (alert, patch, file suggeriti, focus).</summary>
    public void FinalizzaScambioAi(string htmlCorpoAi, string htmlCodaBlocco, bool aggiornaCorpo = true)
    {
        if (!_chatWebViewPronto || _host.ChatTranscript.CoreWebView2 == null)
            return;

        var script = ChatTranscriptHtml.ScriptFinalizzaScambioAi(htmlCorpoAi, htmlCodaBlocco, aggiornaCorpo);
        _ = _host.ChatTranscript.ExecuteScriptAsync(script);
    }

    /// <summary>Aggiunge una nuova bolla utente vuota (pronta per stream).</summary>
    public void AppendiScambioVuoto(string idUser, string testoUser, IReadOnlyList<string>? allegatiModuli = null, bool markerContinua = false)
    {
        if (!_chatWebViewPronto || _host.ChatTranscript.CoreWebView2 == null)
            return;

        var script = ChatTranscriptHtml.ScriptAppendiScambioVuoto(idUser, testoUser, allegatiModuli, markerContinua);
        _ = _host.ChatTranscript.ExecuteScriptAsync(script);
    }

    /// <summary>Inserisce patch applicate sotto l'ultimo blocco AI.</summary>
    public void InserisciPatchApplicate(IReadOnlyList<ChatTranscriptHtml.VocePatchApplicata> voci)
    {
        if (!_chatWebViewPronto || _host.ChatTranscript.CoreWebView2 == null)
            return;

        var script = ChatTranscriptHtml.ScriptInserisciPatchApplicate(voci);
        _ = _host.ChatTranscript.ExecuteScriptAsync(script);
    }

    /// <summary>Inserisce/sostituisce proposta focus sotto l'ultimo blocco AI.</summary>
    public void InserisciFocusProposta(string htmlFocus)
    {
        if (!_chatWebViewPronto || _host.ChatTranscript.CoreWebView2 == null)
            return;

        var script = ChatTranscriptHtml.ScriptInserisciFocusProposta(htmlFocus);
        _ = _host.ChatTranscript.ExecuteScriptAsync(script);
    }

    /// <summary>Appende continuazione focus (sostituisce proposta con conferma + nuovo stream).</summary>
    public void AppendiContinuazioneFocus(string idScambio, string htmlConferma)
    {
        if (!_chatWebViewPronto || _host.ChatTranscript.CoreWebView2 == null)
            return;

        var script = ChatTranscriptHtml.ScriptAppendiContinuazioneFocus(idScambio, htmlConferma);
        _ = _host.ChatTranscript.ExecuteScriptAsync(script);
    }

    /// <summary>Imposta la traccia passi (spinner/passaggi).</summary>
    public void ImpostaTraccia(IReadOnlyList<string> passi)
    {
        if (!_chatWebViewPronto || _host.ChatTranscript.CoreWebView2 == null)
            return;

        var script = ChatTranscriptHtml.ScriptImpostaTraccia(passi);
        _ = _host.ChatTranscript.ExecuteScriptAsync(script);
    }

    /// <summary>Completa la traccia (grigio, tutti fatti).</summary>
    public void CompletaTraccia()
    {
        if (!_chatWebViewPronto || _host.ChatTranscript.CoreWebView2 == null)
            return;

        var script = ChatTranscriptHtml.ScriptCompletaTraccia();
        _ = _host.ChatTranscript.ExecuteScriptAsync(script);
    }

    /// <summary>Imposta profilo programmatore (CSS).</summary>
    public void ImpostaProfiloProgrammatore(bool attivo)
    {
        if (!_chatWebViewPronto || _host.ChatTranscript.CoreWebView2 == null)
            return;

        var script = ChatTranscriptHtml.ScriptImpostaProfiloProgrammatore(attivo);
        _ = _host.ChatTranscript.ExecuteScriptAsync(script);
    }

    /// <summary>Scrolla in fondo alla chat.</summary>
    public async Task ScrollChatInFondoAsync()
    {
        if (!_chatWebViewPronto || _host.ChatTranscript.CoreWebView2 == null)
            return;

        try
        {
            await _host.ChatTranscript.ExecuteScriptAsync(ChatTranscriptHtml.ScriptScrollInFondoCorpo()).ConfigureAwait(true);
        }
        catch
        {
            /* ignora */
        }
    }

    /// <summary>Scrolla a segnaposto specifico. True se l’ancora #cmai-{id} esiste.</summary>
    public async Task<bool> ScrollASegnapostoAsync(string idUser)
    {
        if (!_chatWebViewPronto || _host.ChatTranscript.CoreWebView2 == null)
            return false;

        try
        {
            var script = ChatTranscriptHtml.ScriptScrollASegnaposto(idUser);
            var raw = await _host.ChatTranscript.ExecuteScriptAsync(script).ConfigureAwait(true);
            return ScriptJsTrue(raw);
        }
        catch
        {
            return false;
        }
    }

    static bool ScriptJsTrue(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            return false;
        var t = rawJson.Trim();
        return string.Equals(t, "true", StringComparison.OrdinalIgnoreCase)
               || string.Equals(t, "\"true\"", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Gestione navigazione completata.</summary>
    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_host.ChatTranscript.CoreWebView2 != null)
            _host.ChatTranscript.CoreWebView2.NavigationCompleted -= OnNavigationCompleted;

        _chatNavigazioneInCorso = false;

        if (!e.IsSuccess)
        {
            if (e.WebErrorStatus != CoreWebView2WebErrorStatus.ConnectionAborted)
                _host.AggiungiLogServizio("Chat navigazione fallita: " + e.WebErrorStatus);
        }

        AvviaNavigazioneInCoda();

        if (e.IsSuccess)
        {
            _ = EseguiScrollDopoNavigateAsync();
        }

        _host.FocusCasellaInput();
    }

    /// <summary>Gestione navigazione starting (intercetta link cmai-file:).</summary>
    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        var uri = e.Uri ?? "";
        if (uri.StartsWith(ChatTranscriptHtml.PrefissoFile, StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            var path = Uri.UnescapeDataString(uri.Substring(ChatTranscriptHtml.PrefissoFile.Length));
            _host.Dispatcher.BeginInvoke(new Action(() => _host.ApriFileDaRiferimento(path)));
        }
    }

    /// <summary>Gestisce messaggi WebView2 pubblicamente per delega da MainWindow.</summary>
    public void GestisciWebMessage(CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.TryGetWebMessageAsString() ?? "");
            if (!doc.RootElement.TryGetProperty("t", out var t))
                return;

            var tipo = t.GetString();
            switch (tipo)
            {
                case "mermaid_preview":
                    {
                        var src = doc.RootElement.TryGetProperty("src", out var srcEl) ? srcEl.GetString() : null;
                        var tipoGrafico = doc.RootElement.TryGetProperty("tipo", out var tipoEl) ? tipoEl.GetString() : null;
                        _host.Dispatcher.BeginInvoke(new Action(() => AnteprimaMermaidWindow.ApriDaSorgente(_host, src, tipoGrafico)));
                        break;
                    }
                case "mermaid_h":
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
                        if (h >= SessioneLayoutStore.MermaidAltezzaMin)
                        {
                            ChatTranscriptHtml.MermaidAltezzaPx = h;
                            _host.Dispatcher.BeginInvoke(new Action(_host.SalvaLayoutSplit));
                        }
                        break;
                    }
                case "patch_ripristina":
                    {
                        var idTransazione = doc.RootElement.TryGetProperty("id", out var idElement) ? idElement.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(idTransazione))
                            _ = _host.RipristinaTransazionePatchAsync(idTransazione!);
                        else
                            _host.ImpostaStatus("Non riesco a identificare questa correzione da ripristinare.", busy: false);
                        break;
                    }
                case "patch_test":
                    {
                        var idTransazione = doc.RootElement.TryGetProperty("id", out var idElement) ? idElement.GetString() : null;
                        if (string.IsNullOrWhiteSpace(idTransazione)
                            || _host._solutionInfo == null
                            || GitPatchTransactionStore.LeggiDettagli(_host._solutionInfo.SolutionDirectory, idTransazione!) == null)
                        {
                            _host.ImpostaStatus("Non riesco a identificare la correzione da testare.", busy: false);
                            return;
                        }
                        _host.CompilaSoluzione_OnClick(_host, new RoutedEventArgs());
                        break;
                    }
                case "contesto_tutti":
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
                        var n = _host.AggiungiFileDiContesto(paths, eAllegato: false);
                        _host.ImpostaStatus("Allegati alla domanda: " + n + ".");
                        break;
                    }
                case "proponi_correzione":
                    _host.ImpostaStatus("Proposta correzione non disponibile (agente in rifacimento).", busy: false);
                    break;
                case "focus_selezione":
                    _host.Dispatcher.BeginInvoke(new Action(() => _ = _host.GestisciFocusSelezioneAsync("", new List<string>())));
                    break;
                case "contesto":
                case "allegato":
                    {
                        var path = doc.RootElement.TryGetProperty("p", out var p) ? p.GetString() : null;
                        var aggiunto = doc.RootElement.TryGetProperty("a", out var aEl) && aEl.GetBoolean();
                        if (!string.IsNullOrWhiteSpace(path))
                        {
                            _host.Dispatcher.BeginInvoke(new Action(() =>
                            {
                                var count = _host.AggiungiFileDiContesto(new List<string> { path! }, eAllegato: tipo == "allegato");
                                _host.ImpostaStatus(count > 0 ? "File allegato alla domanda." : "File già presente.", busy: false);
                            }));
                        }
                        break;
                    }
            }
        }
        catch
        {
            /* ignora errori parsing */
        }
    }

    /// <summary>Gestione messaggi WebView2 interna (per inizializzazione WebView2).</summary>
    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        => GestisciWebMessage(e);

    /// <summary>Avvia navigazione in coda se presente.</summary>
    private void AvviaNavigazioneInCoda()
    {
        if (_htmlChatInCoda == null || _chatNavigazioneInCorso)
            return;

        var prossima = _htmlChatInCoda;
        _htmlChatInCoda = null;
        _chatNavigazioneInCorso = true;
        EseguiNavigateChat(prossima);
    }

    /// <summary>Esegue scroll dopo navigazione completata.</summary>
    private async Task EseguiScrollDopoNavigateAsync()
    {
        var id = _scrollDopoNavigateId;
        _scrollDopoNavigateId = null;

        if (string.IsNullOrWhiteSpace(id))
            return;

        try
        {
            await System.Windows.Threading.Dispatcher.Yield();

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
            _host.FocusCasellaInput();
        }
    }

    /// <summary>Esegue navigazione file:// con fallback NavigateToString.</summary>
    private void EseguiNavigateChat(string doc)
    {
        _htmlChatCorrente = doc;

        var core = _host.ChatTranscript.CoreWebView2!;
        core.NavigationCompleted -= OnNavigationCompleted;
        core.NavigationCompleted += OnNavigationCompleted;

        try
        {
            var path = ChatTranscriptHtml.ScriviTranscriptSuDisco(doc);
            var uri = new Uri(path).AbsoluteUri + "?v=" + DateTime.UtcNow.Ticks.ToString();
            core.Navigate(uri);
        }
        catch (Exception ex)
        {
            _host.AggiungiLogServizio("Chat Navigate file: " + ex.Message);
            try
            {
                _host.ChatTranscript.NavigateToString(doc);
            }
            catch (Exception ex2)
            {
                _host.AggiungiLogServizio("Chat NavigateToString: " + ex2.Message);
                core.NavigationCompleted -= OnNavigationCompleted;
                _chatNavigazioneInCorso = false;
            }
        }
    }

    /// <summary>Imposta ID per scroll dopo prossima navigazione.</summary>
    public void ImpostaScrollDopoNavigate(string? id)
        => _scrollDopoNavigateId = id;

    /// <summary>Costruisce le voci HTML dalla cronologia per DocumentoConversazione.</summary>
    private List<ChatTranscriptHtml.VoceScambioHtml> CostruisciVociDaCronologia()
    {
        var risultato = new List<ChatTranscriptHtml.VoceScambioHtml>();

        // Ricostruisce scambi da messaggi persistiti (user + ai a coppie)
        for (var i = 0; i < _host._messaggiPersistiti.Count; i += 2)
        {
            if (i + 1 >= _host._messaggiPersistiti.Count)
                break;

            var userMsg = _host._messaggiPersistiti[i];
            var aiMsg = _host._messaggiPersistiti[i + 1];

            if (!userMsg.IsUser || aiMsg.IsUser)
                continue;

            var allegatiModuli = _cronologiaManager.GetAllegatiModuli(userMsg.Id);
            var focusConferma = _cronologiaManager.GetFocusConferma(userMsg.Id);
            var isContinua = userMsg.Tipo == "conferma_pulsante"
                || string.Equals((userMsg.Testo ?? "").Trim(), "Continua", StringComparison.OrdinalIgnoreCase);

            var voce = new ChatTranscriptHtml.VoceScambioHtml
            {
                IdUser = userMsg.Id,
                TestoUser = userMsg.Testo ?? "",
                TestoAi = aiMsg.Testo ?? "",
                AiFormattato = true,
                MarkerContinua = isContinua,
                AllegatiModuli = allegatiModuli,
                HtmlFocusConferma = focusConferma
            };

            // Patch applicate da SQLite se presenti
            if (!string.IsNullOrWhiteSpace(aiMsg.Tipo) && aiMsg.Tipo.StartsWith("patch_"))
            {
                // TODO: popolare da SQLite se necessario
            }

            risultato.Add(voce);
        }

        return risultato;
    }
}