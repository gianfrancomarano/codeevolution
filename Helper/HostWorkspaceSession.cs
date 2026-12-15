using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AnalysisLayerAI.Roslyn;
using AnalysisLayerAI.Workspace;

namespace CodeMasterAI.Helper;

/// <summary>
/// Workspace Roslyn (MSBuild) riusabile per la solution aperta nell'host.
/// Serve a SymbolLocator / Agent: senza questo, FindRelevantFilesAsync riceveva roslyn:null.
/// </summary>
public static class HostWorkspaceSession
{
    static readonly object Sync = new();
    static readonly SemaphoreSlim CaricamentoGate = new(1, 1);
    static WorkspaceSession? _session;
    static string? _fingerprint;
    static long _generation;
    static Task _smaltimento = Task.CompletedTask;

    public static WorkspaceSession? Corrente
    {
        get { lock (Sync) return _session; }
    }

    public static SolutionWorkspaceHost? Roslyn
    {
        get { lock (Sync) return _session?.Roslyn; }
    }

    /// <summary>Carica (o riusa) MSBuildWorkspace per la solution corrente.</summary>
    public static async Task<SolutionWorkspaceHost?> AssicuraAsync(
        SolutionInfo info,
        Action<string>? status,
        CancellationToken ct)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return null;

        var root = Path.GetFullPath(info.SolutionDirectory);
        var sln = string.IsNullOrWhiteSpace(info.SolutionPath) ? null : info.SolutionPath;
        // Cartella senza .sln: passa null come solution file, i progetti da ProjectPaths.
        if (sln != null
            && !sln.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)
            && !sln.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
            sln = null;

        var cmai = Path.Combine(root, ".cmai");
        var fp = WorkspaceSession.Fingerprint(root, sln, info.ProjectPaths);

        await CaricamentoGate.WaitAsync(ct).ConfigureAwait(false);
        WorkspaceSession? candidata = null;
        try
        {
            WorkspaceSession? precedente;
            long generazione;
            Task smaltimento;
            lock (Sync)
            {
                generazione = _generation;
                if (_session != null
                    && string.Equals(_fingerprint, fp, StringComparison.Ordinal)
                    && _session.Roslyn?.Solution != null)
                    return _session.Roslyn;

                precedente = _session;
                _session = null;
                _fingerprint = null;
                smaltimento = _smaltimento;
            }

            await smaltimento.ConfigureAwait(false);
            if (precedente != null)
                await precedente.DisposeAsync().ConfigureAwait(false);

            candidata = new WorkspaceSession();
            status?.Invoke("Carico workspace Roslyn (MSBuild)…");
            await candidata.EnsureLoadedAsync(
                root,
                sln,
                info.ProjectPaths,
                cmai,
                status,
                ct)
            .ConfigureAwait(false);

            lock (Sync)
            {
                if (_generation == generazione)
                {
                    _session = candidata;
                    _fingerprint = fp;
                    return candidata.Roslyn;
                }
            }

            await candidata.DisposeAsync().ConfigureAwait(false);
            candidata = null;
            status?.Invoke("Il workspace è cambiato durante il caricamento; riprova l'analisi.");
            return null;
        }
        catch
        {
            if (candidata != null)
            {
                try { await candidata.DisposeAsync().ConfigureAwait(false); }
                catch (Exception ex) { AppLogger.Warn("Chiusura workspace Roslyn dopo errore: " + ex.Message); }
            }
            throw;
        }
        finally
        {
            CaricamentoGate.Release();
        }
    }

    public static void Invalida()
    {
        WorkspaceSession? old;
        lock (Sync)
        {
            _generation++;
            old = _session;
            _session = null;
            _fingerprint = null;
            if (old != null)
            {
                var smaltimentoPrecedente = _smaltimento;
                _smaltimento = Task.Run(() => SmaltisciInCodaAsync(smaltimentoPrecedente, old));
            }
        }
    }

    static async Task SmaltisciInCodaAsync(Task precedente, WorkspaceSession sessione)
    {
        try { await precedente.ConfigureAwait(false); }
        catch (Exception ex) { AppLogger.Warn("Chiusura workspace Roslyn precedente: " + ex.Message); }
        try { await sessione.DisposeAsync().ConfigureAwait(false); }
        catch (Exception ex) { AppLogger.Warn("Chiusura workspace Roslyn: " + ex.Message); }
    }
}
