using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using AgentAiHelper.Profile;

namespace CodeMasterAI.Helper;

/// <summary>Costruisce la chat WebView2 con dialoghi e schede delle correzioni.</summary>
public static class ChatTranscriptHtml
{
    public const string PrefissoFile = "cmai-file:";
    public const string NomeFileTranscript = "transcript.html";

    private static string? _chatCss;
    /// <summary>Altezza riquadro mappa in chat (px), persistita dal layout host.</summary>
    public static double MermaidAltezzaPx { get; set; }

    public sealed class VoceScambioHtml
    {
        public string IdUser { get; set; } = "";
        public string TestoUser { get; set; } = "";
        public string TestoAi { get; set; } = "";
        public bool AiFormattato { get; set; }
        public bool Troncata { get; set; }
        public string? AvvisoTroncamento { get; set; }
        /// <summary>Avviso rosso: manca backup di questa chat prima di confermare le modifiche proposte.</summary>
        public string? AvvisoBackup { get; set; }
        /// <summary>Messaggio sistema «Backup fatto» (sfondo rosso / testo bianco). Se valorizzato, lo scambio è solo questo banner.</summary>
        public string? NotaBackupEseguito { get; set; }
        /// <summary>Box conferma patch (testo fisso) se ci sono @@@ non ancora applicate.</summary>
        public string? AvvisoConfermaPatch { get; set; }
        /// <summary>Se valorizzato, in coda allo scambio AI compare l'elenco dei file suggeriti per il contesto.</summary>
        public RigaElencoFileContesto? ElencoFile { get; set; }
        /// <summary>Modifiche già applicate (verdino + Ripristina), da SQLite.</summary>
        public List<VocePatchApplicata>? PatchApplicate { get; set; }
        /// <summary>Chip allegati Moduli (stile VS Code) sul messaggio utente — path assoluti.</summary>
        public List<string>? AllegatiModuli { get; set; }
        /// <summary>True se il testo utente è solo Continua (marker, non domanda).</summary>
        public bool MarkerContinua { get; set; }
        /// <summary>Blocco HTML «Proposta di focus» (checkbox) in coda allo scambio AI.</summary>
        public string? HtmlFocusProposta { get; set; }
        /// <summary>Conferma continuazione: elenco puntato delle aree già scelte (sostituisce la proposta).</summary>
        public string? HtmlFocusConferma { get; set; }
    }

    public sealed class VoceChipAllegato
    {
        public string Nome { get; set; } = "";
        public string Percorso { get; set; } = "";
    }

    /// <summary>Descrive una correzione e indica se la scheda è dedicata al recupero.</summary>
    public sealed class VocePatchApplicata
    {
        public string IdTransazione { get; set; } = "";
        public IReadOnlyList<string> File { get; set; } = Array.Empty<string>();
        public string Stato { get; set; } = "";
        public bool Recupero { get; set; }
    }

    /// <summary>Voce dell'elenco file suggeriti per il contesto, con checkbox per allegarli.</summary>
    public sealed class VoceFileSuggerito
    {
        public string Nome { get; set; } = "";
        public string Percorso { get; set; } = "";
        public bool Selezionato { get; set; }
    }

    /// <summary>Elenco dei file suggeriti per il contesto, mostrato sotto la risposta con checkbox.</summary>
    public sealed class RigaElencoFileContesto
    {
        public List<VoceFileSuggerito> Voci { get; set; } = new List<VoceFileSuggerito>();
    }

    public static string DocumentoVuoto() =>
        Avvolgi("<p class=\"cmai-empty\">Nessuno scambio in conversazione.</p>");

    /// <summary>
    /// Documento conversazione con tutti gli scambi (vista intera stile Cursor).
    /// Ogni domanda ha segnaposto id=cmai-{id}; solo l'ultimo scambio ha id=ai-body per lo stream.
    /// </summary>
    public static string DocumentoConversazione(IReadOnlyList<VoceScambioHtml> scambi)
    {
        if (scambi == null || scambi.Count == 0)
            return DocumentoVuoto();
        var sb = new StringBuilder();
        for (var i = 0; i < scambi.Count; i++)
        {
            var s = scambi[i];
            if (s == null)
                continue;
            var ultimo = i == scambi.Count - 1;
            AppendiScambio(sb, s, ultimo);
        }
        return Avvolgi(sb.ToString());
    }

    /// <summary>
    /// Fallback: imposta HTML pieno su #ai-body (solo finalize / errori).
    /// Lo stream live usa PostWebMessage stream_delta / stream_step.
    /// </summary>
    public static string ScriptImpostaHtmlStream(string? htmlFormattato, bool scrollInFondo)
    {
        var json = JsonSerializer.Serialize(htmlFormattato ?? "");
        var scroll = scrollInFondo ? ScriptScrollVicinoFondo() : "";
        return "(function(){var el=document.getElementById('ai-body');if(!el)return;"
               + "if(window.cmaiStreamCommit)window.cmaiStreamCommit();"
               + "if(window.cmaiStreamReset)window.cmaiStreamReset();"
               + "el.innerHTML=" + json + ";"
               + scroll + "})();";
    }

    /// <summary>Delta testo da accodare (non il buffer intero).</summary>
    public static string JsonMessaggioStreamDelta(string? pezzo, bool scrollSeVicinoFondo)
    {
        return JsonSerializer.Serialize(new
        {
            t = "stream_delta",
            d = pezzo ?? "",
            scroll = scrollSeVicinoFondo
        });
    }

    /// <summary>Step processo grigio: un bullet accodato alla lista live.</summary>
    public static string JsonMessaggioStreamStep(string? testo, bool scrollSeVicinoFondo = true)
    {
        return JsonSerializer.Serialize(new
        {
            t = "stream_step",
            text = testo ?? "",
            scroll = scrollSeVicinoFondo
        });
    }

    /// <summary>
    /// Soft reset mid-turn: azzera prosa/fence pendenti, non i bullet processo già in chat.
    /// (Il full wipe resta in <c>cmaiStreamReset</c> usato da finalize / HTML pieno.)
    /// </summary>
    public static string JsonMessaggioStreamReset()
    {
        return JsonSerializer.Serialize(new { t = "stream_reset" });
    }

    /// <summary>Compat: messaggio cumulativo (legacy) — preferire JsonMessaggioStreamDelta.</summary>
    public static string JsonMessaggioStream(string? testoCumulativo, bool scrollSeVicinoFondo)
        => JsonMessaggioStreamDelta(testoCumulativo, scrollSeVicinoFondo);

    /// <summary>Compat: testo grezzo → HTML documento, poi ScriptImpostaHtmlStream.</summary>
    public static string ScriptImpostaTestoStream(string? testo, int lenGiaApplicato, bool scrollInFondo)
    {
        // lenGiaApplicato ignorato: con HTML formattato serve sempre il replace intero.
        var html = string.IsNullOrWhiteSpace(testo)
            ? ""
            : FormatoRispostaDocumento.InHtmlDocumento(testo);
        return ScriptImpostaHtmlStream(html, scrollInFondo);
    }

    /// <summary>
    /// Finalizza solo il blocco AI corrente (#ai-body): nessun rebuild del transcript.
    /// <paramref name="aggiornaCorpo"/>=false: solo coda (alert/focus), corpo stream già ok.
    /// </summary>
    public static string ScriptFinalizzaScambioAi(string htmlCorpoAi, string htmlCodaBlocco, bool aggiornaCorpo = true)
    {
        var corpoJson = JsonSerializer.Serialize(htmlCorpoAi ?? "");
        var codaJson = JsonSerializer.Serialize(htmlCodaBlocco ?? "");
        var setCorpo = aggiornaCorpo ? "body.innerHTML=" + corpoJson + ";" : "";
        return "(function(){var body=document.getElementById('ai-body');if(!body||!body.parentNode)return false;"
               + "if(window.cmaiStreamCommit)window.cmaiStreamCommit();"
               + "if(window.cmaiStreamReset)window.cmaiStreamReset();"
               + setCorpo
               + "body.removeAttribute('id');"
               + "var parent=body.parentNode;var n=body.nextSibling;"
               + "while(n){var nx=n.nextSibling;parent.removeChild(n);n=nx;}"
               + "var coda=" + codaJson + ";if(coda){var w=document.createElement('div');w.innerHTML=coda;"
               + "while(w.firstChild)parent.appendChild(w.firstChild);}"
               + ScriptScrollVicinoFondo()
               + "return true;})();";
    }

    /// <summary>
    /// HTML coda dopo #ai-body. Ordine fisso:
    /// (eventuale elenco legacy) → Alert Backup → Conferma (sempre ultima se presente).
    /// </summary>
    public static string CostruisciHtmlCodaScambio(VoceScambioHtml s)
    {
        if (s == null)
            return "";
        var sb = new StringBuilder();
        AppendiCodaScambioOrdinata(sb, s);
        return sb.ToString();
    }

    /// <summary>
    /// 1) troncamento / patch già applicate
    /// 2) File suggeriti
    /// 3) Alert Backup
    /// 4) Focus (se c’è)
    /// </summary>
    private static void AppendiCodaScambioOrdinata(StringBuilder sb, VoceScambioHtml s)
    {
        if (sb == null || s == null)
            return;
        AppendiAvvisoTroncamento(sb, s);
        if (s.PatchApplicate != null && s.PatchApplicate.Count > 0)
            AppendiPatchApplicate(sb, s.PatchApplicate);
        if (s.ElencoFile != null)
            AppendiElencoFileContesto(sb, s.ElencoFile);
        AppendiAvvisoBackup(sb, s);
        AppendiAvvisoConfermaPatch(sb, s);
        if (!string.IsNullOrWhiteSpace(s.HtmlFocusConferma))
            AppendiFocusProposta(sb, s.HtmlFocusConferma);
        else
            AppendiFocusProposta(sb, s.HtmlFocusProposta);
    }

    private static void AppendiFocusProposta(StringBuilder sb, string? htmlFocus)
    {
        if (sb == null || string.IsNullOrWhiteSpace(htmlFocus))
            return;
        sb.Append(htmlFocus);
    }

    /// <summary>
    /// Continuazione focus: sostituisce la proposta con la conferma (elenco scelte)
    /// e appende solo il blocco AI per lo stream — nessuna nuova card domanda.
    /// </summary>
    public static string ScriptAppendiContinuazioneFocus(string idScambio, string htmlConferma)
    {
        var idJson = JsonSerializer.Serialize(idScambio ?? "");
        var confJson = JsonSerializer.Serialize(htmlConferma ?? "");
        var prog = PreferenzeHostStore.CaricaLivelloOutputChat() == ChatOutputLevel.Programmatore;
        return "(function(){"
               + "document.body.classList.toggle('cmai-profilo-programmatore'," + (prog ? "true" : "false") + ");"
               + "var wrap=document.querySelector('.cmai-wrap');if(!wrap)return false;"
               + "var empty=wrap.querySelector('.cmai-empty');if(empty)empty.remove();"
               + "var olds=wrap.querySelectorAll('#ai-body');"
               + "for(var i=0;i<olds.length;i++){olds[i].removeAttribute('id');}"
               // Continuazione focus: non scrivere «(annullato)» sullo stream precedente (forviante).
               + "var streamTarget=wrap.querySelector('pre.cmai-stream');"
               + "if(streamTarget){var st=(streamTarget.textContent||'').trim();"
               + "if(!st||st==='···'||st==='(annullato)'){streamTarget.textContent='';streamTarget.className='cmai-stream';}}"
               + "var conf=" + confJson + ";"
               + "var proposta=wrap.querySelector('.cmai-focus-proposta');"
               + "if(proposta){"
               + "var w=document.createElement('div');w.innerHTML=conf;"
               + "var node=w.firstChild;if(node)proposta.parentNode.replaceChild(node,proposta);"
               + "}else if(conf){"
               + "var holder=document.createElement('div');holder.innerHTML=conf;"
               + "while(holder.firstChild)wrap.appendChild(holder.firstChild);"
               + "}"
               + "var id=" + idJson + ";"
               + "var block=document.createElement('div');block.className='cmai-block';"
               + "block.setAttribute('data-focus-cont',id||'');"
               + "block.innerHTML='<div id=\"ai-trace\" class=\"cmai-trace\" style=\"display:none\"></div>"
               + "<div id=\"ai-body\" class=\"cmai-ai\"></div>';"
               + "wrap.appendChild(block);"
               + "if(window.cmaiStreamReset)window.cmaiStreamReset();"
               + "if(window.cmaiStreamEnsure)window.cmaiStreamEnsure();"
               + ScriptScrollInFondoCorpo()
               + "return true;})();";
    }

    private static void AppendiAvvisoTroncamento(StringBuilder sb, VoceScambioHtml s)
    {
        if (s == null || !s.Troncata || string.IsNullOrWhiteSpace(s.AvvisoTroncamento))
            return;
        sb.Append("<div class=\"cmai-alert\" role=\"alert\">")
            .Append(WebUtility.HtmlEncode(s.AvvisoTroncamento))
            .Append("</div>");
    }

    private static void AppendiAvvisoBackup(StringBuilder sb, VoceScambioHtml s)
    {
        if (s == null || string.IsNullOrWhiteSpace(s.AvvisoBackup))
            return;
        sb.Append("<div class=\"cmai-alert-backup\" role=\"alert\">")
            .Append(WebUtility.HtmlEncode(s.AvvisoBackup))
            .Append("</div>");
    }

    private static void AppendiAvvisoConfermaPatch(StringBuilder sb, VoceScambioHtml s)
    {
        if (s == null || string.IsNullOrWhiteSpace(s.AvvisoConfermaPatch))
            return;
        // Marker legacy → testo utente; se già HTML focus conferma, non duplicare.
        if (!string.IsNullOrWhiteSpace(s.HtmlFocusConferma))
            return;
        var testo = string.Equals(
                s.AvvisoConfermaPatch,
                SessioneModoChat.MessaggioRichiestaConfermaPatch,
                StringComparison.Ordinal)
            ? "Conferma le modifiche proposte (pulsante Conferma o «Va bene così?» / sì / ok)."
            : s.AvvisoConfermaPatch!;
        sb.Append("<div class=\"cmai-alert-conferma\" role=\"alert\">")
            .Append("<div class=\"cmai-conferma-titolo\">Conferma richiesta</div>")
            .Append(WebUtility.HtmlEncode(testo))
            .Append("</div>");
    }

    /// <summary>Prepara lo stream e mostra una bolla utente solo se ha contenuto.</summary>
    public static string ScriptAppendiScambioVuoto(
        string idUser, string testoUser, IReadOnlyList<string>? allegatiModuli = null, bool markerContinua = false)
    {
        var idJson = JsonSerializer.Serialize(idUser ?? "");
        var testoJson = JsonSerializer.Serialize(testoUser ?? "");
        var chips = JsonSerializer.Serialize(ChipsDaPercorsi(allegatiModuli));
        var prog = PreferenzeHostStore.CaricaLivelloOutputChat() == ChatOutputLevel.Programmatore;
        var isCont = markerContinua
                     || string.Equals((testoUser ?? "").Trim(), "Continua", StringComparison.OrdinalIgnoreCase);
        return "(function(){"
               + "document.body.classList.toggle('cmai-profilo-programmatore'," + (prog ? "true" : "false") + ");"
               + "var wrap=document.querySelector('.cmai-wrap');if(!wrap)return false;"
               + "var empty=wrap.querySelector('.cmai-empty');if(empty)empty.remove();"
               + "var olds=wrap.querySelectorAll('#ai-body');"
               + "for(var i=0;i<olds.length;i++){olds[i].removeAttribute('id');}"
               + "var streamTarget=wrap.querySelector('pre.cmai-stream');"
               + "if(streamTarget){streamTarget.textContent='(annullato)';streamTarget.className='cmai-stream';}"
               + "var id=" + idJson + ";var testo=" + testoJson + ";var chips=" + chips + ";"
               + "var isCont=" + (isCont ? "true" : "false") + ";"
               + "var haBolla=!!testo.trim()||(!isCont&&chips.length>0);"
               + "var block=document.createElement('div');block.className='cmai-block';"
               + "if(haBolla){"
               + "var card=document.createElement('div');card.className='cmai-card'+(isCont?' cmai-card-continua':'');card.id='cmai-'+id;"
               + "var body=document.createElement('div');body.className='cmai-card-body';"
               + "if(!isCont&&chips&&chips.length){var att=document.createElement('div');att.className='cmai-attachments';"
               + "for(var c=0;c<chips.length;c++){var sp=document.createElement('span');sp.className='cmai-attach-chip';"
               + "sp.title=chips[c].Percorso||'';sp.textContent=chips[c].Nome||'';att.appendChild(sp);}"
               + "body.appendChild(att);}"
               + "if(testo.trim()){var user=document.createElement('div');user.className='cmai-user'+(isCont?' cmai-user-continua':'');user.textContent=testo;body.appendChild(user);}"
               + "card.appendChild(body);wrap.appendChild(card);}else{block.id='cmai-'+id;}"
               + "block.innerHTML='<div id=\"ai-trace\" class=\"cmai-trace\" style=\"display:none\"></div>"
               + "<div id=\"ai-body\" class=\"cmai-ai\"></div>';"
               + "wrap.appendChild(block);"
               + "if(window.cmaiStreamReset)window.cmaiStreamReset();"
               + "if(window.cmaiStreamEnsure)window.cmaiStreamEnsure();"
               + ScriptScrollVicinoFondo()
               + "return true;})();";
    }

    public static string ScriptImpostaProfiloProgrammatore(bool attivo) =>
        "(function(){document.body.classList.toggle('cmai-profilo-programmatore',"
        + (attivo ? "true" : "false") + ");})();";

    static List<VoceChipAllegato> ChipsDaPercorsi(IReadOnlyList<string>? percorsi)
    {
        var list = new List<VoceChipAllegato>();
        if (percorsi == null) return list;
        var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in percorsi)
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            string full;
            try { full = Path.GetFullPath(p); }
            catch { full = p.Trim(); }
            if (!visti.Add(full)) continue;
            list.Add(new VoceChipAllegato
            {
                Nome = Path.GetFileName(full.TrimEnd('\\', '/')) ?? full,
                Percorso = full
            });
        }
        return list;
    }

    /// <summary>Mostra la traccia dei passi di analisi (spinner sul passo attivo, spunta sui completati).</summary>
    public static string ScriptImpostaTraccia(IReadOnlyList<string> passi)
    {
        var json = JsonSerializer.Serialize(passi ?? new List<string>());
        return "(function(){var el=document.getElementById('ai-trace');if(!el)return;"
               + "var passi=" + json + ";"
               + "el.innerHTML='';el.style.display=passi.length?'block':'none';"
               + "for(var i=0;i<passi.length;i++){"
               + "var d=document.createElement('div');"
               + "d.className='cmai-trace-step'+(i===passi.length-1?' cmai-trace-attivo':' cmai-trace-fatto');"
               + "d.textContent=passi[i];el.appendChild(d);}"
               + "})();";
    }

    /// <summary>Nasconde la traccia (legacy; preferire <see cref="ScriptCompletaTraccia"/>).</summary>
    public static string ScriptNascondiTraccia() => ScriptCompletaTraccia();

    /// <summary>
    /// Lascia la traccia in chat in grigio chiaro (tutti i passi «fatti»), senza cancellarla.
    /// </summary>
    public static string ScriptCompletaTraccia() =>
        "(function(){var el=document.getElementById('ai-trace');if(!el)return;"
        + "if(!el.innerHTML||!el.innerHTML.trim()){el.style.display='none';return;}"
        + "el.style.display='block';"
        + "el.classList.add('cmai-trace-completa');"
        + "var steps=el.querySelectorAll('.cmai-trace-step');"
        + "for(var i=0;i<steps.length;i++){"
        + "steps[i].className='cmai-trace-step cmai-trace-fatto';}"
        + "})();";

    /// <summary>Corpo JS (senza IIFE) per restare in fondo: doppio pass per layout che cresce.</summary>
    public static string ScriptScrollInFondoCorpo() =>
        "window.scrollTo(0,Math.max(document.body.scrollHeight,document.documentElement.scrollHeight));"
        + "requestAnimationFrame(function(){"
        + "window.scrollTo(0,Math.max(document.body.scrollHeight,document.documentElement.scrollHeight));"
        + "});";

    /// <summary>Scroll solo se l’utente è già vicino al fondo (niente salti mentre legge sopra).</summary>
    public static string ScriptScrollVicinoFondo() =>
        "(function(){"
        + "var doc=document.documentElement,body=document.body;"
        + "var max=Math.max(body.scrollHeight,doc.scrollHeight);"
        + "var view=window.innerHeight||doc.clientHeight||0;"
        + "var top=window.pageYOffset||doc.scrollTop||body.scrollTop||0;"
        + "if(max-(top+view)<120){" + ScriptScrollInFondoCorpo() + "}"
        + "})();";

    public static string ScriptScrollInFondo() =>
        "(function(){" + ScriptScrollInFondoCorpo() + "})();";

    public static string ScriptScrollASegnaposto(string idUser)
    {
        var idJson = JsonSerializer.Serialize(idUser ?? "");
        return "(function(){"
               + "var id=" + idJson + ";"
               + "var el=document.getElementById('cmai-'+id);"
               + "if(el){el.scrollIntoView({behavior:'smooth',block:'start'});return true;}"
               + "return false;})();";
    }

    /// <summary>
    /// Inizio: card domanda (#cmai-{id}). Fine: solo il blocco AI di quello scambio
    /// (#cmai-{id}-ai oppure #ai-body se è il nextSibling di quella card).
    /// </summary>
    public static string ScriptScrollRispostaAttiva(string idUser, bool allInizio)
    {
        var idJson = JsonSerializer.Serialize(idUser ?? "");
        if (allInizio)
        {
            return "(function(){"
                   + "var id=" + idJson + ";"
                   + "var el=document.getElementById('cmai-'+id);"
                   + "if(el){el.scrollIntoView({behavior:'smooth',block:'start'});return true;}"
                   + "return false;})();";
        }

        return "(function(){"
               + "var id=" + idJson + ";"
               + "var el=document.getElementById('cmai-'+id+'-ai');"
               + "if(!el){var card=document.getElementById('cmai-'+id);"
               + "if(card){var blk=card.nextElementSibling;"
               + "if(blk&&blk.classList&&blk.classList.contains('cmai-block')){"
               + "var body=document.getElementById('ai-body');"
               + "if(body&&blk.contains(body))el=body;"
               + "else el=blk.querySelector('.cmai-ai')||blk;}}}"
               + "if(el){el.scrollIntoView({behavior:'smooth',block:'end'});return true;}"
               + "return false;})();";
    }

    /// <summary>Percorso del transcript.html già usato dalla WebView chat.</summary>
    public static string PercorsoTranscript() =>
        Path.Combine(AppPaths.WebView2UserDataFolder, NomeFileTranscript);

    /// <summary>Scrive l'HTML su disco (cartella WebView2) e restituisce il percorso assoluto.</summary>
    public static string ScriviTranscriptSuDisco(string html)
    {
        Directory.CreateDirectory(AppPaths.WebView2UserDataFolder);
        var path = PercorsoTranscript();
        File.WriteAllText(path, html ?? DocumentoVuoto(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    /// <summary>File univoco (fallback Navigate se NavigateToString non è disponibile).</summary>
    public static string ScriviTranscriptUnicoSuDisco(string html)
    {
        Directory.CreateDirectory(AppPaths.WebView2UserDataFolder);
        var nome = "transcript-" + DateTime.UtcNow.Ticks + ".html";
        var path = Path.Combine(AppPaths.WebView2UserDataFolder, nome);
        File.WriteAllText(path, html ?? DocumentoVuoto(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    /// <summary>Renderizza una bolla utente solo quando contiene testo o allegati.</summary>
    private static void AppendiScambio(StringBuilder sb, VoceScambioHtml s, bool ultimoAiStream)
    {
        if (!string.IsNullOrWhiteSpace(s.NotaBackupEseguito))
        {
            AppendiNotaBackupEseguito(sb, s.IdUser, s.NotaBackupEseguito);
            return;
        }

        var id = s.IdUser ?? "";
        var continua = s.MarkerContinua
                       || string.Equals((s.TestoUser ?? "").Trim(), "Continua", StringComparison.OrdinalIgnoreCase);
        var haTestoUtente = !string.IsNullOrWhiteSpace(s.TestoUser);
        var haAllegati = !continua && s.AllegatiModuli?.Any(p => !string.IsNullOrWhiteSpace(p)) == true;
        var haBollaUtente = haTestoUtente || haAllegati;
        if (haBollaUtente)
        {
            sb.Append("<div class=\"cmai-card").Append(continua ? " cmai-card-continua" : "").Append("\" id=\"cmai-")
                .Append(WebUtility.HtmlEncode(id)).Append("\"><div class=\"cmai-card-body\">");
            if (haAllegati)
                AppendiChipAllegati(sb, s.AllegatiModuli);
            if (haTestoUtente)
                sb.Append("<div class=\"cmai-user").Append(continua ? " cmai-user-continua" : "").Append("\">")
                    .Append(WebUtility.HtmlEncode(s.TestoUser)).Append("</div>");
            sb.Append("</div></div>");
        }

        var idAiAttr = ultimoAiStream
            ? "id=\"ai-body\""
            : "id=\"cmai-" + WebUtility.HtmlEncode(id) + "-ai\"";
        sb.Append("<div class=\"cmai-block\"");
        if (!haBollaUtente)
            sb.Append(" id=\"cmai-").Append(WebUtility.HtmlEncode(id)).Append('"');
        sb.Append('>');
        if (ultimoAiStream)
            sb.Append("<div id=\"ai-trace\" class=\"cmai-trace\" style=\"display:none\"></div>");
        sb.Append("<div ").Append(idAiAttr).Append(" class=\"cmai-ai\">");
        if (s.AiFormattato)
            sb.Append(FormatoRispostaDocumento.InHtmlDocumento(s.TestoAi));
        else if (!string.IsNullOrWhiteSpace(s.TestoAi) || ultimoAiStream && haBollaUtente)
            sb.Append("<pre class=\"cmai-stream\">").Append(WebUtility.HtmlEncode(s.TestoAi ?? "")).Append("</pre>");
        sb.Append("</div>");
        AppendiCodaScambioOrdinata(sb, s);
        sb.Append("</div>");
    }

    private static void AppendiNotaBackupEseguito(StringBuilder sb, string? id, string testo)
    {
        var idAttr = string.IsNullOrWhiteSpace(id) ? "" : " id=\"cmai-" + WebUtility.HtmlEncode(id) + "\"";
        sb.Append("<div class=\"cmai-alert-backup\" role=\"status\"").Append(idAttr).Append(">")
            .Append(WebUtility.HtmlEncode(testo ?? ""))
            .Append("</div>");
    }

    /// <summary>Mostra una scheda con stato, file e azioni disponibili per la correzione.</summary>
    private static void AppendiPatchApplicate(StringBuilder sb, List<VocePatchApplicata> voci)
    {
        foreach (var v in voci ?? new List<VocePatchApplicata>())
        {
            if (v == null || string.IsNullOrWhiteSpace(v.IdTransazione))
                continue;
            sb.Append("<div class=\"cmai-patch-applicata\" data-patch-id=\"")
                .Append(WebUtility.HtmlEncode(v.IdTransazione)).Append("\">");
            sb.Append("<div class=\"cmai-patch-applicata-corpo\">");
            var titolo = v.Stato switch
            {
                "Ripristinata" => "Correzione ripristinata",
                _ when v.Recupero => "Correzione precedente in sospeso",
                "Applicata" or "Test superato" => "Correzione applicata (un’unica transazione)",
                _ => "Correzione da ripristinare"
            };
            sb.Append("<div class=\"cmai-patch-applicata-titolo\">").Append(titolo).Append("</div>");
            sb.Append("<div class=\"cmai-muted\">")
                .Append(WebUtility.HtmlEncode(string.Join(" · ", v.File ?? Array.Empty<string>())))
                .Append("</div>");
            sb.Append("</div>");
            if (!v.Recupero && v.Stato is ("Applicata" or "Test superato"))
            {
                sb.Append("<button type=\"button\" class=\"cmai-btn-ripristina\" "
                          + "onclick=\"cmaiTestPatch(")
                    .Append(WebUtility.HtmlEncode(JsonSerializer.Serialize(v.IdTransazione)))
                    .Append(")\" title=\"Compila e avvia il progetto nell'ambiente di test configurato\">Compila ed esegui test</button>");
            }
            var stato = string.Equals(v.Stato, "Ripristinata", StringComparison.OrdinalIgnoreCase)
                ? "Correzione già ripristinata"
                : "Ripristina questa correzione";
            if (!string.Equals(v.Stato, "Ripristinata", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append("<button type=\"button\" class=\"cmai-btn-ripristina\" "
                          + "onclick=\"cmaiRipristinaPatch(")
                    .Append(WebUtility.HtmlEncode(JsonSerializer.Serialize(v.IdTransazione)))
                    .Append(")\">").Append(stato).Append("</button>");
            }
            sb.Append("</div>");
        }
    }

    /// <summary>Dopo applicazione: inserisce i riquadri verdino sotto #ai-body (o ultimo blocco AI).</summary>
    public static string ScriptInserisciPatchApplicate(IReadOnlyList<VocePatchApplicata> voci)
    {
        if (voci == null || voci.Count == 0)
            return "(function(){})();";
        var html = new StringBuilder();
        AppendiPatchApplicate(html, voci.ToList());
        var json = JsonSerializer.Serialize(html.ToString());
        return "(function(){"
               + "var host=document.getElementById('ai-body');"
               + "if(!host){var blocks=document.querySelectorAll('.cmai-block');"
               + "if(blocks.length)host=blocks[blocks.length-1].querySelector('.cmai-ai');}"
               + "if(!host||!host.parentNode)return;"
               + "var parent=host.parentNode;var ref=host.nextSibling;"
               + "var wrap=document.createElement('div');wrap.innerHTML=" + json + ";"
               + "while(wrap.firstChild){parent.insertBefore(wrap.firstChild,ref);}"
               + "var props=document.querySelectorAll('pre.cmai-patch-proposta');"
               + "for(var i=0;i<props.length;i++){props[i].classList.add('cmai-patch-proposta-fatta');}"
               + ScriptScrollInFondoCorpo()
               + "})();";
    }

    private static void AppendiElencoFileContesto(StringBuilder sb, RigaElencoFileContesto c)
    {
        sb.Append("<div class=\"cmai-file-elenco\" role=\"group\">");
        sb.Append("<div class=\"cmai-file-elenco-testo\">File suggeriti "
                  + "(spunta per allegarli alla prossima domanda):</div>");
        sb.Append("<div class=\"cmai-file-elenco-azioni\"><button type=\"button\" class=\"cmai-btn-accetta\" "
                  + "onclick=\"cmaiAccettaTuttiContesto(this)\">Allega tutti alla domanda</button></div>");
        sb.Append("<ul class=\"cmai-file-elenco-lista\">");
        var vistiPath = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var vistiNome = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in c.Voci ?? new List<VoceFileSuggerito>())
        {
            if (v == null || string.IsNullOrWhiteSpace(v.Percorso))
                continue;
            string full;
            try { full = Path.GetFullPath(v.Percorso); }
            catch { full = v.Percorso; }
            if (!vistiPath.Add(full))
                continue;
            var nome = string.IsNullOrWhiteSpace(v.Nome) ? Path.GetFileName(full) : v.Nome;
            if (!string.IsNullOrWhiteSpace(nome) && !vistiNome.Add(nome!))
                continue;
            var relOPath = (v.Percorso ?? full).Replace('\\', '/');
            var href = PrefissoFile + Uri.EscapeDataString(relOPath);
            sb.Append("<li class=\"cmai-file-row\"><label><input type=\"checkbox\" class=\"cmai-file-check\" data-path=\"")
                .Append(WebUtility.HtmlEncode(full))
                .Append("\"")
                .Append(v.Selezionato ? " checked" : "")
                .Append(" onchange=\"cmaiSetContesto(this)\"> ")
                .Append("<a class=\"cmai-file-link\" href=\"")
                .Append(WebUtility.HtmlEncode(href))
                .Append("\" onclick=\"event.stopPropagation()\">")
                .Append(WebUtility.HtmlEncode(nome ?? ""))
                .Append("</a>")
                .Append("</label></li>");
        }
        sb.Append("</ul></div>");
    }

    private static void AppendiChipAllegati(StringBuilder sb, IReadOnlyList<string>? percorsi)
    {
        var chips = ChipsDaPercorsi(percorsi);
        if (chips.Count == 0)
            return;
        sb.Append("<div class=\"cmai-attachments\">");
        foreach (var c in chips)
        {
            sb.Append("<span class=\"cmai-attach-chip\" title=\"")
                .Append(WebUtility.HtmlEncode(c.Percorso ?? ""))
                .Append("\">")
                .Append(WebUtility.HtmlEncode(c.Nome ?? ""))
                .Append("</span>");
        }
        sb.Append("</div>");
    }

    private static string Avvolgi(string corpo)
    {
        var css = CaricaChatCss();
        var prog = PreferenzeHostStore.CaricaLivelloOutputChat() == ChatOutputLevel.Programmatore;
        var sb = new StringBuilder(css.Length + corpo.Length + 800);
        sb.Append("<!DOCTYPE html><html lang=\"it\"><head><meta charset=\"utf-8\"/>");
        sb.Append("<meta http-equiv=\"X-UA-Compatible\" content=\"IE=edge\"/>");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"/>");
        sb.Append("<style>").Append(css).Append("</style>");
        sb.Append("</head><body");
        if (prog)
            sb.Append(" class=\"cmai-profilo-programmatore\"");
        sb.Append(">");
        sb.Append("<div class=\"cmai-wrap\">").Append(corpo).Append("</div>");
        sb.Append("<script>")
            .Append(ScriptContestoCheckbox())
            .Append(ScriptAnteprimaGrafo())
            .Append(ScriptStreamRuntime())
            .Append("</script>");
        sb.Append("</body></html>");
        return sb.ToString();
    }

    /// <summary>
    /// Runtime stream: delta → append; commit a paragrafo (\n\n) o fence chiuso; scambi chiusi intatti.
    /// </summary>
    private static string ScriptStreamRuntime()
    {
        return "window.cmaiStream=window.cmaiStream||{pend:'',inFence:false,fenceBuf:'',fenceLang:'',scroll:true,raf:0};"
               + "window.cmaiStreamEsc=function(s){return String(s||'').replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/\"/g,'&quot;');};"
               + "window.cmaiStreamInline=function(s){"
               + "var t=window.cmaiStreamEsc(s);"
               + "t=t.replace(/`([^`]+)`/g,'<code>$1</code>');"
               + "t=t.replace(/\\*\\*([^*]+)\\*\\*/g,'<strong>$1</strong>');"
               + "return t;};"
               + "window.cmaiStreamEnsure=function(){"
               + "var el=document.getElementById('ai-body');if(!el)return null;"
               + "if(!el.querySelector('#cmai-stream-live')){"
               + "el.innerHTML='<div id=\"cmai-stream-live\" class=\"cmai-stream-live\">"
               + "<section id=\"cmai-processo-live\" class=\"cmai-processo\" style=\"display:none\" aria-label=\"Processo\">"
               + "<ul id=\"cmai-tool-list-live\" class=\"cmai-tool-list\"></ul></section>"
               + "<div id=\"cmai-prosa-live\"></div>"
               + "<div id=\"cmai-fence-wait\" class=\"cmai-stream-fence-wait\" style=\"display:none\" aria-live=\"polite\">Diagramma…</div>"
               + "<pre id=\"cmai-fence-live\" class=\"cmai-code\" style=\"display:none\"><code></code></pre>"
               + "<div id=\"cmai-tail-live\" class=\"cmai-stream-tail\"></div>"
               + "</div>';}"
               + "return el;};"
               + "window.cmaiStreamSetFenceWait=function(on){"
               + "var w=document.getElementById('cmai-fence-wait');if(!w)return;"
               + "w.style.display=on?'block':'none';};"
               + "window.cmaiStreamReset=function(){"
               + "var S=window.cmaiStream;S.pend='';S.inFence=false;S.fenceBuf='';S.fenceLang='';S.dirty=false;"
               + "if(S.raf){cancelAnimationFrame(S.raf);}S.raf=0;"
               + "var el=document.getElementById('ai-body');"
               + "if(el){var live=el.querySelector('#cmai-stream-live');if(live)live.remove();}"
               + "};"
               // Soft reset mid-turn: azzera solo prosa/fence; i bullet processo già inviati restano.
               + "window.cmaiStreamResetProsa=function(){"
               + "var S=window.cmaiStream;S.pend='';S.inFence=false;S.fenceBuf='';S.fenceLang='';S.dirty=false;"
               + "if(S.raf){cancelAnimationFrame(S.raf);}S.raf=0;"
               + "var prosa=document.getElementById('cmai-prosa-live');if(prosa)prosa.innerHTML='';"
               + "var fence=document.getElementById('cmai-fence-live');"
               + "if(fence){var code=fence.querySelector('code');if(code)code.textContent='';fence.style.display='none';}"
               + "var tail=document.getElementById('cmai-tail-live');"
               + "if(tail){tail.textContent='';tail.style.display='none';}"
               + "window.cmaiStreamSetFenceWait(false);"
               + "};"
               + "window.cmaiStreamAppendStep=function(testo){"
               + "var t=String(testo||'').replace(/^\\s+|\\s+$/g,'');if(!t)return;"
               + "window.cmaiStreamEnsure();"
               + "var sec=document.getElementById('cmai-processo-live');"
               + "var ul=document.getElementById('cmai-tool-list-live');if(!sec||!ul)return;"
               + "var existing=ul.querySelectorAll('li');"
               + "for(var i=0;i<existing.length;i++){if((existing[i].textContent||'')===t)return;}"
               + "sec.style.display='';"
               + "var li=document.createElement('li');"
               + "li.className='cmai-tool cmai-stream-step';li.setAttribute('role','status');"
               + "li.textContent=t;ul.appendChild(li);};"
               + "window.cmaiStreamAppendParagraph=function(prosa,piece){"
               + "if(piece==null||!prosa)return;"
               + "var text=String(piece).replace(/^\\n+|\\n+$/g,'');"
               + "if(!text)return;"
               + "var lines=text.split('\\n');"
               + "var trim0=(lines[0]||'').replace(/^\\s+/,'');"
               + "if(lines.length===1){"
               + "if(/^###\\s/.test(trim0)){var h3=document.createElement('h3');h3.innerHTML=window.cmaiStreamInline(trim0.substring(4));prosa.appendChild(h3);return;}"
               + "if(/^##\\s/.test(trim0)){var h2=document.createElement('h2');h2.innerHTML=window.cmaiStreamInline(trim0.substring(3));prosa.appendChild(h2);return;}"
               + "if(/^#\\s/.test(trim0)){var h1=document.createElement('h2');h1.innerHTML=window.cmaiStreamInline(trim0.substring(2));prosa.appendChild(h1);return;}"
               + "if(/^[-*]\\s/.test(trim0)){var one=document.createElement('div');one.className='cmai-stream-li';"
               + "one.innerHTML='• '+window.cmaiStreamInline(trim0.substring(2));prosa.appendChild(one);return;}"
               + "}"
               + "var allLi=lines.length>0;"
               + "for(var i=0;i<lines.length;i++){var t=(lines[i]||'').replace(/^\\s+/,'');"
               + "if(!t||!(/^[-*]\\s/.test(t))){allLi=false;break;}}"
               + "if(allLi){for(var j=0;j<lines.length;j++){var tj=(lines[j]||'').replace(/^\\s+/,'');"
               + "var li=document.createElement('div');li.className='cmai-stream-li';"
               + "li.innerHTML='• '+window.cmaiStreamInline(tj.substring(2));prosa.appendChild(li);}return;}"
               + "var p=document.createElement('p');p.className='cmai-stream-p';"
               + "var html='';"
               + "for(var k=0;k<lines.length;k++){"
               + "if(k>0)html+='<br>';"
               + "html+=window.cmaiStreamInline(lines[k]);}"
               + "p.innerHTML=html;prosa.appendChild(p);};"
               + "window.cmaiStreamSealFence=function(prosa){"
               + "var S=window.cmaiStream;"
               + "window.cmaiStreamSetFenceWait(false);"
               + "var fence=document.getElementById('cmai-fence-live');if(!fence||!prosa)return;"
               + "var code=fence.querySelector('code');"
               + "if(code&&S.fenceBuf){code.textContent=S.fenceBuf;}"
               + "var has=code&&(code.textContent||'').length>0;"
               + "fence.removeAttribute('id');"
               + "if(has){fence.style.display='block';prosa.appendChild(fence);}"
               + "else if(fence.parentNode)fence.parentNode.removeChild(fence);"
               + "var live=document.getElementById('cmai-stream-live');"
               + "var wait=document.getElementById('cmai-fence-wait');"
               + "var tail=document.getElementById('cmai-tail-live');"
               + "if(!live)return;"
               + "var neu=document.createElement('pre');neu.id='cmai-fence-live';neu.className='cmai-code';"
               + "neu.style.display='none';neu.innerHTML='<code></code>';"
               + "var before=wait||tail;if(before)live.insertBefore(neu,before);else live.appendChild(neu);"
               + "S.inFence=false;S.fenceBuf='';S.fenceLang='';};"
               + "window.cmaiStreamFlushPend=function(){"
               + "var S=window.cmaiStream;var pend=S.pend||'';"
               + "window.cmaiStreamEnsure();"
               + "var prosa=document.getElementById('cmai-prosa-live');"
               + "var fence=document.getElementById('cmai-fence-live');"
               + "var fenceCode=fence?fence.querySelector('code'):null;"
               + "var tail=document.getElementById('cmai-tail-live');"
               + "if(!prosa||!fence||!fenceCode||!tail)return;"
               + "pend=pend.replace(/\\r\\n/g,'\\n').replace(/\\r/g,'\\n');"
               + "while(pend.length){"
               + "if(S.inFence){"
               + "var close=pend.indexOf('\\n```');"
               + "if(close<0&&pend.indexOf('```')===0)close=0;"
               + "if(close<0){"
               + "var nl=pend.lastIndexOf('\\n');"
               + "if(nl<0)break;"
               + "S.fenceBuf=(S.fenceBuf||'')+pend.substring(0,nl+1);"
               + "pend=pend.substring(nl+1);continue;}"
               + "if(close>0)S.fenceBuf=(S.fenceBuf||'')+pend.substring(0,close);"
               + "pend=pend.substring(close===0?3:close+4);"
               + "if(pend.charAt(0)==='\\n')pend=pend.substring(1);"
               + "window.cmaiStreamSealFence(prosa);"
               + "fence=document.getElementById('cmai-fence-live');"
               + "fenceCode=fence?fence.querySelector('code'):null;"
               + "if(!fence||!fenceCode)return;continue;}"
               + "if(/^@@@TOOL\\b/i.test(pend)){"
               + "var end=pend.indexOf('\\n@@@');if(end<0)break;"
               + "var body=pend.substring(0,end).replace(/^@@@TOOL\\s*/i,'').replace(/^\\s+|\\s+$/g,'');"
               + "pend=pend.substring(end+4);if(pend.charAt(0)==='\\n')pend=pend.substring(1);"
               + "if(body)window.cmaiStreamAppendStep(body);continue;}"
               + "if(pend.indexOf('```')===0){"
               + "var rest=pend.substring(3);var eol=rest.indexOf('\\n');if(eol<0)break;"
               + "S.fenceLang=rest.substring(0,eol).replace(/^\\s+|\\s+$/g,'');"
               + "pend=rest.substring(eol+1);S.inFence=true;S.fenceBuf='';"
               + "window.cmaiStreamSetFenceWait(true);continue;}"
               + "var paraEnd=pend.indexOf('\\n\\n');"
               + "var toolPos=pend.search(/\\n@@@TOOL\\b/i);"
               + "var fencePos=pend.indexOf('\\n```');"
               + "var cut=-1;"
               + "if(paraEnd>=0)cut=paraEnd;"
               + "if(toolPos>=0&&(cut<0||toolPos<cut))cut=toolPos;"
               + "if(fencePos>=0&&(cut<0||fencePos<cut))cut=fencePos;"
               + "if(cut>=0){"
               + "if(cut>0)window.cmaiStreamAppendParagraph(prosa,pend.substring(0,cut));"
               + "if(cut===paraEnd)pend=pend.substring(cut+2);"
               + "else pend=pend.substring(cut+1);"
               + "continue;}"
               + "break;}"
               + "S.pend=pend;"
               + "if(S.inFence){tail.textContent='';tail.style.display='none';}"
               + "else{tail.textContent=pend;tail.style.display=pend?'block':'none';}"
               + "};"
               + "window.cmaiStreamCommit=function(){"
               + "window.cmaiStreamFlushPend();"
               + "var S=window.cmaiStream;var prosa=document.getElementById('cmai-prosa-live');"
               + "var tail=document.getElementById('cmai-tail-live');"
               + "if(S.inFence){"
               + "if(S.pend){S.fenceBuf=(S.fenceBuf||'')+S.pend;S.pend='';}"
               + "if(prosa)window.cmaiStreamSealFence(prosa);}"
               + "else if(S.pend&&prosa){window.cmaiStreamAppendParagraph(prosa,S.pend);S.pend='';}"
               + "if(tail){tail.textContent='';tail.style.display='none';}"
               + "window.cmaiStreamSetFenceWait(false);"
               + "};"
               + "window.cmaiStreamFrame=function(){"
               + "var S=window.cmaiStream;S.raf=0;S.dirty=false;"
               + "window.cmaiStreamFlushPend();"
               + "if(S.scroll){" + ScriptScrollVicinoFondo() + "}"
               + "};"
               + "window.cmaiStreamOnHost=function(msg){"
               + "try{"
               + "var m=msg;if(typeof m==='string'){try{m=JSON.parse(m);}catch(ex){return;}}"
               + "if(!m||!m.t)return;"
               + "var S=window.cmaiStream;"
               // Mid-turn: soft reset (tiene i passi già mostrati). Full wipe solo via cmaiStreamReset in finalize/HTML.
               + "if(m.t==='stream_reset'){"
               + "if(window.cmaiStreamResetProsa)window.cmaiStreamResetProsa();"
               + "else if(window.cmaiStreamReset)window.cmaiStreamReset();"
               + "return;}"
               + "if(m.t==='stream_commit'){window.cmaiStreamCommit();return;}"
               + "if(m.t==='stream_step'){"
               + "S.scroll=m.scroll!==false;window.cmaiStreamAppendStep(m.text||'');"
               + "if(S.scroll){" + ScriptScrollVicinoFondo() + "}return;}"
               + "if(m.t==='stream_delta'||m.t==='stream'){"
               + "var pezzo=m.d!=null?m.d:(m.text||'');if(!pezzo)return;"
               + "S.pend=(S.pend||'')+pezzo;S.scroll=m.scroll!==false;S.dirty=true;"
               + "if(!S.raf)S.raf=requestAnimationFrame(window.cmaiStreamFrame);return;}"
               + "}catch(e){}"
               + "};"
               + "if(window.chrome&&window.chrome.webview&&!window.cmaiStreamHooked){"
               + "window.cmaiStreamHooked=true;"
               + "window.chrome.webview.addEventListener('message',function(e){window.cmaiStreamOnHost(e.data);});"
               + "}";
    }

    /// <summary>Inserisce (o sostituisce) il blocco proposta focus sotto #ai-body.</summary>
    public static string ScriptInserisciFocusProposta(string htmlFocus)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(htmlFocus ?? "");
        return "(function(){"
               + "var host=document.getElementById('ai-body');"
               + "if(!host){var blocks=document.querySelectorAll('.cmai-ai');if(blocks.length)host=blocks[blocks.length-1];}"
               + "if(!host)return false;"
               + "var old=host.querySelector('.cmai-focus-proposta');if(old)old.remove();"
               + "var wrap=document.createElement('div');wrap.innerHTML=" + json + ";"
               + "while(wrap.firstChild)host.appendChild(wrap.firstChild);"
               + "return true;})();";
    }

    private static string ScriptAnteprimaGrafo()
    {
        return "window.cmaiMermaidTipo=function(sel){"
               + "try{"
               + "var el=sel;while(el&&!(el.classList&&el.classList.contains('cmai-mermaid-blocco')))el=el.parentElement;"
               + "if(!el)return;"
               + "var nome=String(sel&&sel.value||'').trim();if(!nome)return;"
               + "var pack=el.querySelector('.cmai-mermaid-varianti [data-nome=\"'+nome.replace(/\"/g,'')+'\"]');"
               + "var host=el.querySelector('.cmai-mermaid-svg');"
               + "if(!pack||!host)return;"
               + "host.innerHTML=pack.innerHTML;host.setAttribute('data-disp',nome);"
               + "}catch(e){}"
               + "};"
               + "window.cmaiAnteprimaMermaid=function(btn){"
               + "try{"
               + "if(!window.chrome||!window.chrome.webview)return;"
               + "var el=btn;"
               + "while(el&&!(el.classList&&el.classList.contains('cmai-mermaid-blocco')))el=el.parentElement;"
               + "if(!el)return;"
               + "var wrap=el.querySelector('.cmai-mermaid-wrap');"
               + "if(!wrap)return;"
               + "var raw=el.querySelector('script.cmai-mermaid-raw');"
               + "var src=raw?(raw.textContent||'').trim():'';"
               + "if(!src){var enc=(wrap.getAttribute('data-src')||'').trim();"
               + "try{src=decodeURIComponent(enc);}catch(ex){src=enc;}}"
               + "if(!src){var pre=wrap.querySelector('pre');if(pre)src=(pre.textContent||'').trim();}"
               + "if(!src)return;"
               + "var svgHost=el.querySelector('.cmai-mermaid-svg');"
               + "var tipo=svgHost?(svgHost.getAttribute('data-disp')||''):'';"
               + "var sel=el.querySelector('select.cmai-mermaid-tipo');"
               + "if(sel&&sel.value)tipo=sel.value;"
               + "window.chrome.webview.postMessage(JSON.stringify({t:'mermaid_preview',src:src,tipo:tipo||''}));"
               + "}catch(e){}"
               + "};";
    }

    /// <summary>Notifica all'host il toggle «file suggerito → allegato domanda» via postMessage WebView2.</summary>
    private static string ScriptContestoCheckbox()
    {
        return "function cmaiSetContesto(el){"
               + "if(!window.chrome||!window.chrome.webview){return;}"
               + "window.chrome.webview.postMessage(JSON.stringify({t:'contesto',p:el.getAttribute('data-path'),a:!!el.checked}));"
               + "}"
               + "function cmaiAccettaTuttiContesto(btn){"
               + "if(!window.chrome||!window.chrome.webview){return;}"
               + "var root=btn;while(root&&!(root.classList&&root.classList.contains('cmai-file-elenco')))root=root.parentElement;"
               + "var nodes=(root||document).querySelectorAll('input.cmai-file-check');"
               + "var paths=[];var visti={};"
               + "for(var i=0;i<nodes.length;i++){var p=nodes[i].getAttribute('data-path');"
               + "if(!p)continue;var k=p.toLowerCase();if(visti[k])continue;visti[k]=1;paths.push(p);nodes[i].checked=true;}"
               + "window.chrome.webview.postMessage(JSON.stringify({t:'contesto_tutti',paths:paths}));"
               + "}"
               + "function cmaiRipristinaPatch(id){"
               + "if(!window.chrome||!window.chrome.webview){return;}"
               + "window.chrome.webview.postMessage(JSON.stringify({t:'patch_ripristina',id:id}));"
               + "}"
               + "function cmaiTestPatch(id){"
               + "if(!window.chrome||!window.chrome.webview){return;}"
               + "window.chrome.webview.postMessage(JSON.stringify({t:'patch_test',id:id}));"
               + "}"
               + "function cmaiProponiCorrezione(btn){"
               + "if(!window.chrome||!window.chrome.webview){return;}"
               + "try{if(btn)btn.disabled=true;}catch(e){}"
               + "window.chrome.webview.postMessage(JSON.stringify({t:'proponi_correzione'}));"
               + "}";
    }

    private static string CaricaChatCss()
    {
        if (_chatCss != null)
            return _chatCss;
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            var nome = "CodeMasterAI.Resources.Chat.chat.css";
            using (var stream = asm.GetManifestResourceStream(nome))
            {
                if (stream == null)
                {
                    foreach (var n in asm.GetManifestResourceNames())
                    {
                        if (n.EndsWith("chat.css", StringComparison.OrdinalIgnoreCase))
                        {
                            using (var s2 = asm.GetManifestResourceStream(n))
                            {
                                if (s2 == null)
                                    continue;
                                using (var r = new StreamReader(s2, Encoding.UTF8))
                                    _chatCss = r.ReadToEnd();
                                return _chatCss;
                            }
                        }
                    }
                    _chatCss = "";
                    return _chatCss;
                }
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    _chatCss = reader.ReadToEnd();
            }
        }
        catch
        {
            _chatCss = "";
        }
        return _chatCss ?? "";
    }
}
