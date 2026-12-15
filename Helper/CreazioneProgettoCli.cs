using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace CodeMasterAI.Helper;

/// <summary>Crea un progetto con l’SDK della soluzione e lo registra nel file di soluzione.</summary>
internal static class CreazioneProgettoCli
{
    /// <summary>Identifica linguaggio, framework e famiglia di un progetto esistente.</summary>
    internal sealed record Riferimento(string Percorso, string Linguaggio, string Framework, string Tipo)
    {
        public string Nome => Path.GetFileNameWithoutExtension(Percorso);
        public bool Web => Tipo is "web" or "mvc" or "webapp" or "webapi" or "blazor";
        public bool Desktop => Tipo is "wpf" or "winforms";
    }

    /// <summary>Riconosce i file di soluzione che possono ospitare il nuovo progetto.</summary>
    internal static bool ESoluzione(string? percorso)
        => File.Exists(percorso) && (Path.GetExtension(percorso).Equals(".sln", StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(percorso).Equals(".slnx", StringComparison.OrdinalIgnoreCase));

    /// <summary>Legge i progetti SDK con un framework .NET moderno identificabile.</summary>
    internal static IReadOnlyList<Riferimento> LeggiRiferimenti(IEnumerable<string> progetti)
    {
        var result = new List<Riferimento>();
        foreach (var percorso in progetti)
        {
            if (!File.Exists(percorso))
                continue;
            var estensione = Path.GetExtension(percorso).ToLowerInvariant();
            if (estensione is not (".csproj" or ".vbproj"))
                continue;
            var progetto = XDocument.Load(percorso).Root;
            if (progetto?.Attribute("Sdk")?.Value is not { } sdk)
                continue;
            var proprieta = progetto.Elements("PropertyGroup").Where(p => p.Attribute("Condition") == null)
                .SelectMany(p => p.Elements()).Where(p => p.Attribute("Condition") == null).ToList();
            var framework = (proprieta.LastOrDefault(p => p.Name.LocalName == "TargetFramework")?.Value
                          ?? proprieta.LastOrDefault(p => p.Name.LocalName == "TargetFrameworks")?.Value ?? "")
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault(f => Regex.IsMatch(f, @"^net[5-9]\d*\.\d+(?:-windows[\d.]*)?$|^net[1-9]\d+\.\d+(?:-windows[\d.]*)?$"));
            if (framework == null)
                continue;
            var dir = Path.GetDirectoryName(percorso)!;
            var tipo = "console";
            if (sdk.Equals("Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase))
                tipo = RilevaTipoWeb(dir);
            else if (proprieta.Any(p => p.Name.LocalName == "UseWPF" && p.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)))
                tipo = "wpf";
            else if (proprieta.Any(p => p.Name.LocalName == "UseWindowsForms" && p.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)))
                tipo = "winforms";
            result.Add(new Riferimento(percorso, estensione == ".vbproj" ? "VB" : "C#", framework, tipo));
        }
        return result;
    }

    /// <summary>Riconosce le convenzioni dei progetti ASP.NET Core nel workspace.</summary>
    private static string RilevaTipoWeb(string dir)
    {
        var program = Path.Combine(dir, "Program.cs");
        var sorgente = File.Exists(program) ? File.ReadAllText(program) : "";
        if (sorgente.Contains("AddRazorComponents", StringComparison.Ordinal) || File.Exists(Path.Combine(dir, "Components", "App.razor")))
            return "blazor";
        if (Directory.Exists(Path.Combine(dir, "Views")) || sorgente.Contains("AddControllersWithViews", StringComparison.Ordinal))
            return "mvc";
        if (Directory.Exists(Path.Combine(dir, "Pages")) || sorgente.Contains("AddRazorPages", StringComparison.Ordinal))
            return "webapp";
        if (Directory.Exists(Path.Combine(dir, "Controllers")) || sorgente.Contains("AddControllers(", StringComparison.Ordinal)
            || sorgente.Contains(".MapGet(", StringComparison.Ordinal) || sorgente.Contains(".MapPost(", StringComparison.Ordinal))
            return "webapi";
        return "web";
    }

    /// <summary>Accetta nomi validi per una cartella Windows e per un progetto SDK.</summary>
    internal static bool NomeValido(string nome)
    {
        if (!Regex.IsMatch(nome, @"^[\p{L}\p{Nd}_][\p{L}\p{Nd}_.-]{0,79}$") || nome.EndsWith('.'))
            return false;
        return !Regex.IsMatch(nome.Split('.')[0], @"^(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>Genera i sorgenti in un’area temporanea e sostituisce la soluzione dopo la registrazione.</summary>
    internal static async Task<string> CreaAsync(string soluzione, Riferimento riferimento, string tipo, string nome)
    {
        if (!ESoluzione(soluzione) || !NomeValido(nome))
            throw new InvalidOperationException("Serve una soluzione valida e un nome di progetto valido.");
        soluzione = Path.GetFullPath(soluzione);
        var root = Path.GetDirectoryName(soluzione)!;
        var destinazione = Path.Combine(root, nome);
        if (Directory.Exists(destinazione) || File.Exists(destinazione))
            throw new IOException("Esiste già un elemento chiamato " + nome + " nella cartella della soluzione.");
        if (tipo != "classlib" && tipo != riferimento.Tipo && !(tipo == "console" && riferimento.Desktop))
            throw new InvalidOperationException("Il tipo scelto non è compatibile con il progetto di riferimento.");
        if (riferimento.Web && tipo != "classlib" && riferimento.Linguaggio == "VB")
            throw new InvalidOperationException("L’SDK non offre un progetto ASP.NET Core Visual Basic equivalente.");

        var id = Guid.NewGuid().ToString("N");
        var staging = Path.Combine(root, ".cmai-progetto-" + id);
        var provvisorio = Path.Combine(staging, nome);
        var copiaSoluzione = Path.Combine(staging, Path.GetFileName(soluzione));
        var estensione = riferimento.Linguaggio == "VB" ? ".vbproj" : ".csproj";
        var progetto = Path.Combine(destinazione, nome + estensione);
        var originale = File.ReadAllBytes(soluzione);
        var installato = false;
        var registrato = false;
        try
        {
            var config = ComandiProgettoConfig.Carica();
            if (!config.Modelli.TryGetValue(tipo, out var modello) || string.IsNullOrWhiteSpace(modello))
                throw new InvalidDataException("Modello mancante in " + ComandiProgettoConfig.Percorso + ": " + tipo);
            Directory.CreateDirectory(staging);
            var frameworkSdk = riferimento.Framework.Split('-')[0];
            var valori = new Dictionary<string, string>
            {
                ["modello"] = modello, ["nome"] = nome, ["output"] = provvisorio,
                ["linguaggio"] = riferimento.Linguaggio, ["framework"] = frameworkSdk,
                ["soluzione"] = copiaSoluzione, ["progetto"] = Path.Combine(provvisorio, nome + estensione)
            };
            var argomentiTipo = config.ArgomentiPerTipo.GetValueOrDefault(tipo) ?? Array.Empty<string>();
            await EseguiComandoAsync(root, config, config.Dotnet,
                ComandiProgettoConfig.Espandi(config.CreaProgetto.Concat(argomentiTipo), valori)).ConfigureAwait(false);
            var generato = Path.Combine(provvisorio, nome + estensione);
            if (!File.Exists(generato))
                throw new IOException("L’SDK non ha creato il file di progetto atteso.");
            var xml = XDocument.Load(generato, LoadOptions.PreserveWhitespace);
            var tfm = xml.Root?.Elements("PropertyGroup").Elements("TargetFramework").SingleOrDefault()
                ?? throw new IOException("Il progetto generato non specifica il framework.");
            if (tfm.Value != riferimento.Framework)
            {
                tfm.Value = riferimento.Framework;
                xml.Save(generato, SaveOptions.DisableFormatting);
            }

            File.WriteAllBytes(copiaSoluzione, originale);
            await EseguiComandoAsync(root, config, config.Dotnet,
                ComandiProgettoConfig.Espandi(config.AggiungiAllaSoluzione, valori)).ConfigureAwait(false);
            if (!SolutionExplorerService.LoadSolution(copiaSoluzione).ProjectPaths.Contains(generato, StringComparer.OrdinalIgnoreCase))
                throw new IOException("Il comando non ha registrato il nuovo progetto nella soluzione.");
            Directory.Move(provvisorio, destinazione);
            installato = true;
            if (!File.ReadAllBytes(soluzione).SequenceEqual(originale))
                throw new IOException("La soluzione è cambiata durante la creazione. Ricaricala e riprova.");
            File.Move(copiaSoluzione, soluzione, overwrite: true);
            registrato = true;
            return progetto;
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
            if (installato && !registrato && Directory.Exists(destinazione))
                Directory.Delete(destinazione, recursive: true);
        }
    }

    /// <summary>Avvia Visual Studio configurato oppure quello individuato da vswhere.</summary>
    internal static async Task ApriVisualStudioAsync(string percorso, params string[] argomentiAggiuntivi)
    {
        var config = ComandiProgettoConfig.Carica();
        var root = Directory.Exists(percorso) ? percorso : Path.GetDirectoryName(percorso)!;
        var exe = config.VisualStudio;
        if (string.IsNullOrWhiteSpace(exe))
        {
            var vswhere = Environment.ExpandEnvironmentVariables(config.VsWhere);
            if (!File.Exists(vswhere))
                throw new IOException("Visual Studio non individuato. Imposta VisualStudio o VsWhere in " + ComandiProgettoConfig.Percorso + ".");
            exe = (await EseguiComandoAsync(root, config, vswhere, config.CercaVisualStudio).ConfigureAwait(false))
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault(File.Exists) ?? throw new IOException("Impossibile individuare devenv.exe. Controlla " + ComandiProgettoConfig.Percorso + ".");
        }
        var avvio = new ProcessStartInfo(Environment.ExpandEnvironmentVariables(exe)) { WorkingDirectory = root, UseShellExecute = false };
        foreach (var argomento in ComandiProgettoConfig.Espandi(config.ApriVisualStudio,
                     new Dictionary<string, string> { ["percorso"] = percorso }).Concat(argomentiAggiuntivi))
            avvio.ArgumentList.Add(argomento);
        using var processo = Process.Start(avvio) ?? throw new IOException("Impossibile avviare Visual Studio.");
    }

    /// <summary>Esegue un comando configurato con argomenti separati e tempo massimo.</summary>
    private static async Task<string> EseguiComandoAsync(string root, ComandiProgettoConfig config, string exe, string[] argomenti)
    {
        var avvio = new ProcessStartInfo(Environment.ExpandEnvironmentVariables(exe))
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var variabile in config.VariabiliDaRimuovere)
            avvio.Environment.Remove(variabile);
        foreach (var argomento in argomenti)
            avvio.ArgumentList.Add(argomento);
        using var processo = Process.Start(avvio) ?? throw new IOException("Impossibile avviare " + exe + ".");
        var output = processo.StandardOutput.ReadToEndAsync();
        var errori = processo.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(config.TimeoutSecondi));
        try
        {
            await processo.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (!processo.HasExited)
                processo.Kill(entireProcessTree: true);
            await processo.WaitForExitAsync().ConfigureAwait(false);
            throw new IOException("Il comando ha superato il tempo massimo: " + exe + ".");
        }
        if (processo.ExitCode != 0)
            throw new IOException(((await errori.ConfigureAwait(false)) + "\n" + (await output.ConfigureAwait(false))).Trim());
        return await output.ConfigureAwait(false);
    }
}
