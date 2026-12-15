using System;

namespace CodeMasterAI.Helper;

/// <summary>
/// Stima token grezza (log/UI). Non impone tetti: il contesto host non viene tagliato.
/// </summary>
public static class TokenEstimator
{
    /// <summary>Caratteri medi per token su mix italiano + C#/XML (euristica).</summary>
    public const double CaratteriPerToken = 3.2;

    public static int Stima(string? testo)
    {
        if (string.IsNullOrEmpty(testo))
            return 0;
        var n = testo!.Length;
        var densita = ContaNonSpazi(testo) / (double)Math.Max(1, n);
        var div = densita > 0.85 ? 3.0 : CaratteriPerToken;
        return Math.Max(1, (int)Math.Ceiling(n / div));
    }

    private static int ContaNonSpazi(string s)
    {
        var n = 0;
        foreach (var c in s)
        {
            if (!char.IsWhiteSpace(c))
                n++;
        }
        return n;
    }
}
