using System;
using System.Collections.Generic;
using System.Linq;

namespace CodeMasterAI.Helper.RoslynPass;

/// <summary>BFS su CallGraph da entry point. max_depth=8, max_steps aggregati.</summary>
public static class DebugFlowBuilder
{
    public const int MaxDepth = 8;
    public const int MaxStepsTotal = 200;

    public static List<DebugFlowDto> Build(CallGraphDto graph, IReadOnlyList<string> entryMemberIds)
    {
        var flows = new List<DebugFlowDto>();
        if (graph == null || entryMemberIds == null || entryMemberIds.Count == 0)
            return flows;

        var stepsBudget = MaxStepsTotal;
        var n = 0;
        foreach (var entry in entryMemberIds.Take(12))
        {
            if (stepsBudget <= 0) break;
            n++;
            var steps = new List<string>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var q = new Queue<(string id, int depth)>();
            q.Enqueue((entry, 0));
            visited.Add(entry);
            while (q.Count > 0 && steps.Count < 40 && stepsBudget > 0)
            {
                var (id, depth) = q.Dequeue();
                steps.Add((depth == 0 ? "entry " : "d" + depth + " ") + id);
                stepsBudget--;
                if (depth >= MaxDepth) continue;
                foreach (var e in graph.Edges)
                {
                    if (!string.Equals(e.FromId, id, StringComparison.OrdinalIgnoreCase)) continue;
                    var to = e.External ? ("ext:" + e.ToName) : e.ToName;
                    if (!visited.Add(to)) continue;
                    q.Enqueue((to, depth + 1));
                }
            }
            flows.Add(new DebugFlowDto
            {
                Id = "F:flow" + n,
                Entry = entry,
                Steps = steps,
                Depth = steps.Count == 0 ? 0 : steps.Max(s =>
                {
                    if (s.StartsWith("d", StringComparison.Ordinal) && s.Length > 1 && char.IsDigit(s[1]))
                    {
                        var i = 1;
                        while (i < s.Length && char.IsDigit(s[i])) i++;
                        int.TryParse(s.Substring(1, i - 1), out var d);
                        return d;
                    }
                    return 0;
                })
            });
        }
        return flows;
    }
}
