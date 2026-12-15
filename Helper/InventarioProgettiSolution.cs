using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
namespace CodeMasterAI.Helper;

/// <summary>Inventario leggero dei progetti (nome, tipo, riferimenti) da .vbproj/.csproj.</summary>
public static class InventarioProgettiSolution
{
    public enum StileMermaid
    {
        Piramide = 0,
        Stella = 1,
        Dipendenze = 2
    }

    public sealed class Voce
    {
        public string Nome { get; set; } = "";
        public string PercorsoProj { get; set; } = "";
        public string Tipo { get; set; } = ""; // Library / WinExe / Exe / …
        public int NSorgenti { get; set; }
        public List<string> RiferimentiProgetto { get; set; } = new List<string>();
    }

    /// <summary>
    /// Dalla domanda utente: piramide (default) | stella | dipendenze.
    /// </summary>
    public static StileMermaid RilevaStileMermaid(string? domanda)
    {
        var d = (domanda ?? "").Trim().ToLowerInvariant();
        if (d.Length == 0)
            return StileMermaid.Piramide;
        if (ContieneQualsiasi(d, "stella", "star", "hub", "radiale", "mindmap", "a stella"))
            return StileMermaid.Stella;
        if (ContieneQualsiasi(d, "piramide", "pyramid", "gerarchia", "livelli", "a piramide"))
            return StileMermaid.Piramide;
        // Grafico / flowchart / relazioni tra progetti → dipendenze (frecce ProjectReference).
        if (ContieneQualsiasi(d, "dipendenze", "projectreference", "project reference",
                "grafo dipendenze", "archi", "dependency", "dependencies",
                "relazioni", "relazione", "grafico", "flowchart", "flow chart", "mermaid",
                "mappa dei progett", "mappa progetti"))
            return StileMermaid.Dipendenze;
        return StileMermaid.Piramide;
    }

    /// <summary>
    /// True se la domanda chiede la solution intera / tutti i progetti (niente focus ridotto).
    /// </summary>
    public static bool DomandaVuoleSolutionCompleta(string? domanda)
    {
        var d = (domanda ?? "").Trim().ToLowerInvariant();
        if (d.Length == 0)
            return false;
        return ContieneQualsiasi(d,
            "tutta la soluz", "tutta la solution", "intera soluz", "intera solution",
            "tutti i progett", "tutte le dipenden", "relazioni tra i progett",
            "relazione tra i progett", "tra tutti i progett", "mappa completa",
            "grafo completo", "grafico completo", "di tutta la");
    }

    /// <summary>
    /// True se chiede i «moduli gestionali»: solo gestioni (clienti, fornitori, tesserati, …),
    /// senza classi/metodi e senza librerie di infrastruttura.
    /// </summary>
    public static bool DomandaVuoleModuliGestionali(string? domanda)
    {
        var d = (domanda ?? "").Trim().ToLowerInvariant();
        if (d.Length == 0)
            return false;
        if (ContieneQualsiasi(d,
                "moduli gestional", "modulo gestional", "gestional",
                "gestione amministrativ", "gestioni amministrativ",
                "gestione clienti", "gestione fornitor", "gestione tesserat",
                "solo le gestione", "solo le gestioni", "solo gestioni",
                "gestioni tipiche", "moduli di gestione"))
            return true;
        // Analisi/Manutenzione: «moduli» + grafico/relazioni = gestioni, non classi.
        if (ModalitaLavoroPolicy.LinguaggioSemplice(ModalitaLavoroPolicy.Attuale())
            && ContieneQualsiasi(d, "moduli", "modulo")
            && ContieneQualsiasi(d, "grafico", "diagramma", "mappa", "relazion", "schema", "flowchart")
            && !ContieneQualsiasi(d, "classi", "metodi", "namespace", "assembly", "tutti i progett"))
            return true;
        return false;
    }

    /// <summary>
    /// Nome progetto/modulo che sembra una «Gestione …» (clienti, fornitori, tesserati, …).
    /// </summary>
    public static bool EModuloGestionale(Voce? v)
    {
        if (v == null)
            return false;
        var n = (v.Nome ?? "").Trim();
        if (n.Length == 0)
            return false;
        var low = n.ToLowerInvariant();
        // Infrastruttura / shared: fuori dal perimetro gestionale.
        if (ContieneQualsiasi(low,
                "helper", "softstore", "shared", "commonlibrary", "common.",
                "runtime", "bootstrap", "scaffold", "unittest", "tests",
                "checkupdate", "publisher", "migrat"))
            return false;
        if (low.Contains("gestione") || low.Contains("gestioni"))
            return true;
        // GestClienti, GestFornitori, FrmGestioneTesserati, …
        if (Regex.IsMatch(n, @"^(Frm)?Gest(ione)?[A-Z_]", RegexOptions.CultureInvariant))
            return true;
        if (Regex.IsMatch(n, @"\.Gest(ione)?[A-Z_]", RegexOptions.CultureInvariant))
            return true;
        return false;
    }

    /// <summary>Solo voci moduli gestionali; se nessuna match, lista vuota (niente fallback silenzioso).</summary>
    public static IReadOnlyList<Voce> FiltraVociModuliGestionali(IReadOnlyList<Voce>? voci)
    {
        if (voci == null || voci.Count == 0)
            return Array.Empty<Voce>();
        return voci.Where(EModuloGestionale)
            .OrderBy(v => v.Nome, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Solo il fence ```mermaid pronto per la chat (dipendenze/stella/piramide dalla domanda).
    /// Con «tutta la solution / tutti i progetti» usa sempre l’inventario intero, senza tagli.
    /// </summary>
    public static string FormatoMermaidFence(
        SolutionInfo? info,
        string? domanda = null,
        IList<string>? focusPercorsi = null)
    {
        var tutte = Elenca(info);
        if (tutte.Count == 0)
            return "";
        var vuoleCompleta = DomandaVuoleSolutionCompleta(domanda);
        var focusAttivo = !vuoleCompleta && focusPercorsi != null && focusPercorsi.Count > 0;
        var voci = focusAttivo ? FiltraVociConFocus(tutte, focusPercorsi!) : tutte;
        if (voci.Count == 0)
            voci = tutte;
        var nomeSol = focusAttivo && voci.Count > 0 && voci.Count < tutte.Count
            ? (voci.Count == 1 ? voci[0].Nome : "Focus moduli")
            : NomeSoluzione(info);
        return FormatoMermaidFenceDaVoci(voci, domanda, nomeSol, vuoleCompleta);
    }

    /// <summary>Fence Mermaid da voci già in cache (niente re-Elenca).</summary>
    public static string FormatoMermaidFenceDaVoci(
        IReadOnlyList<Voce> voci,
        string? domanda = null,
        string? nomeSoluzione = null,
        bool? vuoleCompletaOverride = null)
    {
        if (voci == null || voci.Count == 0)
            return "";
        var vuoleGestionali = DomandaVuoleModuliGestionali(domanda);
        var vociLavoro = vuoleGestionali ? FiltraVociModuliGestionali(voci) : voci;
        if (vociLavoro.Count == 0)
            return "";
        var vuoleCompleta = !vuoleGestionali
                            && (vuoleCompletaOverride ?? DomandaVuoleSolutionCompleta(domanda));
        var stile = RilevaStileMermaid(domanda);
        if (vuoleGestionali
            || vuoleCompleta
            || ContieneQualsiasi((domanda ?? "").ToLowerInvariant(),
                "relazioni", "relazione", "projectreference", "dipendenze", "relazionale"))
            stile = StileMermaid.Dipendenze;
        var nomeSol = vuoleGestionali
            ? "Moduli gestionali"
            : (string.IsNullOrWhiteSpace(nomeSoluzione) ? "Soluzione" : nomeSoluzione!.Trim());
        var maxArchi = vuoleCompleta ? 500 : (vuoleGestionali ? 120 : 200);
        var maxNodi = vuoleCompleta ? 120 : (vuoleGestionali ? 80 : 60);
        string diagramma;
        switch (stile)
        {
            case StileMermaid.Stella:
                diagramma = FormatoMermaidStella(vociLavoro, maxNodi);
                break;
            case StileMermaid.Dipendenze:
                diagramma = FormatoMermaidDipendenze(vociLavoro, maxArchi);
                break;
            default:
                diagramma = FormatoMermaidPiramide(vociLavoro, nomeSol, Math.Max(24, maxNodi / 2));
                break;
        }
        if (string.IsNullOrWhiteSpace(diagramma))
            return "";
        return "```mermaid\n" + diagramma.TrimEnd() + "\n```";
    }

    /// <summary>
    /// Tabella progetti + archi senza Mermaid (cache di sessione / path hot).
    /// </summary>
    public static string FormatoMarkdownStabile(
        SolutionInfo? info,
        IReadOnlyList<Voce>? vociGiaPronte = null,
        int maxProj = 40)
    {
        var voci = vociGiaPronte ?? Elenca(info);
        if (voci.Count == 0)
            return "";
        var sb = new StringBuilder();
        sb.AppendLine("## Inventario progetti (da .vbproj/.csproj — FATTO locale)");
        sb.AppendLine("Totale: " + voci.Count);
        sb.AppendLine("Nome | Tipo | Sorgenti | ProjectReference");
        sb.AppendLine("---|---|---|---");
        foreach (var v in voci.Take(maxProj))
        {
            var refs = v.RiferimentiProgetto.Count == 0
                ? "—"
                : string.Join(", ", v.RiferimentiProgetto.Take(8));
            if (v.RiferimentiProgetto.Count > 8)
                refs += ", …";
            sb.AppendLine(v.Nome + " | " + v.Tipo + " | " + v.NSorgenti + " | " + refs);
        }
        if (voci.Count > maxProj)
            sb.AppendLine("… +" + (voci.Count - maxProj) + " progetti");
        var archi = FormatoArchiProjectReference(voci, 100);
        if (!string.IsNullOrWhiteSpace(archi))
        {
            sb.AppendLine();
            sb.AppendLine(archi);
        }
        var top = FormatoNodoTopMermaid(voci, 60);
        if (!string.IsNullOrWhiteSpace(top))
        {
            sb.AppendLine();
            sb.AppendLine(top);
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Conteggio nodi dichiarati nel fence Mermaid (P1[…] / id[…]).</summary>
    public static int ContaNodiMermaidFence(string? fence)
    {
        if (string.IsNullOrWhiteSpace(fence))
            return 0;
        return System.Text.RegularExpressions.Regex.Matches(
            fence, @"^\s*[A-Za-z][A-Za-z0-9_]*\s*\[",
            System.Text.RegularExpressions.RegexOptions.Multiline).Count;
    }

    private static bool ContieneQualsiasi(string testo, params string[] pezzi)
    {
        foreach (var p in pezzi)
        {
            if (!string.IsNullOrEmpty(p) && testo.IndexOf(p, StringComparison.Ordinal) >= 0)
                return true;
        }
        return false;
    }

    public static IReadOnlyList<Voce> Elenca(SolutionInfo? info)
    {
        var res = new List<Voce>();
        if (info?.ProjectPaths == null)
            return res;
        foreach (var proj in info.ProjectPaths)
        {
            if (string.IsNullOrWhiteSpace(proj) || !File.Exists(proj))
                continue;
            var v = Leggi(proj);
            if (v != null)
                res.Add(v);
        }
        return res
            .OrderByDescending(x => string.Equals(x.Tipo, "Library", StringComparison.OrdinalIgnoreCase))
            .ThenBy(x => x.Nome, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string FormatoMarkdown(
        SolutionInfo? info,
        string? domanda = null,
        int maxProj = 40,
        IList<string>? focusPercorsi = null)
    {
        var tutte = Elenca(info);
        if (tutte.Count == 0)
            return "";
        var focusAttivo = focusPercorsi != null && focusPercorsi.Count > 0;
        var voci = focusAttivo ? FiltraVociConFocus(tutte, focusPercorsi!) : tutte;
        if (voci.Count == 0)
            voci = tutte;
        var stile = RilevaStileMermaid(domanda);
        var sb = new StringBuilder();
        if (focusAttivo && !ReferenceEquals(voci, tutte) && voci.Count < tutte.Count)
        {
            sb.AppendLine("## Inventario progetti — FOCUS Moduli ( + ProjectReference diretti )");
            sb.AppendLine("Focus attivo: " + voci.Count + " progetti (solution completa: " + tutte.Count + "). "
                          + "Il Mermaid sotto è sul focus, non sull’intera solution.");
        }
        else
        {
            sb.AppendLine("## Inventario progetti (da .vbproj/.csproj — FATTO locale)");
            sb.AppendLine("Totale: " + voci.Count);
        }
        sb.AppendLine("Nome | Tipo | Sorgenti | ProjectReference");
        sb.AppendLine("---|---|---|---");
        foreach (var v in voci.Take(maxProj))
        {
            var refs = v.RiferimentiProgetto.Count == 0
                ? "—"
                : string.Join(", ", v.RiferimentiProgetto.Take(8));
            if (v.RiferimentiProgetto.Count > 8)
                refs += ", …";
            sb.AppendLine(v.Nome + " | " + v.Tipo + " | " + v.NSorgenti + " | " + refs);
        }
        if (voci.Count > maxProj)
            sb.AppendLine("… +" + (voci.Count - maxProj) + " progetti");
        var archi = FormatoArchiProjectReference(voci, 100);
        if (!string.IsNullOrWhiteSpace(archi))
        {
            sb.AppendLine();
            sb.AppendLine(archi);
        }
        var top = FormatoNodoTopMermaid(voci, 60);
        if (!string.IsNullOrWhiteSpace(top))
        {
            sb.AppendLine();
            sb.AppendLine(top);
        }
        var nomeSol = focusAttivo && voci.Count > 0 && voci.Count < tutte.Count
            ? (voci.Count == 1 ? voci[0].Nome : "Focus moduli")
            : NomeSoluzione(info);
        string diagramma;
        string etichettaStile;
        switch (stile)
        {
            case StileMermaid.Stella:
                diagramma = FormatoMermaidStella(voci, 40);
                etichettaStile = "stella";
                break;
            case StileMermaid.Dipendenze:
                diagramma = FormatoMermaidDipendenze(voci, 80);
                etichettaStile = "dipendenze";
                break;
            default:
                diagramma = FormatoMermaidPiramide(voci, nomeSol, 24);
                etichettaStile = "piramide";
                break;
        }
        if (!string.IsNullOrWhiteSpace(diagramma))
        {
            sb.AppendLine();
            var titoloMermaid = focusAttivo && voci.Count < tutte.Count
                ? "## Mermaid (FATTO — focus Moduli — stile: " + etichettaStile
                  + " — copia il fence così com’è, senza riscriverlo)"
                : "## Mermaid (FATTO — stile: " + etichettaStile
                  + " — copia il fence così com’è, senza riscriverlo)";
            sb.AppendLine(titoloMermaid);
            sb.AppendLine("Stile scelto dalla domanda: " + etichettaStile
                          + " (default piramide se non specificato).");
            sb.AppendLine("```mermaid");
            sb.AppendLine(diagramma);
            sb.AppendLine("```");
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Progetti sotto i path Moduli + ProjectReference diretti (relazione, non tutta la solution).
    /// </summary>
    public static IReadOnlyList<Voce> FiltraVociConFocus(
        IReadOnlyList<Voce> tutte, IList<string> focusPercorsi)
    {
        if (tutte == null || tutte.Count == 0 || focusPercorsi == null || focusPercorsi.Count == 0)
            return tutte ?? new List<Voce>();
        var focus = new List<Voce>();
        var nomiFocus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in tutte)
        {
            if (VoceNelFocus(v, focusPercorsi))
            {
                focus.Add(v);
                nomiFocus.Add(v.Nome);
            }
        }
        if (focus.Count == 0)
            return tutte;
        var perNome = tutte.ToDictionary(x => x.Nome, StringComparer.OrdinalIgnoreCase);
        var conRef = new List<Voce>(focus);
        var visti = new HashSet<string>(nomiFocus, StringComparer.OrdinalIgnoreCase);
        foreach (var f in focus)
        {
            foreach (var r in f.RiferimentiProgetto)
            {
                if (string.IsNullOrWhiteSpace(r) || !visti.Add(r))
                    continue;
                if (perNome.TryGetValue(r, out var dip) && dip != null)
                    conRef.Add(dip);
            }
        }
        return conRef
            .OrderByDescending(x => string.Equals(x.Tipo, "Library", StringComparison.OrdinalIgnoreCase))
            .ThenBy(x => x.Nome, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool VoceNelFocus(Voce v, IList<string> focusPercorsi)
    {
        if (v == null || string.IsNullOrWhiteSpace(v.PercorsoProj))
            return false;
        string projFull;
        try { projFull = Path.GetFullPath(v.PercorsoProj); }
        catch { projFull = v.PercorsoProj; }
        var dirProj = Path.GetDirectoryName(projFull) ?? "";
        var nomeProj = Path.GetFileNameWithoutExtension(projFull) ?? v.Nome;
        foreach (var raw in focusPercorsi)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;
            string full;
            try { full = Path.GetFullPath(raw); }
            catch { full = raw.Trim(); }
            if (File.Exists(full)
                && string.Equals(full, projFull, StringComparison.OrdinalIgnoreCase))
                return true;
            if (Directory.Exists(full))
            {
                var nomeCartella = Path.GetFileName(
                    full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.Equals(nomeCartella, nomeProj, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(nomeCartella, v.Nome, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (dirProj.StartsWith(
                        full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dirProj, full.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            if (string.Equals(Path.GetFileName(full), nomeProj, StringComparison.OrdinalIgnoreCase)
                || string.Equals(Path.GetFileNameWithoutExtension(full), nomeProj,
                    StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string NomeSoluzione(SolutionInfo? info)
    {
        if (!string.IsNullOrWhiteSpace(info?.SolutionName))
            return info!.SolutionName!.Trim();
        if (!string.IsNullOrWhiteSpace(info?.SolutionPath))
            return Path.GetFileNameWithoutExtension(info!.SolutionPath);
        return "Soluzione";
    }

    /// <summary>
    /// Conteggio ProjectReference in ingresso (chi è citato da quanti progetti).
    /// </summary>
    public static Dictionary<string, int> ContaRiferimentiInIngresso(IReadOnlyList<Voce> voci)
    {
        var ingressi = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (voci == null)
            return ingressi;
        var nomi = new HashSet<string>(voci.Select(v => v.Nome), StringComparer.OrdinalIgnoreCase);
        foreach (var v in voci)
            ingressi[v.Nome] = 0;
        foreach (var v in voci)
        {
            foreach (var r in v.RiferimentiProgetto)
            {
                if (string.IsNullOrWhiteSpace(r) || !nomi.Contains(r))
                    continue;
                int n;
                ingressi.TryGetValue(r, out n);
                ingressi[r] = n + 1;
            }
        }
        return ingressi;
    }

    /// <summary>
    /// Nodo top = più referenziato; archi vista Mermaid Top --> Consumer (1→N, usato da).
    /// </summary>
    public static string FormatoNodoTopMermaid(IReadOnlyList<Voce> voci, int maxConsumer = 60)
    {
        if (voci == null || voci.Count == 0)
            return "";
        var ingressi = ContaRiferimentiInIngresso(voci);
        var topNome = "";
        var topIn = -1;
        foreach (var v in voci)
        {
            int n;
            ingressi.TryGetValue(v.Nome, out n);
            if (n > topIn
                || (n == topIn && string.Equals(v.Tipo, "Library", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(TrovaTipo(voci, topNome), "Library", StringComparison.OrdinalIgnoreCase)))
            {
                topIn = n;
                topNome = v.Nome;
            }
        }
        if (string.IsNullOrWhiteSpace(topNome) || topIn <= 0)
            return "";
        var topTipo = TrovaTipo(voci, topNome);
        var consumatori = new List<string>();
        foreach (var v in voci)
        {
            if (v.RiferimentiProgetto.Any(r =>
                    string.Equals(r, topNome, StringComparison.OrdinalIgnoreCase)))
                consumatori.Add(v.Nome);
        }
        consumatori.Sort(StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder();
        sb.AppendLine("## Nodo più referenziato: " + topNome
                      + " (" + topTipo + ", " + topIn + " ingressi)");
        foreach (var c in consumatori.Take(maxConsumer))
            sb.AppendLine("- " + topNome + " <-- " + c);
        if (consumatori.Count > maxConsumer)
            sb.AppendLine("… +" + (consumatori.Count - maxConsumer) + " consumatori");
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Stella (mindmap): più referenziato al centro, consumatori intorno.
    /// </summary>
    public static string FormatoMermaidStella(IReadOnlyList<Voce>? voci, int maxConsumer = 40)
    {
        if (voci == null || voci.Count == 0)
            return "";
        var ingressi = ContaRiferimentiInIngresso(voci);
        string topNome = "";
        var topIn = -1;
        foreach (var v in voci)
        {
            int n;
            ingressi.TryGetValue(v.Nome, out n);
            if (n > topIn
                || (n == topIn && string.Equals(v.Tipo, "Library", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(TrovaTipo(voci, topNome), "Library", StringComparison.OrdinalIgnoreCase)))
            {
                topIn = n;
                topNome = v.Nome;
            }
        }
        if (string.IsNullOrWhiteSpace(topNome) || topIn <= 0)
            return FormatoMermaidPiramide(voci, "Soluzione", 24);
        var consumatori = voci
            .Where(v => v.RiferimentiProgetto.Any(r =>
                string.Equals(r, topNome, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(v => v.Nome, StringComparer.OrdinalIgnoreCase)
            .Take(maxConsumer)
            .ToList();
        var sb = new StringBuilder();
        sb.AppendLine("mindmap");
        sb.AppendLine("  root((" + EtichettaMindmap(
            topNome + " · " + TrovaTipo(voci, topNome) + " · " + topIn + " ref") + "))");
        foreach (var c in consumatori)
            sb.AppendLine("    " + EtichettaMindmap(c.Nome + " · " + c.Tipo));
        var totali = voci.Count(v =>
            v.RiferimentiProgetto.Any(r =>
                string.Equals(r, topNome, StringComparison.OrdinalIgnoreCase)));
        if (totali > consumatori.Count)
            sb.AppendLine("    " + EtichettaMindmap("… +" + (totali - consumatori.Count) + " progetti"));
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Grafo dipendenze: ProjectReference A → B (id sicuri).
    /// </summary>
    public static string FormatoMermaidDipendenze(IReadOnlyList<Voce>? voci, int maxArchi = 80)
    {
        if (voci == null || voci.Count == 0)
            return "";
        var idByNome = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var i = 0;
        foreach (var v in voci.OrderBy(x => x.Nome, StringComparer.OrdinalIgnoreCase))
        {
            i++;
            idByNome[v.Nome] = "P" + i;
        }
        var sb = new StringBuilder();
        sb.AppendLine("flowchart LR");
        foreach (var kv in idByNome)
        {
            var tipo = TrovaTipo(voci, kv.Key);
            sb.AppendLine("  " + kv.Value + "[" + EtichettaNodo(kv.Key + " · " + tipo) + "]");
        }
        var archi = 0;
        foreach (var v in voci)
        {
            if (!idByNome.TryGetValue(v.Nome, out var idA) || idA == null)
                continue;
            foreach (var r in v.RiferimentiProgetto)
            {
                if (string.IsNullOrWhiteSpace(r) || !idByNome.TryGetValue(r, out var idB) || idB == null)
                    continue;
                sb.AppendLine("  " + idA + " --> " + idB);
                archi++;
                if (maxArchi > 0 && archi >= maxArchi)
                {
                    sb.AppendLine("  %% … ulteriori dipendenze omesse (limite " + maxArchi + ")");
                    return sb.ToString().TrimEnd();
                }
            }
        }
        if (archi == 0)
            return FormatoMermaidPiramide(voci, "Soluzione", Math.Max(24, voci.Count));
        return sb.ToString().TrimEnd();
    }

    private static string EtichettaMindmap(string? testo)
    {
        var t = EtichettaNodoRaw(testo).Replace("(", "[").Replace(")", "]");
        if (t.Length > 48)
            t = t.Substring(0, 45) + "…";
        return t;
    }

    /// <summary>
    /// Piramide Mermaid: Soluzione → Librerie / Applicazioni / Utility / Database → progetti.
    /// </summary>
    public static string FormatoMermaidPiramide(
        IReadOnlyList<Voce>? voci, string? nomeSoluzione, int maxPerCategoria = 24)
    {
        if (voci == null || voci.Count == 0)
            return "";
        var libs = FiltraTipo(voci, "Library");
        var apps = FiltraTipo(voci, "WinExe");
        var utils = FiltraTipo(voci, "Exe");
        var altri = voci.Where(v =>
                !ETipo(v, "Library") && !ETipo(v, "WinExe") && !ETipo(v, "Exe"))
            .OrderBy(v => v.Nome, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var dbHint = voci.Where(ENomeDatabaseHint)
            .OrderBy(v => v.Nome, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var titolo = string.IsNullOrWhiteSpace(nomeSoluzione) ? "Soluzione" : nomeSoluzione!.Trim();
        var sb = new StringBuilder();
        sb.AppendLine("flowchart TB");
        sb.AppendLine("  S0[" + EtichettaNodo(titolo) + "]");
        sb.AppendLine("  S0 --> CL[\"Librerie\"]");
        sb.AppendLine("  S0 --> CA[\"Applicazioni\"]");
        if (utils.Count > 0)
            sb.AppendLine("  S0 --> CU[\"Utility\"]");
        if (altri.Count > 0)
            sb.AppendLine("  S0 --> CX[\"Altri\"]");
        sb.AppendLine("  S0 --> CD[\"Database\"]");
        AppendFoglie(sb, "CL", "L", libs, maxPerCategoria);
        AppendFoglie(sb, "CA", "A", apps, maxPerCategoria);
        if (utils.Count > 0)
            AppendFoglie(sb, "CU", "U", utils, maxPerCategoria);
        if (altri.Count > 0)
            AppendFoglie(sb, "CX", "X", altri, maxPerCategoria);
        if (dbHint.Count > 0)
            AppendFoglie(sb, "CD", "D", dbHint, Math.Min(8, maxPerCategoria));
        else
        {
            sb.AppendLine("  D0[\"non rilevato dai .proj\"]");
            sb.AppendLine("  CD --> D0");
        }
        return sb.ToString().TrimEnd();
    }

    private static void AppendFoglie(
        StringBuilder sb, string catId, string prefisso, List<Voce> lista, int max)
    {
        var take = lista.Take(max).ToList();
        for (var i = 0; i < take.Count; i++)
        {
            var id = prefisso + (i + 1);
            var lab = take[i].Nome + " · " + take[i].Tipo + " · " + take[i].NSorgenti;
            sb.AppendLine("  " + id + "[" + EtichettaNodo(lab) + "]");
            sb.AppendLine("  " + catId + " --> " + id);
        }
        if (lista.Count > take.Count)
        {
            var moreId = prefisso + "More";
            sb.AppendLine("  " + moreId + "[\"" + EtichettaNodoRaw("… +" + (lista.Count - take.Count)) + "\"]");
            sb.AppendLine("  " + catId + " --> " + moreId);
        }
    }

    private static List<Voce> FiltraTipo(IReadOnlyList<Voce> voci, string tipo) =>
        voci.Where(v => ETipo(v, tipo))
            .OrderBy(v => v.Nome, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static bool ETipo(Voce v, string tipo) =>
        string.Equals(v.Tipo, tipo, StringComparison.OrdinalIgnoreCase);

    private static bool ENomeDatabaseHint(Voce v)
    {
        var n = v.Nome ?? "";
        return n.IndexOf("Database", StringComparison.OrdinalIgnoreCase) >= 0
               || n.IndexOf("DataAccess", StringComparison.OrdinalIgnoreCase) >= 0
               || n.IndexOf("Dal", StringComparison.OrdinalIgnoreCase) >= 0
               || (n.IndexOf("Sql", StringComparison.OrdinalIgnoreCase) >= 0
                   && n.IndexOf("Sqlite", StringComparison.OrdinalIgnoreCase) < 0)
               || (n.EndsWith("Db", StringComparison.OrdinalIgnoreCase)
                   || n.EndsWith(".Db", StringComparison.OrdinalIgnoreCase));
    }

    private static string EtichettaNodo(string? testo) =>
        "\"" + EtichettaNodoRaw(testo) + "\"";

    private static string EtichettaNodoRaw(string? testo)
    {
        var t = (testo ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        if (t.Length == 0)
            t = "?";
        t = t.Replace("\"", "'");
        if (t.Length > 56)
            t = t.Substring(0, 53) + "…";
        return t;
    }

    private static string TrovaTipo(IReadOnlyList<Voce> voci, string? nome)
    {
        if (string.IsNullOrWhiteSpace(nome))
            return "";
        foreach (var v in voci)
        {
            if (string.Equals(v.Nome, nome, StringComparison.OrdinalIgnoreCase))
                return v.Tipo ?? "";
        }
        return "";
    }

    /// <summary>
    /// Elenco archi certi A → B (A ha ProjectReference a B). Dipendenza tecnica.
    /// </summary>
    public static string FormatoArchiProjectReference(IReadOnlyList<Voce> voci, int maxArchi = 100)
    {
        if (voci == null || voci.Count == 0)
            return "";
        var nomi = new HashSet<string>(
            voci.Select(v => v.Nome), StringComparer.OrdinalIgnoreCase);
        var archi = new List<string>();
        foreach (var v in voci)
        {
            foreach (var r in v.RiferimentiProgetto)
            {
                if (string.IsNullOrWhiteSpace(r))
                    continue;
                if (!nomi.Contains(r))
                    continue;
                archi.Add(v.Nome + " --> " + r);
            }
        }
        if (archi.Count == 0)
            return "";
        var sb = new StringBuilder();
        sb.AppendLine("## Archi ProjectReference (FATTO — A dipende da B)");
        sb.AppendLine("Formato: ProgettoA --> ProgettoB.");
        foreach (var a in archi.Take(maxArchi))
            sb.AppendLine("- " + a);
        if (archi.Count > maxArchi)
            sb.AppendLine("… +" + (archi.Count - maxArchi) + " archi");
        return sb.ToString().TrimEnd();
    }

    private static Voce? Leggi(string percorsoProj)
    {
        try
        {
            var nome = Path.GetFileNameWithoutExtension(percorsoProj) ?? "";
            var dir = Path.GetDirectoryName(percorsoProj) ?? "";
            var xml = File.ReadAllText(percorsoProj);
            var tipo = "Unknown";
            var refs = new List<string>();
            var isWeb = EProgettoWeb(xml);
            var isWpf = xml.IndexOf("UseWPF", StringComparison.OrdinalIgnoreCase) >= 0;
            var isWf = xml.IndexOf("UseWindowsForms", StringComparison.OrdinalIgnoreCase) >= 0;
            // SDK-style: OutputType in PropertyGroup
            var mOut = Regex.Match(xml, @"<OutputType>\s*([^<]+)\s*</OutputType>",
                RegexOptions.IgnoreCase);
            if (isWeb)
                tipo = "Web";
            else if (mOut.Success)
                tipo = NormalizzaTipo(mOut.Groups[1].Value.Trim());
            else if (isWpf || isWf)
                tipo = "WinExe";
            else if (xml.IndexOf("Microsoft.NET.Sdk", StringComparison.OrdinalIgnoreCase) >= 0)
                tipo = "Library";
            foreach (Match m in Regex.Matches(xml,
                         @"<ProjectReference[^>]*Include\s*=\s*""([^""]+)""",
                         RegexOptions.IgnoreCase))
            {
                var inc = m.Groups[1].Value.Replace('/', '\\');
                var n = Path.GetFileNameWithoutExtension(inc);
                if (!string.IsNullOrWhiteSpace(n)
                    && !refs.Any(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)))
                    refs.Add(n);
            }
            var nSrc = 0;
            if (Directory.Exists(dir))
            {
                try
                {
                    nSrc = FileSorgente.ElencaSe(dir, f =>
                    {
                        var e = Path.GetExtension(f);
                        return e.Equals(".vb", StringComparison.OrdinalIgnoreCase)
                               || e.Equals(".cs", StringComparison.OrdinalIgnoreCase);
                    }).Count;
                }
                catch { /* ignore */ }
            }
            return new Voce
            {
                Nome = nome,
                PercorsoProj = percorsoProj,
                Tipo = tipo,
                NSorgenti = nSrc,
                RiferimentiProgetto = refs
            };
        }
        catch
        {
            return null;
        }
    }

    private static string NormalizzaTipo(string raw)
    {
        if (raw.Equals("Library", StringComparison.OrdinalIgnoreCase)
            || raw.Equals("Module", StringComparison.OrdinalIgnoreCase))
            return "Library";
        if (raw.Equals("WinExe", StringComparison.OrdinalIgnoreCase))
            return "WinExe";
        if (raw.Equals("Exe", StringComparison.OrdinalIgnoreCase))
            return "Exe";
        return raw;
    }

    /// <summary>ASP.NET Core (Sdk.Web) o web Framework classico.</summary>
    public static bool EProgettoWeb(string xmlProj)
    {
        if (string.IsNullOrWhiteSpace(xmlProj))
            return false;
        if (xmlProj.IndexOf("Sdk=\"Microsoft.NET.Sdk.Web\"", StringComparison.OrdinalIgnoreCase) >= 0
            || xmlProj.IndexOf("Sdk='Microsoft.NET.Sdk.Web'", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (xmlProj.IndexOf("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (xmlProj.IndexOf("Microsoft.WebApplication.targets", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        // ProjectTypeGuids tipici web ASP.NET Framework
        if (xmlProj.IndexOf("349c5851-65df-11da-9384-00065b846f21", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        return false;
    }
}
