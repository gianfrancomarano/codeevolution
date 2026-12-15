using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace CodeMasterAI.Helper.RoslynPass;

/// <summary>Pass Roslyn deterministico: TypeIndex, MemberSheets, CallGraph, Findings, Flows.</summary>
public static class RoslynPassRunner
{
    public static RoslynPassResult Esegui(
        SolutionInfo? info,
        IReadOnlyList<string> fileScope,
        string? domanda,
        AgentEventLog? log,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var req = log?.ReqId ?? Guid.NewGuid().ToString("N").Substring(0, 8);
        var result = new RoslynPassResult { ReqId = req };
        var scope = (fileScope ?? Array.Empty<string>())
            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        result.FileScope = scope;

        if (info != null)
        {
            result.Solution.SolutionPath = info.SolutionPath ?? "";
            result.Solution.Projects = (info.ProjectPaths ?? new List<string>()).ToList();
            try
            {
                result.Solution.StackSummary = SolutionChatContext.AnalizzaProfiloStack(info, scope);
            }
            catch (Exception ex)
            {
                result.LoadErrors.Add("SolutionModel stack: " + ex.Message);
            }
        }

        foreach (var f in scope)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                result.FileHashes[f] = Sha16(File.ReadAllText(f));
                log?.MarkRead(1);
            }
            catch (Exception ex)
            {
                result.LoadErrors.Add("hash " + Path.GetFileName(f) + ": " + ex.Message);
            }
        }

        SolutionRoslynIndex? idx = null;
        if (info != null)
        {
            try { idx = SolutionRoslynIndex.OttieniOCostruisci(info, ct); }
            catch (Exception ex) { result.LoadErrors.Add("RoslynIndex: " + ex.Message); }
        }

        var typeSeq = 0;
        var memberSeq = 0;
        var membersById = new Dictionary<string, MemberSheetEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in scope.Where(p =>
                     p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                     || p.EndsWith(".vb", StringComparison.OrdinalIgnoreCase)))
        {
            ct.ThrowIfCancellationRequested();
            idx?.AssicuraFile(file);
            var simboli = idx?.SimboliDiFile(file) ?? Array.Empty<SimboloCodice>();
            foreach (var t in simboli.Where(s => !string.Equals(s.Tipo, "metodo", StringComparison.OrdinalIgnoreCase)))
            {
                typeSeq++;
                var tid = "T:" + typeSeq;
                var membri = simboli.Count(s =>
                    string.Equals(s.Tipo, "metodo", StringComparison.OrdinalIgnoreCase)
                    && s.Riga >= t.Riga && (t.RigaFine <= 0 || s.Riga <= t.RigaFine));
                result.Types.Add(new TypeIndexEntry
                {
                    Id = tid,
                    Kind = t.Tipo ?? "type",
                    Name = t.Nome ?? "",
                    File = file,
                    Line = t.Riga,
                    LineEnd = t.RigaFine,
                    MemberCount = membri,
                    Loc = Math.Max(0, t.RigaFine - t.Riga)
                });
            }
            foreach (var m in simboli.Where(s => string.Equals(s.Tipo, "metodo", StringComparison.OrdinalIgnoreCase)))
            {
                memberSeq++;
                var mid = "M:" + (string.IsNullOrWhiteSpace(m.Nome) ? ("m" + memberSeq) : m.Nome);
                if (membersById.ContainsKey(mid))
                    mid = mid + "@" + memberSeq;
                var firma = string.IsNullOrWhiteSpace(m.Firma) ? (m.Nome ?? "") : m.Firma!;
                var entry = new MemberSheetEntry
                {
                    Id = mid,
                    TypeId = "",
                    Name = m.Nome ?? "",
                    Signature = firma,
                    File = file,
                    Line = m.Riga,
                    IsAsync = firma.IndexOf("async", StringComparison.OrdinalIgnoreCase) >= 0,
                    Cyclomatic = 1
                };
                membersById[mid] = entry;
                result.Members.Add(entry);
            }
        }

        var xamlHandlers = XamlEntryParser.EstraiHandler(scope);
        var entryIds = new List<string>();
        foreach (var m in result.Members)
        {
            if (string.Equals(m.Name, "Main", StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.Name, "OnStartup", StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.Name, "App", StringComparison.OrdinalIgnoreCase))
                entryIds.Add(m.Id);
            foreach (var h in xamlHandlers)
            {
                if (string.Equals(m.Name, h, StringComparison.OrdinalIgnoreCase))
                    entryIds.Add(m.Id);
            }
        }
        entryIds = entryIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (entryIds.Count == 0 && result.Members.Count > 0)
            entryIds.Add(result.Members[0].Id);

        result.CallGraph = CallGraphBuilder.Build(scope, membersById, entryIds, result.LoadErrors);
        if (result.CallGraph.EmptyResult && scope.Any(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
        {
            result.EmptyResult = true;
            result.LoadErrors.Add("CallGraph emptyResult=true su scope con sorgenti C#");
        }

        var rap = AnalisiRoslyn.Analizza(scope, sogliaMetodoRighe: 80, ct);
        var fSeq = 0;
        if (rap != null)
        {
            foreach (var r in rap.Rilievi)
            {
                fSeq++;
                var sev = r.Gravita == GravitaRilievo.Alta ? "high"
                    : r.Gravita == GravitaRilievo.Media ? "med" : "info";
                var mid = result.Members.FirstOrDefault(m =>
                    string.Equals(m.File, r.File, StringComparison.OrdinalIgnoreCase)
                    && Math.Abs(m.Line - r.Riga) < 40)?.Id ?? "";
                result.Findings.Add(new StaticFindingDto
                {
                    Id = "F" + fSeq,
                    Severity = sev,
                    Rule = r.Regola ?? r.Categoria ?? "rilievo",
                    MemberId = mid,
                    File = r.File ?? "",
                    Line = r.Riga,
                    Message = string.IsNullOrWhiteSpace(r.Titolo) ? (r.Spiegazione ?? "") : r.Titolo!,
                    FixHint = r.Spiegazione ?? ""
                });
            }
        }
        else if (scope.Count > 0)
        {
            result.LoadErrors.Add("StaticFindings: AnalisiRoslyn non disponibile");
            result.EmptyResult = true;
        }

        var vuoleFlows = DomandaChiedeFlussi(domanda);
        if (vuoleFlows)
        {
            result.Flows = DebugFlowBuilder.Build(result.CallGraph, entryIds);
            log?.Emit("flows", cost: "n=" + result.Flows.Count
                + " steps_total=" + result.Flows.Sum(f => f.Steps.Count)
                + " max_depth=" + DebugFlowBuilder.MaxDepth);
        }

        result.ElapsedMs = sw.ElapsedMilliseconds;
        log?.Emit("roslyn_load",
            cost: "projects=" + result.Solution.Projects.Count
                  + " types=" + result.Types.Count
                  + " members=" + result.Members.Count
                  + " files=" + scope.Count
                  + " errors=" + result.LoadErrors.Count
                  + " findings=" + result.Findings.Count,
            latencyMs: result.ElapsedMs);
        log?.Emit("callgraph",
            cost: "edges=" + result.CallGraph.Edges.Count
                  + " entry=[" + string.Join(",", result.CallGraph.EntryPoints.Take(6)) + "]"
                  + " unreachable=" + result.CallGraph.Unreachable.Count
                  + (result.CallGraph.EmptyResult ? " emptyResult=true" : ""),
            latencyMs: result.ElapsedMs);
        log?.Emit("findings",
            cost: "n=" + result.Findings.Count
                  + " by_sev={high:" + result.Findings.Count(f => f.Severity == "high")
                  + ",med:" + result.Findings.Count(f => f.Severity == "med")
                  + ",info:" + result.Findings.Count(f => f.Severity == "info") + "}");

        return result;
    }

    public static bool DomandaChiedeFlussi(string? domanda)
    {
        var d = (domanda ?? "").Trim();
        if (d.Length == 0) return false;
        return d.IndexOf("debug", StringComparison.OrdinalIgnoreCase) >= 0
               || d.IndexOf("flusso", StringComparison.OrdinalIgnoreCase) >= 0
               || d.IndexOf("come funziona", StringComparison.OrdinalIgnoreCase) >= 0
               || d.IndexOf("esecuzione", StringComparison.OrdinalIgnoreCase) >= 0
               || d.IndexOf("rompe", StringComparison.OrdinalIgnoreCase) >= 0
               || d.IndexOf("patch", StringComparison.OrdinalIgnoreCase) >= 0
               || d.IndexOf("fix", StringComparison.OrdinalIgnoreCase) >= 0
               || d.IndexOf("corri", StringComparison.OrdinalIgnoreCase) >= 0
               || d.IndexOf("bug", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static string Sha16(string testo)
    {
        using (var sha = SHA256.Create())
        {
            var b = sha.ComputeHash(Encoding.UTF8.GetBytes(testo ?? ""));
            var sb = new StringBuilder(16);
            for (var i = 0; i < 8; i++)
                sb.Append(b[i].ToString("x2"));
            return sb.ToString();
        }
    }
}
