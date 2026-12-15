using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace CodeMasterAI.Helper;

/// <summary>
/// Solo sviluppo: importa chat.json + test.log dello scenario nella chat/log nativi CMAI.
/// Non usato in produzione (chiamato sotto #if DEBUG).
/// </summary>
public static class ScenarioChatImportDev
{
    public sealed class MessaggioImport
    {
        public string Id { get; set; } = "";
        public string Autore { get; set; } = "";
        public string Testo { get; set; } = "";
        public string TurnoId { get; set; } = "";
        public DateTime QuandoUtc { get; set; }
    }

    public sealed class PacchettoImport
    {
        public string Cartella { get; set; } = "";
        public string Stamp { get; set; } = "";
        public List<MessaggioImport> Messaggi { get; set; } = new();
        public List<string> RigheLog { get; set; } = new();
    }

    /// <summary>
    /// Importa l’ultimo scenario se la solution aperta in CMAI coincide con quella del run
    /// (pointer.txt riga 1 = solution root) oppure se non c’è vincolo nel pointer.
    /// </summary>
    public static bool EWorkspaceScenario(string? percorsoSoluzione)
    {
        if (string.IsNullOrWhiteSpace(percorsoSoluzione))
            return false;
        try
        {
            var full = Path.GetFullPath(percorsoSoluzione.Trim());
            // Qualsiasi workspace aperto va bene: l’import controlla il marker/pointer.
            return Directory.Exists(full) || File.Exists(full);
        }
        catch
        {
            return false;
        }
    }

    public static PacchettoImport? ProvaCaricaSeNuovo(string? percorsoSoluzione)
    {
        if (!EWorkspaceScenario(percorsoSoluzione))
            return null;

        string rootAperto;
        try
        {
            var p = Path.GetFullPath(percorsoSoluzione!.Trim());
            rootAperto = (File.Exists(p) ? Path.GetDirectoryName(p) : p) ?? "";
            rootAperto = Path.GetFullPath(rootAperto);
        }
        catch
        {
            return null;
        }

        var cartella = ScenarioRisultatiPaths.TrovaCartellaRisultato();
        if (string.IsNullOrWhiteSpace(cartella) || !Directory.Exists(cartella))
            return null;

        // Se il run ha registrato la solution, importa solo se coincide con quella aperta.
        var pointer = Path.Combine(cartella, "pointer.txt");
        if (File.Exists(pointer))
        {
            try
            {
                var lines = File.ReadAllLines(pointer);
                // Formato: riga0=artifacts run, riga1=timestamp, riga2=solutionRoot (se presente)
                if (lines.Length >= 3 && !string.IsNullOrWhiteSpace(lines[2]))
                {
                    var rootRun = Path.GetFullPath(lines[2].Trim());
                    if (!rootAperto.Equals(rootRun, StringComparison.OrdinalIgnoreCase)
                        && !rootAperto.StartsWith(rootRun, StringComparison.OrdinalIgnoreCase)
                        && !rootRun.StartsWith(rootAperto, StringComparison.OrdinalIgnoreCase))
                        return null;
                }
            }
            catch
            {
                // ignora pointer malformato
            }
        }

        var chatPath = Path.Combine(cartella, "chat.json");
        var logPath = Path.Combine(cartella, "test.log");
        if (!File.Exists(chatPath))
            return null;

        var stamp = File.GetLastWriteTimeUtc(chatPath).Ticks.ToString()
                    + "|" + (File.Exists(logPath) ? File.GetLastWriteTimeUtc(logPath).Ticks.ToString() : "0");
        var marker = Path.Combine(AppPaths.RuntimeRoot, "scenario-import.marker");
        try
        {
            if (File.Exists(marker) && string.Equals(File.ReadAllText(marker).Trim(), stamp, StringComparison.Ordinal))
                return null;
        }
        catch
        {
            // riprova import
        }

        List<MessaggioImport>? messaggi;
        try
        {
            messaggi = JsonSerializer.Deserialize<List<MessaggioImport>>(File.ReadAllText(chatPath));
        }
        catch
        {
            return null;
        }
        if (messaggi == null || messaggi.Count == 0)
            return null;

        var righe = new List<string>();
        if (File.Exists(logPath))
        {
            foreach (var line in File.ReadAllLines(logPath))
            {
                if (!string.IsNullOrWhiteSpace(line))
                    righe.Add(line);
            }
        }

        return new PacchettoImport
        {
            Cartella = cartella,
            Stamp = stamp,
            Messaggi = messaggi,
            RigheLog = righe
        };
    }

    public static void SegnaImportato(string stamp)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.RuntimeRoot);
            File.WriteAllText(Path.Combine(AppPaths.RuntimeRoot, "scenario-import.marker"), stamp ?? "");
        }
        catch
        {
            // ignore
        }
    }

    public static bool IsUserAutore(string? autore)
    {
        var a = (autore ?? "").Trim();
        return a.Equals("utente", StringComparison.OrdinalIgnoreCase)
               || a.Equals("user", StringComparison.OrdinalIgnoreCase)
               || a.Equals("tu", StringComparison.OrdinalIgnoreCase);
    }
}
