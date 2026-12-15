namespace CodeMasterAI.Helper.ChatProfilo;

/// <summary>Factory: un solo servizio attivo dalle preferenze host.</summary>
public static class ChatProfiloServizio
{
    public static IChatProfiloServizio DaPreferenze()
        => DaModalita(PreferenzeHostStore.CaricaModalitaLavoro());

    public static IChatProfiloServizio DaModalita(ModalitaLavoro livello)
    {
        switch (livello)
        {
            case ModalitaLavoro.Manutenzione:
                return new ManutenzioneChatServizio();
            case ModalitaLavoro.Sviluppo:
                return new SviluppoChatServizio();
            default:
                return new AnalisiChatServizio();
        }
    }
}
