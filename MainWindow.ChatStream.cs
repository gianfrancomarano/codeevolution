using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using AgentAiHelper;
using CodeMasterAI.Helper;
using CodeMasterAI.Helper.ChatProfilo;
using CodeMasterAI.Pages;
using Microsoft.Web.WebView2.Core;
using SolutionInfo = CodeMasterAI.Helper.SolutionInfo;

namespace CodeMasterAI;

public partial class MainWindow
{

    private void AccodaAggiornamentoStreamAgente(string? delta)
    {
        var pezzo = (delta ?? "").TrimEnd('\0');
        if (pezzo.Length == 0)
            return;
        _streamAgenteAccumulo += pezzo;
        AccodaAggiornamentoStream(
            string.IsNullOrEmpty(_streamPrefissoTurno)
                ? _streamAgenteAccumulo
                : _streamPrefissoTurno + _streamAgenteAccumulo);
    }

    /// <summary>
    /// Fine step: se SSE ha già dipinto lo step, fissa solo il prefisso (niente doppio append).
    /// Altrimenti append come prima.
    /// </summary>
    private void FinalizzaStepStreamInChat(string? testoStep)
    {
        var t = (testoStep ?? "").Trim();
        if (t.Length == 0)
            return;
        var pend = (_streamTestoPendente ?? "").TrimEnd();
        if (pend.Length > 0
            && (string.Equals(pend, t, StringComparison.Ordinal)
                || pend.EndsWith(t, StringComparison.Ordinal)
                || pend.EndsWith(t + "\n\n", StringComparison.Ordinal)))
        {
            FissaPrefissoStreamTurno();
            return;
        }

        FissaPrefissoStreamTurno();
        AccodaAggiornamentoStreamAgente(t + "\n\n");
    }

    private void FissaPrefissoStreamTurno()
    {
        var corrente = (_streamTestoPendente ?? "").TrimEnd();
        if (corrente.Length == 0)
            return;
        _streamPrefissoTurno = corrente + "\n\n";
        _streamAgenteAccumulo = "";
        // Non azzerare _streamLenApplicato / _streamTestoGiaInUi: il DOM ha già i pezzi.
    }

    /// <summary>
    /// Accoda uno step processo in stato locale + bullet DOM (senza delta testo intero).
    /// </summary>
    private void AccodaStepProcessoLocaleEUi(string testo)
    {
        var t = (testo ?? "").Trim();
        if (t.Length == 0)
            return;
        FissaPrefissoStreamTurno();
        var blocco = "@@@TOOL\n" + t + "\n@@@\n";
        _streamAgenteAccumulo = blocco;
        _streamTestoPendente = string.IsNullOrEmpty(_streamPrefissoTurno)
            ? _streamAgenteAccumulo
            : _streamPrefissoTurno + _streamAgenteAccumulo;
        FissaPrefissoStreamTurno();
        SincronizzaCursoreStreamConPendenza();
        PostaStreamStepInChat(t);
    }

    /// <summary>Allinea cursore delta allo stato locale (UI già aggiornata via step o altro).</summary>
    private void SincronizzaCursoreStreamConPendenza()
    {
        var pieno = _streamTestoPendente ?? "";
        _streamLenApplicato = pieno.Length;
        _streamTestoGiaInUi = pieno;
    }

    /// <summary>
    /// Step processo subito in chat (grigio), senza filtri rumore.
    /// Usato all'inizio turno e sui callback host per percepire reattività.
    /// </summary>
    private void MostraPassoProcessoInChat(string? testoUmano)
    {
        var t = (testoUmano ?? "").Trim();
        if (t.Length == 0)
            return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input,
                new Action(() => MostraPassoProcessoInChat(t)));
            return;
        }

        var chiave = "proc:" + NormalizzaChiaveNotaChat(t);
        if (!_noteChatEmesso.Add(chiave))
            return;

        var svc = ChatProfiloServizio.DaPreferenze();
        var max = svc.MaxNoteAttivitaInChat;
        if (_noteAttivitaTurno >= max)
            return;
        _noteAttivitaTurno++;

        AccodaDiarioElaborazione(t);
        AccodaStepProcessoLocaleEUi(t);
    }

    /// <summary>Accoda uno step grigio in chat via PostWebMessage (append DOM).</summary>
    private void PostaStreamStepInChat(string? testo)
    {
        if (!_chatWebViewPronto || ChatTranscript.CoreWebView2 == null)
            return;
        var t = (testo ?? "").Trim();
        if (t.Length == 0)
            return;
        try
        {
            ChatTranscript.CoreWebView2.PostWebMessageAsJson(
                ChatTranscriptHtml.JsonMessaggioStreamStep(t, scrollSeVicinoFondo: true));
        }
        catch
        {
            /* pagina non pronta */
        }
    }

    /// <summary>Traduce status host/agente in frase breve per chat; null = non mostrare.</summary>
    static string? UmanizzaPassoHostPerChat(string? passo)
    {
        var p = (passo ?? "").Trim();
        if (p.Length == 0)
            return null;

        var faseToolLettura = FaseToolLetturaPerChat(p);
        if (!string.IsNullOrWhiteSpace(faseToolLettura))
            return faseToolLettura;

        var breve = PassoChatUmano.SintesiFaseBreve(p);
        if (!string.IsNullOrWhiteSpace(breve))
            return breve;

        if (p.StartsWith("Panoramica solution", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Contesto Explorer", StringComparison.OrdinalIgnoreCase)
            || p.IndexOf("mappa progetti", StringComparison.OrdinalIgnoreCase) >= 0
            || p.IndexOf("mappa solution", StringComparison.OrdinalIgnoreCase) >= 0)
            return "Leggo la mappa dei progetti…";
        if (p.StartsWith("Modalità esplorativa", StringComparison.OrdinalIgnoreCase)
            || p.IndexOf("audit", StringComparison.OrdinalIgnoreCase) >= 0)
            return "Analisi esplorativa…";
        if (p.StartsWith("Cerco nei sorgenti", StringComparison.OrdinalIgnoreCase))
            return "Cerco i file rilevanti…";
        if (p.StartsWith("Scelta opzione breve", StringComparison.OrdinalIgnoreCase))
            return "Applico la scelta…";
        if (p.StartsWith("Turno su Explorer", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Nessuna solution", StringComparison.OrdinalIgnoreCase))
            return "Preparo il contesto Explorer…";

        // Tool / lettura già gestiti da AccodaNotaRagionamentoInChat
        if (PassoChatUmano.Formatta(p) != null)
            return null;
        if (EPassoToolNarrativo(p) || ProvaEstraiFileLeggo(p, out _))
            return null;
        if (EPassoSoloLogRumore(p))
            return null;

        // Agente: fasi utili
        if (p.StartsWith("Agente:", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("AI:", StringComparison.OrdinalIgnoreCase))
        {
            if (p.IndexOf("avvio", StringComparison.OrdinalIgnoreCase) >= 0
                || p.IndexOf("conness", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Connetto all'assistente…";
            if (p.IndexOf("tool", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Uso gli strumenti sul codice…";
            if (p.IndexOf("LLM", StringComparison.OrdinalIgnoreCase) >= 0
                || p.IndexOf("modello", StringComparison.OrdinalIgnoreCase) >= 0
                || p.IndexOf("risposta", StringComparison.OrdinalIgnoreCase) >= 0)
                return "L'assistente elabora…";
            return null;
        }

        return null;
    }

    /// <summary>Mostra i passaggi reali di ricerca e lettura senza esporre gli argomenti del modello.</summary>
    static string? SintesiAvvioToolLettura(string passo)
    {
        const string prefisso = "Agente: tool lettura avviato";
        if (!passo.StartsWith(prefisso, StringComparison.OrdinalIgnoreCase))
            return null;

        var chiamata = 0;
        var inizioNumero = passo.IndexOf("chiamata=", StringComparison.OrdinalIgnoreCase);
        if (inizioNumero >= 0)
        {
            inizioNumero += "chiamata=".Length;
            var fineNumero = inizioNumero;
            while (fineNumero < passo.Length && char.IsDigit(passo[fineNumero]))
                fineNumero++;
            int.TryParse(passo.Substring(inizioNumero, fineNumero - inizioNumero), out chiamata);
        }

        var dettaglio = TestoPerToolLettura(NomeToolLettura(passo), dettagliato: true);
        return chiamata > 0
            ? dettaglio + " · passaggio " + chiamata + "…"
            : dettaglio + "…";
    }

    /// <summary>Fase breve da mostrare una volta in chat, senza il contatore dei singoli richiami.</summary>
    static string? FaseToolLetturaPerChat(string passo)
    {
        if (!passo.StartsWith("Agente: tool lettura avviato", StringComparison.OrdinalIgnoreCase))
            return null;
        return TestoPerToolLettura(NomeToolLettura(passo), dettagliato: false) + "…";
    }

    static string NomeToolLettura(string passo)
    {
        var inizioNome = passo.IndexOf("nome=", StringComparison.OrdinalIgnoreCase);
        if (inizioNome < 0)
            return "";
        inizioNome += "nome=".Length;
        var fineNome = passo.IndexOf('·', inizioNome);
        return (fineNome >= 0 ? passo.Substring(inizioNome, fineNome - inizioNome) : passo.Substring(inizioNome))
            .Trim();
    }

    static string TestoPerToolLettura(string nome, bool dettagliato) => nome.ToLowerInvariant() switch
    {
        "search_text" => dettagliato ? "Cerco nei sorgenti" : "Ricerca dei sorgenti pertinenti",
        "read_file" => dettagliato ? "Leggo un file selezionato" : "Lettura dei file individuati",
        "go_to_definition" => dettagliato ? "Verifico i collegamenti nel codice" : "Verifica dei collegamenti nel codice",
        _ => dettagliato ? "Esamino un'altra parte della solution" : "Esplorazione della solution"
    };

    /// <summary>Passi in chat: elenco sintetico live in grigio (resta sopra la risposta; dettaglio in Log).</summary>
    private void AccodaNotaRagionamentoInChat(string? passo)
    {
        // Piano/risposte step: stream live, poi fissa in prefisso così onToken AI non li cancella.
        if (EPassoRispostaStepAgente(passo))
        {
            FlushLeggoBatchInChat();
            FissaPrefissoStreamTurno();
            AccodaAggiornamentoStreamAgente((passo ?? "").Trim() + "\n\n");
            FissaPrefissoStreamTurno();
            return;
        }

        // Rumore tecnico: solo log/footer.
        if (EPassoSoloLogRumore(passo))
            return;

        if (ProvaEstraiFileLeggo(passo, out var fileLeggo))
        {
            if (!string.IsNullOrWhiteSpace(fileLeggo)
                && !_leggoBatchChat.Exists(x => string.Equals(x, fileLeggo, StringComparison.OrdinalIgnoreCase)))
                _leggoBatchChat.Add(fileLeggo!);
            ImpostaStatus(PassoChatUmano.LetturaFileMultipli(_leggoBatchChat.Count), busy: true, allowCancel: true);
            AggiornaLeggoBatchLiveInChat();
            return;
        }

        FlushLeggoBatchInChat();

        var sintesi = PassoChatUmano.SintesiFaseBreve(passo);
        string? testo = sintesi;
        if (string.IsNullOrWhiteSpace(testo))
        {
            var modalita = PreferenzeHostStore.CaricaModalitaLavoro();
            // Analisi: niente elenco cartella / tool grezzi; fasi già coperte da SintesiFaseBreve.
            if (modalita == ModalitaLavoro.Analisi && EPassoToolNarrativo(passo))
                return;
            var svcFmt = ChatProfiloServizio.DaPreferenze();
            testo = svcFmt.FormattaPassoChat(passo);
        }

        if (string.IsNullOrWhiteSpace(testo))
            return;

        var chiave = NormalizzaChiaveNotaChat(testo);
        if (!_noteChatEmesso.Add(chiave))
            return;

        var svc = ChatProfiloServizio.DaPreferenze();
        var max = svc.MaxNoteAttivitaInChat;
        if (_noteAttivitaTurno >= max)
        {
            if (_noteAttivitaTurno == max)
            {
                _noteAttivitaTurno++;
                AccodaDiarioElaborazione("… ulteriori passi nel Log servizio");
                AccodaStepProcessoLocaleEUi("… ulteriori passi nel Log servizio");
            }
            return;
        }
        _noteAttivitaTurno++;
        AccodaDiarioElaborazione(testo!);
        if (testo!.TrimStart().StartsWith("### ", StringComparison.Ordinal))
        {
            FissaPrefissoStreamTurno();
            AccodaAggiornamentoStreamAgente(testo.Trim() + "\n\n");
            FissaPrefissoStreamTurno();
        }
        else
            AccodaStepProcessoLocaleEUi(testo.Trim());
    }

    static bool EPassoRispostaStepAgente(string? passo)
    {
        var p = (passo ?? "").TrimStart();
        if (p.Length == 0)
            return false;
        return p.StartsWith("## La tua domanda è stata suddivisa", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith("**Domanda originale:**", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith("### Risposta", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Rumore tecnico (MSBuild/Roslyn/cache/ricerca grezza): solo log/footer, non chat.</summary>
    static bool EPassoSoloLogRumore(string? passo)
    {
        var p = (passo ?? "").Trim();
        if (p.Length == 0)
            return false;
        if (p.StartsWith("Carico la solution", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Solution caricata", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Aggiorno l'indice", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("MSBuild:", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Avviso sul carico", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Diagnosi MSBuild:", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Fallback Adhoc", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("LanguageServices:", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Interpretazione della Domanda:", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Interpretazione:", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("**Interpretazione", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Risposta step (", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Richiedo diagramma mermaid", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Rilevato testo non latino", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Avviso: rimossi residui", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Leggo i sorgenti", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Diagnostica Roslyn", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Raccolta:", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Sorgenti in cache", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Dati in cache", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Dati già in cache", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Agente: round", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("PACK|", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("Contesto pack:", StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    static bool EPassoToolNarrativo(string? passo)
    {
        var p = (passo ?? "").Trim();
        if (p.Length == 0) return false;
        return p.StartsWith("Leggo ", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith("Elenco ", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith("Cerco ", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith("Guardo ", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith("Giro ", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith("AI: ", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith("TOOL ", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith("Sto ", StringComparison.OrdinalIgnoreCase);
    }

    static string NormalizzaChiaveNotaChat(string testo)
    {
        var t = (testo ?? "").Trim();
        // Unifica elenco cartella / list_dir / «Elaborazione del progetto» ripetuti.
        if (t.StartsWith("Elenco cartella ", StringComparison.OrdinalIgnoreCase))
            return "list_dir:" + t.Substring("Elenco cartella ".Length).Trim().ToLowerInvariant();
        if (t.StartsWith("FS: list_dir ", StringComparison.OrdinalIgnoreCase))
            return "list_dir:" + t.Substring("FS: list_dir ".Length).Trim().Trim('`').ToLowerInvariant();
        if (t.StartsWith("Elaborazione del progetto ", StringComparison.OrdinalIgnoreCase))
            return "list_dir:" + t.Substring("Elaborazione del progetto ".Length).Trim().Trim('"').ToLowerInvariant();
        if (t.StartsWith("Lettura del file ", StringComparison.OrdinalIgnoreCase))
            return "read_file:" + t.Substring("Lettura del file ".Length).Trim().Trim('"').ToLowerInvariant();
        return t.ToLowerInvariant();
    }

    static bool ProvaEstraiFileLeggo(string? passo, out string? file)
    {
        file = null;
        var p = (passo ?? "").Trim();
        if (p.StartsWith("Leggo ", StringComparison.OrdinalIgnoreCase))
        {
            file = p.Substring("Leggo ".Length).Trim().Trim('"');
            return file.Length > 0;
        }
        if (p.StartsWith("TOOL read_file ", StringComparison.OrdinalIgnoreCase))
        {
            file = p.Substring("TOOL read_file ".Length).Trim().Trim('"');
            return file.Length > 0;
        }
        if (p.StartsWith("TOOL ", StringComparison.OrdinalIgnoreCase)
            && p.IndexOf("read_file", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            var resto = p.Substring(5).Trim();
            var sp = resto.IndexOf(' ');
            if (sp > 0)
            {
                file = resto.Substring(sp + 1).Trim().Trim('"');
                return file.Length > 0;
            }
        }
        return false;
    }

    /// <summary>Aggiorna in chat l’elenco puntato «Leggo» (append step; stato locale per finalize).</summary>
    void AggiornaLeggoBatchLiveInChat()
    {
        if (_leggoBatchChat.Count == 0)
            return;

        var blocco = CostruisciBloccoLeggo(_leggoBatchChat);
        _streamAgenteAccumulo = blocco + "\n\n";
        _streamTestoPendente = string.IsNullOrEmpty(_streamPrefissoTurno)
            ? _streamAgenteAccumulo
            : _streamPrefissoTurno + _streamAgenteAccumulo;
        SincronizzaCursoreStreamConPendenza();

        var ultimo = _leggoBatchChat[_leggoBatchChat.Count - 1];
        var nome = ultimo;
        try
        {
            if (ultimo.IndexOf('\\') >= 0 || ultimo.IndexOf('/') >= 0)
                nome = Path.GetFileName(ultimo);
        }
        catch { /* path grezzo */ }
        if (string.IsNullOrWhiteSpace(nome))
            nome = ultimo;
        PostaStreamStepInChat(_leggoBatchLiveAperto ? nome : ("Leggo · " + nome));
        _leggoBatchLiveAperto = true;
    }

    static string CostruisciBloccoLeggo(IReadOnlyList<string> paths)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("### Leggo");
        foreach (var f in paths)
        {
            var nome = f;
            try
            {
                if (f.IndexOf('\\') >= 0 || f.IndexOf('/') >= 0)
                    nome = System.IO.Path.GetFileName(f);
            }
            catch { /* path grezzo */ }
            sb.Append("- ").Append(string.IsNullOrWhiteSpace(nome) ? f : nome).AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Fissa il blocco Leggo live (o lo emette se non ancora mostrato) prima del passo successivo.</summary>
    void FlushLeggoBatchInChat()
    {
        if (_leggoBatchChat.Count == 0 && !_leggoBatchLiveAperto)
            return;

        var paths = _leggoBatchChat.ToList();
        var blocco = paths.Count > 0 ? CostruisciBloccoLeggo(paths) : null;
        _leggoBatchChat.Clear();

        if (_leggoBatchLiveAperto)
        {
            if (!string.IsNullOrWhiteSpace(blocco))
                AccodaDiarioElaborazione(blocco!);
            FissaPrefissoStreamTurno();
            _leggoBatchLiveAperto = false;
            if (!string.IsNullOrWhiteSpace(blocco))
            {
                var chiaveLive = "read_file:" + string.Join("|", paths.Select(p =>
                {
                    try { return System.IO.Path.GetFileName(p) ?? p; }
                    catch { return p; }
                }).OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
                _noteChatEmesso.Add(chiaveLive);
                _noteAttivitaTurno++;
            }
            return;
        }

        if (string.IsNullOrWhiteSpace(blocco))
            return;

        var chiave = "read_file:" + string.Join("|", paths.Select(p =>
        {
            try { return System.IO.Path.GetFileName(p) ?? p; }
            catch { return p; }
        }).OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
        if (!_noteChatEmesso.Add(chiave))
            return;

        var svc = ChatProfiloServizio.DaPreferenze();
        var max = svc.MaxNoteAttivitaInChat;
        if (_noteAttivitaTurno >= max)
            return;
        _noteAttivitaTurno++;
        AccodaDiarioElaborazione(blocco!);
        FissaPrefissoStreamTurno();
        AccodaAggiornamentoStreamAgente(blocco + "\n\n");
        FissaPrefissoStreamTurno();
    }

    /// <summary>Diario pratico intero (niente taglio caratteri); solo merito programmatore.</summary>
    void AccodaDiarioElaborazione(string testo)
    {
        var t = (testo ?? "").Trim();
        if (t.Length == 0) return;
        if (_diarioElaborazione.Length > 0)
        {
            var prev = _diarioElaborazione.ToString().TrimEnd();
            if (prev.EndsWith(t, StringComparison.Ordinal))
                return;
        }
        if (_diarioElaborazione.Length > 0)
            _diarioElaborazione.AppendLine();
        _diarioElaborazione.AppendLine(t);
    }

    /// <summary>
    /// Timeout/errore del provider AI: avviso esplicito (non sembra un guasto CMAI).
    /// </summary>
    void AvvisaServizioAiSeNecessario(string? risposta)
    {
        if (!ChatLayerAI.Llm.ServizioAiAvvisi.EMessaggioServizioAi(risposta))
            return;
        var msg = (risposta ?? "").Trim();
        AggiungiLogServizio(msg);
        try
        {
            MessageBox.Show(
                this,
                msg,
                "CodeMasterAI — Servizio AI",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch
        {
            // non bloccare la chat se il dialog fallisce
        }
    }

    static bool ERispostaSenzaConclusione(string? testoAi)
    {
        if (string.IsNullOrWhiteSpace(testoAi))
            return true;
        var t = testoAi.Trim();
        if (t == "···" || t == "(annullato)" || t == "Annullato." || t == "Annullato")
            return true;
        if (t.StartsWith("Timeout elaborazione", StringComparison.OrdinalIgnoreCase))
            return true;
        if (ChatLayerAI.Llm.ServizioAiAvvisi.EMessaggioServizioAi(t))
            return true;
        if (t.IndexOf("non ha prodotto un testo visualizzabile", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (t.IndexOf("non ha prodotto una conclusione", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (t.IndexOf("non ha scritto una conclusione", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (t.IndexOf("non ha prodotto una conclusione dopo l'analisi", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;

        // DB mitigabile senza patch → Continua ritenta. Strutturale esterno senza guida → ritenta.
        if (ChatLayerAI.AgentPipeline.EErroreDbMitigabileInCodice(t)
            && t.IndexOf("@@@ FILE:", StringComparison.OrdinalIgnoreCase) < 0)
            return true;
        if (ChatLayerAI.AgentPipeline.EErroreStrutturaleEsterno(t)
            && !ChatLayerAI.AgentPipeline.HaGuidaComeRisolverlo(t))
            return true;

        return false;
    }

    /// <summary>
    /// Analisi che chiede ancora file/conferme senza @@@: Continua deve chiudere con patch, non rifare lo stallo.
    /// </summary>
    static bool ERispostaDaChiudereConPatch(string? testoAi)
    {
        if (string.IsNullOrWhiteSpace(testoAi))
            return false;
        var t = testoAi;
        if (t.IndexOf("@@@ FILE:", StringComparison.OrdinalIgnoreCase) >= 0)
            return false;
        return t.IndexOf("Confermi", StringComparison.OrdinalIgnoreCase) >= 0
               || t.IndexOf("Incollami", StringComparison.OrdinalIgnoreCase) >= 0
               || t.IndexOf("incolla", StringComparison.OrdinalIgnoreCase) >= 0
               || t.IndexOf("mi serve", StringComparison.OrdinalIgnoreCase) >= 0
               || t.IndexOf("non è presente", StringComparison.OrdinalIgnoreCase) >= 0
               || t.IndexOf("non e presente", StringComparison.OrdinalIgnoreCase) >= 0
               || t.IndexOf("Prossimo passo", StringComparison.OrdinalIgnoreCase) >= 0
               || t.IndexOf("per preparare", StringComparison.OrdinalIgnoreCase) >= 0
               || t.IndexOf("blocco del file", StringComparison.OrdinalIgnoreCase) >= 0
               || t.IndexOf("righe da", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    string? UltimoTestoAiPersistito()
    {
        for (var i = _messaggiPersistiti.Count - 1; i >= 0; i--)
        {
            var m = _messaggiPersistiti[i];
            if (m != null && !m.IsUser)
                return m.Testo;
        }
        return null;
    }

    string? UltimaDomandaUtenteNonContinua()
    {
        for (var i = _messaggiPersistiti.Count - 1; i >= 0; i--)
        {
            var m = _messaggiPersistiti[i];
            if (m == null || !m.IsUser)
                continue;
            if (string.Equals(m.Tipo, "conferma_pulsante", StringComparison.Ordinal))
                continue;
            var t = (m.Testo ?? "").Trim();
            if (t.Length == 0)
                continue;
            if (string.Equals(t, "Continua", StringComparison.OrdinalIgnoreCase))
                continue;
            return t;
        }
        return null;
    }

    private async Task PreparaScambioPerStreamAsync(
        string idUser, string testoUser, IReadOnlyList<string>? allegatiModuli = null, bool markerContinua = false)
    {
        // Vista intera: se la pagina è già caricata, aggiungi il nuovo turno in coda senza ricaricare.
        if (_chatWebViewPronto && ChatTranscript.CoreWebView2 != null && string.IsNullOrEmpty(_htmlChatPending))
        {
            try
            {
                var ok = await ChatTranscript.CoreWebView2
                    .ExecuteScriptAsync(ChatTranscriptHtml.ScriptAppendiScambioVuoto(
                        idUser, testoUser, allegatiModuli, markerContinua))
                    .ConfigureAwait(true);
                if (string.Equals((ok ?? "").Trim(), "true", StringComparison.OrdinalIgnoreCase))
                {
                    _streamLenApplicato = 0;
                    _streamTestoGiaInUi = "";
                    await ScrollChatInFondoAsync().ConfigureAwait(true);
                    return;
                }
            }
            catch (Exception ex)
            {
                AggiungiLogServizio("Chat append scambio: " + ex.Message);
            }
        }
        IdScambioVisibile = idUser;
        NavigaConversazioneInFondo();
    }

    private static string? EstraiMention(string domanda, SolutionInfo? info)
    {
        var idx = domanda.IndexOf('@');
        if (idx < 0)
            return null;
        var rest = domanda.Substring(idx + 1).Trim();
        var end = rest.IndexOfAny(new[] { ' ', '\r', '\n', '\t' });
        var path = end < 0 ? rest : rest.Substring(0, end);
        path = path.Trim('"', '\'', ',', ';', ')', '(');
        if (path.Length == 0)
            return null;
        if (File.Exists(path))
            return path;
        // «@NomeFile.cs» o «@NomeFile»: risolto nella solution aperta.
        var radice = info?.SolutionDirectory;
        if (string.IsNullOrWhiteSpace(radice))
            return null;
        return TreeSearchHelper.RisolviNomeFile(radice!, path, null);
    }

    /// <summary>Trasforma @file nel testo in allegato della domanda.</summary>
    private void SincronizzaMentionComeFileDiContesto(string domanda)
    {
        var mention = EstraiMention(domanda, _solutionInfo);
        if (string.IsNullOrWhiteSpace(mention))
            return;
        AggiungiFileDiContesto(new[] { mention! }, eAllegato: false);
    }


    private void AccodaAggiornamentoStream(string? delta)
    {
        _streamTestoPendente = delta ?? "";
        // Priorità Input: paint subito, senza aspettare coda UI pesante.
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => AccodaAggiornamentoStreamUi()));
            return;
        }
        AccodaAggiornamentoStreamUi();
    }

    /// <summary>
    /// Mostra la risposta ricevuta sotto gli step processo (grigio): non li cancella.
    /// </summary>
    private void AccodaStreamRispostaConPrefissoProcesso(string? testoRispostaCumulativo)
    {
        // Sigilla Leggo/note ancora in accumulo prima di sostituire con la risposta AI cumulativa.
        FlushLeggoBatchInChat();
        if (!string.IsNullOrEmpty(_streamAgenteAccumulo)
            && !string.IsNullOrEmpty(_streamPrefissoTurno))
        {
            // Evita che note mid-stream restino solo in accumulo e spariscano al replace.
            var ai = testoRispostaCumulativo ?? "";
            if (!string.IsNullOrEmpty(ai)
                && !_streamAgenteAccumulo.StartsWith(ai, StringComparison.Ordinal)
                && !ai.StartsWith(_streamAgenteAccumulo, StringComparison.Ordinal))
                FissaPrefissoStreamTurno();
        }
        _streamAgenteAccumulo = testoRispostaCumulativo ?? "";
        // Gli step @@@TOOL restano visibili sopra la prosa (reattività + trasparenza).
        AccodaAggiornamentoStream(
            string.IsNullOrEmpty(_streamPrefissoTurno)
                ? _streamAgenteAccumulo
                : _streamPrefissoTurno + _streamAgenteAccumulo);
    }

    /// <summary>Segna fine preparazione; non cancella gli step processo in chat.</summary>
    private void NascondiFasiPreparazioneDopoRisposta()
    {
        if (_fasiPreparazioneNascoste)
            return;
        _fasiPreparazioneNascoste = true;
        // Non azzerare _streamPrefissoTurno: gli step grigi devono restare.
    }

    /// <summary>Testo da salvare/mostrare a fine turno: processo (grigio) + risposta AI.</summary>
    private string ComponiTestoFinaleConProcesso(string? rispostaAi)
    {
        var risposta = (rispostaAi ?? "").TrimEnd();
        var sb = new StringBuilder();

        // Preferisci il diario degli step umani (già sintetici).
        var diario = (_diarioElaborazione.ToString() ?? "").Trim();
        if (diario.Length > 0)
        {
            foreach (var raw in diario.Replace("\r\n", "\n").Split('\n'))
            {
                var riga = (raw ?? "").Trim();
                if (riga.Length == 0)
                    continue;
                sb.AppendLine("@@@TOOL");
                sb.AppendLine(riga);
                sb.AppendLine("@@@");
                sb.AppendLine();
            }
        }
        else
        {
            var prefisso = (_streamPrefissoTurno ?? "").TrimEnd();
            if (prefisso.Length > 0)
            {
                sb.Append(prefisso);
                if (!prefisso.EndsWith("\n", StringComparison.Ordinal))
                    sb.AppendLine();
                sb.AppendLine();
            }
        }

        if (risposta.Length > 0)
            sb.Append(risposta);

        var composto = sb.ToString().TrimEnd();
        return composto.Length > 0 ? composto : risposta;
    }

    private void AccodaAggiornamentoStreamUi()
    {
        if (!_primoTokenUiSegnalato && !string.IsNullOrEmpty(_streamAgenteAccumulo))
        {
            _primoTokenUiSegnalato = true;
            ImpostaStatus("Ricevo…", busy: true, allowCancel: true);
        }
        if (_streamUiInCoda)
            return;
        _streamUiInCoda = true;
#pragma warning disable CS4014
        ScaricaAggiornamentoStreamAsync();
#pragma warning restore CS4014
    }

    private async Task ScaricaAggiornamentoStreamAsync()
    {
        try
        {
            if (!Dispatcher.CheckAccess())
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Send).Task.ConfigureAwait(true);
            // Primo paint subito; poi batch breve (PostWebMessage + rAF in pagina).
            const int msFlush = 8;
            while (true)
            {
                var testo = _streamTestoPendente ?? "";
                if (testo.Length == _streamLenApplicato && _ultimoFlushStreamUtc != DateTime.MinValue)
                    break;

                var ora = DateTime.UtcNow;
                var attesa = msFlush - (ora - _ultimoFlushStreamUtc).TotalMilliseconds;
                if (attesa > 0 && _ultimoFlushStreamUtc != DateTime.MinValue)
                    await Task.Delay((int)attesa).ConfigureAwait(true);

                testo = _streamTestoPendente ?? "";
                // Scroll throttled: meno lavoro DOM mentre arrivano i pezzi.
                var scrollOra = _ultimoScrollStreamUtc == DateTime.MinValue
                                || (DateTime.UtcNow - _ultimoScrollStreamUtc).TotalMilliseconds >= 80;
                await ImpostaTestoStreamAsync(testo, scrollInFondo: scrollOra, streamLeggero: true)
                    .ConfigureAwait(true);
                if (scrollOra)
                    _ultimoScrollStreamUtc = DateTime.UtcNow;
                _ultimoFlushStreamUtc = DateTime.UtcNow;
                if (!string.IsNullOrEmpty(_streamAgenteAccumulo))
                    AggiornaStatusDuranteStream(_streamAgenteAccumulo.Length);
                if (string.Equals(_streamTestoPendente ?? "", testo, StringComparison.Ordinal))
                    break;
                await Dispatcher.Yield(DispatcherPriority.Input);
            }
        }
        finally
        {
            _streamUiInCoda = false;
            var applicato = _streamLenApplicato;
            var pendente = (_streamTestoPendente ?? "").Length;
            if (pendente != applicato)
                AccodaAggiornamentoStreamUi();
        }
    }

    private async Task ScaricaAggiornamentoStream()
    {
        for (var i = 0; i < 100 && _streamUiInCoda; i++)
            await Dispatcher.Yield(DispatcherPriority.Background);
        var testo = _streamTestoPendente ?? "";
        await ImpostaTestoStreamAsync(testo, scrollInFondo: true, streamLeggero: true).ConfigureAwait(true);
        _ultimoScrollStreamUtc = DateTime.UtcNow;
        if (!string.IsNullOrEmpty(_streamAgenteAccumulo))
            AggiornaStatusDuranteStream(_streamAgenteAccumulo.Length);
    }

    private async Task ImpostaTestoStreamAsync(string testo, bool scrollInFondo, bool streamLeggero = true)
    {
        if (!Dispatcher.CheckAccess())
        {
            var op = Dispatcher.InvokeAsync(() => ImpostaTestoStreamCoreAsync(testo, scrollInFondo, streamLeggero));
            await op.Task.ConfigureAwait(true);
            await op.Result.ConfigureAwait(true);
            return;
        }
        await ImpostaTestoStreamCoreAsync(testo, scrollInFondo, streamLeggero).ConfigureAwait(true);
    }

    private async Task ImpostaTestoStreamCoreAsync(string testo, bool scrollInFondo, bool streamLeggero)
    {
        if (!_chatWebViewPronto || ChatTranscript.CoreWebView2 == null)
            return;
        try
        {
            // Stream leggero: solo DELTA (pezzo nuovo) → append JS; scambi chiusi intatti.
            if (streamLeggero)
            {
                var pieno = testo ?? "";
                var gia = _streamTestoGiaInUi ?? "";
                string pezzo;
                if (gia.Length > 0 && !pieno.StartsWith(gia, StringComparison.Ordinal))
                {
                    // Buffer riscritto: soft-reset solo prosa (i passi già in chat restano).
                    ChatTranscript.CoreWebView2.PostWebMessageAsJson(
                        ChatTranscriptHtml.JsonMessaggioStreamReset());
                    pezzo = pieno;
                    gia = "";
                }
                else if (gia.Length > pieno.Length)
                {
                    ChatTranscript.CoreWebView2.PostWebMessageAsJson(
                        ChatTranscriptHtml.JsonMessaggioStreamReset());
                    pezzo = pieno;
                    gia = "";
                }
                else
                {
                    pezzo = pieno.Substring(gia.Length);
                }

                if (pezzo.Length > 0)
                {
                    ChatTranscript.CoreWebView2.PostWebMessageAsJson(
                        ChatTranscriptHtml.JsonMessaggioStreamDelta(pezzo, scrollInFondo));
                }

                _streamTestoGiaInUi = pieno;
                _streamLenApplicato = pieno.Length;
                return;
            }

            // Finalize / documento pieno: ExecuteScript con HTML completo sul solo #ai-body.
            var html = string.IsNullOrWhiteSpace(testo)
                ? ""
                : FormatoRispostaDocumento.InHtmlDocumento(testo, streamLeggero: false);

            await ChatTranscript.CoreWebView2
                .ExecuteScriptAsync(ChatTranscriptHtml.ScriptImpostaHtmlStream(html, scrollInFondo))
                .ConfigureAwait(true);
            _streamTestoGiaInUi = testo ?? "";
            _streamLenApplicato = _streamTestoGiaInUi.Length;
        }
        catch
        {
            /* pagina non pronta */
        }
    }
}
