using System.Collections.Generic;

namespace CodeMasterAI.Helper;

public enum GravitaRilievo
{
    Info = 0,
    Media = 1,
    Alta = 2
}

public sealed class Rilievo
{
    public string Regola { get; set; } = "";
    public string Titolo { get; set; } = "";
    public GravitaRilievo Gravita { get; set; }
    public string File { get; set; } = "";
    public int Riga { get; set; }
    public string Estratto { get; set; } = "";
    public string Spiegazione { get; set; } = "";
    public string Categoria { get; set; } = "";

    public string Posizione => File + ":" + Riga;
}

public sealed class RapportoAnalisi
{
    public List<Rilievo> Rilievi { get; } = new List<Rilievo>();
    public int FileAnalizzati { get; set; }
    public int RigheTotali { get; set; }
    public int FileCs { get; set; }
    public int FileVb { get; set; }
    public int FileFs { get; set; }
    public List<string> MetodiLunghi { get; } = new List<string>();
}
