namespace CodeMasterAI.Helper.ChatProfilo;

/// <summary>
/// Profilo di lavoro (modalità): limiti host e adattamento UI chat.
/// Il prompt di sistema LLM non passa da qui.
/// </summary>
public interface IChatProfiloServizio
{
    string NomeProfilo { get; }
    /// <summary>Valida domanda utente rispetto ai limiti di modalità (non compone prompt LLM).</summary>
    EsitoValidazionePromptUtente ValidaPromptUtente(string? testoUtente);
    /// <summary>Rete di sicurezza post-risposta (Supervisore strip codice).</summary>
    string AdattaRispostaChat(string? grezza);
    bool MostraPassoInChat(string? passo);
    string? FormattaPassoChat(string? passo);
    int MaxNoteAttivitaInChat { get; }
}
