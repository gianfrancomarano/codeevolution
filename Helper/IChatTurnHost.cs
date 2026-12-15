using System.Threading.Tasks;

namespace CodeMasterAI.Helper;

/// <summary>
/// Colla UI per il turno chat. Per ora espone solo l’entry; la logica resta sul host
/// finché non viene spostata integralmente in <see cref="ChatTurnServizio"/>.
/// </summary>
public interface IChatTurnHost
{
    /// <summary>Corpo reale di invio domanda (ancora in MainWindow.ChatTurn).</summary>
    Task EseguiInvioDomandaAsync(string? domanda, string? testoVisibileUi, bool senzaBollaUtente, bool confermaDaPulsante);
}
