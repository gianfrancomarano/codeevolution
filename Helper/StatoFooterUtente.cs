using System;

namespace CodeMasterAI.Helper;

/// <summary>Testi footer: fase breve, senza jargon.</summary>
public static class StatoFooterUtente
{
    public const string Pronto = "Pronto.";
    public const string Preparo = "Preparo il contesto…";
    public const string Connetto = "Contatto il servizio AI esterno…";
    public const string AspettoRisposta = "Attendo la risposta dal servizio AI esterno…";
    /// <summary>Compat nome costante: ricezione stream risposta (non «scrivo sui file»).</summary>
    public const string ScrivoRisposta = "Ricevo la risposta dal servizio AI…";
    public const string Continuo = "Riprendo dalla risposta precedente…";
    public const string AgenteAvvio = "Avvio analisi sul focus…";
    public const string AgenteLavora = "Analizzo il focus…";
    public const string Ragiono = "Valuto le prove…";
    public const string RagionoRisultati = "Valuto i risultati letti…";
    public const string ChiudoAnalisi = "Compongo la conclusione…";
    public const string Formatta = "Formatto la risposta in chat…";
    public const string Completata = "OPERAZIONE COMPLETATA";
    public const string Annullato = "Annullata.";
    /// <summary>Tooltip dopo attesa lunga (non nel testo principale).</summary>
    public const string Lento = "Il servizio AI esterno sta elaborando la risposta. CMAI è attiva e attende; il tempo dipende dal servizio e dalla richiesta.";
    public const string LentoLocale = "CMAI sta ancora completando controlli locali sulla solution. Puoi attendere o annullare.";
    /// <summary>Secondi dopo i quali il tooltip passa a Lento.</summary>
    public const double SogliaLentoSecondi = 12;

    /// <summary>Intervallo senza passo reale prima di ruotare il sottotesto heartbeat.</summary>
    public const double HeartbeatSecondi = 2.5;

    static readonly string[] FrasiPack =
    {
        Preparo,
        "Organizzo i file del progetto…",
        "Analizzo la struttura locale…",
        "Preparo l'inventario…"
    };

    static readonly string[] FrasiAttesaAi =
    {
        AspettoRisposta,
        "Il modello sta elaborando…",
        "Ancora in attesa del modello…",
        Connetto
    };

    static readonly string[] FrasiAnalisi =
    {
        AgenteLavora,
        Ragiono,
        "Collego i risultati al focus…",
        RagionoRisultati
    };

    /// <summary>True se la fase è specifica (step/file/piano): non va ruotata dall'heartbeat.</summary>
    public static bool EFaseSpecificaElaborazione(string? etichetta)
    {
        var t = (etichetta ?? "").Trim();
        if (t.Length == 0)
            return false;
        return t.StartsWith("Step ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Risposta ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Interpretazione", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Suddivido", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Piano pronto", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Raccolgo", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Raccolti", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Dati della solution", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Sorgenti", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Leggo ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Leggo i sorgenti", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Cerco ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Chiedo", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Analizzo i sorgenti", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Steps completati", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Correggo la lingua", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Pulita la risposta", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Elenco ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Modifico ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("TOOL ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Giro ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Ricevo", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Formatto", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("OPERAZIONE", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Famiglia di rotazione in base all'etichetta corrente.</summary>
    public static string[] FamigliaHeartbeat(string? etichetta)
    {
        var t = (etichetta ?? "").Trim();
        if (t.Length == 0)
            return FrasiAttesaAi;
        if (EFaseSpecificaElaborazione(t))
            return Array.Empty<string>();
        if (t.IndexOf("Preparo", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("Organizzo", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("struttura", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("Pack", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("contesto", StringComparison.OrdinalIgnoreCase) >= 0
            || string.Equals(t, AgenteAvvio, StringComparison.OrdinalIgnoreCase))
            return FrasiPack;
        if (t.IndexOf("Attendo", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("Connetto", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("modello", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("in corso", StringComparison.OrdinalIgnoreCase) >= 0)
            return FrasiAttesaAi;
        if (t.IndexOf("Analizzo", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("Ragiono", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("Valuto", StringComparison.OrdinalIgnoreCase) >= 0)
            return FrasiAnalisi;
        return FrasiAttesaAi;
    }

    /// <summary>Prossima frase nella famiglia (ciclica); se famiglia vuota restituisce corrente.</summary>
    public static string ProssimaFraseHeartbeat(string? corrente, int indice)
    {
        var fam = FamigliaHeartbeat(corrente);
        if (fam == null || fam.Length == 0)
            return string.IsNullOrWhiteSpace(corrente) ? AspettoRisposta : corrente!.Trim();
        var i = indice % fam.Length;
        if (i < 0) i += fam.Length;
        return fam[i];
    }

    /// <summary>True se la fase è attesa modello / AI (progresso «morbido»).</summary>
    public static bool EFaseAttesaAi(string? etichetta)
    {
        var t = (etichetta ?? "").Trim();
        if (t.Length == 0) return true;
        if (EFaseSpecificaElaborazione(t) && !t.StartsWith("Risposta ", StringComparison.OrdinalIgnoreCase))
            return false;
        if (t.StartsWith("Risposta ", StringComparison.OrdinalIgnoreCase)
            && t.IndexOf("dal modello", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (t.StartsWith("Ricevo", StringComparison.OrdinalIgnoreCase)) return false;
        if (t.StartsWith("Leggo ", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Cerco ", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Elenco ", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Modifico ", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Preparo", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Organizzo", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Analizzo la struttura", StringComparison.OrdinalIgnoreCase))
            return false;
        return t.IndexOf("Attendo", StringComparison.OrdinalIgnoreCase) >= 0
               || t.IndexOf("Connetto", StringComparison.OrdinalIgnoreCase) >= 0
               || t.IndexOf("modello", StringComparison.OrdinalIgnoreCase) >= 0
               || t.IndexOf("Ragiono", StringComparison.OrdinalIgnoreCase) >= 0
               || t.IndexOf("Valuto", StringComparison.OrdinalIgnoreCase) >= 0
               || t.IndexOf("Analizzo", StringComparison.OrdinalIgnoreCase) >= 0
               || t.IndexOf("in corso", StringComparison.OrdinalIgnoreCase) >= 0
               || string.Equals(t, AspettoRisposta, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True se è solo rumore di log: non deve cambiare il footer.</summary>
    public static bool ERumoreLog(string? evento)
    {
        if (string.IsNullOrWhiteSpace(evento))
            return true;
        var t = evento.Trim();
        if (t.StartsWith("Scheda di sessione", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("System prompt hash", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Modello ", StringComparison.OrdinalIgnoreCase) && t.IndexOf("MaxTokens", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (t.StartsWith("Pezzo #", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Stream completato", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Invio API", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Cache dialogo", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Chat:", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("DEBUG:", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.IndexOf("Sviluppo (DEBUG)", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (t.StartsWith("Patch ", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Patch:", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Post-patch", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Tree →", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Moduli del contesto:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Allegati domanda:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Allegati suggeriti:", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Contesto dialogo:", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Formattazione risposta", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Agente: round", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Path:", StringComparison.OrdinalIgnoreCase))
            return true;
        // Inventario pack: non aggiorna il footer (resta messaggio processo corto).
        if (t.StartsWith("PACK|", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Contesto pack:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Contesto inviato", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Blocchi", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Scope Roslyn", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Copertura:", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.IndexOf("token", StringComparison.OrdinalIgnoreCase) >= 0
            && t.IndexOf("Primo token", StringComparison.OrdinalIgnoreCase) < 0)
            return true;
        return false;
    }

    /// <summary>Rumore tecnico + stati interni elaborazione/config AAH-CMAI (non utili al programmatore).</summary>
    public static bool ERumoreTecnicoChat(string? evento)
    {
        if (string.IsNullOrWhiteSpace(evento))
            return true;
        var t = evento.Trim();
        if (t.StartsWith("DEBUG:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("DEBUG ", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.IndexOf("Sviluppo (DEBUG)", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (t.IndexOf("agent metriche", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (t.StartsWith("System prompt hash", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Scheda di sessione", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Pezzo #", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Stream completato", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Modello ", StringComparison.OrdinalIgnoreCase) && t.IndexOf("MaxTokens", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (string.Equals(t, "Agente: AgentAiHelper…", StringComparison.OrdinalIgnoreCase)
            || string.Equals(t, "Agente…", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Agente: round", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Agente: avvio", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Agente: risposta vuota", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Pack host:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Contesto pack:", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Giro ", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("Sto ragionando", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Sto pensando", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Sto chiudendo", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Sto completando", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.IndexOf("attendo il modello", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("valuto i risultati", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("scrivo la conclusione", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("completo la risposta", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (t.StartsWith("Rendering HTML", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Invio API", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Path:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Workspace seed", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Perimetro seed Moduli:", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("RoundAi=", StringComparison.OrdinalIgnoreCase)
            || t.IndexOf("TrackedFiles=", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        return false;
    }

    /// <summary>True se il passo è informazione pratica per il programmatore (file, inventario, tool, errori).</summary>
    public static bool EPassoPraticoProgrammatore(string? evento)
    {
        if (string.IsNullOrWhiteSpace(evento) || ERumoreTecnicoChat(evento))
            return false;
        var t = evento.Trim();
        if (t.StartsWith("PACK|", StringComparison.OrdinalIgnoreCase))
            return false;
        if (t.StartsWith("INVENTARIO", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("### Inventario", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("### Schede", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("### Indice tipi", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("### Rilievi", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.StartsWith("TOOL ", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Analizzo:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Leggo ", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Cerco ", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Elenco ", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Modifico ", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Elimino ", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Compilo ", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Eseguo ", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Errore:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Guardo ", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Correggo ", StringComparison.OrdinalIgnoreCase))
            return true;
        // Markdown inventario / schede già formattato.
        if (t.StartsWith("### ", StringComparison.Ordinal))
            return true;
        return false;
    }

    /// <summary>Compat: stesso filtro tecnico (Professionale non nasconde pack/AAH).</summary>
    public static bool ERumoreLogChatProgrammatore(string? evento)
        => ERumoreTecnicoChat(evento);

    public static string PerFaseChat(string? grezzo)
    {
        if (string.IsNullOrWhiteSpace(grezzo))
            return AspettoRisposta;
        var t = grezzo.Trim();
        if (t.StartsWith("OPERAZIONE COMPLETATA", StringComparison.OrdinalIgnoreCase)
            || string.Equals(t, Completata, StringComparison.OrdinalIgnoreCase)
            || string.Equals(t, "Fatto.", StringComparison.OrdinalIgnoreCase))
            return Completata;

        // Fasi pipeline / elaborazione: resta il dettaglio (non collassare in «Analizzo…»).
        if (EFaseSpecificaElaborazione(t)
            || EPassoOperativoAgente(t)
            || t.StartsWith("Giro ", StringComparison.OrdinalIgnoreCase))
            return AccorciaFooter(UmanizzaRigaLog(t));

        if (t.StartsWith("Pack host", StringComparison.OrdinalIgnoreCase))
            return Preparo;
        if (string.Equals(t, "Preparo…", StringComparison.OrdinalIgnoreCase)
            || string.Equals(t, Preparo, StringComparison.OrdinalIgnoreCase))
            return Preparo;
        if (t.IndexOf("Continuo", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("riprendendo", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("Riprendo", StringComparison.OrdinalIgnoreCase) >= 0)
            return Continuo;
        if (t.IndexOf("Formatto", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("Formattazione", StringComparison.OrdinalIgnoreCase) >= 0)
            return Formatta;
        if (t.IndexOf("Primo token", StringComparison.OrdinalIgnoreCase) >= 0
            || t.StartsWith("Ricevo", StringComparison.OrdinalIgnoreCase)
            || string.Equals(t, ScrivoRisposta, StringComparison.OrdinalIgnoreCase)
            || string.Equals(t, "Scrivo…", StringComparison.OrdinalIgnoreCase))
            return ScrivoRisposta;
        if (t.IndexOf("Connett", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("contattando", StringComparison.OrdinalIgnoreCase) >= 0)
            return Connetto;
        if (t.IndexOf("chiudendo l'analisi", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("completando la risposta", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("Concludo", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("scrivo la conclusione", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("completo la risposta", StringComparison.OrdinalIgnoreCase) >= 0)
            return ChiudoAnalisi;
        if (t.IndexOf("risultati letti", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("Valuto risultati", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("valuto i risultati", StringComparison.OrdinalIgnoreCase) >= 0)
            return RagionoRisultati;
        if (t.StartsWith("Sto pensando", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Sto ragionando", StringComparison.OrdinalIgnoreCase)
            || string.Equals(t, Ragiono, StringComparison.OrdinalIgnoreCase))
            return t.IndexOf("risultati", StringComparison.OrdinalIgnoreCase) >= 0 ? RagionoRisultati : Ragiono;
        if (t.StartsWith("Agente: AgentAiHelper", StringComparison.OrdinalIgnoreCase)
            || string.Equals(t, "Agente…", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Agente: avvio", StringComparison.OrdinalIgnoreCase)
            || t.IndexOf("Avvio analisi", StringComparison.OrdinalIgnoreCase) >= 0)
            return AgenteAvvio;
        if (t.IndexOf("workspace", StringComparison.OrdinalIgnoreCase) >= 0
            || string.Equals(t, AgenteLavora, StringComparison.OrdinalIgnoreCase)
            || string.Equals(t, "Analizzo…", StringComparison.OrdinalIgnoreCase))
            return AgenteLavora;
        // «Indice» solo se non è già una fase specifica (evita di mangiare messaggi utili).
        if (t.StartsWith("Indice", StringComparison.OrdinalIgnoreCase)
            || t.IndexOf(" indice ", StringComparison.OrdinalIgnoreCase) >= 0)
            return AgenteLavora;
        if (t.IndexOf("Annull", StringComparison.OrdinalIgnoreCase) >= 0)
            return Annullato;
        if (t.IndexOf("Offline", StringComparison.OrdinalIgnoreCase) >= 0)
            return AccorciaFooter(t);
        return AccorciaFooter(UmanizzaRigaLog(t));
    }

    /// <summary>Rende più esplicite le frasi Status AAH senza perdere il dettaglio.</summary>
    public static string UmanizzaRigaLog(string? grezzo)
    {
        var t = (grezzo ?? "").Trim();
        if (t.Length == 0)
            return AspettoRisposta;
        if (t.IndexOf("attendo il modello", StringComparison.OrdinalIgnoreCase) >= 0)
            return AccorciaFooter(t.Replace("attendo il modello", "attendo il modello AI"));
        if (t.IndexOf("scrivo la conclusione", StringComparison.OrdinalIgnoreCase) >= 0)
            return AccorciaFooter(t.Replace("scrivo la conclusione", "compongo la conclusione"));
        if (t.IndexOf("completo la risposta", StringComparison.OrdinalIgnoreCase) >= 0)
            return AccorciaFooter(t.Replace("completo la risposta", "compongo la risposta"));
        if (t.IndexOf("valuto i risultati", StringComparison.OrdinalIgnoreCase) >= 0)
            return AccorciaFooter(t);
        return t;
    }

    /// <summary>Footer durante lo stream: contatore caratteri, non «Scrivo…».</summary>
    public static string RicevoRispostaConConteggio(int caratteri)
    {
        if (caratteri < 1)
            return ScrivoRisposta;
        if (caratteri < 1000)
            return "Ricevo risposta (~" + caratteri + " car.)…";
        var k = caratteri / 1000.0;
        return "Ricevo risposta (~" + k.ToString(k >= 10 ? "0" : "0.0") + "k car.)…";
    }

    static bool EPassoOperativoAgente(string t)
    {
        return t.StartsWith("Giro ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Step ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Risposta ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Leggo ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Cerco ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Elenco ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Modifico ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Elimino ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Compilo ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Eseguo ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Analizzo:", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Analizzo i sorgenti", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Guardo ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Preparo il file", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Correggo ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Controllo che", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Salvo ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Annulla ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Annullo ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Azione ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("TOOL ", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Agente: round", StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Verifico le modifiche", StringComparison.OrdinalIgnoreCase)
               || t.IndexOf("in parallelo", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static string AccorciaFooter(string t)
    {
        // Un po' più lungo: titoli step / interpretazione restano leggibili.
        if (t.Length > 96)
            return t.Substring(0, 93) + "…";
        return t;
    }

    /// <summary>Solo la fase (i secondi stanno a sinistra della progress bar).</summary>
    public static string ConTempo(string fase, double secondi)
    {
        _ = secondi;
        return string.IsNullOrWhiteSpace(fase) ? AspettoRisposta : fase.Trim();
    }

    public static string FormatSecondi(double secondi)
    {
        if (secondi < 0.5)
            return "";
        return secondi.ToString("0") + " s";
    }
}
