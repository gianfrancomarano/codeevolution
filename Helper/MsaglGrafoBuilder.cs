using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Msagl.Drawing;
using Microsoft.Msagl.Layout.Layered;
using Microsoft.Msagl.Layout.MDS;

namespace CodeMasterAI.Helper;

/// <summary>Converte <see cref="GrafoDiagramma"/> in <see cref="Graph"/> MSAGL (layout e stile da riunione).</summary>
public static class MsaglGrafoBuilder
{
    private static readonly Color BordoNeutro = new Color(55, 71, 79);
    private static readonly Color TestoNodo = new Color(33, 33, 33);
    private static readonly Color Arco = new Color(97, 97, 97);

    public static Graph Crea(GrafoDiagramma modello) =>
        Crea(modello, disposizione: null);

    /// <summary>
    /// Stesso grafo con layout allineato alle disposizioni chat
    /// (Flowchart, Piramide, Neurale, Orizzontale, Compatto, Stella).
    /// </summary>
    public static Graph Crea(GrafoDiagramma modello, string? disposizione)
    {
        if (modello == null)
            throw new ArgumentNullException(nameof(modello));
        var nome = (disposizione ?? "").Trim();
        var g = new Graph("cmai");
        g.Attr.LayerDirection = DirezioneDaDisposizione(nome, modello.Direzione);
        g.Attr.BackgroundColor = Color.White;
        g.Attr.Margin = 96;
        g.Attr.OptimizeLabelPositions = true;
        g.Attr.NodeSeparation = 56;
        g.Attr.LayerSeparation = 80;
        g.Attr.MinNodeWidth = 96;
        g.Attr.MinNodeHeight = 40;

        var gradi = CalcolaGradi(modello);
        var hubId = TrovaHub(gradi);
        foreach (var n in modello.Nodi)
        {
            if (n == null || string.IsNullOrWhiteSpace(n.Id))
                continue;
            var id = n.Id.Trim();
            var testo = string.IsNullOrWhiteSpace(n.Etichetta) ? id : n.Etichetta.Trim();
            var node = g.AddNode(id);
            node.LabelText = testo;
            if (node.Label != null)
            {
                node.Label.FontName = "Segoe UI";
                node.Label.FontSize = 14;
                node.Label.FontColor = TestoNodo;
            }
            var stile = ScegliStile(testo, id, string.Equals(id, hubId, StringComparison.OrdinalIgnoreCase));
            var decisione = n.Decisione || TestoSembraDecisione(testo);
            node.Attr.Shape = decisione ? Shape.Diamond : Shape.Box;
            node.Attr.FillColor = stile.Fill;
            node.Attr.Color = stile.Border;
            node.Attr.LineWidth = stile.LineWidth;
            if (!decisione)
            {
                node.Attr.XRadius = 10;
                node.Attr.YRadius = 10;
            }
            node.Attr.LabelMargin = 14;
            node.Attr.Padding = 10;
        }
        foreach (var a in modello.Archi)
        {
            if (a == null || string.IsNullOrWhiteSpace(a.Da) || string.IsNullOrWhiteSpace(a.A))
                continue;
            if (g.FindNode(a.Da) == null)
                AggiungiNodoFallback(g, a.Da);
            if (g.FindNode(a.A) == null)
                AggiungiNodoFallback(g, a.A);
            var edge = g.AddEdge(a.Da, a.A);
            if (!string.IsNullOrWhiteSpace(a.Etichetta))
            {
                edge.LabelText = a.Etichetta.Trim();
                if (edge.Label != null)
                {
                    edge.Label.FontName = "Segoe UI";
                    edge.Label.FontSize = 14;
                    edge.Label.FontColor = new Color(66, 66, 66);
                }
            }
            edge.Attr.Color = Arco;
            edge.Attr.LineWidth = 1.4;
            if (a.Tratteggiato)
                edge.Attr.AddStyle(Microsoft.Msagl.Drawing.Style.Dashed);
        }

        ApplicaLayoutDisposizione(g, nome, gradi);
        return g;
    }

    static LayerDirection DirezioneDaDisposizione(string nome, string? direzioneModello)
    {
        if (string.Equals(nome, "Orizzontale", StringComparison.OrdinalIgnoreCase)
            || string.Equals(nome, "Neurale", StringComparison.OrdinalIgnoreCase))
            return LayerDirection.LR;
        if (string.Equals(nome, "Flowchart", StringComparison.OrdinalIgnoreCase)
            || string.Equals(nome, "Piramide", StringComparison.OrdinalIgnoreCase)
            || string.Equals(nome, "Compatto", StringComparison.OrdinalIgnoreCase)
            || string.Equals(nome, "Stella", StringComparison.OrdinalIgnoreCase))
            return LayerDirection.TB;
        return Direzione(direzioneModello);
    }

    static void ApplicaLayoutDisposizione(
        Graph g,
        string nome,
        Dictionary<string, int> gradi)
    {
        var nNodi = g.NodeCount;
        var maxGrado = gradi.Count == 0 ? 0 : gradi.Values.Max();
        var forzaMds = string.Equals(nome, "Neurale", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(nome, "Stella", StringComparison.OrdinalIgnoreCase);
        var forzaSugiyama = string.Equals(nome, "Flowchart", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(nome, "Piramide", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(nome, "Orizzontale", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(nome, "Compatto", StringComparison.OrdinalIgnoreCase);
        var catena = maxGrado <= 3 || nNodi <= 12;
        var usaMds = forzaMds
                     || (!forzaSugiyama && !catena && maxGrado >= 5 && maxGrado >= Math.Max(4, nNodi / 3));

        if (usaMds)
        {
            var sep = string.Equals(nome, "Stella", StringComparison.OrdinalIgnoreCase) ? 56 : 48;
            g.LayoutAlgorithmSettings = new MdsLayoutSettings
            {
                NodeSeparation = sep,
                ScaleX = 1.0,
                ScaleY = 1.0,
                AdjustScale = false,
                PivotNumber = Math.Min(50, Math.Max(10, nNodi)),
                IterationsWithMajorization = 30
            };
            return;
        }

        var nodeSep = 52.0;
        var layerSep = 72.0;
        if (string.Equals(nome, "Compatto", StringComparison.OrdinalIgnoreCase))
        {
            nodeSep = 36;
            layerSep = 52;
            g.Attr.NodeSeparation = 36;
            g.Attr.LayerSeparation = 52;
        }
        else if (string.Equals(nome, "Piramide", StringComparison.OrdinalIgnoreCase))
        {
            nodeSep = 48;
            layerSep = 88;
            g.Attr.LayerSeparation = 88;
        }

        g.LayoutAlgorithmSettings = new SugiyamaLayoutSettings
        {
            NodeSeparation = nodeSep,
            LayerSeparation = layerSep,
            MinNodeWidth = 100,
            MinNodeHeight = 42,
            AspectRatio = 0
        };
    }

    private static void AggiungiNodoFallback(Graph g, string id)
    {
        var node = g.AddNode(id);
        node.LabelText = id;
        if (node.Label != null)
        {
            node.Label.FontName = "Segoe UI";
            node.Label.FontSize = 14;
            node.Label.FontColor = TestoNodo;
        }
        var stile = ScegliStile(id, id, hub: false);
        node.Attr.Shape = Shape.Box;
        node.Attr.FillColor = stile.Fill;
        node.Attr.Color = stile.Border;
        node.Attr.LineWidth = stile.LineWidth;
        node.Attr.XRadius = 10;
        node.Attr.YRadius = 10;
        node.Attr.LabelMargin = 14;
        node.Attr.Padding = 10;
    }

    private static Dictionary<string, int> CalcolaGradi(GrafoDiagramma modello)
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in modello.Nodi)
        {
            if (n == null || string.IsNullOrWhiteSpace(n.Id))
                continue;
            d[n.Id.Trim()] = 0;
        }
        foreach (var a in modello.Archi)
        {
            if (a == null)
                continue;
            if (!string.IsNullOrWhiteSpace(a.Da))
            {
                var da = a.Da.Trim();
                d[da] = (d.TryGetValue(da, out var v) ? v : 0) + 1;
            }
            if (!string.IsNullOrWhiteSpace(a.A))
            {
                var aId = a.A.Trim();
                d[aId] = (d.TryGetValue(aId, out var v) ? v : 0) + 1;
            }
        }
        return d;
    }

    private static string? TrovaHub(Dictionary<string, int> gradi)
    {
        if (gradi == null || gradi.Count == 0)
            return null;
        string? best = null;
        var max = 0;
        foreach (var kv in gradi)
        {
            if (kv.Value > max)
            {
                max = kv.Value;
                best = kv.Key;
            }
        }
        return max >= 5 ? best : null;
    }

    private sealed class StileNodo
    {
        public Color Fill;
        public Color Border;
        public double LineWidth;
        public StileNodo(Color fill, Color border, double lineWidth)
        {
            Fill = fill;
            Border = border;
            LineWidth = lineWidth;
        }
    }

    private static StileNodo ScegliStile(string testo, string id, bool hub)
    {
        var t = (testo ?? "") + " " + (id ?? "");
        Color fill;
        Color border;
        if (Contiene(t, "Presentation") || Contiene(t, "UI") || Contiene(t, "Wpf"))
        {
            fill = new Color(227, 242, 253);
            border = new Color(25, 118, 210);
        }
        else if (Contiene(t, "Business") || Contiene(t, "Domain") || Contiene(t, "Servizio"))
        {
            fill = new Color(243, 229, 245);
            border = new Color(142, 36, 170);
        }
        else if (Contiene(t, "Data") || Contiene(t, "Db") || Contiene(t, "Sql") || Contiene(t, "Repository"))
        {
            fill = new Color(232, 245, 233);
            border = new Color(56, 142, 60);
        }
        else if (Contiene(t, "Shared") || Contiene(t, "Helper") || Contiene(t, "Common"))
        {
            fill = new Color(255, 243, 224);
            border = new Color(239, 108, 0);
        }
        else if (Contiene(t, "Library") || Contiene(t, "Libreria") || Contiene(t, "SDK"))
        {
            fill = new Color(225, 245, 254);
            border = new Color(2, 136, 209);
        }
        else if (Contiene(t, "WinExe"))
        {
            fill = new Color(232, 245, 233);
            border = new Color(46, 125, 50);
        }
        else if (Contiene(t, "Exe") || Contiene(t, "Utility"))
        {
            fill = new Color(255, 236, 179);
            border = new Color(245, 124, 0);
        }
        else
        {
            fill = new Color(236, 239, 241);
            border = BordoNeutro;
        }
        var lw = hub ? 2.6 : 1.6;
        if (hub)
        {
            fill = new Color(
                (byte)Math.Max(0, fill.R - 12),
                (byte)Math.Max(0, fill.G - 8),
                (byte)Math.Max(0, fill.B - 4));
            border = new Color(
                (byte)Math.Max(0, border.R - 20),
                (byte)Math.Max(0, border.G - 20),
                (byte)Math.Max(0, border.B - 10));
        }
        return new StileNodo(fill, border, lw);
    }

    private static bool Contiene(string testo, string pezzo) =>
        !string.IsNullOrEmpty(testo)
        && testo.IndexOf(pezzo, StringComparison.OrdinalIgnoreCase) >= 0;

    private static bool TestoSembraDecisione(string? testo)
    {
        var t = (testo ?? "").Trim();
        if (t.Length == 0)
            return false;
        if (t.EndsWith("?", StringComparison.Ordinal))
            return true;
        return Contiene(t, " ok?") || Contiene(t, "sì/no") || Contiene(t, "si/no");
    }

    private static LayerDirection Direzione(string? dir)
    {
        switch ((dir ?? "TB").Trim().ToUpperInvariant())
        {
            case "LR": return LayerDirection.LR;
            case "RL": return LayerDirection.RL;
            case "BT": return LayerDirection.BT;
            default: return LayerDirection.TB;
        }
    }
}
