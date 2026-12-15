using System;
using System.Collections.Generic;
using System.Linq;

namespace CodeMasterAI.Helper;

/// <summary>Strip/parse del blocco «Riferimenti/Allegati» nei messaggi storici (legacy).</summary>
public static class ChatTestoStorico
{
    public static string RimuoviEnunciazioneAllegati(string? testo)
    {
        if (string.IsNullOrEmpty(testo))
            return "";
        var t = testo!;
        var idx = IndiceEnunciazione(t);
        if (idx < 0)
            return t.TrimEnd();
        return t.Substring(0, idx).TrimEnd();
    }

    public static List<string> EstraiPercorsiAllegati(string? testo)
    {
        var percorsi = new List<string>();
        if (string.IsNullOrEmpty(testo))
            return percorsi;
        var t = testo!;
        var idx = IndiceEnunciazione(t);
        if (idx < 0)
            return percorsi;
        var blocco = t.Substring(idx);
        foreach (var riga in blocco.Split('\n'))
        {
            var r = riga.Trim();
            if (!r.StartsWith("- ", StringComparison.Ordinal))
                continue;
            var corpo = r.Substring(2).Trim();
            var aperta = corpo.LastIndexOf('(');
            var chiusa = corpo.LastIndexOf(')');
            var candidato = corpo;
            if (aperta >= 0 && chiusa > aperta)
                candidato = corpo.Substring(aperta + 1, chiusa - aperta - 1).Trim();
            if (string.IsNullOrWhiteSpace(candidato))
                continue;
            var assoluto = candidato.Length >= 3 && candidato[1] == ':'
                ? candidato
                : candidato.StartsWith("\\\\", StringComparison.Ordinal)
                    ? candidato
                    : string.Empty;
            if (string.IsNullOrWhiteSpace(assoluto))
                continue;
            if (!percorsi.Any(p => string.Equals(p, assoluto, StringComparison.OrdinalIgnoreCase)))
                percorsi.Add(assoluto);
        }
        return percorsi;
    }

    public static bool IsTextDocumentExt(string ext)
    {
        ext = (ext ?? "").ToLowerInvariant();
        return ext == ".txt" || ext == ".md" || ext == ".cs" || ext == ".vb" || ext == ".fs"
               || ext == ".xaml" || ext == ".xml"
               || ext == ".json" || ext == ".csv" || ext == ".log" || ext == ".html" || ext == ".htm"
               || ext == ".csproj" || ext == ".vbproj" || ext == ".user" || ext == ".props" || ext == ".targets" || ext == ".config"
               || ext == ".js" || ext == ".ts" || ext == ".css" || ext == ".sql" || ext == ".yml"
               || ext == ".yaml" || ext == ".resx" || ext == ".razor" || ext == ".cshtml";
    }

    private static int IndiceEnunciazione(string t)
    {
        string[] markers =
        {
            "\n---\nRiferimenti:", "\r\n---\r\nRiferimenti:", "---\nRiferimenti:",
            "\n---\nAllegati:", "\r\n---\r\nAllegati:", "---\nAllegati:"
        };
        var best = -1;
        foreach (var m in markers)
        {
            var i = t.IndexOf(m, StringComparison.Ordinal);
            if (i >= 0 && (best < 0 || i < best))
                best = i;
        }
        return best;
    }
}
