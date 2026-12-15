using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CodeMasterAI.Helper;

/// <summary>
/// Cache di sessione dell'analisi già effettuata sul perimetro del dialogo.
/// Evita di rinviare i corpi sorgente e rifare l'analisi a blocchi ad ogni follow-up.
/// </summary>
public sealed class CacheAnalisiDialogo
{
    private string _chiavePerimetro = "";
    private string _sintesi = "";
    private string _domandaOriginale = "";
    private readonly List<string> _fileValutati = new List<string>();

    public bool HaValore =>
        !string.IsNullOrWhiteSpace(_sintesi) && _fileValutati.Count > 0;

    public string ChiavePerimetro => _chiavePerimetro ?? "";

    public string DomandaOriginale => _domandaOriginale ?? "";

    public IReadOnlyList<string> FileValutati => _fileValutati;

    public void Azzera()
    {
        _chiavePerimetro = "";
        _sintesi = "";
        _domandaOriginale = "";
        _fileValutati.Clear();
    }

    /// <summary>Ripristino da store (fingerprint già validato dal caller).</summary>
    public void Ripristina(string chiavePerimetro, string sintesi, string domanda, IEnumerable<string>? fileValutati)
    {
        Azzera();
        if (string.IsNullOrWhiteSpace(sintesi))
            return;
        var files = NormalizzaFile(fileValutati);
        if (files.Count == 0)
            return;
        _chiavePerimetro = chiavePerimetro ?? "";
        _sintesi = sintesi.Trim();
        _domandaOriginale = (domanda ?? "").Trim();
        _fileValutati.AddRange(files);
    }

    public string SintesiSnapshot => _sintesi ?? "";

    public void Salva(
        IList<string>? radiciPerimetro,
        IEnumerable<string>? fileValutati,
        string? sintesiRisposta,
        string? domandaOriginale)
    {
        if (string.IsNullOrWhiteSpace(sintesiRisposta))
            return;
        var sintesi = sintesiRisposta!;
        if (sintesi.StartsWith("Errore:", StringComparison.Ordinal)
            || sintesi.StartsWith("(annullato)", StringComparison.Ordinal))
            return;
        var files = NormalizzaFile(fileValutati);
        if (files.Count == 0)
            return;
        _chiavePerimetro = ChiaveDaRadici(radiciPerimetro);
        _sintesi = sintesi.Trim();
        _domandaOriginale = (domandaOriginale ?? "").Trim();
        _fileValutati.Clear();
        _fileValutati.AddRange(files);
    }

    public bool PuoRiusare(IList<string>? radiciCorrenti, string? domanda)
    {
        if (!HaValore)
            return false;
        if (DomandaForzaRianalisi(domanda))
            return false;
        var chiave = ChiaveDaRadici(radiciCorrenti);
        return string.Equals(_chiavePerimetro ?? "", chiave ?? "", StringComparison.OrdinalIgnoreCase);
    }

    public string BloccoContesto()
    {
        var sb = new StringBuilder();
        sb.AppendLine("DIALOGO CONTINUATIVO — analisi già effettuata sullo stesso perimetro.");
        sb.AppendLine("Rispondi come SEGUITO di questa analisi: non ripetere inventario, sweep solution né riletture a caso dei file già elencati.");
        sb.AppendLine("NON rianalizzare da zero: riusa i risultati sotto e tratta la domanda corrente come passo successivo.");
        sb.AppendLine("Espandi (tool/letture) SOLO se la domanda nuova richiede dati assenti sotto; dichiara le lacune senza rifare il lavoro già fatto.");
        sb.AppendLine("Se servono altri sorgenti, cita i nomi file esatti. Solo se introvabili: \"## Cosa serve da te\". Non inventare collegamenti.");
        if (!string.IsNullOrWhiteSpace(_domandaOriginale))
            sb.AppendLine("Domanda che ha prodotto l'analisi: " + _domandaOriginale);
        sb.AppendLine("File già valutati (" + _fileValutati.Count + "):");
        foreach (var f in _fileValutati)
            sb.AppendLine("- " + f);
        sb.AppendLine();
        sb.AppendLine("### Risultati analisi precedente");
        sb.AppendLine(_sintesi);
        return sb.ToString().TrimEnd();
    }

    public static bool DomandaForzaRianalisi(string? domanda)
    {
        if (string.IsNullOrWhiteSpace(domanda))
            return false;
        var d = domanda!;
        string[] chiavi =
        {
            "rianalizza", "ri-analizza", "ricalcola", "ri calcola", "analizza di nuovo",
            "analisi di nuovo", "rifai l'analisi", "rifai analisi", "da capo", "ricomincia analisi",
            "reanalyze", "re-analyse", "scan di nuovo", "riscan"
        };
        foreach (var k in chiavi)
        {
            if (d.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    public static string ChiaveDaRadici(IList<string>? radici)
    {
        if (radici == null || radici.Count == 0)
            return "";
        var parts = new List<string>();
        foreach (var r in radici)
        {
            if (string.IsNullOrWhiteSpace(r))
                continue;
            try { parts.Add(Path.GetFullPath(r).TrimEnd('\\', '/').ToLowerInvariant()); }
            catch { parts.Add(r.Trim().ToLowerInvariant()); }
        }
        parts.Sort(StringComparer.Ordinal);
        return string.Join("|", parts);
    }

    private static List<string> NormalizzaFile(IEnumerable<string>? file)
    {
        var res = new List<string>();
        if (file == null)
            return res;
        var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in file)
        {
            if (string.IsNullOrWhiteSpace(f))
                continue;
            string full;
            try { full = Path.GetFullPath(f); }
            catch { full = f.Trim(); }
            if (!visti.Add(full))
                continue;
            res.Add(full);
        }
        return res;
    }
}
