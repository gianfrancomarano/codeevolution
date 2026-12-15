using System;
using CodeMasterAI.Helper;

namespace CodeMasterAI.Helper.ChatProfilo;

/// <summary>Modalità Sviluppo: limiti host/UI.</summary>
public sealed class SviluppoChatServizio : IChatProfiloServizio
{
    public string NomeProfilo => "Sviluppo";
    public int MaxNoteAttivitaInChat => int.MaxValue;

    public EsitoValidazionePromptUtente ValidaPromptUtente(string? testoUtente)
        => ValidazionePromptUtenteHost.Valida(testoUtente, ModalitaLavoro.Sviluppo);

    public string AdattaRispostaChat(string? grezza)
        => AgentAiHelper.Chat.ChatOutputPostProcess.SanificaLinguaggioChat(grezza);

    public bool MostraPassoInChat(string? passo)
    {
        if (string.IsNullOrWhiteSpace(passo))
            return false;
        var t = passo.Trim();
        if (t.StartsWith("PACK|", StringComparison.OrdinalIgnoreCase))
            return false;
        return StatoFooterUtente.EPassoPraticoProgrammatore(passo);
    }

    public string? FormattaPassoChat(string? passo)
    {
        if (!MostraPassoInChat(passo))
            return null;
        var p = passo!.Trim();
        if (p.StartsWith("INVENTARIO", StringComparison.OrdinalIgnoreCase))
        {
            var corpo = p.Length > 10 ? p.Substring(10).TrimStart('\r', '\n', ' ') : "";
            return string.IsNullOrWhiteSpace(corpo) ? "### inventory" : corpo;
        }
        var umano = PassoChatUmano.Formatta(p);
        if (!string.IsNullOrWhiteSpace(umano))
            return umano;
        return NormalizzaPassoOperativo(p);
    }

    static string NormalizzaPassoOperativo(string p)
    {
        if (p.StartsWith("### ", StringComparison.Ordinal))
            return p;
        var idx = p.IndexOf(": ", StringComparison.Ordinal);
        if (idx > 0 && idx < 40 && !p.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            var testa = p.Substring(0, idx).Trim();
            var resto = p.Substring(idx + 2).Trim();
            if (testa.IndexOf(' ') < 0 && resto.Length > 0)
                return testa + " — " + resto;
        }
        return p;
    }
}
