using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeMasterAI.Helper;

/// <summary>
/// Colorazione testo stile Visual Studio Light (solo span; nessuno sfondo).
/// Indentazione e whitespace restano invariati.
/// </summary>
public static class CodeHighlightHtml
{
    static readonly Regex RxStringCs = new(
        @"@""(?:""""|[^""])*""|""(?:\\.|[^\\""])*""|'\\.'|'.'",
        RegexOptions.Compiled);

    static readonly Regex RxStringVb = new(
        @"""(?:""""|[^""])*""",
        RegexOptions.Compiled);

    static readonly Regex RxCommentCs = new(
        @"//.*?$|/\*[\s\S]*?\*/",
        RegexOptions.Compiled | RegexOptions.Multiline);

    static readonly Regex RxCommentVb = new(
        @"'''.*?$|'.*?$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    static readonly Regex RxIdent = new(
        @"\b[A-Za-z_][\w]*\b",
        RegexOptions.Compiled);

    static readonly HashSet<string> KwCs = new(StringComparer.Ordinal)
    {
        "abstract","as","base","bool","break","byte","case","catch","char","checked","class","const","continue",
        "decimal","default","delegate","do","double","else","enum","event","explicit","extern","false","finally",
        "fixed","float","for","foreach","goto","if","implicit","in","int","interface","internal","is","lock",
        "long","namespace","new","null","object","operator","out","override","params","private","protected",
        "public","readonly","ref","return","sbyte","sealed","short","sizeof","stackalloc","static","string",
        "struct","switch","this","throw","true","try","typeof","uint","ulong","unchecked","unsafe","ushort",
        "using","virtual","void","volatile","while","async","await","var","dynamic","nameof","record","when",
        "where","yield","get","set","init","value","partial","required","file","scoped"
    };

    static readonly HashSet<string> KwVb = new(StringComparer.OrdinalIgnoreCase)
    {
        "AddHandler","AddressOf","Alias","And","AndAlso","As","Boolean","ByRef","Byte","ByVal","Call","Case",
        "Catch","CBool","CByte","CChar","CDate","CDbl","CDec","Char","CInt","Class","CLng","CObj","Const",
        "Continue","CSByte","CShort","CSng","CStr","CType","CUInt","CULng","CUShort","Date","Decimal",
        "Declare","Default","Delegate","Dim","DirectCast","Do","Double","Each","Else","ElseIf","End","EndIf",
        "Enum","Erase","Error","Event","Exit","False","Finally","For","Friend","Function","Get","GetType",
        "GetXMLNamespace","Global","GoSub","GoTo","Handles","If","Implements","Imports","In","Inherits",
        "Integer","Interface","Is","IsNot","Let","Lib","Like","Long","Loop","Me","Mod","Module","MustInherit",
        "MustOverride","MyBase","MyClass","Namespace","Narrowing","New","Next","Not","Nothing","NotInheritable",
        "NotOverridable","Object","Of","On","Operator","Option","Optional","Or","OrElse","Overloads",
        "Overridable","Overrides","ParamArray","Partial","Private","Property","Protected","Public","RaiseEvent",
        "ReadOnly","ReDim","REM","RemoveHandler","Resume","Return","SByte","Select","Set","Shadows","Shared",
        "Short","Single","Static","Step","Stop","String","Structure","Sub","SyncLock","Then","Throw","To",
        "True","Try","TryCast","TypeOf","UInteger","ULong","UShort","Using","Variant","Wend","When","While",
        "Widening","With","WithEvents","WriteOnly","Xor","Async","Await","Iterator","Yield","Region","Region"
    };

    /// <summary>Colora il codice (VS Light) e normalizza l'indentazione.</summary>
    /// <param name="formatoVisualStudio">
    /// True per Cerca/Sostituisci: tab e livelli come in VS (non schiaccia a sinistra).
    /// </param>
    public static string ToHtml(string? codice, string? langOrPath, bool formatoVisualStudio = false)
    {
        var src = codice ?? "";
        if (src.Length == 0)
            return "";
        // Normalizza solo CRLF; le righe vuote restano (come in Visual Studio).
        src = src.Replace("\r\n", "\n").Replace('\r', '\n');
        // Al massimo collassa 3+ righe vuote → 1 (rumore LLM), mai togliere l'indent strutturale.
        src = Regex.Replace(src, @"\n{4,}", "\n\n\n");
        var lang = RisolviLingua(langOrPath);
        // Tab reali + struttura (se il LLM ha mandato tutto a sinistra).
        src = formatoVisualStudio
            ? CodeIndentatura.NormalizzaComeVisualStudio(src, langOrPath ?? lang)
            : CodeIndentatura.Normalizza(src, langOrPath ?? lang);
        try
        {
            if (lang == "vb")
                return Colorizza(src, RxStringVb, RxCommentVb, KwVb, ignoreCaseKw: true);
            if (lang == "cs")
                return Colorizza(src, RxStringCs, RxCommentCs, KwCs, ignoreCaseKw: false);
        }
        catch
        {
            /* fallback plain */
        }
        return WebUtility.HtmlEncode(src);
    }

    public static string RisolviLingua(string? langOrPath)
    {
        var t = (langOrPath ?? "").Trim().ToLowerInvariant();
        if (t.Length == 0)
            return "";
        if (t is "vb" or "vbnet" or "visualbasic" or "vbs")
            return "vb";
        if (t is "cs" or "c#" or "csharp" or "c♯")
            return "cs";
        if (t.EndsWith(".vb", StringComparison.Ordinal) || t.EndsWith(".vbproj", StringComparison.Ordinal))
            return "vb";
        if (t.EndsWith(".cs", StringComparison.Ordinal) || t.EndsWith(".csproj", StringComparison.Ordinal)
            || t.EndsWith(".xaml.cs", StringComparison.Ordinal))
            return "cs";
        if (t.EndsWith(".xaml", StringComparison.Ordinal) || t.EndsWith(".xml", StringComparison.Ordinal)
            || t.EndsWith(".config", StringComparison.Ordinal))
            return "xml";
        return t;
    }

    static string Colorizza(
        string src,
        Regex rxString,
        Regex rxComment,
        HashSet<string> keywords,
        bool ignoreCaseKw)
    {
        // Maschera stringhe PRIMA dei commenti (in VB ' dentro "..." non è commento),
        // poi keyword sul resto, poi ripristina (multi-pass se un token ne annida un altro).
        var tokens = new List<string>();
        string Tok(string html)
        {
            var i = tokens.Count;
            tokens.Add(html);
            // Solo cifre tra private-use: RxIdent non le mangia (niente hex A–F).
            return "\uE000" + i.ToString("D4") + "\uE001";
        }

        string Ph(int i) => "\uE000" + i.ToString("D4") + "\uE001";

        var work = src;
        work = rxString.Replace(work, m =>
            Tok("<span class=\"cmai-hl-string\">" + WebUtility.HtmlEncode(m.Value) + "</span>"));
        work = rxComment.Replace(work, m =>
            Tok("<span class=\"cmai-hl-comment\">" + WebUtility.HtmlEncode(m.Value) + "</span>"));

        var sb = new StringBuilder(work.Length * 2);
        var pos = 0;
        foreach (Match m in RxIdent.Matches(work))
        {
            if (m.Index > pos)
                sb.Append(WebUtility.HtmlEncode(work.Substring(pos, m.Index - pos)));
            var id = m.Value;
            var isKw = ignoreCaseKw
                ? keywords.Contains(id)
                : keywords.Contains(id);
            if (isKw)
                sb.Append("<span class=\"cmai-hl-keyword\">")
                    .Append(WebUtility.HtmlEncode(id))
                    .Append("</span>");
            else
                sb.Append(WebUtility.HtmlEncode(id));
            pos = m.Index + m.Length;
        }
        if (pos < work.Length)
            sb.Append(WebUtility.HtmlEncode(work.Substring(pos)));

        var html = sb.ToString();
        // Indici alti prima (evita collisioni) + pass ripetuti se un token conteneva un altro Ph.
        for (var pass = 0; pass < 3; pass++)
        {
            var cambiato = false;
            for (var i = tokens.Count - 1; i >= 0; i--)
            {
                var ph = Ph(i);
                if (html.IndexOf(ph, StringComparison.Ordinal) < 0)
                    continue;
                html = html.Replace(ph, tokens[i]);
                cambiato = true;
            }
            if (!cambiato)
                break;
        }
        return html;
    }

    /// <summary>Riapplica highlight su &lt;pre class="cmai-code…"&gt; e corpi patch già in HTML.</summary>
    public static string ArricchisciBlocchiPre(string? html, string? langHint)
    {
        if (string.IsNullOrEmpty(html))
            return "";
        var langDefault = RisolviLingua(langHint);
        return Regex.Replace(
            html,
            @"<pre\s+class=""(?<cls>cmai-code(?:-errore)?|cmai-patch-block-body)""(?<attrs>[^>]*)><code>(?<body>.*?)</code></pre>",
            m =>
            {
                var cls = m.Groups["cls"].Value;
                var attrs = m.Groups["attrs"].Value ?? "";
                var bodyEnc = m.Groups["body"].Value ?? "";
                // Se già highlightato, lascia.
                if (bodyEnc.IndexOf("cmai-hl-", StringComparison.Ordinal) >= 0)
                    return m.Value;
                var plain = WebUtility.HtmlDecode(Regex.Replace(bodyEnc, "<[^>]+>", ""));
                var lang = langDefault;
                var mLang = Regex.Match(attrs, @"data-lang\s*=\s*""(?<l>[^""]*)""", RegexOptions.IgnoreCase);
                if (mLang.Success)
                    lang = RisolviLingua(WebUtility.HtmlDecode(mLang.Groups["l"].Value));
                if (string.IsNullOrEmpty(lang))
                    lang = IndovinaDaTesto(plain);
                var comeVs = string.Equals(cls, "cmai-patch-block-body", StringComparison.OrdinalIgnoreCase);
                var hi = ToHtml(plain, lang, formatoVisualStudio: comeVs);
                var dataLang = string.IsNullOrEmpty(lang) ? "" : " data-lang=\"" + WebUtility.HtmlEncode(lang) + "\"";
                return "<pre class=\"" + cls + "\"" + dataLang + "><code>" + hi + "</code></pre>";
            },
            RegexOptions.Singleline | RegexOptions.IgnoreCase);
    }

    /// <summary>Guess lingua da testo (vb/cs) per highlight quando manca data-lang.</summary>
    public static string IndovinaDaTestoPubblico(string? plain) => IndovinaDaTesto(plain ?? "");

    static string IndovinaDaTesto(string plain)
    {
        if (Regex.IsMatch(plain, @"\b(Dim|End\s+Sub|End\s+Function|ByVal|MyBase)\b", RegexOptions.IgnoreCase))
            return "vb";
        if (Regex.IsMatch(plain, @"\b(using|namespace|public\s+class|async\s+Task)\b"))
            return "cs";
        return "";
    }
}
