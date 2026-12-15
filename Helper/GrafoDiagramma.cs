using System.Collections.Generic;

namespace CodeMasterAI.Helper;

/// <summary>Grafo semplice nodi/archi (flowchart) per MSAGL.</summary>
public sealed class GrafoDiagramma
{
    public string Direzione { get; set; } = "TB";
    public List<GrafoNodo> Nodi { get; } = new List<GrafoNodo>();
    public List<GrafoArco> Archi { get; } = new List<GrafoArco>();
}

public sealed class GrafoNodo
{
    public string Id { get; set; } = "";
    public string Etichetta { get; set; } = "";
    /// <summary>True se nel Mermaid era un nodo decisione {…}.</summary>
    public bool Decisione { get; set; }
}

public sealed class GrafoArco
{
    public string Da { get; set; } = "";
    public string A { get; set; } = "";
    public string Etichetta { get; set; } = "";
    /// <summary>True se Mermaid usava un arco tratteggiato (-.-> / …).</summary>
    public bool Tratteggiato { get; set; }
}
