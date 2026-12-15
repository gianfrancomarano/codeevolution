using System;
using System.Collections.Generic;
using System.Linq;

namespace CodeMasterAI.Helper;

/// <summary>
/// Normalizza un <see cref="GrafoDiagramma"/> prima di MSAGL:
/// etichette corte, niente isole Si/No, una sola componente connessa principale.
/// </summary>
public static class GrafoIgiene
{
    public const int MaxEtichettaCaratteri = 40;

    /// <summary>
    /// True se il grafo è utilizzabile per PNG (almeno 2 nodi e 1 arco dopo igiene).
    /// </summary>
    public static bool ProvaNormalizza(GrafoDiagramma? modello, out string errore)
    {
        errore = "";
        if (modello == null)
        {
            errore = "Grafo assente.";
            return false;
        }
        TroncaEtichette(modello);
        RimuoviNodiRispostaOrfani(modello);
        TieniComponentePrincipale(modello);
        if (modello.Nodi.Count < 2 || modello.Archi.Count < 1)
        {
            errore = "Diagramma non utilizzabile (troppo frammentato o senza collegamenti).";
            return false;
        }
        return true;
    }

    private static void TroncaEtichette(GrafoDiagramma g)
    {
        foreach (var n in g.Nodi)
        {
            if (n == null)
                continue;
            n.Etichetta = Tronca(n.Etichetta, MaxEtichettaCaratteri);
            if (string.IsNullOrWhiteSpace(n.Etichetta))
                n.Etichetta = n.Id ?? "";
        }
        foreach (var a in g.Archi)
        {
            if (a == null || string.IsNullOrWhiteSpace(a.Etichetta))
                continue;
            a.Etichetta = Tronca(a.Etichetta, 24);
        }
    }

    private static string Tronca(string? s, int max)
    {
        var t = (s ?? "").Replace('\n', ' ').Replace('\r', ' ').Trim();
        while (t.IndexOf("  ", StringComparison.Ordinal) >= 0)
            t = t.Replace("  ", " ");
        if (t.Length <= max)
            return t;
        if (max <= 1)
            return "…";
        return t.Substring(0, max - 1).TrimEnd() + "…";
    }

    /// <summary>Nodi il cui id/etichetta è solo Si/No/Yes senza senso se isolati o foglia inutile.</summary>
    private static void RimuoviNodiRispostaOrfani(GrafoDiagramma g)
    {
        var grado = CalcolaGrado(g);
        var daRimuovere = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in g.Nodi)
        {
            if (n == null || string.IsNullOrWhiteSpace(n.Id))
                continue;
            if (!ESoloRispostaSiNo(n.Id) && !ESoloRispostaSiNo(n.Etichetta))
                continue;
            var gr = grado.TryGetValue(n.Id.Trim(), out var v) ? v : 0;
            if (gr <= 1)
                daRimuovere.Add(n.Id.Trim());
        }
        if (daRimuovere.Count == 0)
            return;
        g.Nodi.RemoveAll(n => n != null && daRimuovere.Contains((n.Id ?? "").Trim()));
        g.Archi.RemoveAll(a =>
            a == null
            || daRimuovere.Contains((a.Da ?? "").Trim())
            || daRimuovere.Contains((a.A ?? "").Trim()));
    }

    private static bool ESoloRispostaSiNo(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
            return false;
        var t = s!.Trim();
        return string.Equals(t, "si", StringComparison.OrdinalIgnoreCase)
               || string.Equals(t, "sì", StringComparison.OrdinalIgnoreCase)
               || string.Equals(t, "no", StringComparison.OrdinalIgnoreCase)
               || string.Equals(t, "yes", StringComparison.OrdinalIgnoreCase)
               || string.Equals(t, "true", StringComparison.OrdinalIgnoreCase)
               || string.Equals(t, "false", StringComparison.OrdinalIgnoreCase)
               || string.Equals(t, "ok", StringComparison.OrdinalIgnoreCase);
    }

    private static void TieniComponentePrincipale(GrafoDiagramma g)
    {
        var ids = g.Nodi
            .Where(n => n != null && !string.IsNullOrWhiteSpace(n.Id))
            .Select(n => n.Id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (ids.Count == 0)
            return;
        var adj = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids)
            adj[id] = new List<string>();
        foreach (var a in g.Archi)
        {
            if (a == null || string.IsNullOrWhiteSpace(a.Da) || string.IsNullOrWhiteSpace(a.A))
                continue;
            var da = a.Da.Trim();
            var aId = a.A.Trim();
            if (!adj.ContainsKey(da))
                adj[da] = new List<string>();
            if (!adj.ContainsKey(aId))
                adj[aId] = new List<string>();
            adj[da].Add(aId);
            adj[aId].Add(da);
        }
        var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var componenti = new List<HashSet<string>>();
        foreach (var id in ids)
        {
            if (visti.Contains(id))
                continue;
            var comp = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var coda = new Queue<string>();
            coda.Enqueue(id);
            visti.Add(id);
            while (coda.Count > 0)
            {
                var cur = coda.Dequeue();
                comp.Add(cur);
                if (!adj.TryGetValue(cur, out var vicini) || vicini == null)
                    continue;
                foreach (var v in vicini)
                {
                    if (visti.Add(v))
                        coda.Enqueue(v);
                }
            }
            componenti.Add(comp);
        }
        if (componenti.Count <= 1)
        {
            // togli nodi senza archi se esiste almeno un arco altrove
            if (g.Archi.Count > 0)
            {
                var inArco = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var a in g.Archi)
                {
                    if (a == null) continue;
                    if (!string.IsNullOrWhiteSpace(a.Da)) inArco.Add(a.Da.Trim());
                    if (!string.IsNullOrWhiteSpace(a.A)) inArco.Add(a.A.Trim());
                }
                g.Nodi.RemoveAll(n => n == null || !inArco.Contains((n.Id ?? "").Trim()));
            }
            return;
        }
        var migliore = ScegliComponente(g, componenti);
        g.Nodi.RemoveAll(n => n == null || !migliore.Contains((n.Id ?? "").Trim()));
        g.Archi.RemoveAll(a =>
            a == null
            || !migliore.Contains((a.Da ?? "").Trim())
            || !migliore.Contains((a.A ?? "").Trim()));
    }

    private static HashSet<string> ScegliComponente(
        GrafoDiagramma g, List<HashSet<string>> componenti)
    {
        HashSet<string>? preferita = null;
        foreach (var c in componenti)
        {
            if (ContieneAvvio(g, c))
            {
                if (preferita == null || c.Count > preferita.Count)
                    preferita = c;
            }
        }
        if (preferita != null)
            return preferita;
        return componenti.OrderByDescending(c => c.Count).First();
    }

    private static bool ContieneAvvio(GrafoDiagramma g, HashSet<string> comp)
    {
        foreach (var n in g.Nodi)
        {
            if (n == null || string.IsNullOrWhiteSpace(n.Id))
                continue;
            if (!comp.Contains(n.Id.Trim()))
                continue;
            var t = ((n.Etichetta ?? "") + " " + n.Id).ToLowerInvariant();
            if (t.IndexOf("avvio", StringComparison.Ordinal) >= 0
                || t.IndexOf("start", StringComparison.Ordinal) >= 0
                || t.IndexOf("load", StringComparison.Ordinal) >= 0
                || t.IndexOf("menu", StringComparison.Ordinal) >= 0
                || t.IndexOf("application", StringComparison.Ordinal) >= 0)
                return true;
        }
        return false;
    }

    private static Dictionary<string, int> CalcolaGrado(GrafoDiagramma g)
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in g.Nodi)
        {
            if (n == null || string.IsNullOrWhiteSpace(n.Id))
                continue;
            d[n.Id.Trim()] = 0;
        }
        foreach (var a in g.Archi)
        {
            if (a == null) continue;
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
}
