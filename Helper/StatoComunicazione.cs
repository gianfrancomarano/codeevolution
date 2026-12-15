namespace CodeMasterAI.Helper;

/// <summary>
/// Stato comunicazione chat (stile Cursor Ask/Agent), ortogonale alla modalità di lavoro.
/// Default: Analizza. Modifica abilita scritture solo se il ruolo lo consente.
/// Gli stati scheda (Obiettivo…) aggiungono voci alla sessione attiva senza chiamare l’AI.
/// </summary>
public enum StatoComunicazione
{
    /// <summary>Ask: analizza e capisce, nessuna scrittura su file (anche se ruolo Manutenzione/Sviluppo).</summary>
    Analizza = 0,
    /// <summary>Agent: abilita proposte applicabili; serve comunque conferma operazione.</summary>
    Modifica = 1,
    /// <summary>Invio sostituisce l’obiettivo della scheda sessione (niente AI).</summary>
    Obiettivo = 2,
    /// <summary>Invio aggiunge una decisione alla scheda (niente AI).</summary>
    Decisioni = 3,
    /// <summary>Invio aggiunge un vincolo alla scheda (niente AI).</summary>
    Vincoli = 4,
    /// <summary>Invio aggiunge un punto aperto alla scheda (niente AI).</summary>
    PuntiAperti = 5,
    /// <summary>Invio aggiunge un file in lavoro alla scheda (niente AI).</summary>
    FileInLavoro = 6
}

public static class StatoComunicazioneHelper
{
    /// <summary>True se lo stato gestisce solo la scheda sessione (niente domanda AI).</summary>
    public static bool EStatoScheda(StatoComunicazione s)
        => s is StatoComunicazione.Obiettivo
            or StatoComunicazione.Decisioni
            or StatoComunicazione.Vincoli
            or StatoComunicazione.PuntiAperti
            or StatoComunicazione.FileInLavoro;
}
