using System;
using AgentAiHelper.Profile;
using ChatLayerAI.Prompt;

namespace CodeMasterAI.Helper;

/// <summary>
/// Policy centrale per capacità per modalità di lavoro.
/// Unica fonte usata da prompt, UI, gate patch/tool.
/// </summary>
public static class ModalitaLavoroPolicy
{
    /// <summary>Messaggio standard quando l'utente non ha licenza per l'azione.</summary>
    public const string MessaggioUtenteNonAbilitato =
        "Impossibile effettuare la richiesta, Utente non abilitato";

    /// <summary>Messaggio quando serve stato Modifica per applicare patch (testo costante).</summary>
    public const string MessaggioServeStatoModificaTesto =
        "Sei in Analizza. Per applicare modifiche ai file passa a «Modifica» nella tendina Stato, poi conferma l'operazione.";

    /// <summary>Messaggio quando serve stato Modifica per applicare patch (metodo per compatibilità).</summary>
    public static string MessaggioServeStatoModifica() => MessaggioServeStatoModificaTesto;

    // --- Capabilità base ---

    /// <summary>Restituisce la modalità attuale dalle preferenze utente.</summary>
    public static ModalitaLavoro Attuale() => PreferenzeHostStore.CaricaModalitaLavoro();

    /// <summary>Analisi sempre consentita (sola lettura).</summary>
    public static bool PuoAnalizzare(ModalitaLavoro c) => true;

    /// <summary>Modifica consentita se licenza attiva e ruolo Manutenzione o Sviluppo.</summary>
    public static bool PuoModificare(ModalitaLavoro c)
        => HostLivelloOperativo.EConsentita(c)
           && (c == ModalitaLavoro.Manutenzione || c == ModalitaLavoro.Sviluppo);

    /// <summary>Stato Modifica selezionabile solo se il ruolo lo consente.</summary>
    public static bool PuoSelezionareStatoModifica(ModalitaLavoro c) => PuoModificare(c);

    /// <summary>Applicazione patch: ruolo ok + stato comunicazione Modifica.</summary>
    public static bool PuoApplicareModifiche(ModalitaLavoro c, StatoComunicazione stato)
        => PuoModificare(c) && stato == StatoComunicazione.Modifica;

    /// <summary>Etichetta per stato comunicazione (chat o campo scheda).</summary>
    public static string EtichettaStato(StatoComunicazione s) => s switch
    {
        StatoComunicazione.Modifica => "Modifica",
        StatoComunicazione.Obiettivo => "Obiettivo",
        StatoComunicazione.Decisioni => "Decisioni",
        StatoComunicazione.Vincoli => "Vincoli",
        StatoComunicazione.PuntiAperti => "Punti aperti",
        StatoComunicazione.FileInLavoro => "File in lavoro",
        _ => "Analizza"
    };

    // --- Capabilità avanzate ---

    /// <summary>Creazione file/funzioni: solo Sviluppo con licenza.</summary>
    public static bool PuoCreare(ModalitaLavoro c)
        => HostLivelloOperativo.EConsentita(c) && c == ModalitaLavoro.Sviluppo;

    /// <summary>Eliminazione file: solo Sviluppo con licenza.</summary>
    public static bool PuoEliminareFile(ModalitaLavoro c)
        => HostLivelloOperativo.EConsentita(c) && c == ModalitaLavoro.Sviluppo;

    /// <summary>Mostrare codice in chat: solo Sviluppo con licenza.</summary>
    public static bool MostraCodiceInChat(ModalitaLavoro c)
        => HostLivelloOperativo.EConsentita(c) && c == ModalitaLavoro.Sviluppo;

    /// <summary>Conferma patch solo via finestra (non chat): solo Manutenzione.</summary>
    public static bool ConfermaPatchSoloFinestra(ModalitaLavoro c)
        => c == ModalitaLavoro.Manutenzione;

    /// <summary>Linguaggio semplice (non tecnico): Analisi e Manutenzione.</summary>
    public static bool LinguaggioSemplice(ModalitaLavoro c)
        => c == ModalitaLavoro.Analisi || c == ModalitaLavoro.Manutenzione;

    /// <summary>Etichetta localizzata per la modalità.</summary>
    public static string Etichetta(ModalitaLavoro c) => c switch
    {
        ModalitaLavoro.Manutenzione => "Manutenzione",
        ModalitaLavoro.Sviluppo => "Sviluppo",
        _ => "Analisi"
    };

    /// <summary>Descrizione capacità/limiti per tooltip UI.</summary>
    public static string SottotitoloPuoiNonPuoi(ModalitaLavoro c) => c switch
    {
        ModalitaLavoro.Manutenzione =>
            "Domande: illimitate. Azioni: correggere file già esistenti (con conferma). " +
            "Non puoi: creare funzioni/file nuovi o eliminare file. Risposte semplici, senza gergo tecnico.",
        ModalitaLavoro.Sviluppo =>
            "Domande: illimitate. Azioni: correggere, creare ed eliminare file (con conferma), con piano e patch. " +
            "Linguaggio tecnico completo in chat.",
        _ =>
            "Domande: illimitate (spiegare, grafici, analisi). " +
            "Azioni: non puoi modificare, creare o eliminare file. Risposte semplici, senza gergo tecnico."
    };

    /// <summary>Messaggio di blocco per azione non consentita nella modalità.</summary>
    public static string MessaggioBlocco(ModalitaLavoro c, string azione)
    {
        if (!HostLivelloOperativo.EConsentita(c))
            return HostLivelloOperativo.MessaggioModalitaNonInclusa(c);

        if (c == ModalitaLavoro.Analisi)
            return MessaggioUtenteNonAbilitato;

        if (c != ModalitaLavoro.Manutenzione)
            return "Operazione non consentita.";

        var a = (azione ?? "").Trim().ToLowerInvariant();
        var vuoleCreare = a.Contains("creat") || a.Contains("nuov") || a.Contains("funzion");
        var vuoleEliminare = a.Contains("elimin") || a.Contains("delete");

        if (vuoleCreare)
            return "In Manutenzione puoi solo correggere codice già esistente. Per creare o ampliare passa a Sviluppo in Preferenze.";

        if (vuoleEliminare)
            return "In Manutenzione non puoi eliminare file. Passa a Sviluppo in Preferenze.";

        return "Operazione non consentita in Manutenzione (solo correzioni su file esistenti).";
    }

    /// <summary>
    /// Rifiuto precoce della domanda in chat: sempre null.
    /// Le domande sono libere; i limiti valgono solo sulle azioni (patch, crea, elimina).
    /// </summary>
    public static string? MessaggioRifiutoDomanda(ModalitaLavoro c, string? domanda)
    {
        _ = c;
        _ = domanda;
        return null;
    }

    /// <summary>Livello output AAH compatibile per modalità.</summary>
    public static ChatOutputLevel AahCompat(ModalitaLavoro c)
        => c == ModalitaLavoro.Sviluppo
            ? ChatOutputLevel.Programmatore
            : ChatOutputLevel.Supervisore;
}