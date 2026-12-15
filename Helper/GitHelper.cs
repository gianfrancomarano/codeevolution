using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace CodeMasterAI.Helper;

/// <summary>Accesso in sola lettura a git (diff, log, stato) per review delle modifiche.</summary>
public static class GitHelper
{
    public static bool Disponibile()
    {
        var r = Esegui(Environment.CurrentDirectory, "--version", 5000);
        return r != null && r.StartsWith("git version", StringComparison.OrdinalIgnoreCase);
    }

    public static string? RadiceRepo(string directory)
    {
        var r = Esegui(directory, "rev-parse --show-toplevel", 5000);
        if (string.IsNullOrWhiteSpace(r))
            return null;
        return r!.Trim().Replace('/', Path.DirectorySeparatorChar);
    }

    public static string Stato(string directory) =>
        Esegui(directory, "status --short --branch", 8000) ?? "";

    public static string DiffLavoro(string directory) =>
        Esegui(directory, "diff --no-color --unified=3 -- . \":(exclude).cmai\"", 120000) ?? "";

    public static string DiffStaged(string directory) =>
        Esegui(directory, "diff --staged --no-color --unified=3 -- . \":(exclude).cmai\"", 120000) ?? "";

    public static string UltimiCommit(string directory, int n = 10) =>
        Esegui(directory, "log -n " + n + " \"--pretty=format:%h %ad %an %s\" --date=short", 8000) ?? "";

    /// <summary>Restituisce l'identificativo completo del commit attivo, se il repository ha una cronologia.</summary>
    public static string? CommitCorrente(string directory)
    {
        var hash = Esegui(directory, "rev-parse --verify HEAD", 8000)?.Trim();
        return string.IsNullOrWhiteSpace(hash) ? null : hash;
    }

    /// <summary>Ripristina file specifici dal commit di sicurezza senza spostare il ramo Git.</summary>
    public static (bool Ok, string Messaggio) RipristinaFileDaCommit(
        string directory,
        string commit,
        params string[] percorsiRelativiOAssoluti)
    {
        var radice = RadiceRepo(directory);
        if (radice == null)
            return (false, "Nessun repository Git nella cartella di lavoro.");
        if (!Disponibile())
            return (false, "Git non disponibile sul PC.");
        if (string.IsNullOrWhiteSpace(commit)
            || commit.Length < 7 || commit.Length > 64
            || commit.Any(c => !Uri.IsHexDigit(c)))
            return (false, "Identificativo del punto Git non valido.");
        if (percorsiRelativiOAssoluti == null || percorsiRelativiOAssoluti.Length == 0)
            return (false, "Nessun file da ripristinare.");

        var args = new StringBuilder("restore --source=").Append(commit).Append(" --worktree --");
        var conteggio = 0;
        foreach (var raw in percorsiRelativiOAssoluti)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;
            try
            {
                var full = Path.IsPathRooted(raw)
                    ? Path.GetFullPath(raw)
                    : Path.GetFullPath(Path.Combine(radice, raw));
                if (!DentroRadice(radice, full))
                    return (false, "Path fuori dal repo: " + raw);
                var relativo = Path.GetRelativePath(radice, full).Replace('\\', '/');
                if (string.IsNullOrWhiteSpace(relativo) || relativo.StartsWith(".cmai/", StringComparison.OrdinalIgnoreCase))
                    return (false, "Path non valido per il ripristino Git: " + raw);
                args.Append(" \"").Append(relativo.Replace("\"", "\\\"")).Append('"');
                conteggio++;
            }
            catch (Exception ex)
            {
                return (false, "Path non valido: " + ex.Message);
            }
        }

        if (conteggio == 0)
            return (false, "Nessun path valido da ripristinare.");
        if (!ProvaEsegui(radice, args.ToString(), out var errore, 60000))
            return (false, "Ripristino Git non riuscito: " + errore);
        return (true, "File ripristinati dal punto Git " + commit.Substring(0, Math.Min(8, commit.Length)) + ".");
    }

    /// <summary>
    /// Ripristina un file (o più) allo stato HEAD: <c>git restore --source=HEAD --workdir --</c>.
    /// Solo path sotto la radice repo; niente force su tutta la tree senza path.
    /// </summary>
    public static (bool Ok, string Messaggio) RipristinaFile(string directory, params string[] percorsiRelativiOAssoluti)
    {
        var radice = RadiceRepo(directory);
        if (radice == null)
            return (false, "Nessun repository git nella cartella di lavoro.");
        if (!Disponibile())
            return (false, "Git non disponibile sul PC.");
        if (percorsiRelativiOAssoluti == null || percorsiRelativiOAssoluti.Length == 0)
            return (false, "Nessun file da ripristinare.");

        var args = new StringBuilder("restore --source=HEAD --workdir --");
        var n = 0;
        foreach (var raw in percorsiRelativiOAssoluti)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;
            string rel;
            try
            {
                var full = Path.IsPathRooted(raw)
                    ? Path.GetFullPath(raw)
                    : Path.GetFullPath(Path.Combine(radice, raw));
                if (!full.StartsWith(radice.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    && !full.Equals(radice, StringComparison.OrdinalIgnoreCase))
                    return (false, "Path fuori dal repo: " + raw);
                rel = full.Substring(radice.Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Replace('\\', '/');
            }
            catch
            {
                return (false, "Path non valido: " + raw);
            }

            if (string.IsNullOrWhiteSpace(rel) || rel.StartsWith(".cmai/", StringComparison.OrdinalIgnoreCase))
                continue;
            args.Append(" \"").Append(rel.Replace("\"", "\\\"")).Append('"');
            n++;
        }

        if (n == 0)
            return (false, "Nessun path valido da ripristinare.");

        if (!ProvaEsegui(radice, args.ToString(), out var err, 60000))
            return (false, "git restore fallito: " + err);

        return (true, "Ripristinati " + n + " file da HEAD.");
    }

    /// <summary>Ripristina tutti i file modificati nel worktree (escluso .cmai).</summary>
    public static (bool Ok, string Messaggio) RipristinaTuttoLavoro(string directory)
    {
        var radice = RadiceRepo(directory);
        if (radice == null)
            return (false, "Nessun repository git nella cartella di lavoro.");
        if (!Disponibile())
            return (false, "Git non disponibile sul PC.");

        if (!ProvaEsegui(radice, "restore --source=HEAD --workdir -- . \":(exclude).cmai\"", out var err, 120000))
            return (false, "git restore fallito: " + err);
        return (true, "Worktree ripristinato da HEAD (escluso .cmai).");
    }

    public static string CostruisciBloccoReview(string directory)
    {
        var radice = RadiceRepo(directory);
        if (radice == null)
            return "";
        var sb = new StringBuilder();
        sb.AppendLine("### Stato git");
        sb.AppendLine(Stato(radice));
        var staged = DiffStaged(radice);
        var lavoro = DiffLavoro(radice);
        // Diff grezzi: redazione a cura del chiamante.
        if (!string.IsNullOrWhiteSpace(staged))
        {
            sb.AppendLine();
            sb.AppendLine("### Diff in stage");
            sb.AppendLine("```diff");
            sb.AppendLine(staged);
            sb.AppendLine("```");
        }
        if (!string.IsNullOrWhiteSpace(lavoro))
        {
            sb.AppendLine();
            sb.AppendLine("### Diff non in stage");
            sb.AppendLine("```diff");
            sb.AppendLine(lavoro);
            sb.AppendLine("```");
        }
        var log = UltimiCommit(radice, 8);
        if (!string.IsNullOrWhiteSpace(log))
        {
            sb.AppendLine();
            sb.AppendLine("### Ultimi commit");
            sb.AppendLine(log);
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Stdout di un comando git (null se fallisce).</summary>
    public static string? EseguiTesto(string directory, string args, int timeoutMs = 30000)
        => Esegui(directory, args, timeoutMs);

    /// <summary>True se exit 0; <paramref name="errore"/> valorizzato altrimenti.</summary>
    public static bool ProvaEsegui(string directory, string args, out string errore, int timeoutMs = 60000)
        => ProvaEseguiInterno(directory, args, out errore, timeoutMs, riprovaProprieta: true);

    private static readonly HashSet<string> CartelleAutorizzate =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private static readonly object SyncCartelleAutorizzate = new object();

    private static bool ProvaEseguiInterno(
        string directory, string args, out string errore, int timeoutMs, bool riprovaProprieta)
    {
        errore = "";
        if (riprovaProprieta)
            AssicuraCartellaPrimaDelComando(directory);
        try
        {
            var psi = new ProcessStartInfo(PercorsoEseguibileGit(), args)
            {
                WorkingDirectory = Directory.Exists(directory) ? directory : Environment.CurrentDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using var p = Process.Start(psi);
            if (p == null)
            {
                errore = "processo non avviato";
                return false;
            }

            var out1 = p.StandardOutput.ReadToEndAsync();
            var err1 = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(); } catch { /* ignora */ }
                errore = "timeout";
                return false;
            }

            var stderr = "";
            try { stderr = err1.Result ?? ""; } catch { /* ignore */ }
            _ = out1.Result;
            if (p.ExitCode != 0)
            {
                if (riprovaProprieta && EProprietaDubbia(stderr) && ProvaAutorizzaCartellaDubbia(directory, stderr))
                    return ProvaEseguiInterno(directory, args, out errore, timeoutMs, riprovaProprieta: false);
                errore = string.IsNullOrWhiteSpace(stderr) ? ("exit " + p.ExitCode) : TroncaLog(stderr);
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            errore = ex.Message;
            return false;
        }
    }

    private static string TroncaLog(string s)
    {
        const int max = 500;
        var t = (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return t.Length <= max ? t : t.Substring(0, max) + "…";
    }

    /// <summary>Verifica che il percorso risolto resti dentro la radice del repository.</summary>
    private static bool DentroRadice(string radice, string percorso)
    {
        var basePath = Path.GetFullPath(radice).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        return percorso.StartsWith(basePath, StringComparison.OrdinalIgnoreCase)
               || string.Equals(percorso.TrimEnd('\\', '/'), radice.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    private static string? Esegui(string directory, string args, int timeoutMs)
        => EseguiInterno(directory, args, timeoutMs, riprovaProprieta: true);

    private static string? EseguiInterno(string directory, string args, int timeoutMs, bool riprovaProprieta)
    {
        if (riprovaProprieta)
            AssicuraCartellaPrimaDelComando(directory);
        try
        {
            var psi = new ProcessStartInfo(PercorsoEseguibileGit(), args)
            {
                WorkingDirectory = Directory.Exists(directory) ? directory : Environment.CurrentDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using (var p = Process.Start(psi))
            {
                if (p == null)
                    return null;
                var out1 = p.StandardOutput.ReadToEndAsync();
                var err1 = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { /* ignora */ }
                    AppLogger.Warn("git timeout: " + args);
                    return null;
                }
                var stderr = "";
                try { stderr = err1.Result ?? ""; } catch { /* ignore */ }
                var proprietaDubbia = EProprietaDubbia(stderr);
                if (!string.IsNullOrWhiteSpace(stderr) && !proprietaDubbia)
                    AppLogger.Info("git stderr (" + args + "): " + TroncaLog(stderr));
                if (p.ExitCode != 0)
                {
                    if (riprovaProprieta && proprietaDubbia && ProvaAutorizzaCartellaDubbia(directory, stderr))
                        return EseguiInterno(directory, args, timeoutMs, riprovaProprieta: false);
                    AppLogger.Warn("git exit " + p.ExitCode + ": " + args);
                    return null;
                }
                return out1.Result;
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("git fallito: " + args, ex);
            return null;
        }
    }

    /// <summary>
    /// Prima di entrare nella cartella, la registra in safe.directory.
    /// Git altrimenti rifiuta i repo il cui proprietario Windows non è l'utente corrente.
    /// </summary>
    private static void AssicuraCartellaPrimaDelComando(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;
        var radice = TrovaRadiceGitSuDisco(directory) ?? directory;
        RegistraSafeDirectory(radice);
    }

    private static string? TrovaRadiceGitSuDisco(string directory)
    {
        try
        {
            var dir = new DirectoryInfo(Path.GetFullPath(directory));
            for (var i = 0; dir != null && i < 40; i++)
            {
                var git = Path.Combine(dir.FullName, ".git");
                if (Directory.Exists(git) || File.Exists(git))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        catch
        {
            /* il comando git riproverà da solo */
        }
        return null;
    }

    private static bool EProprietaDubbia(string stderr) =>
        stderr.IndexOf("dubious ownership", StringComparison.OrdinalIgnoreCase) >= 0
        || stderr.IndexOf("unsafe repository", StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>
    /// Git rifiuta una cartella di un altro utente Windows. Autorizza solo quel percorso e consente un nuovo tentativo.
    /// </summary>
    private static bool ProvaAutorizzaCartellaDubbia(string directory, string stderr)
    {
        var percorso = EstraiPercorsoDubbio(stderr);
        if (string.IsNullOrWhiteSpace(percorso))
            percorso = directory;
        return RegistraSafeDirectory(percorso);
    }

    private static bool RegistraSafeDirectory(string? percorso)
    {
        if (string.IsNullOrWhiteSpace(percorso))
            return false;
        var perGit = percorso.Trim().Replace('\\', '/').TrimEnd('/');
        if (perGit.Length == 0 || perGit == "*")
            return false;

        lock (SyncCartelleAutorizzate)
        {
            if (CartelleAutorizzate.Contains(perGit))
                return true;
        }

        if (CartellaGiaSicura(perGit))
        {
            lock (SyncCartelleAutorizzate)
                CartelleAutorizzate.Add(perGit);
            return true;
        }

        var profilo = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!ProvaEseguiInterno(
                string.IsNullOrWhiteSpace(profilo) ? Path.GetTempPath() : profilo,
                "config --global --add safe.directory \"" + perGit.Replace("\"", "") + "\"",
                out var errore,
                15000,
                riprovaProprieta: false))
        {
            AppLogger.Warn("safe.directory non registrata per " + perGit + ": " + errore);
            return false;
        }

        lock (SyncCartelleAutorizzate)
            CartelleAutorizzate.Add(perGit);
        AppLogger.Info("Git: cartella autorizzata (safe.directory): " + perGit);
        return true;
    }

    private static bool CartellaGiaSicura(string perGit)
    {
        var profilo = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var elenco = EseguiInterno(
            string.IsNullOrWhiteSpace(profilo) ? Path.GetTempPath() : profilo,
            "config --global --get-all safe.directory",
            8000,
            riprovaProprieta: false);
        if (string.IsNullOrWhiteSpace(elenco))
            return false;
        foreach (var riga in elenco.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var voce = riga.Trim().Replace('\\', '/').TrimEnd('/');
            if (string.Equals(voce, perGit, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string? EstraiPercorsoDubbio(string stderr)
    {
        const string marca = "repository at '";
        var i = stderr.IndexOf(marca, StringComparison.OrdinalIgnoreCase);
        if (i < 0)
            return null;
        i += marca.Length;
        var fine = stderr.IndexOf('\'', i);
        if (fine <= i)
            return null;
        return stderr.Substring(i, fine - i).Trim();
    }

    private static string PercorsoEseguibileGit()
    {
        var dalPath = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => Path.Combine(p.Trim().Trim('"'), "git.exe"))
            .FirstOrDefault(File.Exists);
        if (!string.IsNullOrWhiteSpace(dalPath))
            return dalPath;

        var cartelleNote = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Git", "cmd"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git", "cmd")
        };
        foreach (var cartella in cartelleNote)
        {
            var eseguibile = Path.Combine(cartella, "git.exe");
            if (File.Exists(eseguibile))
                return eseguibile;
        }

        return "git";
    }
}
