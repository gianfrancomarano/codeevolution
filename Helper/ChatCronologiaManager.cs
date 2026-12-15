using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using CodeMasterAI.Helper.ChatProfilo;
using CodeMasterAI.Pages;

namespace CodeMasterAI.Helper;

/// <summary>
/// Gestisce la cronologia domande/risposte: salvataggio, caricamento, eliminazione, ripetizione.
/// </summary>
public sealed class ChatCronologiaManager
{
    private readonly MainWindow _host;
    private readonly List<MessaggioChatDto> _messaggiPersistiti;
    private readonly ObservableCollection<ChatCronologiaVoce> _cronologia;
    private readonly Dictionary<string, List<string>> _allegatiModuliPerScambio;
    private readonly Dictionary<string, string> _focusConfermaPerScambio;
    private readonly string _percorsoFileCronologia;

    /// <summary>Crea il manager cronologia.</summary>
    public ChatCronologiaManager(
        MainWindow host,
        List<MessaggioChatDto> messaggiPersistiti,
        ObservableCollection<ChatCronologiaVoce> cronologia,
        Dictionary<string, List<string>> allegatiModuliPerScambio,
        Dictionary<string, string> focusConfermaPerScambio)
    {
        _host = host;
        _messaggiPersistiti = messaggiPersistiti;
        _cronologia = cronologia;
        _allegatiModuliPerScambio = allegatiModuliPerScambio;
        _focusConfermaPerScambio = focusConfermaPerScambio;
        _percorsoFileCronologia = Path.Combine(AppPaths.AppDataFolder, "chat_cronologia.json");
    }

    /// <summary>Salva la conversazione corrente su disco.</summary>
    public void SalvaConversazioneCorrente()
    {
        try
        {
            var voci = new List<object>();
            for (var i = 0; i < _messaggiPersistiti.Count; i += 2)
            {
                if (i + 1 >= _messaggiPersistiti.Count)
                    break;
                var user = _messaggiPersistiti[i];
                var ai = _messaggiPersistiti[i + 1];
                if (user.IsUser && !ai.IsUser)
                {
                    voci.Add(new
                    {
                        id = user.Id,
                        domanda = user.Testo,
                        risposta = ai.Testo,
                        allegatiModuli = _allegatiModuliPerScambio.TryGetValue(user.Id, out var al) ? al : new List<string>(),
                        focusConferma = _focusConfermaPerScambio.TryGetValue(user.Id, out var fc) ? fc : null
                    });
                }
            }
            var json = JsonSerializer.Serialize(voci, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_percorsoFileCronologia, json, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            _host.AggiungiLogServizio("Salva cronologia: " + ex.Message);
        }
    }

    /// <summary>Carica la cronologia da disco all'avvio.</summary>
    public void CaricaCronologiaPersistita()
    {
        try
        {
            if (!File.Exists(_percorsoFileCronologia))
                return;

            var json = File.ReadAllText(_percorsoFileCronologia);
            using var doc = JsonDocument.Parse(json);
            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                var id = elem.TryGetProperty("id", out var idEl) ? idEl.GetString() : Guid.NewGuid().ToString("N");
                var domanda = elem.TryGetProperty("domanda", out var dEl) ? dEl.GetString() ?? "" : "";
                var risposta = elem.TryGetProperty("risposta", out var rEl) ? rEl.GetString() ?? "" : "";
                var allegatiModuli = new List<string>();
                if (elem.TryGetProperty("allegatiModuli", out var aEl) && aEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in aEl.EnumerateArray())
                    {
                        var s = a.GetString();
                        if (!string.IsNullOrWhiteSpace(s))
                            allegatiModuli.Add(s!);
                    }
                }
                string? focusConferma = null;
                if (elem.TryGetProperty("focusConferma", out var fEl))
                    focusConferma = fEl.GetString();

                if (!string.IsNullOrWhiteSpace(id))
                {
                    _cronologia.Add(new ChatCronologiaVoce
                    {
                        Id = id,
                        Domanda = domanda,
                        Risposta = risposta
                    });

                    if (allegatiModuli.Count > 0)
                        _allegatiModuliPerScambio[id] = allegatiModuli;

                    if (!string.IsNullOrWhiteSpace(focusConferma))
                        _focusConfermaPerScambio[id] = focusConferma!;
                }
            }
            _host.AggiungiLogServizio("Cronologia caricata: " + _cronologia.Count + " scambi.");
        }
        catch (Exception ex)
        {
            _host.AggiungiLogServizio("Carica cronologia: " + ex.Message);
        }
    }

    /// <summary>
    /// Inserisce subito la domanda in cronologia (in testa). Se <paramref name="idUser"/> esiste già, aggiorna.
    /// A fine turno richiamare con la risposta completa.
    /// </summary>
    public void AggiungiScambio(string idUser, string domanda, string risposta, List<string>? allegatiModuli = null)
    {
        if (string.IsNullOrWhiteSpace(idUser))
            return;

        var esistente = _cronologia.FirstOrDefault(v =>
            v != null && string.Equals(v.Id, idUser, StringComparison.Ordinal));
        if (esistente != null)
        {
            if (!string.IsNullOrWhiteSpace(domanda))
                esistente.Domanda = domanda;
            // Non azzerare una risposta già presente se arriva un aggiornamento vuoto.
            if (!string.IsNullOrWhiteSpace(risposta) || esistente.Risposta.Length == 0)
                esistente.Risposta = risposta ?? "";
            esistente.QuandoUtc = DateTime.UtcNow;
            // Sempre in testa + CollectionChanged (così la lista si aggiorna subito).
            var idx = _cronologia.IndexOf(esistente);
            if (idx >= 0)
                _cronologia.RemoveAt(idx);
            _cronologia.Insert(0, esistente);
        }
        else
        {
            _cronologia.Insert(0, new ChatCronologiaVoce
            {
                Id = idUser,
                Domanda = domanda ?? "",
                Risposta = risposta ?? "",
                QuandoUtc = DateTime.UtcNow
            });
        }

        if (allegatiModuli != null && allegatiModuli.Count > 0)
            _allegatiModuliPerScambio[idUser] = allegatiModuli;

        // Mantieni solo ultimi 100 scambi
        while (_cronologia.Count > 100)
        {
            var daRimuovere = _cronologia[_cronologia.Count - 1].Id;
            _cronologia.RemoveAt(_cronologia.Count - 1);
            _allegatiModuliPerScambio.Remove(daRimuovere);
            _focusConfermaPerScambio.Remove(daRimuovere);
        }

        // Allinea domanda attiva e selezione lista per ▲/▼
        _host.IdScambioVisibile = idUser;
        _host.SyncSelezioneCronologia(idUser);

        SalvaConversazioneCorrente();
    }

    /// <summary>Solo domanda in testa, subito all’invio (risposta ancora vuota).</summary>
    public void AggiungiDomandaSubito(string idUser, string domanda, List<string>? allegatiModuli = null)
        => AggiungiScambio(idUser, domanda, risposta: "", allegatiModuli);

    /// <summary>Elimina uno scambio dalla cronologia (domanda + risposta).</summary>
    public void EliminaVoceCronologia(string idUser)
    {
        var voce = _cronologia.FirstOrDefault(v => v != null && string.Equals(v.Id, idUser, StringComparison.Ordinal));
        if (voce != null)
        {
            _cronologia.Remove(voce);
            _allegatiModuliPerScambio.Remove(idUser);
            _focusConfermaPerScambio.Remove(idUser);
            SalvaConversazioneCorrente();
            _host.ImpostaStatus("Voce eliminata dalla cronologia.", busy: false);
        }
    }

    /// <summary>Ripete una domanda: la copia nell'input chat.</summary>
    public void RipetiVoceCronologia(string idUser)
    {
        var voce = _cronologia.FirstOrDefault(v => v != null && string.Equals(v.Id, idUser, StringComparison.Ordinal));
        if (voce != null)
        {
            _host.TxtInput.Text = voce.Domanda ?? "";
            _host.TxtInput.Focus();
            _host.TxtInput.CaretIndex = (_host.TxtInput.Text ?? "").Length;
        }
    }

    /// <summary>Vai a segnaposto cronologia (scroll chat; rebuild se ancora assente).</summary>
    public async Task VaiASegnapostoCronologiaAsync(string idUser)
    {
        if (string.IsNullOrWhiteSpace(idUser))
            return;
        var ok = await _host.ScrollASegnapostoAsync(idUser).ConfigureAwait(true);
        if (!ok)
            _host.NavigaConversazioneCompleta(scrollAId: idUser, scrollInFondoSeNullo: false);
    }

    /// <summary>Ottiene gli allegati moduli per uno scambio.</summary>
    public List<string>? GetAllegatiModuli(string idUser)
        => _allegatiModuliPerScambio.TryGetValue(idUser, out var list) ? list : null;

    /// <summary>Imposta/aggiorna focus conferma per uno scambio.</summary>
    public void SetFocusConferma(string idUser, string html)
        => _focusConfermaPerScambio[idUser] = html;

    /// <summary>Ottiene focus conferma per uno scambio.</summary>
    public string? GetFocusConferma(string idUser)
        => _focusConfermaPerScambio.TryGetValue(idUser, out var html) ? html : null;

    /// <summary>Svuota la cronologia completa (con conferma).</summary>
    public void SvuotaCronologia()
    {
        _cronologia.Clear();
        _allegatiModuliPerScambio.Clear();
        _focusConfermaPerScambio.Clear();
        SalvaConversazioneCorrente();
    }

    /// <summary>Lista voci cronologia per UI.</summary>
    public IReadOnlyList<ChatCronologiaVoce> Voci => _cronologia;
}