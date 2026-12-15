using System;
using AgentAiHelper.Chat;
using CodeMasterAI.Helper;

namespace CodeMasterAI.Helper.ChatProfilo;

/// <summary>Modalità Analisi: limiti host/UI.</summary>
public sealed class AnalisiChatServizio : IChatProfiloServizio
{
    public string NomeProfilo => "Analisi";
    public int MaxNoteAttivitaInChat => 24;

    public EsitoValidazionePromptUtente ValidaPromptUtente(string? testoUtente)
        => ValidazionePromptUtenteHost.Valida(testoUtente, ModalitaLavoro.Analisi);

    public string AdattaRispostaChat(string? grezza)
        => ChatOutputPostProcess.SanificaLinguaggioChat(
            ChatOutputPostProcess.RimuoviBlocchiCodice(grezza ?? ""));

    public bool MostraPassoInChat(string? passo)
    {
        if (string.IsNullOrWhiteSpace(passo) || StatoFooterUtente.ERumoreLog(passo))
            return false;
        var p = passo!.Trim();
        if (p.StartsWith("pipeline=", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Roslyn pass:", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Contesto: layers=", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("done", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("[req=", StringComparison.OrdinalIgnoreCase))
            return false;
        return p.StartsWith("Giro ", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith("Analizzo", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith("Risposta ", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith("Step ", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith("Piano ", StringComparison.OrdinalIgnoreCase);
    }

    public string? FormattaPassoChat(string? passo)
    {
        if (!MostraPassoInChat(passo))
            return null;
        return PassoChatUmano.Formatta(passo) ?? passo!.Trim();
    }
}
