using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ChatLayerAI.Prompt;

namespace CodeMasterAI.Helper;

/// <summary>
/// Cache RAM per solution aperta: inventario csproj, mappa compatta, riepilogo indice.
/// Evita Elenca/FormatoMarkdown a ogni domanda. Mermaid resta turn-scoped.
/// </summary>
public static class ContestoSolutionSessione
{
    public sealed class Bundle
    {
        public string Radice { get; init; } = "";
        public string Fingerprint { get; init; } = "";
        public IReadOnlyList<InventarioProgettiSolution.Voce> Voci { get; init; }
            = Array.Empty<InventarioProgettiSolution.Voce>();
        public string MappaCompatta { get; init; } = "";
        /// <summary>Tabella + archi, senza fence Mermaid.</summary>
        public string InventarioMarkdown { get; init; } = "";
        public string RiepilogoIndice { get; init; } = "";
        public DateTime QuandoUtc { get; init; }
    }

    static readonly object Sync = new();
    static Bundle? _cache;
    static Task<Bundle?>? _inCorso;
    static CancellationTokenSource? _ctsWarm;

    public static void Invalida()
    {
        lock (Sync)
        {
            _cache = null;
            try { _ctsWarm?.Cancel(); } catch { /* ignore */ }
            _ctsWarm = null;
            _inCorso = null;
        }
    }

    /// <summary>Hit RAM se fingerprint ancora valido; altrimenti null.</summary>
    public static Bundle? ProvaGet(SolutionInfo? info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return null;
        var fp = CalcolaFingerprint(info);
        lock (Sync)
        {
            if (_cache != null
                && string.Equals(_cache.Radice, info.SolutionDirectory, StringComparison.OrdinalIgnoreCase)
                && string.Equals(_cache.Fingerprint, fp, StringComparison.Ordinal))
                return _cache;
        }
        return null;
    }

    /// <summary>Garantisce il bundle (usa cache o costruisce). Thread-safe.</summary>
    public static async Task<Bundle?> AssicuraAsync(
        SolutionInfo? info,
        CancellationToken ct = default,
        Action<string>? status = null)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return null;

        var hit = ProvaGet(info);
        if (hit != null)
            return hit;

        Task<Bundle?> lavoro;
        lock (Sync)
        {
            hit = ProvaGet(info);
            if (hit != null)
                return hit;
            if (_inCorso != null)
                lavoro = _inCorso;
            else
            {
                status?.Invoke("Preparo inventario solution…");
                lavoro = _inCorso = Task.Run(
                    () => (Bundle?)Costruisci(info, ct), ct);
            }
        }

        try
        {
            var bundle = await lavoro.ConfigureAwait(false);
            return bundle;
        }
        finally
        {
            lock (Sync)
            {
                if (ReferenceEquals(_inCorso, lavoro))
                    _inCorso = null;
            }
        }
    }

    /// <summary>Avvio background all’apertura solution (non blocca UI).</summary>
    public static void AvviaWarmInBackground(SolutionInfo? info, Action<string>? status = null)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return;
        CancellationToken ct;
        lock (Sync)
        {
            try { _ctsWarm?.Cancel(); } catch { /* ignore */ }
            _ctsWarm = new CancellationTokenSource();
            ct = _ctsWarm.Token;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await SolutionRoslynIndex.PreriscaldaAsync(info, ct).ConfigureAwait(false);
                await SolutionMultiLangIndex.PreriscaldaAsync(info, ct).ConfigureAwait(false);
                await AssicuraAsync(info, ct, status).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { /* cambio solution */ }
            catch (Exception ex)
            {
                AppLogger.Info("Warm sessione solution: " + ex.Message);
            }
        }, ct);
    }

    /// <summary>
    /// Inventario per il prompt: tabella stabile + Mermaid solo se la domanda lo richiede.
    /// </summary>
    public static string InventarioPerTurno(Bundle bundle, string? domanda, int maxProj = 48)
    {
        if (bundle == null)
            return "";
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(bundle.InventarioMarkdown))
            sb.AppendLine(bundle.InventarioMarkdown.TrimEnd());

        var vuoleMermaid = DomandaVuoleMermaid(domanda);
        if (vuoleMermaid && bundle.Voci.Count > 0)
        {
            var fence = InventarioProgettiSolution.FormatoMermaidFenceDaVoci(
                bundle.Voci, domanda, nomeSoluzione: null);
            if (!string.IsNullOrWhiteSpace(fence))
            {
                sb.AppendLine();
                sb.AppendLine("## Mermaid (FATTO — copia il fence così com’è)");
                sb.AppendLine(fence);
            }
        }

        var testo = sb.ToString().TrimEnd();
        if (maxProj > 0 && bundle.Voci.Count > maxProj && testo.Length > 0)
        {
            // Tabella già limitata in FormatoMarkdownStabile; niente altro.
        }
        return testo;
    }

    /// <summary>True se la domanda richiede un fence Mermaid in chat.</summary>
    public static bool DomandaVuoleMermaid(string? domanda)
    {
        var d = (domanda ?? "").Trim().ToLowerInvariant();
        if (d.Length == 0)
            return false;
        return d.IndexOf("mermaid", StringComparison.Ordinal) >= 0
               || d.IndexOf("grafico", StringComparison.Ordinal) >= 0
               || d.IndexOf("flowchart", StringComparison.Ordinal) >= 0
               || d.IndexOf("diagramma", StringComparison.Ordinal) >= 0
               || d.IndexOf("piramide", StringComparison.Ordinal) >= 0
               || d.IndexOf("stella", StringComparison.Ordinal) >= 0
               || d.IndexOf("mappa dei progett", StringComparison.Ordinal) >= 0
               || d.IndexOf("mappa progett", StringComparison.Ordinal) >= 0
               || d.IndexOf("mappa dipenden", StringComparison.Ordinal) >= 0
               || d.IndexOf("schema relaz", StringComparison.Ordinal) >= 0
               || d.IndexOf("schema delle", StringComparison.Ordinal) >= 0
               || d.IndexOf("flusso", StringComparison.Ordinal) >= 0
               || d.IndexOf("architettur", StringComparison.Ordinal) >= 0
               || d.IndexOf("dipendenze", StringComparison.Ordinal) >= 0
               || InventarioProgettiSolution.DomandaVuoleSolutionCompleta(domanda);
    }

    static Bundle Costruisci(SolutionInfo info, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var fp = CalcolaFingerprint(info);
        var voci = InventarioProgettiSolution.Elenca(info);
        ct.ThrowIfCancellationRequested();
        var progetti = AssicuraElencoProgetti(info);
        var mappa = PromptComposer.MappaCompatta(info.SolutionDirectory, progetti, maxElenco: 48);
        var inventario = InventarioProgettiSolution.FormatoMarkdownStabile(info, voci, maxProj: 48);

        string riepilogo = "";
        try
        {
            var idx = SolutionRoslynIndex.ProvaCacheODisco(info, ct)
                      ?? SolutionRoslynIndex.OttieniOCostruisci(info, ct);
            if (idx != null)
                riepilogo = idx.RiepilogoPerChat(info.SolutionDirectory, 3500) ?? "";
        }
        catch
        {
            /* soft: mappa + inventario bastano */
        }

        // Indice multi-linguaggio (TS/Python/Java/…): affianca Roslyn se disponibile.
        try
        {
            var ml = SolutionMultiLangIndex.ProvaCache(info)
                     ?? SolutionMultiLangIndex.OttieniOCostruisci(info, ct);
            var pezzoMl = ml?.RiepilogoPerChat(info.SolutionDirectory, 2500);
            if (!string.IsNullOrWhiteSpace(pezzoMl))
            {
                riepilogo = string.IsNullOrWhiteSpace(riepilogo)
                    ? pezzoMl!.Trim()
                    : riepilogo.TrimEnd() + "\n\n" + pezzoMl!.Trim();
            }
        }
        catch
        {
            /* soft */
        }

        var bundle = new Bundle
        {
            Radice = info.SolutionDirectory,
            Fingerprint = fp,
            Voci = voci,
            MappaCompatta = mappa,
            InventarioMarkdown = inventario,
            RiepilogoIndice = riepilogo,
            QuandoUtc = DateTime.UtcNow
        };

        lock (Sync)
        {
            _cache = bundle;
        }
        return bundle;
    }

    static string CalcolaFingerprint(SolutionInfo info)
    {
        var paths = info.ProjectPaths;
        var count = paths?.Count ?? 0;
        long maxMtime = 0;
        if (paths != null)
        {
            foreach (var p in paths)
            {
                if (string.IsNullOrWhiteSpace(p))
                    continue;
                try
                {
                    if (!File.Exists(p))
                        continue;
                    var ticks = File.GetLastWriteTimeUtc(p).Ticks;
                    if (ticks > maxMtime)
                        maxMtime = ticks;
                }
                catch { /* ignore */ }
            }
        }
        return count + "|" + maxMtime + "|" + (info.SolutionDirectory ?? "").Trim().ToLowerInvariant();
    }

    static IReadOnlyList<string> AssicuraElencoProgetti(SolutionInfo info)
    {
        if (info.ProjectPaths is { Count: > 0 })
            return info.ProjectPaths;
        var root = info.SolutionDirectory;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return Array.Empty<string>();
        try
        {
            return FileSorgente.ElencaProgettiVs(root);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}
