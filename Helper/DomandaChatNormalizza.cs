using System;
using System.Text.RegularExpressions;

namespace CodeMasterAI.Helper;

/// <summary>
/// Normalizza il testo domanda in input/invio (es. «grafico» → Mermaid flowchart).
/// </summary>
public static class DomandaChatNormalizza
{
    static readonly Regex RxGrafico = new Regex(
        @"\b[Gg]rafici?\b",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// Se compare la parola «grafico»/«grafici» e non c’è già mermaid/flowchart,
    /// la sostituisce con «Mermaid flowchart».
    /// </summary>
    public static string ConvertiGraficoInMermaidFlowchart(string? testo)
    {
        if (string.IsNullOrWhiteSpace(testo))
            return testo ?? "";

        var t = testo;
        if (t.IndexOf("mermaid", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("flowchart", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("flow chart", StringComparison.OrdinalIgnoreCase) >= 0)
            return t;

        if (!RxGrafico.IsMatch(t))
            return t;

        return RxGrafico.Replace(t, "Mermaid flowchart");
    }
}
