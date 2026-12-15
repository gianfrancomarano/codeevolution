using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

namespace CodeMasterAI.Helper;

/// <summary>Esporta flowchart in SVG con etichette dimensionate sul testo e livelli disposti secondo la modalità scelta.</summary>
public static class MermaidSvgEsporta
{
    // Stessi caratteri della chat (body 14px Segoe UI).
    const double FontSize = 14;
    const double CharW = 7.7;
    const double LineH = 20;
    const double PadX = 12;
    const double PadY = 8;
    const double GapX = 28;
    const double GapY = 44;
    const double CanvasPad = 20;
    const double MinW = 56;
    const double MinH = 28;
    const int MaxCharsPerLine = 34;
    const int MaxLines = 4;

    /// <summary>Disposizioni selezionabili in chat (stesso grafo, layout diversi).</summary>
    public static readonly string[] DisposizioniChat =
    {
        "Flowchart",
        "Piramide",
        "Neurale",
        "Orizzontale",
        "Compatto",
        "Stella"
    };

    sealed class NodoGeom
    {
        public string Id = "";
        public string[] Lines = Array.Empty<string>();
        public bool Decisione;
        public double W;
        public double H;
        public double X;
        public double Y;
    }

    /// <summary>Usa la disposizione dichiarata nel sorgente Mermaid.</summary>
    public static bool ProvaSvg(string? sorgenteMermaid, out string svg, out string errore) =>
        ProvaSvg(sorgenteMermaid, out svg, out errore, null);

    /// <summary>Esporta il flowchart in file compatte, colonne centrate o livelli centrati a piramide.</summary>
    public static bool ProvaSvg(string? sorgenteMermaid, out string svg, out string errore, string? disposizione)
    {
        svg = "";
        errore = "";
        var t = (sorgenteMermaid ?? "").Trim();
        if (t.Length == 0)
        {
            errore = "Sorgente vuota.";
            return false;
        }

        if (!MermaidFlowchartParser.ProvaAnalizza(t, out var modello, out var errParse))
        {
            errore = string.IsNullOrWhiteSpace(errParse) ? "Parse Mermaid fallito." : errParse;
            return false;
        }

        if (!GrafoIgiene.ProvaNormalizza(modello, out var errIgiene))
        {
            errore = string.IsNullOrWhiteSpace(errIgiene) ? "Diagramma non utilizzabile." : errIgiene;
            return false;
        }

        if (modello.Nodi.Count == 0)
        {
            errore = "Nessun nodo.";
            return false;
        }

        svg = DisegnaSvg(modello, disposizione);
        return true;
    }

    /// <summary>Disegna il grafo normalizzato con metadati per lo spostamento dei nodi.</summary>
    public static string DisegnaSvg(GrafoDiagramma modello, string? disposizione)
    {
        var direzione = modello.Direzione ?? "";
        var nome = (disposizione ?? "").Trim();
        var neurale = string.Equals(nome, "Neurale", StringComparison.OrdinalIgnoreCase);
        var piramide = string.Equals(nome, "Piramide", StringComparison.OrdinalIgnoreCase);
        var orizzontale = string.Equals(nome, "Orizzontale", StringComparison.OrdinalIgnoreCase);
        var compattoExtra = string.Equals(nome, "Compatto", StringComparison.OrdinalIgnoreCase);
        var stella = string.Equals(nome, "Stella", StringComparison.OrdinalIgnoreCase);
        var flowchart = string.Equals(nome, "Flowchart", StringComparison.OrdinalIgnoreCase)
                        || nome.Length == 0;
        var compatto = flowchart || piramide || compattoExtra;
        var perRigaCompatto = compattoExtra ? 6 : 4;
        var tb = disposizione == null
            ? !direzione.Equals("LR", StringComparison.OrdinalIgnoreCase)
              && !direzione.Equals("RL", StringComparison.OrdinalIgnoreCase)
            : !(neurale || orizzontale || stella);
        // Sempre 14px = tipografia chat (body / .cmai-ai).
        const double dimensioneTesto = FontSize;
        var altezzaRiga = LineH;
        var livelli = CalcolaLivelli(modello, tb || stella);
        var geom = new Dictionary<string, NodoGeom>(StringComparer.OrdinalIgnoreCase);

        foreach (var n in modello.Nodi)
        {
            if (n == null || string.IsNullOrWhiteSpace(n.Id))
                continue;
            var label = string.IsNullOrWhiteSpace(n.Etichetta) ? n.Id : n.Etichetta;
            var lines = SpezzaEtichetta(label!);
            var maxLen = lines.Max(l => l.Length);
            var w = Math.Max(MinW, maxLen * CharW + PadX * 2);
            var h = Math.Max(MinH, lines.Length * altezzaRiga + PadY * 2);
            if (n.Decisione)
            {
                // Rombo: bounding box un po' più largo del testo.
                w = Math.Max(w * 1.15, w + 12);
                h = Math.Max(h * 1.25, h + 10);
            }

            geom[n.Id!] = new NodoGeom
            {
                Id = n.Id!,
                Lines = lines,
                Decisione = n.Decisione,
                W = w,
                H = h
            };
        }

        double maxX = 0, maxY = 0;
        double cursorY = CanvasPad;
        double cursorX = CanvasPad;
        var fasce = new List<NodoGeom[]>();

        if (stella && geom.Count > 0)
        {
            PosizionaStella(modello, geom, out maxX, out maxY);
        }
        else
        {
            // Cap: evita for 0..N enormi se il grafo ha cicli / livelli degeneri.
            const int maxLivelloCap = 64;
            var maxLivello = Math.Min(maxLivelloCap, livelli.Values.DefaultIfEmpty(0).Max());
            var perLivello = new Dictionary<int, List<string>>();
            foreach (var kv in livelli)
            {
                if (!geom.ContainsKey(kv.Key))
                    continue;
                var liv = Math.Min(maxLivelloCap, Math.Max(0, kv.Value));
                if (!perLivello.TryGetValue(liv, out var list))
                {
                    list = new List<string>();
                    perLivello[liv] = list;
                }
                list.Add(kv.Key);
            }

            if (tb)
            {
                for (var liv = 0; liv <= maxLivello; liv++)
                {
                    if (!perLivello.TryGetValue(liv, out var ids) || ids.Count == 0)
                        continue;
                    var perRiga = compatto ? perRigaCompatto : ids.Count;
                    for (var offset = 0; offset < ids.Count; offset += perRiga)
                    {
                        var riga = ids.Skip(offset).Take(perRiga).Select(id => geom[id]).ToArray();
                        if (piramide)
                            fasce.Add(riga);
                        var rowH = riga.Max(nodo => nodo.H);
                        double x = CanvasPad;
                        foreach (var g in riga)
                        {
                            g.X = x;
                            g.Y = cursorY + (rowH - g.H) / 2;
                            x += g.W + GapX;
                            maxX = Math.Max(maxX, g.X + g.W);
                            maxY = Math.Max(maxY, g.Y + g.H);
                        }
                        cursorY += rowH + GapY;
                    }
                }
            }
            else
            {
                for (var liv = 0; liv <= maxLivello; liv++)
                {
                    if (!perLivello.TryGetValue(liv, out var ids) || ids.Count == 0)
                        continue;
                    var colW = ids.Max(id => geom[id].W);
                    if (neurale)
                        fasce.Add(ids.Select(id => geom[id]).ToArray());
                    double y = CanvasPad;
                    foreach (var id in ids)
                    {
                        var g = geom[id];
                        g.X = cursorX + (colW - g.W) / 2;
                        g.Y = y;
                        y += g.H + GapY;
                        maxX = Math.Max(maxX, g.X + g.W);
                        maxY = Math.Max(maxY, g.Y + g.H);
                    }
                    cursorX += colW + GapX;
                }
            }

            foreach (var fascia in fasce)
            {
                if (piramide)
                {
                    var scarto = (maxX - fascia.Max(nodo => nodo.X + nodo.W)) / 2;
                    foreach (var nodo in fascia)
                        nodo.X += scarto;
                }
                else
                {
                    var scarto = (maxY - fascia.Max(nodo => nodo.Y + nodo.H)) / 2;
                    foreach (var nodo in fascia)
                        nodo.Y += scarto;
                }
            }
        }

        var wSvg = Math.Ceiling(maxX + CanvasPad);
        var hSvg = Math.Ceiling(maxY + CanvasPad);
        var sb = new StringBuilder();
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 ")
            .Append(F(wSvg)).Append(' ')
            .Append(F(hSvg))
            .Append("\" width=\"").Append(F(wSvg)).Append("\" height=\"").Append(F(hSvg))
            .Append("\" role=\"img\" aria-label=\"Diagramma flusso\">");
        sb.Append("<defs><marker id=\"cmaiArrow\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" ")
            .Append("markerWidth=\"7\" markerHeight=\"7\" orient=\"auto-start-reverse\">")
            .Append("<path d=\"M0 0 L10 5 L0 10 z\" fill=\"#334155\"/></marker></defs>");

        foreach (var a in modello.Archi)
        {
            if (a == null || !geom.TryGetValue(a.Da ?? "", out var da) || !geom.TryGetValue(a.A ?? "", out var aPos))
                continue;
            double x1, y1, x2, y2;
            if (stella)
            {
                // Raggi: dal bordo del hub verso il bordo del satellite.
                var c1x = da.X + da.W / 2;
                var c1y = da.Y + da.H / 2;
                var c2x = aPos.X + aPos.W / 2;
                var c2y = aPos.Y + aPos.H / 2;
                var dx = c2x - c1x;
                var dy = c2y - c1y;
                var len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1) len = 1;
                var ux = dx / len;
                var uy = dy / len;
                x1 = c1x + ux * (da.W / 2);
                y1 = c1y + uy * (da.H / 2);
                x2 = c2x - ux * (aPos.W / 2);
                y2 = c2y - uy * (aPos.H / 2);
            }
            else if (compatto && Math.Abs(da.Y + da.H / 2 - aPos.Y - aPos.H / 2) < 1)
            {
                var avanti = aPos.X >= da.X;
                x1 = avanti ? da.X + da.W : da.X;
                x2 = avanti ? aPos.X : aPos.X + aPos.W;
                y1 = da.Y + da.H / 2;
                y2 = aPos.Y + aPos.H / 2;
            }
            else if (tb)
            {
                x1 = da.X + da.W / 2;
                var indietro = compatto && aPos.Y < da.Y;
                y1 = indietro ? da.Y : da.Y + da.H;
                x2 = aPos.X + aPos.W / 2;
                y2 = indietro ? aPos.Y + aPos.H : aPos.Y;
            }
            else
            {
                x1 = da.X + da.W;
                y1 = da.Y + da.H / 2;
                x2 = aPos.X;
                y2 = aPos.Y + aPos.H / 2;
            }

            sb.Append("<line data-layout-from=\"").Append(WebUtility.HtmlEncode(da.Id))
                .Append("\" data-layout-to=\"").Append(WebUtility.HtmlEncode(aPos.Id))
                .Append("\" x1=\"").Append(F(x1)).Append("\" y1=\"").Append(F(y1))
                .Append("\" x2=\"").Append(F(x2)).Append("\" y2=\"").Append(F(y2))
                .Append("\" stroke=\"#334155\" stroke-width=\"1.5\"");
            if (a.Tratteggiato)
                sb.Append(" stroke-dasharray=\"4 3\"");
            sb.Append(" marker-end=\"url(#cmaiArrow)\"/>");
        }

        foreach (var n in modello.Nodi)
        {
            if (n == null || !geom.TryGetValue(n.Id ?? "", out var g))
                continue;

            sb.Append("<g data-layout-node=\"").Append(WebUtility.HtmlEncode(g.Id))
                .Append("\" data-layout-box=\"").Append(F(g.X)).Append(' ').Append(F(g.Y)).Append(' ')
                .Append(F(g.W)).Append(' ').Append(F(g.H)).Append("\">");
            if (g.Decisione)
            {
                var cx = g.X + g.W / 2;
                var cy = g.Y + g.H / 2;
                var rw = g.W / 2;
                var rh = g.H / 2;
                sb.Append("<polygon points=\"")
                    .Append(F(cx)).Append(',').Append(F(cy - rh)).Append(' ')
                    .Append(F(cx + rw)).Append(',').Append(F(cy)).Append(' ')
                    .Append(F(cx)).Append(',').Append(F(cy + rh)).Append(' ')
                    .Append(F(cx - rw)).Append(',').Append(F(cy))
                    .Append("\" fill=\"#fef3c7\" stroke=\"#b45309\" stroke-width=\"1.2\"/>");
            }
            else
            {
                sb.Append("<rect x=\"").Append(F(g.X)).Append("\" y=\"").Append(F(g.Y))
                    .Append("\" width=\"").Append(F(g.W)).Append("\" height=\"").Append(F(g.H))
                    .Append("\" rx=\"8\" fill=\"#f1f5f9\" stroke=\"#475569\" stroke-width=\"1.2\"/>");
            }

            AppendTestoNodo(sb, g, dimensioneTesto, altezzaRiga);
            sb.Append("</g>");
        }

        sb.Append("</svg>");
        return sb.ToString();
    }

    /// <summary>Hub al centro, satelliti in cerchio (layout «Stella»).</summary>
    static void PosizionaStella(
        GrafoDiagramma modello,
        Dictionary<string, NodoGeom> geom,
        out double maxX,
        out double maxY)
    {
        maxX = CanvasPad;
        maxY = CanvasPad;
        if (geom.Count == 0)
            return;

        var gradi = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in geom.Keys)
            gradi[id] = 0;
        foreach (var a in modello.Archi)
        {
            if (a == null)
                continue;
            var da = (a.Da ?? "").Trim();
            var aId = (a.A ?? "").Trim();
            if (gradi.ContainsKey(da))
                gradi[da]++;
            if (gradi.ContainsKey(aId))
                gradi[aId]++;
        }

        string hubId = geom.Keys.First();
        var maxG = -1;
        foreach (var kv in gradi)
        {
            if (kv.Value > maxG)
            {
                maxG = kv.Value;
                hubId = kv.Key;
            }
        }

        var hub = geom[hubId];
        var satelliti = geom.Values.Where(n => !string.Equals(n.Id, hubId, StringComparison.OrdinalIgnoreCase)).ToList();
        var raggio = 140.0 + Math.Max(hub.W, hub.H) * 0.35;
        if (satelliti.Count > 0)
        {
            var maxSat = satelliti.Max(n => Math.Max(n.W, n.H));
            raggio = Math.Max(raggio, maxSat * 0.7 + 80 + satelliti.Count * 6);
        }

        var cx = CanvasPad + raggio + hub.W / 2 + 40;
        var cy = CanvasPad + raggio + hub.H / 2 + 40;
        hub.X = cx - hub.W / 2;
        hub.Y = cy - hub.H / 2;
        maxX = hub.X + hub.W;
        maxY = hub.Y + hub.H;

        for (var i = 0; i < satelliti.Count; i++)
        {
            var ang = -Math.PI / 2 + 2 * Math.PI * i / Math.Max(1, satelliti.Count);
            var n = satelliti[i];
            n.X = cx + Math.Cos(ang) * raggio - n.W / 2;
            n.Y = cy + Math.Sin(ang) * raggio - n.H / 2;
            maxX = Math.Max(maxX, n.X + n.W);
            maxY = Math.Max(maxY, n.Y + n.H);
        }

        // Trasla in positivo se qualche nodo è sotto CanvasPad.
        var minX = geom.Values.Min(n => n.X);
        var minY = geom.Values.Min(n => n.Y);
        var dx = minX < CanvasPad ? CanvasPad - minX : 0;
        var dy = minY < CanvasPad ? CanvasPad - minY : 0;
        if (dx > 0 || dy > 0)
        {
            maxX = CanvasPad;
            maxY = CanvasPad;
            foreach (var n in geom.Values)
            {
                n.X += dx;
                n.Y += dy;
                maxX = Math.Max(maxX, n.X + n.W);
                maxY = Math.Max(maxY, n.Y + n.H);
            }
        }
    }

    /// <summary>Disegna le etichette con la stessa dimensione usata per calcolare i nodi.</summary>
    static void AppendTestoNodo(StringBuilder sb, NodoGeom g, double dimensioneTesto, double altezzaRiga)
    {
        var cx = g.X + g.W / 2;
        var blockH = g.Lines.Length * altezzaRiga;
        var y0 = g.Y + (g.H - blockH) / 2 + altezzaRiga * 0.78;
        sb.Append("<text x=\"").Append(F(cx)).Append("\" y=\"").Append(F(y0))
            .Append("\" text-anchor=\"middle\" font-family=\"Segoe UI, system-ui, sans-serif\" font-size=\"")
            .Append(F(dimensioneTesto)).Append("\" fill=\"#0f172a\">");
        for (var i = 0; i < g.Lines.Length; i++)
        {
            if (i == 0)
            {
                sb.Append(WebUtility.HtmlEncode(g.Lines[i]));
            }
            else
            {
                sb.Append("<tspan x=\"").Append(F(cx)).Append("\" dy=\"").Append(F(altezzaRiga)).Append("\">")
                    .Append(WebUtility.HtmlEncode(g.Lines[i]))
                    .Append("</tspan>");
            }
        }
        sb.Append("</text>");
    }

    static string[] SpezzaEtichetta(string s)
    {
        s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        if (s.Length == 0)
            return new[] { "?" };

        var linee = new List<string>();
        var resto = s;
        while (resto.Length > 0 && linee.Count < MaxLines)
        {
            if (resto.Length <= MaxCharsPerLine)
            {
                linee.Add(resto);
                resto = "";
                break;
            }

            var chunk = resto.Substring(0, MaxCharsPerLine);
            var lastSpace = chunk.LastIndexOf(' ');
            var lastBreak = Math.Max(lastSpace, chunk.LastIndexOfAny(new[] { '-', '/', '=', ',', ';' }));
            int take;
            if (lastBreak >= MaxCharsPerLine / 3)
                take = lastBreak + (lastSpace == lastBreak ? 0 : 1);
            else
                take = MaxCharsPerLine;

            if (lastBreak >= MaxCharsPerLine / 3 && lastSpace == lastBreak)
            {
                linee.Add(resto.Substring(0, lastBreak).TrimEnd());
                resto = resto.Substring(lastBreak + 1).TrimStart();
            }
            else if (lastBreak >= MaxCharsPerLine / 3)
            {
                linee.Add(resto.Substring(0, take).TrimEnd());
                resto = resto.Substring(take).TrimStart();
            }
            else
            {
                linee.Add(resto.Substring(0, take));
                resto = resto.Substring(take);
            }
        }

        if (resto.Length > 0)
        {
            var ultima = linee[linee.Count - 1];
            if (ultima.Length > 1)
                linee[linee.Count - 1] = ultima.Substring(0, Math.Min(ultima.Length, MaxCharsPerLine - 1)) + "…";
            else
                linee[linee.Count - 1] = ultima + "…";
        }

        return linee.ToArray();
    }

    static Dictionary<string, int> CalcolaLivelli(GrafoDiagramma g, bool tb)
    {
        var ids = g.Nodi.Where(n => n != null && !string.IsNullOrWhiteSpace(n.Id))
            .Select(n => n.Id!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var incoming = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var outgoing = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids)
        {
            incoming[id] = 0;
            outgoing[id] = new List<string>();
        }

        foreach (var a in g.Archi)
        {
            var da = (a.Da ?? "").Trim();
            var aId = (a.A ?? "").Trim();
            if (!outgoing.ContainsKey(da) || !incoming.ContainsKey(aId))
                continue;
            outgoing[da].Add(aId);
            incoming[aId]++;
        }

        // Kahn / BFS: ogni nodo in coda al massimo una volta. Cicli → livello 0, niente loop infinito.
        var livello = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var indeg = new Dictionary<string, int>(incoming, StringComparer.OrdinalIgnoreCase);
        var q = new Queue<string>();
        foreach (var id in ids)
        {
            if (indeg[id] == 0)
            {
                livello[id] = 0;
                q.Enqueue(id);
            }
        }

        if (q.Count == 0 && ids.Count > 0)
        {
            // Grafo tutto ciclico: parte da un nodo e spezza.
            livello[ids[0]] = 0;
            indeg[ids[0]] = 0;
            q.Enqueue(ids[0]);
        }

        var visitati = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (q.Count > 0)
        {
            var u = q.Dequeue();
            if (!visitati.Add(u))
                continue;
            var lu = livello[u];
            foreach (var v in outgoing[u])
            {
                if (!indeg.ContainsKey(v))
                    continue;
                indeg[v] = Math.Max(0, indeg[v] - 1);
                var candidato = lu + 1;
                if (!livello.TryGetValue(v, out var lv) || candidato > lv)
                    livello[v] = candidato;
                // Enqueue solo quando tutti i predecessori DAG sono stati visti (o già in coda una volta).
                if (indeg[v] == 0 && !visitati.Contains(v))
                    q.Enqueue(v);
            }
        }

        // Nodi ancora in ciclo / non raggiunti: livello 0 (layout piatto, niente hang).
        foreach (var id in ids)
        {
            if (!livello.ContainsKey(id))
                livello[id] = 0;
        }

        _ = tb;
        return livello;
    }

    static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}
