using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AnalysisLayerAI.Roslyn;

namespace CodeMasterAI.Helper;

/// <summary>Contesto per l’agente: solo file necessari via <see cref="ContestoRoslynPerAgente"/>.</summary>
public static class ExplorerDumpPerAgente
{
    public static ContestoRoslynPerAgente.Esito CostruisciMirato(
        SolutionInfo? info,
        string? domanda,
        IReadOnlyList<string>? allegati,
        CancellationToken ct = default)
        => ContestoRoslynPerAgente.Costruisci(info, domanda, allegati, ct);

    public static Task<ContestoRoslynPerAgente.Esito> CostruisciMiratoAsync(
        SolutionInfo? info,
        string? domanda,
        IReadOnlyList<string>? allegati,
        SolutionWorkspaceHost? roslyn = null,
        Action<string>? status = null,
        CancellationToken ct = default)
        => ContestoRoslynPerAgente.CostruisciAsync(info, domanda, allegati, roslyn, status, ct);
}
