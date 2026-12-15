using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CodeMasterAI.Helper.RoslynPass;

/// <summary>Entry point da XAML (handler Click/Loaded/Command) — prerequisito DebugFlows WPF.</summary>
public static class XamlEntryParser
{
    static readonly Regex RxHandler = new(
        @"\b(?:Click|Loaded|SelectionChanged|TextChanged|Checked|Unchecked|MouseDoubleClick)\s*=\s*""(?<h>[^""]+)""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static readonly Regex RxCommand = new(
        @"\bCommand\s*=\s*""\{Binding\s+(?<c>[^}]+)\}""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static List<string> EstraiHandler(IEnumerable<string> files)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
        {
            if (string.IsNullOrWhiteSpace(f) || !f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!File.Exists(f)) continue;
            string testo;
            try { testo = File.ReadAllText(f); }
            catch { continue; }

            foreach (Match m in RxHandler.Matches(testo))
            {
                var h = m.Groups["h"].Value.Trim();
                if (h.Length > 0 && h.IndexOf(' ') < 0)
                    set.Add(h);
            }
            foreach (Match m in RxCommand.Matches(testo))
            {
                var c = m.Groups["c"].Value.Trim().Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim();
                if (c.Length > 0)
                    set.Add(c);
            }

            try
            {
                var xdoc = XDocument.Parse(testo, LoadOptions.None);
                var cls = xdoc.Root?.Attribute(XName.Get("Class", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value;
                if (!string.IsNullOrWhiteSpace(cls))
                    set.Add("x:Class=" + cls.Trim());
            }
            catch
            {
                /* XAML non ben formato: restano regex */
            }
        }
        return set.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
