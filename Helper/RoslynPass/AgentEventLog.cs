using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace CodeMasterAI.Helper.RoslynPass;

/// <summary>Log a eventi azionabili (req/action/reason/cost/latency/model).</summary>
public sealed class AgentEventLog
{
    readonly Action<string>? _emit;
    readonly Stopwatch _wall = Stopwatch.StartNew();
    public string ReqId { get; }
    public string? Model { get; set; }
    public int Reads { get; private set; }
    public int Turns { get; private set; }

    public AgentEventLog(string? reqId, Action<string>? emit)
    {
        ReqId = string.IsNullOrWhiteSpace(reqId)
            ? Guid.NewGuid().ToString("N").Substring(0, 8)
            : reqId!.Trim();
        _emit = emit;
    }

    public void Emit(string action, string? reason = null, string? cost = null, long? latencyMs = null)
    {
        var sb = new StringBuilder();
        sb.Append("[req=").Append(ReqId).Append("] t=")
            .Append(_wall.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture))
            .Append("ms  ").Append(action ?? "event");
        if (!string.IsNullOrWhiteSpace(reason))
            sb.Append("  reason=").Append(reason.Trim());
        if (!string.IsNullOrWhiteSpace(cost))
            sb.Append("  cost=").Append(cost.Trim());
        if (latencyMs.HasValue)
            sb.Append("  latency_ms=").Append(latencyMs.Value.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(Model))
            sb.Append("  model=").Append(Model.Trim());
        _emit?.Invoke(sb.ToString());
    }

    public void MarkRead(int n = 1) => Reads += Math.Max(0, n);
    public void MarkTurn() => Turns++;

    public void Done()
    {
        Emit("done",
            reason: "turns=" + Turns + " reads=" + Reads + " (una volta)",
            cost: "total=" + (_wall.ElapsedMilliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "s");
    }
}
