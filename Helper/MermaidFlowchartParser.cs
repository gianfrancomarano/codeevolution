using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace CodeMasterAI.Helper;

/// <summary>
/// Parser sottoinsieme Mermaid flowchart/graph → <see cref="GrafoDiagramma"/>.
/// Supporta nodi (anche A["etichetta"]), archi e contenuto dentro subgraph.
/// </summary>
public static class MermaidFlowchartParser
{
    private static readonly Regex RxDirettiva = new Regex(
        @"^\s*(flowchart|graph)\s+(TB|TD|BT|RL|LR)?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RxNodo = new Regex(
        @"^\s*([A-Za-z_][\w]*)\s*"
        + @"(?:\[[""']([^""']*)[""']\]|\[([^\]]*)\]|\([""']([^""']*)[""']\)|\(([^\)]*)\)|\{([^\}]*)\}|\(\(([^\)]*)\)\)|>[^]]*\]|\[\[[^\]]*\]\])"
        + @"\s*$",
        RegexOptions.Compiled);
    private static readonly Regex RxArco = new Regex(
        @"([A-Za-z_][\w]*)(?:\s*(?:\[[""'][^""']*[""']\]|\[[^\]]*\]|\([""'][^""']*[""']\)|\([^\)]*\)|\{[^\}]*\}|\(\([^\)]*\)\)|>[^]]*\]|\[\[[^\]]*\]\]))?\s*"
        + @"((?:--+>|==+>|\.?-+\.?>|--o|--x|-\.-+>))\s*(?:\|([^|]*)\|)?\s*"
        + @"([A-Za-z_][\w]*)",
        RegexOptions.Compiled);
    private static readonly Regex RxIdInLinea = new Regex(
        @"\b([A-Za-z_][\w]*)\s*"
        + @"(?:\[[""']([^""']*)[""']\]|\[([^\]]*)\]|\([""']([^""']*)[""']\)|\(([^\)]*)\)|\{([^\}]*)\}|\(\(([^\)]*)\)\)|>[^]]*\]|\[\[[^\]]*\]\])",
        RegexOptions.Compiled);

    public static bool ProvaAnalizza(string? sorgente, out GrafoDiagramma grafo, out string errore)
    {
        grafo = new GrafoDiagramma();
        errore = "";
        var t = (sorgente ?? "").Trim().TrimStart('\uFEFF');
        if (t.Length == 0)
        {
            errore = "Diagramma vuoto.";
            return false;
        }
        var linee = t.Replace("\r\n", "\n").Split('\n');
        var i0 = 0;
        while (i0 < linee.Length && string.IsNullOrWhiteSpace(PulisciCommento(linee[i0])))
            i0++;
        if (i0 >= linee.Length)
        {
            errore = "Diagramma vuoto.";
            return false;
        }
        var prima = PulisciCommento(linee[i0]).Trim();
        if (prima.StartsWith("classDiagram", StringComparison.OrdinalIgnoreCase)
            || prima.StartsWith("sequenceDiagram", StringComparison.OrdinalIgnoreCase)
            || prima.StartsWith("mindmap", StringComparison.OrdinalIgnoreCase)
            || prima.StartsWith("erDiagram", StringComparison.OrdinalIgnoreCase)
            || prima.StartsWith("stateDiagram", StringComparison.OrdinalIgnoreCase))
        {
            errore = "Questo tipo di diagramma non è supportato (solo flowchart/graph). "
                     + "Usa un flowchart (es. flowchart TB) con nodi e frecce.";
            return false;
        }
        var mDir = RxDirettiva.Match(prima);
        if (mDir.Success)
        {
            var dir = (mDir.Groups[2].Value ?? "").Trim().ToUpperInvariant();
            if (dir == "TD" || dir.Length == 0)
                dir = "TB";
            grafo.Direzione = dir;
            i0++;
        }
        else
            grafo.Direzione = "TB";

        var nodi = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var decisioni = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var archi = new List<GrafoArco>();
        for (var i = i0; i < linee.Length; i++)
        {
            var line = PulisciCommento(linee[i]).Trim();
            if (line.Length == 0)
                continue;
            if (line.StartsWith("subgraph", StringComparison.OrdinalIgnoreCase)
                || string.Equals(line, "end", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("classDef", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("class ", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("style ", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("linkStyle", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("click ", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("direction ", StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (Match mn in RxIdInLinea.Matches(line))
                AssicuraNodo(nodi, decisioni, mn.Groups[1].Value, LabelDaGruppi(mn), EDecisione(mn));

            var mSolo = RxNodo.Match(line);
            if (mSolo.Success && !HaArco(line))
            {
                AssicuraNodo(nodi, decisioni, mSolo.Groups[1].Value, LabelDaGruppi(mSolo), EDecisione(mSolo));
                continue;
            }

            var pos = 0;
            while (pos < line.Length)
            {
                var m = RxArco.Match(line, pos);
                if (!m.Success)
                    break;
                var da = m.Groups[1].Value;
                var freccia = (m.Groups[2].Value ?? "").Trim();
                var et = (m.Groups[3].Value ?? "").Trim();
                var a = m.Groups[4].Value;
                AssicuraNodo(nodi, decisioni, da, null, false);
                AssicuraNodo(nodi, decisioni, a, null, false);
                archi.Add(new GrafoArco
                {
                    Da = da,
                    A = a,
                    Etichetta = et,
                    Tratteggiato = freccia.IndexOf('.') >= 0
                });
                pos = m.Groups[4].Index + m.Groups[4].Length;
            }
        }

        if (nodi.Count == 0)
        {
            errore = "Nessun nodo riconosciuto. Usa sintassi flowchart, es.:\n"
                     + "flowchart TB\n  A[Modulo] --> B[Servizio]";
            return false;
        }
        foreach (var kv in nodi)
        {
            grafo.Nodi.Add(new GrafoNodo
            {
                Id = kv.Key,
                Etichetta = kv.Value,
                Decisione = decisioni.Contains(kv.Key)
            });
        }
        grafo.Archi.AddRange(archi);
        return true;
    }

    private static string LabelDaGruppi(Match m)
    {
        for (var i = 2; i < m.Groups.Count; i++)
        {
            if (m.Groups[i].Success && !string.IsNullOrWhiteSpace(m.Groups[i].Value))
                return DecodificaLabel(m.Groups[i].Value);
        }
        return "";
    }

    /// <summary>Gruppo 6 = contenuto di {…} nei pattern nodo / id-in-linea.</summary>
    private static bool EDecisione(Match m) =>
        m != null && m.Groups.Count > 6 && m.Groups[6].Success;

    private static bool HaArco(string line) =>
        line.IndexOf("-->", StringComparison.Ordinal) >= 0
        || line.IndexOf("---", StringComparison.Ordinal) >= 0
        || line.IndexOf("-.->", StringComparison.Ordinal) >= 0
        || line.IndexOf("==>", StringComparison.Ordinal) >= 0;

    private static void AssicuraNodo(
        Dictionary<string, string> nodi,
        HashSet<string> decisioni,
        string id,
        string? etichetta,
        bool decisione)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;
        var lab = DecodificaLabel(etichetta);
        if (!nodi.ContainsKey(id))
            nodi[id] = string.IsNullOrWhiteSpace(lab) ? id : lab;
        else if (!string.IsNullOrWhiteSpace(lab) && string.Equals(nodi[id], id, StringComparison.Ordinal))
            nodi[id] = lab;
        if (decisione)
            decisioni.Add(id);
    }

    private static string DecodificaLabel(string? lab)
    {
        if (string.IsNullOrWhiteSpace(lab))
            return "";
        var t = lab!.Trim().Trim('"').Trim('\'');
        t = Regex.Replace(t, "<br\\s*/?>", "\n", RegexOptions.IgnoreCase);
        return t.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");
    }

    private static string PulisciCommento(string line)
    {
        if (string.IsNullOrEmpty(line))
            return "";
        var i = line.IndexOf("%%", StringComparison.Ordinal);
        if (i < 0)
            return line;
        return line.Substring(0, i);
    }
}
