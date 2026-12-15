using System;
using System.Text.RegularExpressions;
using AgentAiHelper.Chat;
using CodeMasterAI.Helper;

namespace CodeMasterAI.Helper.ChatProfilo;

/// <summary>Modalità Manutenzione: limiti host/UI.</summary>
public sealed class ManutenzioneChatServizio : IChatProfiloServizio
{
    static readonly Regex RxAtAt = new Regex(
        @"@@@\s*FILE:[\s\S]*?@@@\s*END",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public string NomeProfilo => "Manutenzione";
    public int MaxNoteAttivitaInChat => 16;

    public EsitoValidazionePromptUtente ValidaPromptUtente(string? testoUtente)
        => ValidazionePromptUtenteHost.Valida(testoUtente, ModalitaLavoro.Manutenzione);

    public string AdattaRispostaChat(string? grezza)
    {
        var t = grezza ?? "";
        // Strip payload @@@ dalla bolla chat se presente come testo grezzo.
        t = RxAtAt.Replace(t, "");
        return ChatOutputPostProcess.SanificaLinguaggioChat(t);
    }

    public bool MostraPassoInChat(string? passo)
    {
        if (string.IsNullOrWhiteSpace(passo) || StatoFooterUtente.ERumoreLog(passo))
            return false;
        return true;
    }

    public string? FormattaPassoChat(string? passo)
    {
        if (!MostraPassoInChat(passo))
            return null;
        return PassoChatUmano.Formatta(passo) ?? passo!.Trim();
    }
}
