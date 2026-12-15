using System;

namespace CodeMasterAI.Helper;

/// <summary>
/// Contesto utente di sessione: modalità di lavoro, stato comunicazione, gate scrittura.
/// Unica fonte per i tipi utente; la Window solo legge/imposta e aggiorna la UI.
/// </summary>
public sealed class ContestoUtenteHost
{
    private StatoComunicazione _stato = StatoComunicazione.Analizza;

    /// <summary>Stato comunicazione corrente (Analizza / Modifica / campi scheda).</summary>
    public StatoComunicazione Stato => _stato;

    /// <summary>True se lo stato corrente aggiorna solo la scheda sessione (niente AI).</summary>
    public bool EStatoScheda => StatoComunicazioneHelper.EStatoScheda(_stato);

    /// <summary>True se l'utente ha già scelto una modalità di lavoro.</summary>
    public bool ModalitaScelta => PreferenzeHostStore.EModalitaLavoroScelta();

    /// <summary>Modalità effettiva; se non scelta, Analisi (più restrittiva).</summary>
    public ModalitaLavoro Modalita
        => ModalitaScelta
            ? PreferenzeHostStore.CaricaModalitaLavoro()
            : ModalitaLavoro.Analisi;

    /// <summary>True se l'utente può selezionare lo stato Modifica (ruolo Manutenzione/Sviluppo).</summary>
    public bool PuoSelezionareModifica
        => ModalitaScelta && ModalitaLavoroPolicy.PuoSelezionareStatoModifica(Modalita);

    /// <summary>True se si possono applicare modifiche (ruolo ok + stato Modifica).</summary>
    public bool PuoApplicareModifiche
        => ModalitaLavoroPolicy.PuoApplicareModifiche(Modalita, _stato);

    /// <summary>Etichetta localizzata modalità per UI.</summary>
    public string EtichettaModalita => ModalitaLavoroPolicy.Etichetta(Modalita);

    /// <summary>Etichetta stato comunicazione per UI.</summary>
    public string EtichettaStato => ModalitaLavoroPolicy.EtichettaStato(_stato);

    /// <summary>Tooltip capacità/limiti per modalità corrente.</summary>
    public string SottotitoloPuoiNonPuoi => ModalitaLavoroPolicy.SottotitoloPuoiNonPuoi(Modalita);

    /// <summary>Tooltip contestuale per il controllo stato.</summary>
    public string TooltipStato
    {
        get
        {
            if (EStatoScheda)
                return "Stato scheda: ciò che invii viene aggiunto alla Sessione attiva (niente domanda AI). Correzioni dalla finestra Sessione attiva.";

            if (Modalita == ModalitaLavoro.Analisi)
                return "Analisi: Analizza o campi scheda (Obiettivo…). Per scrivere file passa a Manutenzione/Sviluppo e scegli Modifica.";

            return "Default Analizza. Modifica = proposte file con conferma. Obiettivo/Decisioni/… = solo scheda sessione.";
        }
    }

    /// <summary>
    /// Allinea lo stato alle regole di modalità:
    /// Analisi non può restare su Modifica; gli stati scheda restano validi.
    /// </summary>
    public void ClampStatoAllaModalita()
    {
        if (Modalita == ModalitaLavoro.Analisi && _stato == StatoComunicazione.Modifica)
            _stato = StatoComunicazione.Analizza;
    }

    /// <summary>
    /// Dopo scelta/cambio modalità:
    /// Analisi → Analizza; Manutenzione/Sviluppo → Analizza (default), utente può scegliere Modifica.
    /// </summary>
    public void ImpostaDefaultDopoSceltaModalita()
    {
        _stato = StatoComunicazione.Analizza;
    }

    /// <summary>
    /// Imposta lo stato; rifiuta Modifica se fuori policy.
    /// </summary>
    /// <param name="scelto">Stato richiesto.</param>
    /// <param name="errore">Messaggio errore se rifiutato.</param>
    /// <returns>True se impostato, false se rifiutato.</returns>
    public bool ProvaImpostaStato(StatoComunicazione scelto, out string? errore)
    {
        errore = null;

        if (scelto == StatoComunicazione.Modifica && !PuoSelezionareModifica)
        {
            errore = "«Modifica» è disponibile solo in Manutenzione o Sviluppo.";
            return false;
        }

        // Stati scheda e Analizza: sempre ok.
        _stato = scelto;
        return true;
    }

    /// <summary>
    /// Rifiuto precoce domanda in chat: sempre null (domande libere; limiti solo sulle azioni).
    /// </summary>
    public string? MessaggioRifiutoDomanda(string? domanda)
        => ModalitaLavoroPolicy.MessaggioRifiutoDomanda(Modalita, domanda);

    /// <summary>
    /// Messaggio se non si possono applicare modifiche (null se ok).
    /// </summary>
    public string? MessaggioSeNonPuoApplicare()
        => PuoApplicareModifiche ? null : ModalitaLavoroPolicy.MessaggioServeStatoModifica();
}