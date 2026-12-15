namespace CodeMasterAI.Helper;

/// <summary>Modalità di lavoro scelta dall'utente (paletti host).</summary>
public enum ModalitaLavoro
{
    /// <summary>Solo analisi / spiegazione.</summary>
    Analisi = 0,
    /// <summary>Modifica file esistenti (debug/manutenzione); no create; no delete file.</summary>
    Manutenzione = 1,
    /// <summary>Analisi, modifica, delete file, creazione.</summary>
    Sviluppo = 2
}
