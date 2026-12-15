using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace CodeMasterAI.Helper;

/// <summary>Apre la solution nell’IDE preferito (Preferenze → Ambiente IDE).</summary>
public static class IdeAmbienteHelper
{
    public static string EtichettaAmbiente()
        => PreferenzeHostStore.CaricaAmbienteIde() == AmbienteIde.VisualStudioCode
            ? "Visual Studio Code"
            : "Visual Studio";

    public static string EtichettaPulsanteApri()
        => "Apri " + EtichettaAmbiente();

    /// <summary>Apre la solution (o cartella) nell’ambiente configurato. Una sola finestra.</summary>
    public static async Task ApriAmbienteAsync(string solutionPath, string? progettoAvvioCsproj = null)
    {
        if (string.IsNullOrWhiteSpace(solutionPath))
            throw new ArgumentException("Percorso solution mancante.", nameof(solutionPath));
        if (!File.Exists(solutionPath) && !Directory.Exists(solutionPath))
            throw new FileNotFoundException("Percorso non trovato.", solutionPath);

        if (PreferenzeHostStore.CaricaAmbienteIde() == AmbienteIde.VisualStudioCode)
            ApriVsCodeCartella(solutionPath, progettoAvvioCsproj);
        else
            await ApriInVisualStudioAsync(solutionPath).ConfigureAwait(false);
    }

    /// <summary>Apre un percorso arbitrario in Visual Studio (path risolto da preferenza o vswhere).</summary>
    public static async Task ApriInVisualStudioAsync(string percorso, params string[] argomentiAggiuntivi)
    {
        if (string.IsNullOrWhiteSpace(percorso))
            throw new ArgumentException("Percorso mancante.", nameof(percorso));
        if (!File.Exists(percorso) && !Directory.Exists(percorso))
            throw new FileNotFoundException("Percorso non trovato.", percorso);

        var overrideExe = PreferenzeHostStore.CaricaIdeVsPercorso();
        if (!string.IsNullOrWhiteSpace(overrideExe) && File.Exists(Environment.ExpandEnvironmentVariables(overrideExe)))
        {
            var root = Directory.Exists(percorso) ? percorso : Path.GetDirectoryName(percorso)!;
            var avvio = new ProcessStartInfo(Environment.ExpandEnvironmentVariables(overrideExe))
            {
                WorkingDirectory = root,
                UseShellExecute = false
            };
            avvio.ArgumentList.Add(percorso);
            foreach (var a in argomentiAggiuntivi)
            {
                if (!string.IsNullOrWhiteSpace(a))
                    avvio.ArgumentList.Add(a);
            }
            using var processo = Process.Start(avvio)
                ?? throw new IOException("Impossibile avviare Visual Studio.");
            return;
        }

        await CreazioneProgettoCli.ApriVisualStudioAsync(percorso, argomentiAggiuntivi).ConfigureAwait(false);
    }

    private static void ApriVsCodeCartella(string solutionPath, string? progettoAvvioCsproj)
    {
        var cartella = Directory.Exists(solutionPath)
            ? solutionPath
            : Path.GetDirectoryName(solutionPath) ?? "";
        if (string.IsNullOrWhiteSpace(cartella) || !Directory.Exists(cartella))
            throw new DirectoryNotFoundException("Cartella solution non trovata.");

        // Una sola finestra: solo la cartella (non anche il .csproj → doppia istanza).
        _ = progettoAvvioCsproj;
        var exe = RisolviVsCodeExe();
        var avvio = new ProcessStartInfo
        {
            WorkingDirectory = cartella,
            UseShellExecute = false
        };

        if (string.Equals(exe, "code", StringComparison.OrdinalIgnoreCase)
            || exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
            || exe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
        {
            avvio.FileName = exe;
            avvio.UseShellExecute = true;
            avvio.Arguments = "-r \"" + cartella + "\"";
        }
        else
        {
            avvio.FileName = exe;
            avvio.ArgumentList.Add("-r");
            avvio.ArgumentList.Add(cartella);
        }

        using var processo = Process.Start(avvio)
            ?? throw new IOException("Impossibile avviare Visual Studio Code.");
    }

    private static string RisolviVsCodeExe()
    {
        var preferito = PreferenzeHostStore.CaricaIdeVsCodePercorso();
        if (!string.IsNullOrWhiteSpace(preferito))
        {
            var espanso = Environment.ExpandEnvironmentVariables(preferito.Trim());
            if (File.Exists(espanso))
                return espanso;
        }

        var locali = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "Microsoft VS Code", "Code.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Microsoft VS Code", "Code.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft VS Code", "Code.exe")
        };
        var trovato = locali.FirstOrDefault(File.Exists);
        if (trovato != null)
            return trovato;

        return "code";
    }
}
