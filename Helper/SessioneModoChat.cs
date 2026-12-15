using System;
using System.Text.RegularExpressions;

namespace CodeMasterAI.Helper;

/// <summary>
/// Riconoscimento frasi utente per conferma patch, verifica, moduli e scelte.
/// Meccanica host: nessuna logica AI, solo pattern matching deterministico.
/// </summary>
public static class SessioneModoChat
{
    // --- Regex compilate ---

    /// <summary>Match opzioni brevi: A, B, C, 1, 2, 3 (con prefissi opzionali).</summary>
    private static readonly Regex RxSceltaOpzioneBreve = new(
        @"^(?:opzione\s+|scelta\s+|schema\s+|alternativa\s+)?[a-c1-3]$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // --- Frasi riconoscimento (readonly, ordinate per frequenza) ---

    /// <summary>Frasi che confermano un'azione (patch, esecuzione, continuazione).</summary>
    public static readonly string[] FrasiConferma =
    {
        "va bene così", "va bene cosi", "vabene così", "vabene cosi", "vabe cosi", "vabe così",
        "va be cosi", "va be così", "va bene", "vabene",
        "sì", "si", "ok", "okay", "confermo", "conferma", "esegui", "applica", "vai",
        "procedi", "avanti", "continua",
        "tutte", "si tutte", "sì tutte", "applica tutte", "tutte le patch",
        "1"
    };

    /// <summary>Alias per compatibilità: frasi che confermano esecuzione.</summary>
    public static string[] FrasiConfermaEsegui => FrasiConferma;

    /// <summary>Marker HTML per rendere avviso conferma patch in chat.</summary>
    public const string MessaggioRichiestaConfermaPatch = "conferma-patch";

    /// <summary>Flag legacy (sempre true): mantenuto per compatibilità chiamanti.</summary>
    public static bool PuoModificareSorgenti => true;

    // --- Riconoscimento frasi ---

    /// <summary>True se il testo è una frase di conferma (esatta o come prefisso).</summary>
    public static bool EFraseConferma(string? testo)
    {
        var t = NormalizzaPerConfronto(testo);
        if (t.Length == 0)
            return false;

        foreach (var f in FrasiConferma)
        {
            if (string.Equals(t, f, StringComparison.OrdinalIgnoreCase))
                return true;

            if (t.StartsWith(f + " ", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith(f + ",", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        // Forme compresse senza spazi/accenti
        var compatto = t.Replace(" ", "").Replace("ì", "i").Replace("Ì", "i");
        return compatto switch
        {
            "vabenecosi" or "vabecosi" or "situtte" or "applicatutte" or "tuttelepatch" => true,
            _ => false
        };
    }

    /// <summary>True se l'utente rifiuta esplicitamente le patch proposte.</summary>
    public static bool EFraseRifiutoPatch(string? testo)
    {
        var t = NormalizzaFrase(testo);
        if (t.Length == 0)
            return false;

        return t switch
        {
            "no" or "no grazie" or "non applicare" or "non applicare nulla" or "annulla"
                or "non confermo" or "lascia stare" or "niente" => true,
            _ => t.StartsWith("no ") || t.StartsWith("non ")
        };
    }

    /// <summary>True se il testo assistente contiene almeno un blocco @@@ FILE (proposta patch).</summary>
    public static bool ContienePropostaPatch(string? testoAi)
    {
        var t = testoAi ?? "";
        return t.IndexOf("@@@ FILE:", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>True se l'utente segnala che la patch non funziona (trigger undo).</summary>
    public static bool EFraseVerificaNegativa(string? testo)
    {
        var t = NormalizzaFrase(testo);
        if (t.Length == 0)
            return false;

        return t switch
        {
            "non funziona" or "non va" or "non va bene" or "non ok" or "nonok"
                or "undo" or "annulla modifica" or "annulla modifiche" or "ripristina tutto"
                or "torna indietro" or "rollback" or "errore" or "non corretto" or "sbagliato" => true,
            "no" => true,
            _ => false
        };
    }

    /// <summary>True se l'utente conferma che la patch funziona.</summary>
    public static bool EFraseVerificaPositiva(string? testo)
    {
        var t = NormalizzaFrase(testo);
        if (t.Length == 0)
            return false;

        return t switch
        {
            "funziona" or "va bene" or "ok funziona" or "tutto ok" or "corretto" or "verificato" => true,
            _ => false
        };
    }

    /// <summary>
    /// True se dopo "aggiungi ai Moduli" l'utente dice di averli aggiunti o vuole continuare.
    /// Include anche le frasi di conferma generiche.
    /// </summary>
    public static bool EFraseContinuaDopoModuli(string? testo)
    {
        if (EFraseConferma(testo))
            return true;

        var t = NormalizzaFrase(testo);
        if (t.Length == 0)
            return false;

        return t switch
        {
            "continua" or "procedi" or "avanti" or "rianalizza" or "rianalizza pure"
                or "ho aggiunto" or "aggiunto" or "moduli ok" or "fatto" or "pronto" => true,
            _ => t.Contains(" continua") || t.Contains(" procedi") || t.Contains(" avanti")
                    || t.Contains(" ho aggiunto") || t.Contains(" aggiunto") || t.Contains(" fatto")
        };
    }

    /// <summary>True se la risposta AI chiede conferma/scelta all'utente (sblocca input).</summary>
    public static bool ERichiestaRispostaUtente(string? testo) =>
        ChatLayerAI.Prompt.PromptComposer.ChiedeRispostaUtente(testo);

    /// <summary>
    /// True se il testo è una scelta breve di opzione già proposta (A/B/C/1/2/3).
    /// Non va trattato come nuova richiesta di analisi codice.
    /// </summary>
    public static bool ESceltaOpzioneBreve(string? testo)
    {
        var t = (testo ?? "").Trim().TrimEnd('.', '!', '?').Trim();
        if (t.Length == 0 || t.Length > 24)
            return false;

        return RxSceltaOpzioneBreve.IsMatch(t);
    }

    /// <summary>
    /// Istruzione per LLM quando utente sceglie opzione A/B senza ripetere analisi.
    /// </summary>
    public static string HintSceltaOpzionePerLlm(string? scelta)
    {
        var s = (scelta ?? "").Trim();
        if (s.Length == 0)
            s = "?";

        return "L'utente ha scelto l'opzione «" + s
               + "» tra quelle proposte nel messaggio precedente. "
               + "Non ripetere causa/analisi/correzione già spiegate. "
               + "Procedi solo con l'opzione scelta (blocco Cerca/Sostituisci o passi operativi di quella opzione).";
    }

    /// <summary>True se l'utente rifiuta il nome file proposto (create).</summary>
    public static bool EFraseRifiutoNomeFile(string? testo)
    {
        var t = NormalizzaFrase(testo);
        if (t.Length == 0)
            return false;

        return t switch
        {
            "no" or "no grazie" or "non mi va" or "non va bene" or "cambia nome" or "altro nome"
                or "nome diverso" or "rinomina" or "cambia" => true,
            _ => false
        };
    }

    // --- Helper interni ---

    /// <summary>Normalizza per confronto esatto/prefisso: trim, rimuove punteggiatura finale.</summary>
    private static string NormalizzaPerConfronto(string? testo)
        => (testo ?? "").Trim().TrimEnd('.', '!', '?').Trim();

    /// <summary>Normalizza per matching contenuto: lower + trim punteggiatura.</summary>
    private static string NormalizzaFrase(string? testo)
        => (testo ?? "").Trim().TrimEnd('.', '!', '?').Trim().ToLowerInvariant();
}