using System;
using System.IO;

namespace CodeMasterAI.Helper.ChatProfilo;

/// <summary>Traduce passi tool/FS in frasi italiane chiare per lo sviluppatore in chat.</summary>
public static class PassoChatUmano
{
    public static string? Formatta(string? passo)
    {
        var p = (passo ?? "").Trim();
        if (p.Length == 0)
            return null;

        if (p.StartsWith("Elenco cartella ", StringComparison.OrdinalIgnoreCase))
            return ElaborazioneProgetto(p.Substring("Elenco cartella ".Length).Trim());

        if (p.StartsWith("Leggo ", StringComparison.OrdinalIgnoreCase))
            return LetturaFile(p.Substring("Leggo ".Length).Trim());

        if (p.StartsWith("Cerco ", StringComparison.OrdinalIgnoreCase))
            return "Ricerca " + Virgolette(p.Substring("Cerco ".Length).Trim());

        if (p.StartsWith("Modifico ", StringComparison.OrdinalIgnoreCase))
            return "Modifica del file " + Virgolette(NomeBreve(p.Substring("Modifico ".Length).Trim()));

        if (p.StartsWith("Elimino ", StringComparison.OrdinalIgnoreCase))
            return "Eliminazione del file " + Virgolette(NomeBreve(p.Substring("Elimino ".Length).Trim()));

        if (p.StartsWith("Compilo ", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p, "Compilo la solution", StringComparison.OrdinalIgnoreCase))
            return "Compilazione della solution";

        if (p.StartsWith("Eseguo ", StringComparison.OrdinalIgnoreCase))
            return "Esecuzione comando";

        if (p.StartsWith("TOOL ", StringComparison.OrdinalIgnoreCase))
            return FormattaTool(p);

        if (p.StartsWith("FS: list_dir ", StringComparison.OrdinalIgnoreCase))
            return ElaborazioneProgetto(PulisciBacktick(p.Substring("FS: list_dir ".Length).Trim()));

        if (p.StartsWith("FS: read_file ", StringComparison.OrdinalIgnoreCase))
            return LetturaFile(PulisciBacktick(p.Substring("FS: read_file ".Length).Trim()));

        return null;
    }

    public static string ElaborazioneProgetto(string nome)
    {
        var n = NomeBreve(PulisciBacktick(nome));
        if (string.IsNullOrWhiteSpace(n))
            return "Elaborazione del progetto";
        return "Elaborazione del progetto " + Virgolette(n);
    }

    public static string LetturaFile(string path)
    {
        var n = NomeBreve(PulisciBacktick(path));
        if (string.IsNullOrWhiteSpace(n))
            return "Lettura file";
        return "Lettura del file " + Virgolette(n);
    }

    public static string LetturaFileMultipli(int n)
    {
        if (n <= 1) return "Lettura di 1 file";
        return "Lettura di " + n + " file";
    }

    /// <summary>Etichetta brevissima per fasi pipeline in chat (null = non mostrare come fase).</summary>
    public static string? SintesiFaseBreve(string? passo)
    {
        var p = (passo ?? "").Trim();
        if (p.Length == 0)
            return null;

        if (p.StartsWith("Soggetto individuato:", StringComparison.OrdinalIgnoreCase))
            return "Soggetto: " + p.Substring("Soggetto individuato:".Length).Trim();
        if (p.StartsWith("Scorporo domanda:", StringComparison.OrdinalIgnoreCase))
            return Tronca("Scorporo: " + p.Substring("Scorporo domanda:".Length).Trim(), 110);
        if (p.StartsWith("Cerco per:", StringComparison.OrdinalIgnoreCase))
            return Tronca("Cerco per: " + p.Substring("Cerco per:".Length).Trim(), 110);
        if (p.StartsWith("Cerco «", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Cerco \"", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Step: cerco «", StringComparison.OrdinalIgnoreCase))
            return Tronca(p.TrimEnd('.').TrimEnd('…') + (p.EndsWith("…") ? "" : "…"), 100);
        if (p.StartsWith("Indice:", StringComparison.OrdinalIgnoreCase))
            return Tronca(p, 100);
        if (p.StartsWith("Indice semantico:", StringComparison.OrdinalIgnoreCase))
            return "Cerco nell'indice…";
        if (p.StartsWith("Risposta diretta da indice", StringComparison.OrdinalIgnoreCase))
            return "Sintesi dal soggetto…";
        if (p.StartsWith("Chiedo la sintesi", StringComparison.OrdinalIgnoreCase))
            return "Sintesi…";
        if (p.StartsWith("Risposta descrittiva pronta", StringComparison.OrdinalIgnoreCase))
            return "Sintesi pronta";

        if (p.StartsWith("Raccolgo i dati", StringComparison.OrdinalIgnoreCase))
            return "Raccolgo i dati…";
        if (p.StartsWith("Procedura raccolta", StringComparison.OrdinalIgnoreCase))
            return "Raccolta dati…";
        if (p.StartsWith("Procedura pianificazione", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Suddivido la domanda", StringComparison.OrdinalIgnoreCase))
            return "Pianificazione…";
        if (p.StartsWith("Procedura avvio", StringComparison.OrdinalIgnoreCase))
            return "Avvio analisi…";
        if (p.StartsWith("Procedura:", StringComparison.OrdinalIgnoreCase))
            return "Elaborazione…";
        if (p.StartsWith("Piano pronto", StringComparison.OrdinalIgnoreCase))
            return p.Length > 80 ? "Piano pronto…" : p;
        if (p.StartsWith("Step ", StringComparison.OrdinalIgnoreCase)
            && p.IndexOf(':') > 0
            && !p.StartsWith("Step: cerco", StringComparison.OrdinalIgnoreCase))
            return p.Length > 90 ? p.Substring(0, 87).TrimEnd() + "…" : p;
        if (p.StartsWith("Risposta ", StringComparison.OrdinalIgnoreCase)
            && p.IndexOf("dal modello", StringComparison.OrdinalIgnoreCase) >= 0)
            return p.Length > 90 ? p.Substring(0, 87).TrimEnd() + "…" : p;
        if (p.StartsWith("Organizzo", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Analizzo la struttura", StringComparison.OrdinalIgnoreCase))
            return p.Length > 80 ? p.Substring(0, 77).TrimEnd() + "…" : p;

        // Host: ContestoRoslyn / Explorer (prima della risposta LLM).
        if (p.StartsWith("Panoramica solution", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Contesto Explorer", StringComparison.OrdinalIgnoreCase))
            return "Leggo la mappa dei progetti…";
        if (p.StartsWith("Modalità esplorativa", StringComparison.OrdinalIgnoreCase))
            return "Analisi esplorativa…";
        if (p.StartsWith("Cerco nei sorgenti", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Cerco i file rilevanti", StringComparison.OrdinalIgnoreCase))
            return "Cerco i file rilevanti…";
        if (p.StartsWith("Connetto", StringComparison.OrdinalIgnoreCase))
            return "Connetto al servizio AI…";

        return null;
    }

    static string Tronca(string s, int max)
    {
        if (string.IsNullOrEmpty(s) || s.Length <= max)
            return s;
        return s.Substring(0, max - 1).TrimEnd() + "…";
    }

    static string FormattaTool(string p)
    {
        var resto = p.Substring(5).Trim();
        var sp = resto.IndexOf(' ');
        var name = sp < 0 ? resto : resto.Substring(0, sp).Trim();
        var arg = sp < 0 ? "" : resto.Substring(sp + 1).Trim().Trim('"');
        arg = PulisciBacktick(arg);

        if (string.Equals(name, "list_dir", StringComparison.OrdinalIgnoreCase))
            return ElaborazioneProgetto(arg);
        if (string.Equals(name, "read_file", StringComparison.OrdinalIgnoreCase))
            return LetturaFile(arg);
        if (string.Equals(name, "search_text", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "search_index", StringComparison.OrdinalIgnoreCase))
            return "Ricerca " + Virgolette(arg);
        if (string.Equals(name, "write_file", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "edit_file", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "replace_lines", StringComparison.OrdinalIgnoreCase))
            return "Modifica del file " + Virgolette(NomeBreve(arg));
        if (string.Equals(name, "delete_file", StringComparison.OrdinalIgnoreCase))
            return "Eliminazione del file " + Virgolette(NomeBreve(arg));
        if (string.Equals(name, "build", StringComparison.OrdinalIgnoreCase))
            return "Compilazione della solution";
        if (string.Equals(name, "run_command", StringComparison.OrdinalIgnoreCase))
            return "Esecuzione comando";
        if (string.Equals(name, "solution_info", StringComparison.OrdinalIgnoreCase))
            return "Lettura informazioni solution";

        if (string.IsNullOrWhiteSpace(arg))
            return "Operazione " + name;
        return "Operazione " + name + " su " + Virgolette(NomeBreve(arg));
    }

    static string NomeBreve(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try
        {
            var n = Path.GetFileName(path.TrimEnd('\\', '/'));
            return string.IsNullOrWhiteSpace(n) ? path.Trim() : n;
        }
        catch
        {
            return path.Trim();
        }
    }

    static string PulisciBacktick(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Trim().Trim('`', '"', '\'');
    }

    static string Virgolette(string s) => "\"" + (s ?? "").Replace("\"", "'") + "\"";
}
