using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.VisualBasic;
using Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace CodeMasterAI.Helper;

/// <summary>
/// Controllo automatico stile: /// summary mancanti e metodi troppo lunghi (Roslyn SyntaxTree).
/// Garantisce ciò che il prompt di sistema chiede sullo stile.
/// </summary>
public static class ControlloStileRoslyn
{
    /// <summary>Soglia righe corpo metodo (oltre → segnalazione).</summary>
    public const int MaxRigheMetodo = 80;

    public sealed class Trova
    {
        public string Percorso { get; init; } = "";
        public string Simbolo { get; init; } = "";
        public int Riga { get; init; }
        public string Motivo { get; init; } = "";
    }

    /// <summary>Analizza fino a <paramref name="maxFile"/> sorgenti; ritorna elenco problemi (max 40).</summary>
    public static IReadOnlyList<Trova> AnalizzaFile(
        IEnumerable<string> percorsi,
        int maxFile = 8,
        int maxTrova = 40)
    {
        var res = new List<Trova>();
        if (percorsi == null)
            return res;
        foreach (var raw in percorsi.Where(p => !string.IsNullOrWhiteSpace(p)).Take(maxFile))
        {
            if (res.Count >= maxTrova)
                break;
            try
            {
                var path = Path.GetFullPath(raw);
                if (!File.Exists(path))
                    continue;
                var ext = Path.GetExtension(path);
                var testo = File.ReadAllText(path);
                if (ext.Equals(".cs", StringComparison.OrdinalIgnoreCase))
                    AnalizzaCs(path, testo, res, maxTrova);
                else if (ext.Equals(".vb", StringComparison.OrdinalIgnoreCase))
                    AnalizzaVb(path, testo, res, maxTrova);
            }
            catch
            {
                /* file locked / encoding */
            }
        }
        return res;
    }

    /// <summary>Testo breve da iniettare nel contesto agente (vuoto se ok).</summary>
    public static string FormatoPerPrompt(IReadOnlyList<Trova> trovati)
    {
        if (trovati == null || trovati.Count == 0)
            return "";
        var sb = new StringBuilder();
        sb.AppendLine("## Controllo stile Roslyn (obbligatorio correggere nei pezzi che tocchi)");
        foreach (var t in trovati.Take(24))
            sb.AppendLine("- " + Path.GetFileName(t.Percorso) + ":" + t.Riga
                          + " " + t.Simbolo + " — " + t.Motivo);
        if (trovati.Count > 24)
            sb.AppendLine("- … +" + (trovati.Count - 24) + " altri");
        return sb.ToString().TrimEnd();
    }

    static void AnalizzaCs(string path, string testo, List<Trova> res, int max)
    {
        var tree = CSharpSyntaxTree.ParseText(testo, path: path);
        var root = tree.GetCompilationUnitRoot();
        foreach (var m in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (res.Count >= max)
                return;
            var nome = m.Identifier.Text;
            var riga = m.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            if (!HaSummaryCs(m))
            {
                res.Add(new Trova
                {
                    Percorso = path,
                    Simbolo = nome + "()",
                    Riga = riga,
                    Motivo = "manca /// <summary>"
                });
            }
            var righe = ContaRigheCorpo(m.Body?.ToString() ?? m.ExpressionBody?.ToString());
            if (righe > MaxRigheMetodo)
            {
                res.Add(new Trova
                {
                    Percorso = path,
                    Simbolo = nome + "()",
                    Riga = riga,
                    Motivo = "metodo lungo (" + righe + " righe, max " + MaxRigheMetodo + ")"
                });
            }
        }
        foreach (var t in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
        {
            if (res.Count >= max)
                return;
            if (HaSummaryCs(t))
                continue;
            res.Add(new Trova
            {
                Percorso = path,
                Simbolo = t.Identifier.Text,
                Riga = t.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                Motivo = "tipo senza /// <summary>"
            });
        }
    }

    static void AnalizzaVb(string path, string testo, List<Trova> res, int max)
    {
        var tree = VisualBasicSyntaxTree.ParseText(testo, path: path);
        var root = tree.GetCompilationUnitRoot();
        foreach (var m in root.DescendantNodes().OfType<MethodBlockSyntax>())
        {
            if (res.Count >= max)
                return;
            var stmt = m.BlockStatement as MethodStatementSyntax;
            var nome = stmt?.Identifier.Text ?? "(method)";
            var riga = m.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            if (!HaSummaryVb(m))
            {
                res.Add(new Trova
                {
                    Percorso = path,
                    Simbolo = nome + "()",
                    Riga = riga,
                    Motivo = "manca ''' <summary>"
                });
            }
            var righe = ContaRigheCorpo(m.Statements.ToFullString());
            if (righe > MaxRigheMetodo)
            {
                res.Add(new Trova
                {
                    Percorso = path,
                    Simbolo = nome + "()",
                    Riga = riga,
                    Motivo = "metodo lungo (" + righe + " righe, max " + MaxRigheMetodo + ")"
                });
            }
        }
    }

    static bool HaSummaryCs(SyntaxNode node)
    {
        var trivia = node.GetLeadingTrivia();
        foreach (var t in trivia)
        {
            if (!t.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.SingleLineDocumentationCommentTrivia)
                && !t.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.MultiLineDocumentationCommentTrivia))
                continue;
            var s = t.ToFullString();
            if (s.IndexOf("<summary>", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    static bool HaSummaryVb(SyntaxNode node)
    {
        var s = node.GetLeadingTrivia().ToFullString();
        return s.IndexOf("<summary>", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static int ContaRigheCorpo(string? corpo)
    {
        if (string.IsNullOrWhiteSpace(corpo))
            return 0;
        var n = 1;
        foreach (var c in corpo)
        {
            if (c == '\n')
                n++;
        }
        return n;
    }
}
