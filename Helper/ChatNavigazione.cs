using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace CodeMasterAI.Helper;

/// <summary>
/// Gestisce la navigazione nella chat: ▲/▼ tra scambi, scroll a segnaposto, sincronizzazione con Cronologia.
/// </summary>
public sealed class ChatNavigazione
{
    private readonly MainWindow _host;
    private readonly ObservableCollection<ChatCronologiaVoce> _cronologia;
    private readonly ListBox? _listaCronologia;
    private string? _idScambioVisibile;
    private bool _sopprimiSelezioneCronologia;

    /// <summary>Crea il navigatore chat.</summary>
    public ChatNavigazione(
        MainWindow host,
        ObservableCollection<ChatCronologiaVoce> cronologia,
        ListBox? listaCronologia)
    {
        _host = host;
        _cronologia = cronologia;
        _listaCronologia = listaCronologia;
    }

    /// <summary>ID scambio attualmente visibile in chat.</summary>
    public string? IdScambioVisibile
    {
        get => _idScambioVisibile;
        set => _idScambioVisibile = value;
    }

    /// <summary>Naviga alla domanda precedente (▲) o successiva (▼).</summary>
    public async Task NavigaDomandaRispostaAsync(bool versoAltoElenco)
    {
        if (_cronologia.Count == 0)
        {
            _host.ImpostaStatus("Nessuna domanda in cronologia.", busy: false);
            return;
        }

        AllineaSelezioneSeServe();

        var idx = IndiceCronologiaAttiva();
        if (idx < 0)
            idx = 0;

        if (versoAltoElenco) // ▲ Precedente -> più vecchia (indice+1)
        {
            if (idx >= _cronologia.Count - 1)
            {
                _host.ImpostaStatus("Sei già alla domanda più vecchia.", busy: false);
                return;
            }
            idx++;
        }
        else // ▼ Successiva -> più recente (indice-1)
        {
            if (idx <= 0)
            {
                _host.ImpostaStatus("Sei già alla domanda più recente.", busy: false);
                return;
            }
            idx--;
        }

        var voce = _cronologia[idx];
        if (voce == null || string.IsNullOrWhiteSpace(voce.Id))
            return;

        var idTarget = voce.Id;
        _idScambioVisibile = idTarget;
        SyncSelezioneCronologia(idTarget);
        PortaInVistaCronologia(voce);

        var anteprima = (voce.Domanda ?? "").Trim();
        if (anteprima.Length > 60)
            anteprima = anteprima.Substring(0, 60) + "…";
        _host.ImpostaStatus("Domanda " + (idx + 1) + "/" + _cronologia.Count
                          + (anteprima.Length > 0 ? ": " + anteprima : ""), busy: false);

        var ok = await ScrollASegnapostoAsync(idTarget).ConfigureAwait(true);
        if (!ok)
            _host.NavigaConversazioneCompleta(scrollAId: idTarget, scrollInFondoSeNullo: false);
        _host.FocusCasellaInput();
    }

    /// <summary>Scrolla al segnaposto dello scambio specificato (via WebView pronto).</summary>
    public async Task<bool> ScrollASegnapostoAsync(string idUser)
    {
        if (string.IsNullOrWhiteSpace(idUser))
            return false;
        return await _host.ScrollASegnapostoAsync(idUser).ConfigureAwait(true);
    }

    /// <summary>Scrolla in fondo alla chat.</summary>
    public async Task ScrollChatInFondoAsync()
    {
        try
        {
            await _host.ChatTranscript.ExecuteScriptAsync(ChatTranscriptHtml.ScriptScrollInFondoCorpo()).ConfigureAwait(true);
        }
        catch
        {
            /* ignora */
        }
    }

    /// <summary>Sincronizza la selezione nella ListBox Cronologia.</summary>
    public void SyncSelezioneCronologia(string idUser)
    {
        if (_listaCronologia == null)
            return;

        ChatCronologiaVoce? match = null;
        foreach (var c in _cronologia)
        {
            if (c != null && string.Equals(c.Id, idUser, StringComparison.Ordinal))
            {
                match = c;
                break;
            }
        }

        if (ReferenceEquals(_listaCronologia.SelectedItem, match))
            return;

        _sopprimiSelezioneCronologia = true;
        try
        {
            _listaCronologia.SelectedItem = match;
        }
        finally
        {
            _sopprimiSelezioneCronologia = false;
        }
    }

    /// <summary>Porta in vista l'elemento selezionato nella Cronologia.</summary>
    public void PortaInVistaCronologia(ChatCronologiaVoce voce)
    {
        if (_listaCronologia == null || voce == null)
            return;
        try
        {
            _listaCronologia.ScrollIntoView(voce);
        }
        catch
        {
            /* ignore */
        }
    }

    /// <summary>Indice cronologia attiva: priorità a selezione ListaCronologia, poi scambio visibile in chat.</summary>
    private int IndiceCronologiaAttiva()
    {
        if (_listaCronologia?.SelectedItem is ChatCronologiaVoce sel
            && !string.IsNullOrWhiteSpace(sel.Id))
        {
            for (var i = 0; i < _cronologia.Count; i++)
            {
                var c = _cronologia[i];
                if (c != null && string.Equals(c.Id, sel.Id, StringComparison.Ordinal))
                    return i;
            }
        }

        if (!string.IsNullOrWhiteSpace(_idScambioVisibile))
        {
            for (var i = 0; i < _cronologia.Count; i++)
            {
                var c = _cronologia[i];
                if (c != null && string.Equals(c.Id, _idScambioVisibile, StringComparison.Ordinal))
                    return i;
            }
        }

        return -1;
    }

    /// <summary>Allinea selezione ListBox all'exambio visibile prima di navigare ▲/▼.</summary>
    private void AllineaSelezioneSeServe()
    {
        if (_listaCronologia?.SelectedItem == null && !string.IsNullOrWhiteSpace(_idScambioVisibile))
            SyncSelezioneCronologia(_idScambioVisibile!);
    }

    /// <summary>Flag per sopprimere event handler selezione cronologia durante sync programmato.</summary>
    public bool SopprimiSelezioneCronologia
    {
        get => _sopprimiSelezioneCronologia;
        set => _sopprimiSelezioneCronologia = value;
    }

    /// <summary>Vai a segnaposto cronologia (scroll chat).</summary>
    public async Task VaiASegnapostoCronologiaAsync(string idUser)
    {
        if (string.IsNullOrWhiteSpace(idUser))
            return;
        _idScambioVisibile = idUser;
        if (_host.ChatTranscript.CoreWebView2 != null)
        {
            var ok = await ScrollASegnapostoAsync(idUser).ConfigureAwait(true);
            if (ok)
                return;
        }
        // Ancora assente o WebView non pronto: rebuild + scroll post-navigate sul renderer.
        _host.NavigaConversazioneCompleta(scrollAId: idUser, scrollInFondoSeNullo: false);
    }
}