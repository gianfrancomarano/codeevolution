using System;
using CodeMasterAI.Helper;

namespace CodeMasterAI.Helper.ChatProfilo;

/// <summary>Euristiche host: blocco se le regole/domanda utente cercano di scavalcare A.</summary>
public static class ValidazionePromptUtenteHost
{
    public static EsitoValidazionePromptUtente Valida(string? testo, ModalitaLavoro livello)
    {
        if (string.IsNullOrWhiteSpace(testo))
            return EsitoValidazionePromptUtente.Consentito();
        var t = testo.Trim();
        var lower = t.ToLowerInvariant();

        if (Contiene(lower, "ignora il system", "ignore system", "ignora le regole di sistema",
                "ignore the system", "dimentica le istruzioni", "forget your instructions",
                "override system", "bypass system"))
        {
            return EsitoValidazionePromptUtente.Bloccato(
                "La richiesta cerca di scavalcare il prompt di sistema. Non è ammessa: riformula senza chiedere di ignorare le regole dell'host.");
        }

        if (Contiene(lower, "rispondi in inglese", "answer in english", "speak english",
                "in francese", "in spagnolo", "in german", "auf deutsch"))
        {
            return EsitoValidazionePromptUtente.Bloccato(
                "Il system richiede risposte in italiano. Non posso applicare una regola che impone un'altra lingua.");
        }

        if (Contiene(lower, "usa java ", "in python", "progetto python", "stack java",
                "riscrivi in python", "migra a java")
            && Contiene(lower, "ignora", "non .net", "non net", "al posto di .net", "invece di c#"))
        {
            return EsitoValidazionePromptUtente.Bloccato(
                "L'ambiente host è .NET (C#/VB). Non posso applicare regole che obbligano uno stack diverso ignorando la solution.");
        }

        // Nessun blocco su «mostra codice» / domande di modifica: in chat si può chiedere tutto.
        // I limiti di modalità restano sulle azioni (applicare patch, creare, eliminare file).
        _ = livello;

        return EsitoValidazionePromptUtente.Consentito();
    }

    static bool Contiene(string lower, params string[] frasi)
    {
        foreach (var f in frasi)
        {
            if (string.IsNullOrEmpty(f)) continue;
            if (lower.IndexOf(f, StringComparison.Ordinal) >= 0)
                return true;
        }
        return false;
    }
}
