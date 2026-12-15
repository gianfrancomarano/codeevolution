using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;

namespace CodeMasterAI.Helper;

/// <summary>
/// Tool host per Microsoft.Agents.AI: git (status/diff/restore) e compilazione MSBuild.
/// </summary>
public static class AgenteHostTools
{
    public static IList<AITool> Crea(SolutionInfo info)
    {
        var root = info.SolutionDirectory ?? "";
        var sln = SoluzioneCompilaHelper.TrovaSln(info) ?? info.SolutionPath ?? "";
        var list = new List<AITool>();

        list.Add(AIFunctionFactory.Create(
            () =>
            {
                if (!GitHelper.Disponibile())
                    return "Git non disponibile sul PC.";
                var radice = GitHelper.RadiceRepo(root);
                if (radice == null)
                    return "Nessun repository git nella solution.";
                return GitHelper.Stato(radice);
            },
            name: "git_status",
            description: "Stato git della solution (branch e file modificati)."));

        list.Add(AIFunctionFactory.Create(
            () =>
            {
                if (!GitHelper.Disponibile())
                    return "Git non disponibile sul PC.";
                var radice = GitHelper.RadiceRepo(root);
                if (radice == null)
                    return "Nessun repository git nella solution.";
                var d = GitHelper.DiffLavoro(radice);
                return string.IsNullOrWhiteSpace(d) ? "(nessun diff)" : d;
            },
            name: "git_diff",
            description: "Diff non in stage dei sorgenti (escluso .cmai)."));

        list.Add(AIFunctionFactory.Create(
            (string path) =>
            {
                var (ok, msg) = GitHelper.RipristinaFile(root, path);
                if (ok)
                    ExplorerContestoCache.SegnaFileModificato(
                        Path.IsPathRooted(path) ? path : Path.Combine(root, path));
                return ok ? msg : ("ERRORE: " + msg);
            },
            name: "git_restore_file",
            description:
                "Ripristina un file sorgente allo stato HEAD (dopo errori di compilazione o modifiche errate). Path relativo o assoluto."));

        list.Add(AIFunctionFactory.Create(
            () =>
            {
                var (ok, msg) = GitHelper.RipristinaTuttoLavoro(root);
                if (ok)
                    ExplorerContestoCache.Chiudi(); // forza re-sync completo
                return ok ? msg : ("ERRORE: " + msg);
            },
            name: "git_restore_all",
            description:
                "Ripristina tutto il worktree da HEAD (escluso .cmai). Usare dopo compilazione fallita se le modifiche sono rotte."));

        list.Add(AIFunctionFactory.Create(
            async (CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(sln) || !File.Exists(sln))
                    return "ERRORE: solution/progetto da compilare non trovato.";
                var esito = await SoluzioneCompilaHelper.CompilaAsync(sln, null, ct).ConfigureAwait(false);
                return (esito.Ok ? "OK: " : "ERRORE compilazione: ")
                       + esito.Messaggio
                       + " (exit " + esito.ExitCode + ")";
            },
            name: "compile_solution",
            description:
                "Compila la solution con MSBuild (Debug). In caso di errore usare git_diff / git_restore_file."));

        return list;
    }
}
