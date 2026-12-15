using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CodeMasterAI.Helper.RoslynPass;

/// <summary>
/// Assembla strati L0–L4. Soglia: tok_est &lt;= 0.7 * model_context_window → tutto incluso corpi.
/// L3 deterministico: path + tipi + keyword + chiusura CallGraph d=1.
/// </summary>
public static class ContextAssembler
{
    public const double SogliaBudget = 0.7;
    public const int L3CapNodi = 40;

    public sealed class EsitoAssemble
    {
        public string Testo { get; set; } = "";
        public int TokEst { get; set; }
        public int Budget { get; set; }
        public bool UnderBudget { get; set; }
        public List<string> Layers { get; set; } = new List<string>();
        public string Reason { get; set; } = "";
        public List<string> CorpiInclusi { get; set; } = new List<string>();
        public List<string> CorpiOmessiBudget { get; set; } = new List<string>();
        public List<string> L3Ids { get; set; } = new List<string>();
    }

    public static EsitoAssemble Assemble(
        RoslynPassResult pass,
        string? domanda,
        IReadOnlyList<string>? moduliPath,
        int modelContextWindow,
        IReadOnlyList<string>? corpiEspansione = null,
        AgentEventLog? log = null,
        bool omettiL4 = false)
    {
        var budget = Math.Max(2048, modelContextWindow);
        var soglia = (int)(budget * SogliaBudget);
        var sb = new StringBuilder();
        var layers = new List<string>();
        var reasonParts = new List<string>();

        sb.AppendLine("## Fatti Roslyn (cita gli ID T:/M:/F nelle affermazioni tecniche)");
        sb.AppendLine();
        if (pass.LoadErrors.Count > 0 || pass.EmptyResult)
        {
            sb.AppendLine("### loadErrors / emptyResult");
            if (pass.EmptyResult)
                sb.AppendLine("- emptyResult=true — NON dire «nessun problema rilevato» senza dichiararlo.");
            foreach (var e in pass.LoadErrors)
                sb.AppendLine("- " + e);
            sb.AppendLine();
        }

        // L0
        layers.Add("L0");
        sb.AppendLine("### L0 SolutionModel");
        sb.AppendLine("- Solution: " + (pass.Solution.SolutionPath ?? ""));
        sb.AppendLine("- Projects: " + pass.Solution.Projects.Count);
        if (!string.IsNullOrWhiteSpace(pass.Solution.StackSummary))
            sb.AppendLine(pass.Solution.StackSummary.Trim());
        sb.AppendLine();

        // L1 TypeIndex completo
        layers.Add("L1");
        sb.AppendLine("### L1 TypeIndex");
        foreach (var t in pass.Types.OrderBy(x => x.Id, StringComparer.OrdinalIgnoreCase))
        {
            sb.AppendLine("- " + t.Id + " " + t.Kind + " `" + t.Name + "` @"
                          + Path.GetFileName(t.File) + ":" + t.Line
                          + " members=" + t.MemberCount + " loc~" + t.Loc);
        }
        if (pass.Types.Count == 0)
            sb.AppendLine("- (nessun tipo)");
        sb.AppendLine();

        // L2 MemberSheets
        layers.Add("L2");
        sb.AppendLine("### L2 MemberSheets");
        foreach (var m in pass.Members.OrderBy(x => x.Id, StringComparer.OrdinalIgnoreCase).Take(200))
        {
            sb.AppendLine("- " + m.Id + (m.IsAsync ? " async" : "")
                          + " `" + TrimFirma(m.Signature) + "` @"
                          + Path.GetFileName(m.File) + ":" + m.Line);
        }
        if (pass.Members.Count > 200)
            sb.AppendLine("- … altri " + (pass.Members.Count - 200) + " membri");
        sb.AppendLine();

        // L2.5 CallGraph
        layers.Add("L2.5");
        sb.AppendLine("### L2.5 CallGraph");
        sb.AppendLine("- entry: " + string.Join(", ", pass.CallGraph.EntryPoints.Take(12)));
        foreach (var e in pass.CallGraph.Edges.Take(120))
        {
            sb.AppendLine("- " + e.FromId + " -" + e.Kind + "-> "
                          + (e.External ? "ext:" : "") + e.ToName
                          + " @" + Path.GetFileName(e.File) + ":" + e.Line);
        }
        if (pass.CallGraph.Edges.Count > 120)
            sb.AppendLine("- … altri " + (pass.CallGraph.Edges.Count - 120) + " edge");
        sb.AppendLine();

        // Findings sempre (filtro: high+med prima; info se budget)
        layers.Add("Findings");
        sb.AppendLine("### StaticFindings");
        foreach (var f in pass.Findings
                     .OrderByDescending(x => SevRank(x.Severity))
                     .ThenBy(x => x.Id, StringComparer.OrdinalIgnoreCase))
        {
            sb.AppendLine("- [" + f.Id + "] " + f.Severity + " " + f.Rule
                          + (string.IsNullOrWhiteSpace(f.MemberId) ? "" : " " + f.MemberId)
                          + " — " + f.Message
                          + " @" + Path.GetFileName(f.File) + ":" + f.Line);
        }
        if (pass.Findings.Count == 0)
            sb.AppendLine("- (nessun finding; se emptyResult vedi loadErrors)");
        sb.AppendLine();

        // L3 selezione
        var l3 = SelezionaL3(pass, domanda, moduliPath, reasonParts);
        if (l3.Count > 0)
        {
            layers.Add("L3");
            sb.AppendLine("### L3 Focus deterministico");
            sb.AppendLine("- ids: " + string.Join(", ", l3));
            sb.AppendLine();
        }

        // Flows
        if (pass.Flows.Count > 0)
        {
            layers.Add("L3Flows");
            sb.AppendLine("### DebugFlows");
            foreach (var fl in pass.Flows)
            {
                sb.AppendLine("- [" + fl.Id + "] entry=" + fl.Entry
                              + " steps=" + fl.Steps.Count + " depth=" + fl.Depth);
                foreach (var st in fl.Steps.Take(20))
                    sb.AppendLine("  · " + st);
            }
            sb.AppendLine();
        }

        var baseTok = TokenEstimator.Stima(sb.ToString());
        var under = baseTok <= soglia;
        var corpiInclusi = new List<string>();
        var corpiOmessi = new List<string>();
        var candidatiCorpi = new List<string>();

        if (omettiL4)
        {
            reasonParts.Add("l4_omesso_pack");
        }
        else if (corpiEspansione != null && corpiEspansione.Count > 0)
            candidatiCorpi.AddRange(corpiEspansione);
        else if (under)
            candidatiCorpi.AddRange(pass.FileScope);
        else
        {
            // oltre soglia: solo path L3 / moduli
            foreach (var id in l3)
            {
                var m = pass.Members.FirstOrDefault(x => x.Id == id);
                if (m != null && !string.IsNullOrWhiteSpace(m.File))
                    candidatiCorpi.Add(m.File);
                var t = pass.Types.FirstOrDefault(x => x.Id == id);
                if (t != null && !string.IsNullOrWhiteSpace(t.File))
                    candidatiCorpi.Add(t.File);
            }
            if (moduliPath != null)
                candidatiCorpi.AddRange(moduliPath);
        }

        candidatiCorpi = candidatiCorpi
            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p)
                        && (p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                            || p.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)
                            || p.EndsWith(".vb", StringComparison.OrdinalIgnoreCase)
                            || p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (candidatiCorpi.Count > 0)
        {
            layers.Add("L4");
            sb.AppendLine("### L4 Corpi");
            var tokNow = TokenEstimator.Stima(sb.ToString());
            foreach (var path in candidatiCorpi)
            {
                string body;
                try { body = File.ReadAllText(path); }
                catch { corpiOmessi.Add(path); continue; }
                var pezzo = "#### `" + Path.GetFileName(path) + "`\n```\n" + body + "\n```\n";
                var addTok = TokenEstimator.Stima(pezzo);
                if (tokNow + addTok > soglia && corpiInclusi.Count > 0)
                {
                    corpiOmessi.Add(path);
                    continue;
                }
                if (tokNow + addTok > budget && corpiInclusi.Count > 0)
                {
                    corpiOmessi.Add(path);
                    continue;
                }
                sb.AppendLine(pezzo);
                corpiInclusi.Add(path);
                tokNow += addTok;
            }
            if (corpiOmessi.Count > 0)
            {
                sb.AppendLine("Corpi omessi per budget: "
                              + string.Join(", ", corpiOmessi.Select(Path.GetFileName)));
                reasonParts.Add("l4_truncated");
            }
            sb.AppendLine();
        }

        var reason = under ? "under_budget" : "over_budget_layers";
        if (reasonParts.Count > 0)
            reason += "|" + string.Join("|", reasonParts.Distinct());

        var testo = sb.ToString().TrimEnd();
        var esito = new EsitoAssemble
        {
            Testo = testo,
            TokEst = TokenEstimator.Stima(testo),
            Budget = budget,
            UnderBudget = under,
            Layers = layers,
            Reason = reason,
            CorpiInclusi = corpiInclusi,
            CorpiOmessiBudget = corpiOmessi,
            L3Ids = l3
        };
        log?.Emit("ctx_assembled",
            reason: esito.Reason,
            cost: "layers=[" + string.Join(",", layers) + "] tok=" + esito.TokEst
                  + " budget=" + budget + " reads_bodies=" + corpiInclusi.Count);
        return esito;
    }

    /// <summary>Espansione L4: troncamento con dichiarazione se non ci stanno.</summary>
    public static EsitoAssemble EspandiCorpi(
        RoslynPassResult pass,
        EsitoAssemble precedente,
        IReadOnlyList<string> pathRichiesti,
        int modelContextWindow,
        AgentEventLog? log = null)
    {
        var lista = pathRichiesti
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        log?.Emit("ai_expand", cost: "files=[" + string.Join(",", lista.Select(Path.GetFileName).Take(20)) + "]");
        return Assemble(pass, null, null, modelContextWindow, lista, log);
    }

    static List<string> SelezionaL3(
        RoslynPassResult pass, string? domanda, IReadOnlyList<string>? moduli, List<string> reasonParts)
    {
        var set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var d = (domanda ?? "").Trim();

        void Add(string id, string why)
        {
            if (string.IsNullOrWhiteSpace(id)) return;
            if (set.Add(id))
                reasonParts.Add(why);
        }

        if (moduli != null)
        {
            foreach (var p in moduli)
            {
                foreach (var m in pass.Members.Where(x =>
                             string.Equals(x.File, p, StringComparison.OrdinalIgnoreCase)
                             || string.Equals(Path.GetFileName(x.File), Path.GetFileName(p), StringComparison.OrdinalIgnoreCase)))
                    Add(m.Id, "path");
                foreach (var t in pass.Types.Where(x =>
                             string.Equals(x.File, p, StringComparison.OrdinalIgnoreCase)
                             || string.Equals(Path.GetFileName(x.File), Path.GetFileName(p), StringComparison.OrdinalIgnoreCase)))
                    Add(t.Id, "path");
            }
        }

        if (d.Length > 0)
        {
            foreach (var t in pass.Types)
            {
                if (!string.IsNullOrWhiteSpace(t.Name) && d.IndexOf(t.Name, StringComparison.OrdinalIgnoreCase) >= 0)
                    Add(t.Id, "type");
            }
            foreach (var m in pass.Members)
            {
                if (!string.IsNullOrWhiteSpace(m.Name) && m.Name.Length >= 3
                    && d.IndexOf(m.Name, StringComparison.OrdinalIgnoreCase) >= 0)
                    Add(m.Id, "type");
            }
            if (RoslynPassRunner.DomandaChiedeFlussi(d))
                reasonParts.Add("keyword");
        }

        // Chiusura dipendenze CallGraph distanza 1
        var seed = set.ToList();
        foreach (var id in seed)
        {
            foreach (var e in pass.CallGraph.Edges)
            {
                if (string.Equals(e.FromId, id, StringComparison.OrdinalIgnoreCase) && !e.External)
                {
                    var to = pass.Members.FirstOrDefault(m =>
                        string.Equals(m.Id, e.ToName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(m.Name, e.ToName, StringComparison.OrdinalIgnoreCase));
                    if (to != null) Add(to.Id, "closure");
                }
                var mem = pass.Members.FirstOrDefault(x =>
                    string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
                if (mem != null && string.Equals(e.ToName, mem.Name, StringComparison.OrdinalIgnoreCase))
                    Add(e.FromId, "closure");
                else if (string.Equals(e.ToName, id, StringComparison.OrdinalIgnoreCase))
                    Add(e.FromId, "closure");
            }
        }

        if (set.Count > L3CapNodi)
        {
            reasonParts.Add("l3_cap");
            return set.Take(L3CapNodi).ToList();
        }
        return set.ToList();
    }

    static int SevRank(string s) =>
        string.Equals(s, "high", StringComparison.OrdinalIgnoreCase) ? 2
        : string.Equals(s, "med", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

    static string TrimFirma(string f)
    {
        if (string.IsNullOrEmpty(f)) return "";
        return f.Length <= 120 ? f : f.Substring(0, 117) + "…";
    }
}
