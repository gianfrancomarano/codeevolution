using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.VisualBasic;

namespace CodeMasterAI.Helper;

/// <summary>Validazione sintassi C#/VB (solo parse, senza semantica) prima di scrivere patch.</summary>
public static class RoslynSyntaxCheck
{
    public static bool SupportaEstensione(string? percorso)
    {
        var ext = Path.GetExtension(percorso ?? "");
        return ext.Equals(".cs", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".vb", StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<string> ErroriSintassi(string testo, string? percorsoPerMessaggio = null)
    {
        var etichetta = string.IsNullOrWhiteSpace(percorsoPerMessaggio) ? "file" : percorsoPerMessaggio!;
        var ext = Path.GetExtension(percorsoPerMessaggio ?? "");
        try
        {
            SyntaxTree tree;
            if (ext.Equals(".vb", StringComparison.OrdinalIgnoreCase))
                tree = VisualBasicSyntaxTree.ParseText(testo ?? "");
            else
                tree = CSharpSyntaxTree.ParseText(testo ?? "");
            var errori = tree.GetDiagnostics()
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Take(20)
                .Select(d =>
                {
                    var span = d.Location.GetLineSpan();
                    var riga = span.IsValid ? span.StartLinePosition.Line + 1 : 0;
                    return etichetta + (riga > 0 ? ":" + riga : "") + " — " + d.Id + ": " + d.GetMessage();
                })
                .ToList();
            return errori;
        }
        catch (Exception ex)
        {
            return new[] { etichetta + " — parse Roslyn fallito: " + ex.Message };
        }
    }

    public static bool EValido(string testo, string? percorso = null) =>
        ErroriSintassi(testo, percorso).Count == 0;
}
