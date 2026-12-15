using System;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeMasterAI.Helper;

/// <summary>
/// Indentazione codice stile Visual Studio: tabulazioni (4 spazi = 1 tab),
/// livelli strutturali VB/C# se il blocco arriva «piatto» dal modello.
/// </summary>
public static class CodeIndentatura
{
    const int SpaziPerTab = 4;

    static readonly Regex RxApriVb = new(
        @"^\s*(?:Public|Private|Protected|Friend|Partial|Shadows|Shared|Overridable|Overrides|MustOverride|NotOverridable|MustInherit|NotInheritable|Static)?\s*(?:Sub|Function|Class|Module|Structure|Interface|Enum|Property|Get|Set|Namespace|SyncLock|Using|With|Try|While|Do|For|Select(?:\s+Case)?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    static readonly Regex RxChiudiVb = new(
        @"^\s*(?:End\s+(?:If|Sub|Function|Class|Module|Structure|Interface|Enum|Property|Get|Set|Namespace|SyncLock|Using|With|Try|While|Select)|Next|Loop|Else(?:If)?\b|Catch\b|Finally\b|Case\b)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    static readonly Regex RxElseVb = new(
        @"^\s*(?:Else(?:If)?\b|Catch\b|Finally\b|Case\b)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Chat generica: tab + toglie indent comune (blocco allineato a sinistra).</summary>
    public static string Normalizza(string? codice, string? lang)
        => NormalizzaCore(codice, lang, rimuoviIndentComune: true);

    /// <summary>
    /// Cerca/Sostituisci e scrittura su disco: tab come VS, tiene i livelli (non «schiaccia» a sinistra).
    /// </summary>
    public static string NormalizzaComeVisualStudio(string? codice, string? lang)
        => NormalizzaCore(codice, lang, rimuoviIndentComune: false);

    /// <summary>Solo spazi iniziali → tab; non cambia la struttura delle righe.</summary>
    public static string SoloSpaziInTab(string? codice)
    {
        var src = (codice ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        if (src.Length == 0)
            return "";
        var lines = src.Split('\n');
        for (var i = 0; i < lines.Length; i++)
            lines[i] = SpaziInizialiInTab(lines[i]);
        return string.Join("\n", lines);
    }

    static string NormalizzaCore(string? codice, string? lang, bool rimuoviIndentComune)
    {
        var src = (codice ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        if (src.Length == 0)
            return "";

        var lines = src.Split('\n');
        for (var i = 0; i < lines.Length; i++)
            lines[i] = SpaziInizialiInTab(lines[i]);

        if (rimuoviIndentComune)
            lines = RimuoviIndentComune(lines);

        if (EPiatto(lines))
        {
            var l = (lang ?? "").Trim().ToLowerInvariant();
            if (l is "vb" or "vbnet" or "visualbasic" or "vbs"
                || l.EndsWith(".vb", StringComparison.Ordinal))
                lines = ReindentaVb(lines);
            else if (l is "cs" or "c#" or "csharp" or "c♯"
                     || l.EndsWith(".cs", StringComparison.Ordinal)
                     || l.EndsWith(".xaml.cs", StringComparison.Ordinal))
                lines = ReindentaCs(lines);
            else if (SembraVb(lines))
                lines = ReindentaVb(lines);
            else if (SembraCs(lines))
                lines = ReindentaCs(lines);
        }

        return string.Join("\n", lines);
    }

    static string SpaziInizialiInTab(string line)
    {
        if (string.IsNullOrEmpty(line))
            return line ?? "";
        var i = 0;
        var spazi = 0;
        var tabs = 0;
        while (i < line.Length)
        {
            var c = line[i];
            if (c == '\t')
            {
                tabs++;
                i++;
            }
            else if (c == ' ')
            {
                spazi++;
                i++;
            }
            else
                break;
        }
        if (i == 0)
            return line;
        var livello = tabs + spazi / SpaziPerTab;
        var restoSpazi = spazi % SpaziPerTab;
        var sb = new StringBuilder(line.Length);
        for (var t = 0; t < livello; t++)
            sb.Append('\t');
        for (var s = 0; s < restoSpazi; s++)
            sb.Append(' ');
        sb.Append(line, i, line.Length - i);
        return sb.ToString();
    }

    static string[] RimuoviIndentComune(string[] lines)
    {
        var minTab = int.MaxValue;
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            var n = 0;
            while (n < line.Length && line[n] == '\t')
                n++;
            // Solo spazi residui dopo i tab: conta come frazione; qui se inizia con spazio senza tab
            if (n == 0 && line.Length > 0 && line[0] == ' ')
            {
                var s = 0;
                while (s < line.Length && line[s] == ' ')
                    s++;
                n = s / SpaziPerTab;
            }
            if (n < minTab)
                minTab = n;
        }
        if (minTab == int.MaxValue || minTab <= 0)
            return lines;

        var outLines = new string[lines.Length];
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                outLines[i] = "";
                continue;
            }
            var removed = 0;
            var pos = 0;
            while (removed < minTab && pos < line.Length && line[pos] == '\t')
            {
                pos++;
                removed++;
            }
            outLines[i] = line.Substring(pos);
        }
        return outLines;
    }

    static bool EPiatto(string[] lines)
    {
        var conCodice = 0;
        var conIndent = 0;
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            conCodice++;
            if (line.Length > 0 && line[0] == '\t')
                conIndent++;
        }
        if (conCodice < 3)
            return false;
        // Piatto se meno di 15% delle righe ha già un tab di indent.
        return conIndent * 100 < conCodice * 15;
    }

    static bool SembraVb(string[] lines)
    {
        var n = 0;
        foreach (var line in lines)
        {
            if (Regex.IsMatch(line, @"\b(Dim|End\s+Sub|End\s+Function|ByVal|MyBase|Then)\b",
                    RegexOptions.IgnoreCase))
                n++;
        }
        return n >= 2;
    }

    static bool SembraCs(string[] lines)
    {
        var n = 0;
        foreach (var line in lines)
        {
            if (line.IndexOf('{') >= 0 || line.IndexOf('}') >= 0
                || Regex.IsMatch(line, @"\b(using|namespace|async\s+Task|public\s+class)\b"))
                n++;
        }
        return n >= 2;
    }

    static string[] ReindentaVb(string[] lines)
    {
        var livello = 0;
        var outLines = new string[lines.Length];
        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i] ?? "";
            if (string.IsNullOrWhiteSpace(raw))
            {
                outLines[i] = "";
                continue;
            }
            var trim = raw.TrimStart('\t', ' ');
            // Chiudi / Else: riduci prima di scrivere.
            if (RxChiudiVb.IsMatch(trim) || RxElseVb.IsMatch(trim))
                livello = Math.Max(0, livello - 1);

            outLines[i] = new string('\t', livello) + trim;

            // Apri dopo la riga (If … Then, Sub, Try, …). Non aumenta su ElseIf già gestito sopra.
            if (AumentaDopoVb(trim))
                livello++;
        }
        return outLines;
    }

    static bool AumentaDopoVb(string trim)
    {
        if (trim.Length == 0)
            return false;
        // Commento / REM: niente.
        if (trim.StartsWith("'", StringComparison.Ordinal)
            || trim.StartsWith("REM ", StringComparison.OrdinalIgnoreCase))
            return false;
        // Else / ElseIf / Catch / Finally / Case: dopo di loro il corpo è indentato.
        if (RxElseVb.IsMatch(trim))
            return true;
        // If … Then (anche a fine riga).
        if (Regex.IsMatch(trim, @"\bThen\s*$", RegexOptions.IgnoreCase))
            return true;
        // Dichiarazioni / blocchi strutturali.
        if (RxApriVb.IsMatch(trim))
        {
            // Property / Function one-liner con = a fine? rare; evita se c'è "End " sulla stessa riga.
            if (trim.IndexOf(" End ", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            return true;
        }
        return false;
    }

    static string[] ReindentaCs(string[] lines)
    {
        var livello = 0;
        var outLines = new string[lines.Length];
        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i] ?? "";
            if (string.IsNullOrWhiteSpace(raw))
            {
                outLines[i] = "";
                continue;
            }
            var trim = raw.TrimStart('\t', ' ');
            var chiudi = ContaChar(trim, '}');
            var apri = ContaChar(trim, '{');
            // Righe che iniziano con }: riduci prima.
            var leadingClose = 0;
            foreach (var c in trim)
            {
                if (c == '}')
                    leadingClose++;
                else if (!char.IsWhiteSpace(c))
                    break;
            }
            if (leadingClose > 0)
                livello = Math.Max(0, livello - leadingClose);

            outLines[i] = new string('\t', livello) + trim;

            var delta = apri - chiudi;
            if (leadingClose > 0)
                delta += leadingClose; // già sottratti prima
            livello = Math.Max(0, livello + delta);
        }
        return outLines;
    }

    static int ContaChar(string s, char c)
    {
        var n = 0;
        foreach (var ch in s)
        {
            if (ch == c)
                n++;
        }
        return n;
    }
}
