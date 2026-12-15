using System;
using System.Threading.Tasks;

namespace CodeMasterAI.Helper;

/// <summary>
/// Entry point turno chat. Il corpo (Roslyn/agente/path) resta sul host finché non migrato per intero;
/// da fuori la Window si passa solo da qui.
/// </summary>
public sealed class ChatTurnServizio
{
    private readonly IChatTurnHost _host;

    public ChatTurnServizio(IChatTurnHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
    }

    public Task InviaDomandaAsync(
        string? domanda,
        string? testoVisibileUi = null,
        bool senzaBollaUtente = false,
        bool confermaDaPulsante = false)
        => _host.EseguiInvioDomandaAsync(domanda, testoVisibileUi, senzaBollaUtente, confermaDaPulsante);
}
