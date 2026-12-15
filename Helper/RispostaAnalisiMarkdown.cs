using System;

namespace CodeMasterAI.Helper;

/// <summary>Pulisce la risposta AI destinata a .cmai/PROGETTO.md (niente thinking/patch).</summary>
public static class RispostaAnalisiMarkdown
{
    public static string EstraiPulito(string? grezzo)
    {
        if (string.IsNullOrWhiteSpace(grezzo))
            return "";
        var t = grezzo!.Trim().Replace("\r\n", "\n");
        var daReplace = EstraiDopoReplace(t);
        if (!string.IsNullOrWhiteSpace(daReplace))
            return daReplace!.Trim() + "\n";
        var daTitolo = EstraiDaPrimoTitolo(t);
        if (!string.IsNullOrWhiteSpace(daTitolo))
            return RimuoviDirettivePatch(daTitolo!).Trim() + "\n";
        return RimuoviDirettivePatch(t).Trim() + "\n";
    }

    private static string? EstraiDopoReplace(string t)
    {
        const string marker = "@@@ REPLACE";
        var idx = t.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return null;
        var after = t.Substring(idx + marker.Length).TrimStart('\n', ' ', '\t');
        var end = after.IndexOf("@@@ END", StringComparison.OrdinalIgnoreCase);
        if (end >= 0)
            after = after.Substring(0, end);
        after = RimuoviDirettivePatch(after).Trim();
        return after.Length > 0 ? after : null;
    }

    private static string? EstraiDaPrimoTitolo(string t)
    {
        if (t.StartsWith("# ", StringComparison.Ordinal))
            return t;
        var idx = t.IndexOf("\n# ", StringComparison.Ordinal);
        if (idx < 0)
            return null;
        return t.Substring(idx + 1);
    }

    private static string RimuoviDirettivePatch(string t)
    {
        if (t.IndexOf("@@@", StringComparison.Ordinal) < 0)
            return t;
        var lines = t.Replace("\r\n", "\n").Split('\n');
        var sb = new System.Text.StringBuilder(t.Length);
        foreach (var raw in lines)
        {
            var trim = (raw ?? "").TrimStart();
            if (trim.StartsWith("@@@", StringComparison.Ordinal))
                continue;
            sb.AppendLine(raw);
        }
        return sb.ToString();
    }
}
