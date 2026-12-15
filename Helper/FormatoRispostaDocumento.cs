using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using AgentAiHelper.Chat;

namespace CodeMasterAI.Helper;

/// <summary>
/// Guscio CMAI sulla formattazione documento AAH: TOOL, Mermaid PNG, patch, alias aah-* → cmai-*.
/// </summary>
public static class FormatoRispostaDocumento
{
    private static readonly Regex BloccoTool = new(
        @"@@@TOOL\s*(?:\r?\n)?(?<body>.*?)(?:\s*@@@|(?<aperto>$))",
        RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);

    private static readonly Regex RxAahMermaid = new(
        @"<div\s+class=""aah-mermaid""\s+data-src=""(?<src>[^""]*)""\s*>.*?</div>",
        RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);

    private static readonly Regex RxAahPatch = new(
        @"<pre\s+class=""aah-patch""\s*><code>(?<body>.*?)</code></pre>",
        RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);

    private static readonly Regex RxAahCode = new(
        @"<pre\s+class=""aah-code(?:-errore)?""\s*><code>(?<body>.*?)</code></pre>",
        RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);

    /// <summary>Blocco avviso post-patch in chat (sfondo arancione pastello).</summary>
    private static readonly Regex RxCmaiWarn = new(
        @"@@@CMAI_WARN\s*\r?\n(?<body>.*?)\r?\n@@@\s*",
        RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);

    /// <summary>Testo piano stile documento (per TextBox / Analisi).</summary>
    public static string InTestoDocumento(string? testo) =>
        ChatOutputPostProcess.FormattaTesto(testo);

    /// <summary>
    /// HTML stile documento (chat WebView). I blocchi @@@TOOL diventano .cmai-tool.
    /// Corpo documento da AAH; poi Mermaid PNG, patch e alias classi.
    /// </summary>
    /// <param name="streamLeggero">
    /// Se true: usa <see cref="InHtmlStreamImmediato"/> (paint tipo Cursor, senza FormattaHtml pieno).
    /// </param>
    public static string InHtmlDocumento(string? testo, bool streamLeggero = false)
    {
        if (string.IsNullOrEmpty(testo))
            return "";
        if (streamLeggero)
            return InHtmlStreamImmediato(testo);

        var grezzo = ChatOutputPostProcess.SanificaLinguaggioChat(testo);
        var htmlDoc = FormattaDocumentoConSezioni(grezzo);
        if (htmlDoc != null)
            return htmlDoc;
        var sb = new StringBuilder();
        var toolAperti = false;
        foreach (var segmento in SplitConTool(grezzo))
        {
            if (segmento.IsTool)
            {
                var body = (segmento.Testo ?? "").Trim();
                if (body.Length == 0)
                    continue;
                // Residui « TOOL » (@@@ strippato): uno <li> per passo, non un unico amalgama.
                var passi = Regex.Split(body, @"\s+TOOL\s+", RegexOptions.CultureInvariant);
                if (passi.Length == 0)
                    continue;
                if (!toolAperti)
                {
                    sb.Append("<section class=\"cmai-processo\" aria-label=\"Processo\">")
                        .Append("<ul class=\"cmai-tool-list\">");
                    toolAperti = true;
                }
                foreach (var passo in passi)
                {
                    var p = (passo ?? "").Trim();
                    if (p.Length == 0)
                        continue;
                    sb.Append("<li class=\"cmai-tool\" role=\"status\">")
                        .Append(FormattaCorpoToolComeDocumento(p))
                        .Append("</li>");
                }
                continue;
            }
            if (toolAperti)
            {
                sb.Append("</ul></section>");
                toolAperti = false;
            }
            sb.Append(FormattaCorpoAi(segmento.Testo));
        }
        if (toolAperti)
            sb.Append("</ul></section>");
        return sb.ToString();
    }

    /// <summary>
    /// HTML stream ultraleggero: testo subito in chat (come Cursor), senza FormattaHtml/highlight.
    /// A fine turno si sostituisce col documento pieno.
    /// </summary>
    public static string InHtmlStreamImmediato(string? testo)
    {
        if (string.IsNullOrEmpty(testo))
            return "";

        var grezzo = ChatOutputPostProcess.PulisciTestoPerChat(testo) ?? "";
        grezzo = grezzo.Replace("\r\n", "\n").Replace('\r', '\n');
        if (grezzo.Length == 0)
            return "";

        var sb = new StringBuilder(grezzo.Length + 128);
        sb.Append("<div class=\"cmai-stream-live\">");

        var inFence = false;
        var inTools = false;
        var lines = grezzo.Split('\n');
        void ChiudiTools()
        {
            if (!inTools)
                return;
            sb.Append("</ul></section>");
            inTools = false;
        }
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i] ?? "";
            var trim = line.TrimStart();
            if (trim.StartsWith("```", StringComparison.Ordinal))
            {
                ChiudiTools();
                if (!inFence)
                {
                    inFence = true;
                    sb.Append("<pre class=\"cmai-code\"><code>");
                }
                else
                {
                    inFence = false;
                    sb.Append("</code></pre>");
                }
                continue;
            }

            if (inFence)
            {
                sb.Append(WebUtility.HtmlEncode(line));
                if (i < lines.Length - 1)
                    sb.Append('\n');
                continue;
            }

            // Step processo (grigio, elenco puntato): @@@TOOL … @@@
            if (trim.StartsWith("@@@TOOL", StringComparison.OrdinalIgnoreCase))
            {
                var body = new StringBuilder();
                var coda = trim.Length > 7 ? trim.Substring(7).TrimStart() : "";
                if (coda.Length > 0
                    && !string.Equals(coda, "@@@", StringComparison.Ordinal))
                    body.AppendLine(coda);
                i++;
                while (i < lines.Length)
                {
                    var rigaTool = lines[i] ?? "";
                    if (string.Equals(rigaTool.Trim(), "@@@", StringComparison.Ordinal))
                        break;
                    body.AppendLine(rigaTool);
                    i++;
                }
                var testoStep = body.ToString().Trim();
                if (testoStep.Length > 0)
                {
                    if (!inTools)
                    {
                        sb.Append("<section class=\"cmai-processo\" aria-label=\"Processo\">")
                            .Append("<ul class=\"cmai-tool-list\">");
                        inTools = true;
                    }
                    sb.Append("<li class=\"cmai-tool cmai-stream-step\" role=\"status\">")
                        .Append(WebUtility.HtmlEncode(testoStep))
                        .Append("</li>");
                }
                continue;
            }

            if (string.Equals(trim, "@@@", StringComparison.Ordinal))
                continue;

            ChiudiTools();

            if (trim.Length == 0)
                continue;

            // Blocco fino a riga vuota (stile Cursor: paragrafo, non una riga = un div).
            var pezzo = new StringBuilder();
            pezzo.AppendLine(line);
            while (i + 1 < lines.Length)
            {
                var nxt = lines[i + 1] ?? "";
                var nxtTrim = nxt.TrimStart();
                if (nxtTrim.Length == 0
                    || nxtTrim.StartsWith("```", StringComparison.Ordinal)
                    || nxtTrim.StartsWith("@@@TOOL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(nxtTrim, "@@@", StringComparison.Ordinal))
                    break;
                i++;
                pezzo.AppendLine(nxt);
            }
            var blocco = pezzo.ToString().TrimEnd('\r', '\n');
            var righeBlocco = blocco.Replace("\r\n", "\n").Split('\n');
            var prima = (righeBlocco.Length > 0 ? righeBlocco[0] : "").TrimStart();
            if (righeBlocco.Length == 1)
            {
                if (prima.StartsWith("### ", StringComparison.Ordinal))
                {
                    sb.Append("<h3>").Append(InlineStream(prima.Substring(4))).Append("</h3>");
                    continue;
                }
                if (prima.StartsWith("## ", StringComparison.Ordinal))
                {
                    sb.Append("<h2>").Append(InlineStream(prima.Substring(3))).Append("</h2>");
                    continue;
                }
                if (prima.StartsWith("# ", StringComparison.Ordinal))
                {
                    sb.Append("<h2>").Append(InlineStream(prima.Substring(2))).Append("</h2>");
                    continue;
                }
                if (prima.StartsWith("- ", StringComparison.Ordinal)
                    || prima.StartsWith("* ", StringComparison.Ordinal))
                {
                    sb.Append("<div class=\"cmai-stream-li\">• ")
                        .Append(InlineStream(prima.Substring(2)))
                        .Append("</div>");
                    continue;
                }
            }
            var tutteLi = righeBlocco.Length > 0;
            foreach (var rb in righeBlocco)
            {
                var t = (rb ?? "").TrimStart();
                if (t.Length == 0
                    || !(t.StartsWith("- ", StringComparison.Ordinal)
                         || t.StartsWith("* ", StringComparison.Ordinal)))
                {
                    tutteLi = false;
                    break;
                }
            }
            if (tutteLi)
            {
                foreach (var rb in righeBlocco)
                {
                    var t = (rb ?? "").TrimStart();
                    sb.Append("<div class=\"cmai-stream-li\">• ")
                        .Append(InlineStream(t.Substring(2)))
                        .Append("</div>");
                }
                continue;
            }
            sb.Append("<p class=\"cmai-stream-p\">");
            for (var k = 0; k < righeBlocco.Length; k++)
            {
                if (k > 0)
                    sb.Append("<br>");
                sb.Append(InlineStream(righeBlocco[k]));
            }
            sb.Append("</p>");
        }

        ChiudiTools();
        if (inFence)
            sb.Append("</code></pre>");
        sb.Append("</div>");
        return sb.ToString();
    }

    /// <summary>Inline minimo per lo stream: escape + `code` + **grassetto**.</summary>
    static string InlineStream(string? testo)
    {
        var s = WebUtility.HtmlEncode(testo ?? "");
        if (s.Length == 0)
            return "";

        // `codice`
        s = Regex.Replace(
            s,
            @"`([^`]+)`",
            "<code>$1</code>",
            RegexOptions.CultureInvariant);

        // **grassetto**
        s = Regex.Replace(
            s,
            @"\*\*([^*]+)\*\*",
            "<strong>$1</strong>",
            RegexOptions.CultureInvariant);

        return s;
    }

    static string? FormattaDocumentoConSezioni(string testo)
    {
        var idxProc = IndexOfHeading(testo, "Processo");
        var idxResp = IndexOfHeading(testo, "Risposta");
        if (idxProc < 0)
            return null;
        string processoMd;
        string restoMd;
        if (idxResp > idxProc)
        {
            processoMd = EstraiDopoHeading(testo, idxProc, idxResp);
            restoMd = testo.Substring(idxResp).TrimStart();
        }
        else
        {
            processoMd = EstraiDopoHeading(testo, idxProc, testo.Length);
            restoMd = "";
        }
        var sb = new StringBuilder();
        sb.Append("<section class=\"cmai-processo\" aria-label=\"Processo\">");
        sb.Append("<h2>Processo</h2>");
        sb.Append(FormattaCorpoAi(processoMd));
        sb.Append("</section>");
        if (!string.IsNullOrWhiteSpace(restoMd))
            sb.Append(FormattaCorpoAi(restoMd));
        return sb.ToString();
    }

    static int IndexOfHeading(string testo, string titolo)
    {
        var patterns = new[]
        {
            "## " + titolo,
            "# " + titolo
        };
        var best = -1;
        foreach (var p in patterns)
        {
            var i = testo.IndexOf(p, StringComparison.OrdinalIgnoreCase);
            if (i >= 0 && (best < 0 || i < best))
                best = i;
        }
        return best;
    }

    static string EstraiDopoHeading(string testo, int idxHeading, int idxFine)
    {
        var slice = testo.Substring(idxHeading, Math.Max(0, idxFine - idxHeading));
        var nl = slice.IndexOf('\n');
        if (nl < 0) return "";
        var corpo = slice.Substring(nl + 1).Trim();
        if (corpo.StartsWith("---", StringComparison.Ordinal))
        {
            var n2 = corpo.IndexOf('\n');
            corpo = n2 >= 0 ? corpo.Substring(n2 + 1).Trim() : "";
        }
        return corpo;
    }

    static string FormattaCorpoAi(string? pezzo)
    {
        if (string.IsNullOrEmpty(pezzo))
            return "";
        if (pezzo.IndexOf("@@@CMAI_WARN", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            var sb = new StringBuilder();
            var last = 0;
            foreach (Match m in RxCmaiWarn.Matches(pezzo))
            {
                if (m.Index > last)
                    sb.Append(FormattaCorpoAiSenzaWarn(pezzo.Substring(last, m.Index - last)));
                var body = (m.Groups["body"].Value ?? "").Trim();
                sb.Append("<div class=\"cmai-alert-warn\" role=\"alert\">")
                    .Append(FormattaCorpoAiSenzaWarn(body))
                    .Append("<div class=\"cmai-warn-azioni\">")
                    .Append("<button type=\"button\" class=\"cmai-btn-proponi\" ")
                    .Append("onclick=\"cmaiProponiCorrezione(this)\">Proponi</button>")
                    .Append("</div>")
                    .Append("</div>");
                last = m.Index + m.Length;
            }
            if (last < pezzo.Length)
                sb.Append(FormattaCorpoAiSenzaWarn(pezzo.Substring(last)));
            return sb.ToString();
        }
        return FormattaCorpoAiSenzaWarn(pezzo);
    }

    static string FormattaCorpoAiSenzaWarn(string? pezzo)
    {
        // File:/Cerca:/Sostituisci in testo piano → fence patch (giallo/verde), non paragrafi amalgamati.
        var grezzo = WrappaPatchPianeInFence(pezzo ?? "");
        var html = ChatOutputPostProcess.FormattaHtml(grezzo);
        html = ArricchisciMermaidConPng(html);
        html = ArricchisciPatch(html);
        html = ArricchisciFileInCodice(html);
        html = AliasAahToCmai(html);
        html = CodeHighlightHtml.ArricchisciBlocchiPre(html, null);
        return html;
    }

    /// <summary>
    /// Avvolge blocchi File/Cerca/Sostituisci fuori dai fence in ```patch … ```.
    /// </summary>
    static string WrappaPatchPianeInFence(string testo)
    {
        if (string.IsNullOrEmpty(testo))
            return testo;
        if (testo.IndexOf("Cerca:", StringComparison.OrdinalIgnoreCase) < 0
            && testo.IndexOf("File:", StringComparison.OrdinalIgnoreCase) < 0)
            return testo;

        var lines = testo.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder(testo.Length + 64);
        var inFence = false;
        var inPatch = false;

        static bool EInizio(string t) =>
            t.Equals("File:", StringComparison.OrdinalIgnoreCase)
            || t.Equals("File", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("File:", StringComparison.OrdinalIgnoreCase)
            || t.Equals("Cerca:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Cerca:", StringComparison.OrdinalIgnoreCase);

        static bool EMarker(string t) =>
            EInizio(t)
            || t.StartsWith("Sostituisci con:", StringComparison.OrdinalIgnoreCase)
            || t.Equals("Sostituisci:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Sostituisci:", StringComparison.OrdinalIgnoreCase)
            || t.Equals("+ Sostituisci", StringComparison.OrdinalIgnoreCase);

        static bool SembraProsa(string t)
        {
            if (t.Length < 24)
                return false;
            if (t.IndexOf(" = ", StringComparison.Ordinal) >= 0
                || t.IndexOf("Dim ", StringComparison.OrdinalIgnoreCase) >= 0
                || t.IndexOf("End ", StringComparison.OrdinalIgnoreCase) >= 0
                || t.IndexOf("();", StringComparison.Ordinal) >= 0)
                return false;
            var spazi = 0;
            foreach (var c in t)
            {
                if (c == ' ')
                    spazi++;
            }
            return spazi >= 3;
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i] ?? "";
            var trim = line.Trim();

            if (!inPatch)
            {
                if (trim.StartsWith("```", StringComparison.Ordinal))
                {
                    inFence = !inFence;
                    sb.AppendLine(line);
                    continue;
                }
                if (inFence)
                {
                    sb.AppendLine(line);
                    continue;
                }
                if (EInizio(trim))
                {
                    sb.AppendLine("```patch");
                    inPatch = true;
                    sb.AppendLine(line);
                    continue;
                }
                sb.AppendLine(line);
                continue;
            }

            // inPatch
            if (trim.StartsWith("#", StringComparison.Ordinal) && trim.Length > 1
                && (trim[1] == '#' || trim[1] == ' ' || char.IsLetter(trim[1])))
            {
                sb.AppendLine("```");
                inPatch = false;
                sb.AppendLine(line);
                continue;
            }
            if (string.IsNullOrWhiteSpace(line) && i + 1 < lines.Length)
            {
                var next = (lines[i + 1] ?? "").Trim();
                if (next.Length > 0
                    && !EMarker(next)
                    && !next.StartsWith("- ", StringComparison.Ordinal)
                    && !next.StartsWith("* ", StringComparison.Ordinal)
                    && !next.StartsWith("```", StringComparison.Ordinal)
                    && (next.StartsWith("#", StringComparison.Ordinal) || SembraProsa(next)))
                {
                    sb.AppendLine("```");
                    inPatch = false;
                    sb.AppendLine(line);
                    continue;
                }
            }
            sb.AppendLine(line);
        }

        if (inPatch)
            sb.AppendLine("```");
        return sb.ToString().TrimEnd() + "\n";
    }

    /// <summary>
    /// Popola un pannello con paragrafi/titoli/elenchi e callback per i blocchi codice.
    /// </summary>
    public static void PopolaPannello(
        StackPanel stack,
        string? testo,
        Func<string, FrameworkElement> creaRiquadroCodice,
        Action<TextBox>? preparaTestoSelezionabile = null,
        Action<string>? apriFile = null)
    {
        if (stack == null)
            return;
        foreach (var parte in DocumentoRisposta.Parti(testo ?? ""))
        {
            if (parte.IsCode)
            {
                if (!string.IsNullOrWhiteSpace(parte.Testo))
                    AggiungiBloccoCodice(stack, DocumentoRisposta.PerVisualizzazioneCodice(parte.Testo), creaRiquadroCodice, apriFile);
                continue;
            }
            foreach (var blocco in DocumentoRisposta.Blocchi(parte.Testo))
            {
                if (string.IsNullOrWhiteSpace(blocco.Testo) && blocco.Tipo == "paragrafo")
                    continue;
                var el = CreaElementoBlocco(blocco);
                if (el is TextBox tb)
                    preparaTestoSelezionabile?.Invoke(tb);
                stack.Children.Add(el);
            }
        }
    }

    public static string EstraiPrimoBloccoMermaid(string? testo) =>
        DocumentoRisposta.EstraiPrimoBloccoMermaid(testo);

    public static List<(bool IsCode, string Testo, string Lang)> SplitPartiCodice(string testo)
    {
        var lista = new List<(bool, string, string)>();
        foreach (var p in DocumentoRisposta.Parti(testo ?? ""))
            lista.Add((p.IsCode, p.Testo, p.Lang));
        return lista;
    }

    public static string PerVisualizzazioneCodice(string? testo) =>
        DocumentoRisposta.PerVisualizzazioneCodice(testo);

    static string AliasAahToCmai(string html)
    {
        if (string.IsNullOrEmpty(html))
            return "";
        // Nomi più lunghi prima.
        return html
            .Replace("aah-code-errore", "cmai-code-errore")
            .Replace("aah-table-wrap", "cmai-table-wrap")
            .Replace("aah-diff-add", "cmai-diff-add")
            .Replace("aah-diff-del", "cmai-diff-del")
            .Replace("aah-diff-ctx", "cmai-diff-ctx")
            .Replace("aah-diff", "cmai-diff-controprova")
            .Replace("aah-ottimizza", "cmai-ottimizza")
            .Replace("aah-table", "cmai-table")
            .Replace("aah-code", "cmai-code")
            .Replace("aah-mermaid", "cmai-mermaid");
    }

    static string ArricchisciMermaidConPng(string html)
    {
        if (string.IsNullOrEmpty(html) || html.IndexOf("aah-mermaid", StringComparison.OrdinalIgnoreCase) < 0)
            return html;
        return RxAahMermaid.Replace(html, m =>
        {
            var encoded = m.Groups["src"].Value ?? "";
            var t = DocumentoRisposta.SanificaSorgenteMermaid(WebUtility.HtmlDecode(encoded));
            if (t.Length == 0)
                return "";

            // SVG a 14px (come chat) + varianti di disposizione; PNG MSAGL solo fallback.
            var varianti = new List<(string Nome, string Svg)>();
            string errSvg = "";
            string? errParse = null;
            string? errIgiene = null;
            if (MermaidFlowchartParser.ProvaAnalizza(t, out var modello, out errParse)
                && GrafoIgiene.ProvaNormalizza(modello!, out errIgiene))
            {
                foreach (var nome in MermaidSvgEsporta.DisposizioniChat)
                {
                    try
                    {
                        var svg = MermaidSvgEsporta.DisegnaSvg(modello!, nome);
                        if (!string.IsNullOrWhiteSpace(svg))
                            varianti.Add((nome, svg));
                    }
                    catch
                    {
                        // Variante singola fallita: continua con le altre.
                    }
                }
            }
            else
            {
                errSvg = !string.IsNullOrWhiteSpace(errParse)
                    ? errParse!
                    : (string.IsNullOrWhiteSpace(errIgiene) ? "Diagramma non utilizzabile." : errIgiene!);
            }

            var haSvg = varianti.Count > 0;
            string svgDefault = haSvg ? varianti[0].Svg : "";
            string nomeDefault = haSvg ? varianti[0].Nome : "Flowchart";

            var haPng = false;
            string pngB64 = "";
            string errPng = "";
            if (!haSvg)
                haPng = MsaglGrafoImmagine.ProvaPngBase64(t, out pngB64, out errPng);

            var sb = new StringBuilder();
            sb.Append("<div class=\"cmai-mermaid-blocco\">")
                .Append("<div class=\"cmai-mermaid-azioni\">");
            if (varianti.Count > 1)
            {
                sb.Append("<label class=\"cmai-mermaid-tipo-label\">Tipo ")
                    .Append("<select class=\"cmai-mermaid-tipo\" aria-label=\"Tipo di grafico\" ")
                    .Append("onchange=\"cmaiMermaidTipo(this)\">");
                foreach (var v in varianti)
                {
                    sb.Append("<option value=\"").Append(WebUtility.HtmlEncode(v.Nome)).Append('"');
                    if (string.Equals(v.Nome, nomeDefault, StringComparison.Ordinal))
                        sb.Append(" selected");
                    sb.Append('>').Append(WebUtility.HtmlEncode(v.Nome)).Append("</option>");
                }
                sb.Append("</select></label>");
            }
            sb.Append("<button type=\"button\" class=\"cmai-btn-anteprima\" onclick=\"cmaiAnteprimaMermaid(this)\">Anteprima</button>")
                .Append("</div>");

            var dataSrc = Uri.EscapeDataString(t);
            sb.Append("<div class=\"cmai-mermaid-wrap\" data-src=\"")
                .Append(WebUtility.HtmlEncode(dataSrc))
                .Append("\">");
            sb.Append("<script type=\"text/plain\" class=\"cmai-mermaid-raw\">")
                .Append(t.Replace("</", "<\\/"))
                .Append("</script>");

            if (haSvg)
            {
                sb.Append("<div class=\"cmai-mermaid-varianti\" hidden aria-hidden=\"true\">");
                foreach (var v in varianti)
                {
                    sb.Append("<div data-nome=\"").Append(WebUtility.HtmlEncode(v.Nome)).Append("\">")
                        .Append(v.Svg)
                        .Append("</div>");
                }
                sb.Append("</div>");
                sb.Append("<div class=\"cmai-mermaid-svg\" data-disp=\"")
                    .Append(WebUtility.HtmlEncode(nomeDefault))
                    .Append("\">")
                    .Append(svgDefault)
                    .Append("</div>");
            }
            else if (haPng)
            {
                sb.Append("<img class=\"cmai-mermaid-img\" alt=\"Grafico\" src=\"data:image/png;base64,")
                    .Append(pngB64)
                    .Append("\"/>");
            }
            else
            {
                sb.Append("<pre class=\"mermaid\">")
                    .Append(WebUtility.HtmlEncode(t))
                    .Append("</pre>");
            }
            sb.Append("</div>");
            if (haSvg || haPng)
            {
                sb.Append("<details class=\"cmai-mermaid-src\"><summary>Sorgente mappa</summary>")
                    .Append("<pre class=\"mermaid\">")
                    .Append(WebUtility.HtmlEncode(t))
                    .Append("</pre></details>")
                    .Append("<p class=\"cmai-mermaid-hint\"><strong>Tipo</strong> cambia la disposizione; ")
                    .Append("<strong>Anteprima</strong> apre zoom, spostamento e stampa.</p>");
            }
            else
            {
                var motivo = !string.IsNullOrWhiteSpace(errSvg)
                    ? errSvg.Trim()
                    : (string.IsNullOrWhiteSpace(errPng)
                        ? "Sintassi non supportata. Usa un flowchart (es. flowchart TB) con nodi e frecce."
                        : errPng.Trim());
                sb.Append("<p class=\"cmai-mermaid-hint\">Grafico non disegnato. ")
                    .Append(WebUtility.HtmlEncode(motivo))
                    .Append("</p>");
            }
            sb.Append("</div>");
            return sb.ToString();
        });
    }

    static string ArricchisciPatch(string html)
    {
        if (string.IsNullOrEmpty(html) || html.IndexOf("aah-patch", StringComparison.OrdinalIgnoreCase) < 0)
            return html;
        return RxAahPatch.Replace(html, m =>
        {
            var body = WebUtility.HtmlDecode(m.Groups["body"].Value ?? "");
            var sb = new StringBuilder();
            AppendHtmlPatchBlocchiInteri(sb, body);
            return sb.ToString();
        });
    }

    static string ArricchisciFileInCodice(string html)
    {
        if (string.IsNullOrEmpty(html))
            return html;
        return RxAahCode.Replace(html, m =>
        {
            var body = WebUtility.HtmlDecode(m.Groups["body"].Value ?? "");
            // Patch strutturata finita in aah-code → split giallo Cerca / verde Sostituisci.
            if (DocumentoRisposta.SembraPatchStrutturata(body))
            {
                var patchSb = new StringBuilder();
                AppendHtmlPatchBlocchiInteri(patchSb, body);
                return patchSb.ToString();
            }
            // Solo "File: path" senza Cerca → link cliccabile, resto codice invariato.
            if (body.IndexOf("File:", StringComparison.OrdinalIgnoreCase) < 0)
                return m.Value;

            var cls = m.Value.IndexOf("aah-code-errore", StringComparison.OrdinalIgnoreCase) >= 0
                ? "aah-code-errore"
                : "aah-code";
            var sb = new StringBuilder();
            var chunk = new StringBuilder();
            void FlushCorpo()
            {
                // Solo trim dei fine-riga esterni: non togliere tab/spazi di indentazione.
                var t = chunk.ToString().Trim('\r', '\n');
                chunk.Clear();
                if (t.Length == 0 || string.IsNullOrWhiteSpace(t))
                    return;
                var lang = CodeHighlightHtml.IndovinaDaTestoPubblico(t);
                sb.Append("<pre class=\"").Append(cls).Append("\"");
                if (lang.Length > 0)
                    sb.Append(" data-lang=\"").Append(lang).Append('"');
                sb.Append("><code>")
                    .Append(CodeHighlightHtml.ToHtml(t, lang))
                    .Append("</code></pre>");
            }
            foreach (var raw in body.Replace("\r\n", "\n").Split('\n'))
            {
                var t = (raw ?? "").Trim();
                if (t.StartsWith("File:", StringComparison.OrdinalIgnoreCase))
                {
                    FlushCorpo();
                    var path = t.Substring("File:".Length).Trim();
                    if (path.Length > 0)
                    {
                        var href = "cmai-file:" + Uri.EscapeDataString(path);
                        sb.Append("<p class=\"cmai-file-row\"><span class=\"cmai-muted\">File: </span>")
                            .Append("<a class=\"cmai-file-link\" href=\"")
                            .Append(WebUtility.HtmlEncode(href))
                            .Append("\">").Append(WebUtility.HtmlEncode(path)).Append("</a></p>");
                    }
                    continue;
                }
                chunk.AppendLine(raw);
            }
            FlushCorpo();
            return sb.ToString();
        });
    }

    static void AppendHtmlPatchBlocchiInteri(StringBuilder sb, string visualizzato)
    {
        var mode = 0;
        var cerca = new StringBuilder();
        var replace = new StringBuilder();
        var ultimoPath = "";
        void FlushSezioni()
        {
            var c = cerca.ToString().TrimEnd('\r', '\n');
            var r = replace.ToString().TrimEnd('\r', '\n');
            cerca.Clear();
            replace.Clear();
            var lang = CodeHighlightHtml.RisolviLingua(ultimoPath);
            var dataLang = string.IsNullOrEmpty(lang)
                ? ""
                : " data-lang=\"" + System.Net.WebUtility.HtmlEncode(lang) + "\"";
            if (c.Length > 0)
            {
                sb.Append("<div class=\"cmai-patch-block cmai-patch-del\">")
                    .Append("<div class=\"cmai-patch-block-label\">− Cerca</div>")
                    .Append("<pre class=\"cmai-patch-block-body\"").Append(dataLang).Append("><code>")
                    .Append(CodeHighlightHtml.ToHtml(c, ultimoPath.Length > 0 ? ultimoPath : lang, formatoVisualStudio: true))
                    .Append("</code></pre></div>");
            }
            if (r.Length > 0)
            {
                sb.Append("<div class=\"cmai-patch-block cmai-patch-add\">")
                    .Append("<div class=\"cmai-patch-block-label\">+ Sostituisci</div>")
                    .Append("<pre class=\"cmai-patch-block-body\"").Append(dataLang).Append("><code>")
                    .Append(CodeHighlightHtml.ToHtml(r, ultimoPath.Length > 0 ? ultimoPath : lang, formatoVisualStudio: true))
                    .Append("</code></pre></div>");
            }
            mode = 0;
        }
        var elencoFileAperto = false;
        void ChiudiElencoFile()
        {
            if (!elencoFileAperto)
                return;
            sb.Append("</ul>");
            elencoFileAperto = false;
        }
        void ApriElencoFileSeServe()
        {
            if (elencoFileAperto)
                return;
            FlushSezioni();
            sb.Append("<p class=\"cmai-patch-file-title\"><strong>File</strong></p>")
                .Append("<ul class=\"cmai-patch-file-list\">");
            elencoFileAperto = true;
        }
        void AppendVoceFile(string path)
        {
            if (path.Length == 0)
                return;
            ultimoPath = path;
            ApriElencoFileSeServe();
            var href = "cmai-file:" + Uri.EscapeDataString(path);
            var nome = path;
            try { nome = System.IO.Path.GetFileName(path); } catch { /* ignore */ }
            sb.Append("<li class=\"cmai-patch-file-item\">")
                .Append("<a class=\"cmai-patch-file-link\" href=\"")
                .Append(WebUtility.HtmlEncode(href))
                .Append("\">")
                .Append(WebUtility.HtmlEncode(nome ?? path))
                .Append("</a>")
                .Append("<span class=\"cmai-muted\"> ")
                .Append(WebUtility.HtmlEncode(path))
                .Append("</span></li>");
        }
        foreach (var raw in visualizzato.Replace("\r\n", "\n").Split('\n'))
        {
            var t = (raw ?? "").Trim();
            if (t.Equals("File:", StringComparison.OrdinalIgnoreCase)
                || t.Equals("File", StringComparison.OrdinalIgnoreCase))
            {
                // Intestazione elenco: le voci arrivano come «- path» o «File: path».
                ApriElencoFileSeServe();
                continue;
            }
            if (t.StartsWith("File:", StringComparison.OrdinalIgnoreCase))
            {
                AppendVoceFile(t.Substring("File:".Length).Trim());
                continue;
            }
            if ((t.StartsWith("- ", StringComparison.Ordinal) || t.StartsWith("* ", StringComparison.Ordinal))
                && elencoFileAperto && mode == 0)
            {
                AppendVoceFile(t.Substring(2).Trim());
                continue;
            }
            if (t.Equals("Cerca:", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("Cerca:", StringComparison.OrdinalIgnoreCase))
            {
                ChiudiElencoFile();
                if (mode == 2)
                    FlushSezioni();
                mode = 1;
                continue;
            }
            // Verde paglierino: "Sostituisci con:" oppure "Sostituisci:" (niente fence giallo).
            if (t.Equals("Sostituisci con:", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("Sostituisci con:", StringComparison.OrdinalIgnoreCase)
                || t.Equals("Sostituisci:", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("Sostituisci:", StringComparison.OrdinalIgnoreCase)
                || t.Equals("+ Sostituisci", StringComparison.OrdinalIgnoreCase))
            {
                ChiudiElencoFile();
                mode = 2;
                continue;
            }
            if (mode == 1)
                cerca.AppendLine(raw);
            else if (mode == 2)
                replace.AppendLine(raw);
            else
            {
                ChiudiElencoFile();
                // Non buttare prosa finita per sbaglio nel blocco patch.
                if (t.Length > 0)
                    sb.Append("<p>").Append(WebUtility.HtmlEncode(t)).Append("</p>");
            }
        }
        ChiudiElencoFile();
        FlushSezioni();
    }

    static List<(bool IsTool, string Testo)> SplitConTool(string testo)
    {
        var lista = new List<(bool, string)>();
        if (string.IsNullOrEmpty(testo))
            return lista;
        var pos = 0;
        foreach (Match m in BloccoTool.Matches(testo))
        {
            if (m.Index > pos)
                lista.Add((false, testo.Substring(pos, m.Index - pos)));
            var body = (m.Groups["body"].Value ?? "").Trim();
            lista.Add((true, body));
            pos = m.Index + m.Length;
        }
        if (pos < testo.Length)
            lista.Add((false, testo.Substring(pos)));
        if (lista.Count == 0)
            lista.Add((false, testo));
        return lista;
    }

    /// <summary>Corpo @@@TOOL → HTML documento (elenchi se bullet; niente marche grezze).</summary>
    static string FormattaCorpoToolComeDocumento(string body)
    {
        var lines = (body ?? "").Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder();
        var inLista = false;
        void ChiudiLista()
        {
            if (!inLista)
                return;
            sb.Append("</ul>");
            inLista = false;
        }
        foreach (var raw in lines)
        {
            var t = (raw ?? "").Trim();
            if (t.Length == 0)
            {
                ChiudiLista();
                continue;
            }
            if (t.StartsWith("@@@", StringComparison.Ordinal))
                continue;
            if (t.StartsWith("- ", StringComparison.Ordinal) || t.StartsWith("* ", StringComparison.Ordinal)
                || t.StartsWith("• ", StringComparison.Ordinal))
            {
                if (!inLista)
                {
                    sb.Append("<ul class=\"cmai-tool-list\">");
                    inLista = true;
                }
                var voce = t.StartsWith("• ", StringComparison.Ordinal) ? t.Substring(2).Trim() : t.Substring(2).Trim();
                sb.Append("<li>").Append(WebUtility.HtmlEncode(voce)).Append("</li>");
                continue;
            }
            ChiudiLista();
            // Riga semplice: testo diretto (il wrapper esterno è già <li class="cmai-tool">).
            if (sb.Length > 0)
                sb.Append(' ');
            sb.Append(WebUtility.HtmlEncode(t));
        }
        ChiudiLista();
        return sb.ToString();
    }

    static void AggiungiBloccoCodice(
        StackPanel stack,
        string visualizzato,
        Func<string, FrameworkElement> creaRiquadroCodice,
        Action<string>? apriFile)
    {
        if (apriFile == null
            || visualizzato.IndexOf("File:", StringComparison.OrdinalIgnoreCase) < 0)
        {
            stack.Children.Add(creaRiquadroCodice(visualizzato));
            return;
        }
        var body = new StringBuilder();
        void FlushCorpo()
        {
            var t = body.ToString().TrimEnd();
            body.Clear();
            if (t.Length > 0)
                stack.Children.Add(creaRiquadroCodice(t));
        }
        foreach (var raw in visualizzato.Replace("\r\n", "\n").Split('\n'))
        {
            var t = (raw ?? "").Trim();
            if (t.StartsWith("File:", StringComparison.OrdinalIgnoreCase))
            {
                FlushCorpo();
                var path = t.Substring("File:".Length).Trim();
                if (path.Length > 0)
                    stack.Children.Add(CreaRigaLinkFile(path, apriFile));
                continue;
            }
            body.AppendLine(raw);
        }
        FlushCorpo();
    }

    static FrameworkElement CreaRigaLinkFile(string path, Action<string> apriFile)
    {
        var link = new Hyperlink(new Run(path))
        {
            Cursor = Cursors.Hand,
            TextDecorations = TextDecorations.Underline,
            ToolTip = "Apri sorgente"
        };
        try { link.SetResourceReference(TextElement.ForegroundProperty, "Theme.Shell.Accent"); }
        catch { /* tema assente */ }
        var percorso = path;
        link.Click += (_, __) => apriFile(percorso);
        var tb = new TextBlock
        {
            Margin = new Thickness(0, 8, 0, 2),
            FontSize = 12.5,
            FontFamily = new FontFamily("Segoe UI, Consolas")
        };
        try { tb.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Foreground"); }
        catch { /* tema assente */ }
        tb.Inlines.Add(new Run("File: "));
        tb.Inlines.Add(link);
        return tb;
    }

    static FrameworkElement CreaElementoBlocco(DocumentoRisposta.BloccoDoc blocco)
    {
        string testo;
        double fontSize;
        var weight = FontWeights.Normal;
        var margin = new Thickness(0, 0, 0, 6);
        switch (blocco.Tipo)
        {
            case "titolo":
                testo = blocco.Testo;
                weight = FontWeights.SemiBold;
                fontSize = blocco.LivelloTitolo <= 1 ? 16 : blocco.LivelloTitolo == 2 ? 14.5 : 13.5;
                margin = new Thickness(0, 10, 0, 4);
                break;
            case "elenco":
                testo = "• " + blocco.Testo;
                fontSize = 13.5;
                margin = new Thickness(12, 1, 0, 1);
                break;
            case "numerato":
                testo = blocco.Numero + ". " + blocco.Testo;
                fontSize = 13.5;
                margin = new Thickness(12, 1, 0, 1);
                break;
            case "tabella":
                testo = TabellaInTestoPiano(blocco.Testo);
                fontSize = 13.5;
                break;
            default:
                testo = blocco.Testo ?? "";
                fontSize = 13.5;
                break;
        }
        var tb = new TextBox
        {
            Text = testo ?? "",
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            Margin = margin,
            FontSize = fontSize,
            FontWeight = weight,
            FontFamily = new FontFamily("Segoe UI"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            IsUndoEnabled = false,
            Cursor = Cursors.IBeam,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        tb.SetResourceReference(Control.ForegroundProperty, "Theme.Foreground");
        return tb;
    }

    static string TabellaInTestoPiano(string? markdownTabella)
    {
        var sb = new StringBuilder();
        foreach (var raw in (markdownTabella ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var line = (raw ?? "").Trim();
            if (line.Length == 0)
                continue;
            if (Regex.IsMatch(line.Trim('|'), @"^\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)*$"))
                continue;
            var parts = line.Trim('|').Split('|');
            var celle = new List<string>();
            foreach (var p in parts)
            {
                var c = (p ?? "").Trim();
                if (c.Length > 0)
                    celle.Add(c);
            }
            if (celle.Count > 0)
                sb.AppendLine(string.Join(" · ", celle));
        }
        return sb.ToString().TrimEnd();
    }
}
