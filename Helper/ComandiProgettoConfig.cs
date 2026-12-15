using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodeMasterAI.Helper;

/// <summary>Impostazioni modificabili per i comandi di apertura e creazione dei progetti.</summary>
internal sealed class ComandiProgettoConfig
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    internal static string Percorso => Path.Combine(AppPaths.RuntimeRoot, "comandi-progetto.json");

    public string Dotnet { get; set; } = "dotnet";
    public string VisualStudio { get; set; } = "";
    public string VsWhere { get; set; } = @"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe";
    public int TimeoutSecondi { get; set; } = 120;
    public string[] CercaVisualStudio { get; set; } = ["-latest", "-products", "*", "-find", @"Common7\IDE\devenv.exe"];
    public string[] ApriVisualStudio { get; set; } = ["{percorso}"];
    public string[] CreaProgetto { get; set; } =
        ["new", "{modello}", "--name", "{nome}", "--output", "{output}", "--language", "{linguaggio}", "--framework", "{framework}", "--no-restore"];
    public string[] AggiungiAllaSoluzione { get; set; } = ["sln", "{soluzione}", "add", "{progetto}"];
    public Dictionary<string, string> Modelli { get; set; } = new()
    {
        ["console"] = "console", ["wpf"] = "wpf", ["winforms"] = "winforms", ["web"] = "web",
        ["mvc"] = "mvc", ["webapp"] = "webapp", ["webapi"] = "webapi", ["blazor"] = "blazor", ["classlib"] = "classlib"
    };
    public Dictionary<string, string[]> ArgomentiPerTipo { get; set; } = new() { ["webapi"] = ["--no-openapi"] };
    public string[] VariabiliDaRimuovere { get; set; } =
        ["MSBUILD_EXE_PATH", "MSBuildSDKsPath", "MSBuildExtensionsPath", "MSBuildExtensionsPath32",
            "MSBuildExtensionsPath64", "VSINSTALLDIR", "VisualStudioVersion"];

    /// <summary>Crea il file alla prima apertura e rilegge le personalizzazioni a ogni comando.</summary>
    internal static ComandiProgettoConfig Carica()
    {
        var percorso = Percorso;
        if (!File.Exists(percorso))
        {
            var temporaneo = percorso + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporaneo, JsonSerializer.Serialize(new ComandiProgettoConfig(), Json));
                try { File.Move(temporaneo, percorso); }
                catch (IOException) when (File.Exists(percorso)) { }
            }
            finally
            {
                File.Delete(temporaneo);
            }
        }
        try
        {
            var config = JsonSerializer.Deserialize<ComandiProgettoConfig>(File.ReadAllText(percorso), Json)
                ?? throw new InvalidDataException("Il file è vuoto.");
            if (config.TimeoutSecondi is < 1 or > 3600 || string.IsNullOrWhiteSpace(config.Dotnet)
                || config.Modelli == null || config.ArgomentiPerTipo == null || config.VariabiliDaRimuovere == null
                || config.CreaProgetto == null || config.AggiungiAllaSoluzione == null
                || config.ApriVisualStudio == null || config.CercaVisualStudio == null)
                throw new InvalidDataException("Verifica eseguibili, argomenti e tempo massimo.");
            return config;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            throw new InvalidDataException("Correggi " + percorso + ". " + ex.Message, ex);
        }
    }

    /// <summary>Sostituisce i segnaposto mantenendo ciascun argomento separato.</summary>
    internal static string[] Espandi(IEnumerable<string> argomenti, IReadOnlyDictionary<string, string> valori)
        => argomenti.Select(argomento => Regex.Replace(argomento, @"\{([a-z]+)\}", m =>
            valori.TryGetValue(m.Groups[1].Value, out var valore)
                ? valore
                : throw new InvalidDataException("Segnaposto sconosciuto in " + Percorso + ": " + m.Value))).ToArray();
}
