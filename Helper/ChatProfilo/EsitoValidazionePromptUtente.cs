namespace CodeMasterAI.Helper.ChatProfilo;

/// <summary>Esito controllo prompt utente (B) rispetto al system (A).</summary>
public sealed class EsitoValidazionePromptUtente
{
    public bool Ok { get; private set; }
    public string Messaggio { get; private set; }

    public EsitoValidazionePromptUtente(bool ok, string messaggio)
    {
        Ok = ok;
        Messaggio = messaggio ?? "";
    }

    public static EsitoValidazionePromptUtente Consentito()
    {
        return new EsitoValidazionePromptUtente(true, "");
    }

    public static EsitoValidazionePromptUtente Bloccato(string messaggio)
    {
        return new EsitoValidazionePromptUtente(false, messaggio ?? "Richiesta non ammessa.");
    }
}
