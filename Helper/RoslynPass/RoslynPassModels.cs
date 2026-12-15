using System;
using System.Collections.Generic;

namespace CodeMasterAI.Helper.RoslynPass;

/// <summary>Prodotti Roslyn push (fatti verificabili con ID stabili).</summary>
public sealed class RoslynPassResult
{
    public string ReqId { get; set; } = "";
    public SolutionModelDto Solution { get; set; } = new SolutionModelDto();
    public List<TypeIndexEntry> Types { get; set; } = new List<TypeIndexEntry>();
    public List<MemberSheetEntry> Members { get; set; } = new List<MemberSheetEntry>();
    public CallGraphDto CallGraph { get; set; } = new CallGraphDto();
    public List<StaticFindingDto> Findings { get; set; } = new List<StaticFindingDto>();
    public List<DebugFlowDto> Flows { get; set; } = new List<DebugFlowDto>();
    public List<string> LoadErrors { get; set; } = new List<string>();
    public bool EmptyResult { get; set; }
    public List<string> FileScope { get; set; } = new List<string>();
    public Dictionary<string, string> FileHashes { get; set; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public long ElapsedMs { get; set; }
}

public sealed class SolutionModelDto
{
    public string SolutionPath { get; set; } = "";
    public List<string> Projects { get; set; } = new List<string>();
    public string StackSummary { get; set; } = "";
    public int DiagnosticsErrors { get; set; }
    public int DiagnosticsWarnings { get; set; }
}

public sealed class TypeIndexEntry
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
    public string File { get; set; } = "";
    public int Line { get; set; }
    public int LineEnd { get; set; }
    public int MemberCount { get; set; }
    public int Loc { get; set; }
}

public sealed class MemberSheetEntry
{
    public string Id { get; set; } = "";
    public string TypeId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Signature { get; set; } = "";
    public string File { get; set; } = "";
    public int Line { get; set; }
    public bool IsAsync { get; set; }
    public int Cyclomatic { get; set; }
}

public sealed class CallGraphDto
{
    public List<CallEdgeDto> Edges { get; set; } = new List<CallEdgeDto>();
    public List<string> EntryPoints { get; set; } = new List<string>();
    public List<string> Unreachable { get; set; } = new List<string>();
    public bool EmptyResult { get; set; }
}

public sealed class CallEdgeDto
{
    public string FromId { get; set; } = "";
    public string ToName { get; set; } = "";
    public string Kind { get; set; } = "call";
    public string File { get; set; } = "";
    public int Line { get; set; }
    public bool External { get; set; }
}

public sealed class StaticFindingDto
{
    public string Id { get; set; } = "";
    public string Severity { get; set; } = "info";
    public string Rule { get; set; } = "";
    public string MemberId { get; set; } = "";
    public string File { get; set; } = "";
    public int Line { get; set; }
    public string Message { get; set; } = "";
    public string FixHint { get; set; } = "";
}

public sealed class DebugFlowDto
{
    public string Id { get; set; } = "";
    public string Entry { get; set; } = "";
    public List<string> Steps { get; set; } = new List<string>();
    public int Depth { get; set; }
}
