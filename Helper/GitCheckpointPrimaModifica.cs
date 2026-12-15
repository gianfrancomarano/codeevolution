using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CodeMasterAI.Helper;

/// <summary>Crea con Git un punto locale da cui recuperare i file prima di una patch CMAI.</summary>
public static class GitCheckpointPrimaModifica
{
    public sealed class Esito
    {
        public bool Ok { get; init; }
        public string Messaggio { get; init; } = "";
        public string? Commit { get; init; }
    }

    public static Esito Crea(string cartellaSolution, IReadOnlyCollection<string> fileDaProteggere)
    {
        if (string.IsNullOrWhiteSpace(cartellaSolution) || !Directory.Exists(cartellaSolution))
            return new Esito { Messaggio = "Cartella solution non valida." };
        if (fileDaProteggere == null || fileDaProteggere.Count == 0)
            return new Esito { Messaggio = "La patch non contiene file da proteggere." };
        if (!GitHelper.Disponibile())
            return new Esito { Messaggio = "Git non è disponibile." };

        var root = Path.GetFullPath(cartellaSolution);
        var files = new List<string>();
        var nuovi = new List<string>();
        foreach (var file in fileDaProteggere)
        {
            if (string.IsNullOrWhiteSpace(file))
                return new Esito { Messaggio = "La patch contiene un percorso file vuoto." };
            var full = Path.GetFullPath(file);
            if (!Dentro(root, full))
                return new Esito { Messaggio = "File fuori dalla solution: " + file };
            if (File.Exists(full)) files.Add(full);
            else nuovi.Add(full);
        }

        files = files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var repo = GitHelper.RadiceRepo(root);
        if (repo == null)
        {
            if (!GitHelper.ProvaEsegui(root, "init", out var erroreInit))
                return new Esito { Messaggio = "Non riesco a inizializzare Git nella solution: " + erroreInit };
            repo = root;
        }

        var pathspec = new List<string>();
        foreach (var file in files)
        {
            var relativo = Path.GetRelativePath(repo, file).Replace('\\', '/');
            pathspec.Add("\"" + relativo.Replace("\"", "\\\"") + "\"");
        }

        AssicuraIdentitaLocale(repo);
        if (pathspec.Count > 0 && !GitHelper.ProvaEsegui(repo, "add -- " + string.Join(" ", pathspec), out var erroreAdd))
            return new Esito { Messaggio = "Git non ha potuto preparare i file esistenti: " + erroreAdd };

        var stato = pathspec.Count == 0 ? "" : GitHelper.EseguiTesto(repo, "status --porcelain -- " + string.Join(" ", pathspec));
        string? commit = null;
        if (!string.IsNullOrWhiteSpace(stato))
        {
            if (!GitHelper.ProvaEsegui(
                    repo,
                    "commit --only -m \"cmai: punto di ripristino prima della modifica\" -- " + string.Join(" ", pathspec),
                    out var erroreCommit,
                    120000))
                return new Esito { Messaggio = "Git non ha creato il punto di ripristino: " + erroreCommit };
            commit = (GitHelper.EseguiTesto(repo, "rev-parse --short HEAD") ?? "").Trim();
        }

        var tracciati = pathspec.Count == 0 ? "" : GitHelper.EseguiTesto(repo, "ls-files --error-unmatch -- " + string.Join(" ", pathspec));
        if (pathspec.Count > 0 && string.IsNullOrWhiteSpace(tracciati))
            return new Esito { Messaggio = "Git non riconosce i file esistenti come ripristinabili." };

        return new Esito
        {
            Ok = true,
            Commit = commit,
            Messaggio = nuovi.Count > 0
                ? (string.IsNullOrWhiteSpace(commit) ? "" : "Punto di ripristino Git creato (" + commit + "). ")
                  + "I nuovi file saranno registrati in Git dopo l'applicazione."
                : string.IsNullOrWhiteSpace(commit)
                ? "I file sono già protetti dal commit Git corrente."
                : "Punto di ripristino Git creato (" + commit + ")."
        };
    }

    public static Esito RegistraNuoviFile(string cartellaSolution, IReadOnlyCollection<string> nuoviFile)
    {
        if (nuoviFile == null || nuoviFile.Count == 0)
            return new Esito { Ok = true, Messaggio = "Nessun nuovo file da registrare." };
        var root = Path.GetFullPath(cartellaSolution);
        var repo = GitHelper.RadiceRepo(root);
        if (repo == null)
            return new Esito { Messaggio = "Repository Git non trovato dopo la creazione dei file." };
        var specs = new List<string>();
        foreach (var path in nuoviFile)
        {
            var full = Path.GetFullPath(path);
            if (!Dentro(root, full) || !File.Exists(full))
                return new Esito { Messaggio = "Nuovo file non presente o fuori solution: " + path };
            specs.Add("\"" + Path.GetRelativePath(repo, full).Replace('\\', '/').Replace("\"", "\\\"") + "\"");
        }
        if (!GitHelper.ProvaEsegui(repo, "add -f -- " + string.Join(" ", specs), out var addError))
            return new Esito { Messaggio = "Git non ha preparato i nuovi file: " + addError };
        if (!GitHelper.ProvaEsegui(repo, "commit --only -m \"cmai: registra nuovi file\" -- " + string.Join(" ", specs), out var commitError, 120000))
            return new Esito { Messaggio = "Git non ha registrato i nuovi file: " + commitError };
        var commit = (GitHelper.EseguiTesto(repo, "rev-parse --short HEAD") ?? "").Trim();
        return new Esito { Ok = true, Commit = commit, Messaggio = "Nuovi file registrati nel punto Git " + commit + "." };
    }

    public static Esito RipristinaDopoErrore(string cartellaSolution, IReadOnlyDictionary<string, bool> fileEsistentiPrima)
    {
        var root = Path.GetFullPath(cartellaSolution);
        var repo = GitHelper.RadiceRepo(root);
        if (repo == null) return new Esito { Messaggio = "Repository Git non trovato per il ripristino." };
        var problemi = new List<string>();
        foreach (var item in fileEsistentiPrima)
        {
            var full = Path.GetFullPath(item.Key);
            if (!Dentro(root, full)) { problemi.Add("Percorso fuori solution: " + item.Key); continue; }
            if (item.Value)
            {
                var spec = "\"" + Path.GetRelativePath(repo, full).Replace('\\', '/').Replace("\"", "\\\"") + "\"";
                if (!GitHelper.ProvaEsegui(repo, "restore --source=HEAD --worktree -- " + spec, out var errore))
                    problemi.Add(Path.GetFileName(full) + ": " + errore);
            }
            else if (File.Exists(full))
            {
                try { File.Delete(full); }
                catch (Exception ex) { problemi.Add(Path.GetFileName(full) + ": " + ex.Message); }
            }
        }
        return problemi.Count == 0
            ? new Esito { Ok = true, Messaggio = "Ripristino Git completato." }
            : new Esito { Messaggio = "Ripristino incompleto: " + string.Join("; ", problemi) };
    }

    private static bool Dentro(string root, string file)
    {
        var basePath = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                       + Path.DirectorySeparatorChar;
        return file.StartsWith(basePath, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssicuraIdentitaLocale(string repo)
    {
        var name = GitHelper.EseguiTesto(repo, "config user.name");
        if (string.IsNullOrWhiteSpace(name))
            GitHelper.ProvaEsegui(repo, "config user.name \"CodeMasterAI\"", out _);
        var email = GitHelper.EseguiTesto(repo, "config user.email");
        if (string.IsNullOrWhiteSpace(email))
            GitHelper.ProvaEsegui(repo, "config user.email \"cmai@localhost\"", out _);
    }
}
