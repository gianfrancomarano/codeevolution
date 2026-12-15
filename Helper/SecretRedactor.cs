using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace CodeMasterAI.Helper;

/// <summary>
/// Redige segreti prima dell'invio al servizio AI. Solo valori letterali tipici (virgolette,
/// Bearer, chiavi sk-/gh-/AKIA, JWT, URL con password). Segnaposto numerati reversibili.
/// </summary>
public static class SecretRedactor
{
    public const string PrefissoSegnaposto = "[REDATTO:";
    public const string SegnapostoLegacy = "[REDATTO]";

    private static readonly object Sync = new object();
    private static readonly Dictionary<int, string> Mappa = new Dictionary<int, string>();
    private static int _prossimoId = 1;

    private static readonly string[] FileSensibili =
    {
        ".env", "secrets.json", "appsettings.secrets.json", "id_rsa", "id_dsa", "id_ed25519"
    };

    private static readonly string[] EstensioniSensibili =
    {
        ".pfx", ".p12", ".pem", ".key", ".snk", ".jks", ".kdbx", ".publishsettings"
    };

    private static readonly Regex ChiavePrivata = new(
        @"-----BEGIN [A-Z ]*PRIVATE KEY-----.*?-----END [A-Z ]*PRIVATE KEY-----",
        RegexOptions.Compiled | RegexOptions.Singleline);

    /// <summary>Solo assegnazioni con valore tra virgolette (evita token = await …).</summary>
    private static readonly Regex AssegnazioneVirgolette = new(
        @"(?<k>(?:password|passwd|pwd|secret|client_?secret|api[_\-]?key|apikey|access[_\-]?key|auth[_\-]?token|token|private[_\-]?key|bearer)\s*[:=]\s*)(?<q>[""'])(?<v>[^""']{4,})(?<q2>[""'])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex Bearer = new(
        @"(?<k>Bearer\s+)[A-Za-z0-9\-_\.=]{16,}",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ChiaveSk = new(
        @"\b(?:sk|pk|rk)-[A-Za-z0-9_\-]{16,}\b",
        RegexOptions.Compiled);

    private static readonly Regex Aws = new(@"\bAKIA[0-9A-Z]{16}\b", RegexOptions.Compiled);

    private static readonly Regex Github = new(@"\bgh[pousr]_[A-Za-z0-9]{30,}\b", RegexOptions.Compiled);

    private static readonly Regex Jwt = new(
        @"\beyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\b",
        RegexOptions.Compiled);

    private static readonly Regex UrlCredenziali = new(
        @"(?<p>[a-z][a-z0-9+.\-]*://[^/\s:@]+:)(?<pw>[^@\s/]+)(?<s>@)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex SegnapostoRx = new(
        @"\[REDATTO(?::\d+)?\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static void ResetSessione()
    {
        lock (Sync)
        {
            Mappa.Clear();
            _prossimoId = 1;
        }
    }

    public static bool ContieneSegnaposto(string? testo)
    {
        if (string.IsNullOrEmpty(testo))
            return false;
        return SegnapostoRx.IsMatch(testo!);
    }

    public static string? Ripristina(string? testo)
    {
        if (string.IsNullOrEmpty(testo) || !ContieneSegnaposto(testo))
            return testo;
        lock (Sync)
        {
            return SegnapostoRx.Replace(testo!, m =>
            {
                var t = m.Value;
                if (t.Equals(SegnapostoLegacy, StringComparison.OrdinalIgnoreCase))
                    return t;
                var duePunti = t.IndexOf(':');
                if (duePunti < 0)
                    return t;
                var num = t.Substring(duePunti + 1).TrimEnd(']');
                if (!int.TryParse(num, out var id))
                    return t;
                return Mappa.TryGetValue(id, out var v) ? v : t;
            });
        }
    }

    public static bool EFileSensibile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        try
        {
            var nome = Path.GetFileName(path!.Trim());
            var ext = Path.GetExtension(nome);
            foreach (var f in FileSensibili)
            {
                if (string.Equals(nome, f, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            if (nome.StartsWith(".env.", StringComparison.OrdinalIgnoreCase))
                return true;
            foreach (var e in EstensioniSensibili)
            {
                if (string.Equals(ext, e, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch
        {
            return true;
        }
        return false;
    }

    public static string Redigi(string? testo) => Redigi(testo, out _);

    public static string Redigi(string? testo, out int sostituzioni)
    {
        sostituzioni = 0;
        if (string.IsNullOrEmpty(testo))
            return testo ?? "";
        var n = 0;
        var r = testo!;
        r = ChiavePrivata.Replace(r, m => { n++; return "-----BEGIN PRIVATE KEY----- " + NuovoSegnaposto(m.Value) + " -----END PRIVATE KEY-----"; });
        r = UrlCredenziali.Replace(r, m =>
        {
            n++;
            return m.Groups["p"].Value + NuovoSegnaposto(m.Groups["pw"].Value) + m.Groups["s"].Value;
        });
        r = AssegnazioneVirgolette.Replace(r, m =>
        {
            var v = m.Groups["v"].Value;
            if (v.StartsWith("$", StringComparison.Ordinal) || v.StartsWith("{", StringComparison.Ordinal)
                || v.StartsWith("%", StringComparison.Ordinal) || v.Equals("null", StringComparison.OrdinalIgnoreCase)
                || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("false", StringComparison.OrdinalIgnoreCase))
                return m.Value;
            n++;
            return m.Groups["k"].Value + m.Groups["q"].Value + NuovoSegnaposto(v) + m.Groups["q2"].Value;
        });
        r = Bearer.Replace(r, m =>
        {
            n++;
            var tutto = m.Value;
            var pref = m.Groups["k"].Value;
            var val = tutto.Length > pref.Length ? tutto.Substring(pref.Length) : tutto;
            return pref + NuovoSegnaposto(val);
        });
        r = ChiaveSk.Replace(r, m => { n++; return NuovoSegnaposto(m.Value); });
        r = Aws.Replace(r, m => { n++; return NuovoSegnaposto(m.Value); });
        r = Github.Replace(r, m => { n++; return NuovoSegnaposto(m.Value); });
        r = Jwt.Replace(r, m => { n++; return NuovoSegnaposto(m.Value); });
        sostituzioni = n;
        return r;
    }

    private static string NuovoSegnaposto(string valoreOriginale)
    {
        lock (Sync)
        {
            var id = _prossimoId++;
            Mappa[id] = valoreOriginale ?? "";
            return PrefissoSegnaposto + id + "]";
        }
    }
}
