using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace CodeMasterAI.Helper;

/// <summary>Verifica Git all'avvio e propone un'installazione assistita quando manca.</summary>
public static class GitPrerequisitoAvvio
{
    private const string PaginaDownloadGit = "https://git-scm.com/download/win";

    public static async Task<bool> VerificaEProponiInstallazioneAsync(Window? owner, CancellationToken ct = default)
    {
        if (GitHelper.Disponibile())
            return true;

        owner?.Activate();
        var risposta = owner == null
            ? MessageBox.Show(
                "Git non è installato. CMAI lo usa per tenere traccia delle modifiche e poterle ripristinare.\n\nVuoi installarlo adesso?",
                "Git richiesto da CMAI",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning)
            : MessageBox.Show(
                owner,
                "Git non è installato. CMAI lo usa per tenere traccia delle modifiche e poterle ripristinare.\n\nVuoi installarlo adesso?",
                "Git richiesto da CMAI",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

        if (risposta != MessageBoxResult.Yes)
            return false;

        if (!WingetDisponibile())
        {
            ApriPaginaDownload();
            MostraMessaggio(owner,
                "Windows Package Manager non è disponibile. Ho aperto la pagina ufficiale di Git. "
                + "Installa Git e riavvia CMAI per abilitare il ripristino delle modifiche.",
                "Installazione Git");
            return false;
        }

        try
        {
            MostraMessaggio(owner,
                "Avvio l'installazione di Git tramite Windows Package Manager. Potrebbe essere richiesta una conferma di Windows.",
                "Installazione Git");

            var info = new ProcessStartInfo("winget")
            {
                Arguments = "install --id Git.Git --exact --source winget --accept-source-agreements --accept-package-agreements --silent",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var processo = Process.Start(info);
            if (processo == null)
                throw new InvalidOperationException("Windows non ha avviato l'installazione di Git.");

            var stdout = processo.StandardOutput.ReadToEndAsync();
            var stderr = processo.StandardError.ReadToEndAsync();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            await processo.WaitForExitAsync(timeout.Token).ConfigureAwait(true);

            AggiornaPathGitProcesso();
            if (GitHelper.Disponibile())
            {
                MostraMessaggio(owner, "Git è installato e disponibile. CMAI può gestire il ripristino delle modifiche.", "Git pronto");
                return true;
            }

            var dettaglio = processo.ExitCode == 0
                ? "L'installazione è terminata, ma Git non è ancora raggiungibile. Riavvia CMAI dopo aver completato l'installazione."
                : "L'installazione non è riuscita. " + LeggiUltimaRiga(stderr.Result, stdout.Result);
            MostraMessaggio(owner, dettaglio, "Installazione Git non completata");
            return false;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            MostraMessaggio(owner, "L'installazione di Git ha superato il tempo previsto. Riavvia CMAI dopo aver verificato Git.", "Installazione Git");
            return false;
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Installazione Git: " + ex.Message);
            ApriPaginaDownload();
            MostraMessaggio(owner,
                "Non sono riuscito a completare l'installazione automatica. Ho aperto la pagina ufficiale di Git.\n\nDettaglio: " + ex.Message,
                "Installazione Git");
            return false;
        }
    }

    private static bool WingetDisponibile()
    {
        try
        {
            using var processo = Process.Start(new ProcessStartInfo("winget", "--version")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (processo == null)
                return false;
            processo.WaitForExit(5000);
            return processo.HasExited && processo.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void AggiornaPathGitProcesso()
    {
        var candidati = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Git", "cmd"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git", "cmd")
        };
        foreach (var directory in candidati)
        {
            if (!File.Exists(Path.Combine(directory, "git.exe")))
                continue;
            var path = Environment.GetEnvironmentVariable("PATH") ?? "";
            if (path.Split(Path.PathSeparator).Contains(directory, StringComparer.OrdinalIgnoreCase))
                return;
            Environment.SetEnvironmentVariable("PATH", directory + Path.PathSeparator + path);
            return;
        }
    }

    private static string LeggiUltimaRiga(string stderr, string stdout)
    {
        var testo = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
        var righe = (testo ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        return righe.Length == 0 ? "Controlla la connessione e riprova." : righe[^1].Trim();
    }

    private static void ApriPaginaDownload()
    {
        try { Process.Start(new ProcessStartInfo(PaginaDownloadGit) { UseShellExecute = true }); }
        catch (Exception ex) { AppLogger.Warn("Apertura pagina download Git: " + ex.Message); }
    }

    private static void MostraMessaggio(Window? owner, string testo, string titolo)
    {
        owner?.Activate();
        if (owner == null)
            MessageBox.Show(testo, titolo, MessageBoxButton.OK, MessageBoxImage.Information);
        else
            MessageBox.Show(owner, testo, titolo, MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
