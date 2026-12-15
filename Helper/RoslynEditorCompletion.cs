using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.VisualBasic;
using Cs = Microsoft.CodeAnalysis.CSharp.Syntax;
using Vb = Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace CodeMasterAI.Helper;

/// <summary>
/// Completamento editor: keyword + identificatori del file (Roslyn SyntaxTree)
/// + simboli dall'indice soluzione. Niente SemanticModel/Features (net48 leggero).
/// </summary>
public static class RoslynEditorCompletion
{
    private static readonly string[] KeywordCs =
    {
        "abstract","as","base","bool","break","byte","case","catch","char","checked","class","const",
        "continue","decimal","default","delegate","do","double","else","enum","event","explicit",
        "extern","false","finally","fixed","float","for","foreach","goto","if","implicit","in",
        "int","interface","internal","is","lock","long","namespace","new","null","object","operator",
        "out","override","params","private","protected","public","readonly","ref","return","sbyte",
        "sealed","short","sizeof","stackalloc","static","string","struct","switch","this","throw",
        "true","try","typeof","uint","ulong","unchecked","unsafe","ushort","using","virtual","void",
        "volatile","while","async","await","var","dynamic","nameof","record","init","required","file",
        "partial","yield","when","where","get","set","add","remove","value"
    };

    private static readonly string[] KeywordVb =
    {
        "AddHandler","AddressOf","Alias","And","AndAlso","As","Boolean","ByRef","Byte","ByVal","Call",
        "Case","Catch","CBool","CByte","CChar","CDate","CDbl","CDec","Char","CInt","Class","CLng",
        "CObj","Const","Continue","CSByte","CShort","CSng","CStr","CType","CUInt","CULng","CUShort",
        "Date","Decimal","Declare","Default","Delegate","Dim","DirectCast","Do","Double","Each",
        "Else","ElseIf","End","Enum","Erase","Error","Event","Exit","False","Finally","For","Friend",
        "Function","Get","GetType","GetXmlNamespace","Global","GoTo","Handles","If","Implements",
        "Imports","In","Inherits","Integer","Interface","Is","IsNot","Let","Lib","Like","Long","Loop",
        "Me","Mod","Module","MustInherit","MustOverride","MyBase","MyClass","Namespace","Narrowing",
        "New","Next","Not","Nothing","NotInheritable","NotOverridable","Object","Of","On","Operator",
        "Option","Optional","Or","OrElse","Overloads","Overridable","Overrides","ParamArray","Partial",
        "Private","Property","Protected","Public","RaiseEvent","ReadOnly","ReDim","REM","RemoveHandler",
        "Resume","Return","SByte","Select","Set","Shadows","Shared","Short","Single","Static","Step",
        "Stop","String","Structure","Sub","SyncLock","Then","Throw","To","True","Try","TryCast","TypeOf",
        "UInteger","ULong","UShort","Using","Variant","Wend","When","While","Widening","With","WithEvents",
        "WriteOnly","Xor","Async","Await","Iterator","Yield"
    };

    public static IReadOnlyList<VoceCompletamento> Suggerisci(
        string percorsoFile,
        string testo,
        int offsetCaret,
        SolutionInfo? info,
        int maxVoci = 40)
    {
        var prefisso = EstraiPrefisso(testo, offsetCaret);
        var ext = Path.GetExtension(percorsoFile ?? "") ?? "";
        var vb = ext.Equals(".vb", StringComparison.OrdinalIgnoreCase);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lista = new List<VoceCompletamento>();

        void Aggiungi(string testoVoce, string categoria)
        {
            if (string.IsNullOrWhiteSpace(testoVoce) || testoVoce.Length < 2)
                return;
            if (!string.IsNullOrEmpty(prefisso)
                && !testoVoce.StartsWith(prefisso, StringComparison.OrdinalIgnoreCase))
                return;
            if (!set.Add(testoVoce))
                return;
            lista.Add(new VoceCompletamento(testoVoce, categoria));
        }

        foreach (var k in vb ? KeywordVb : KeywordCs)
            Aggiungi(k, "keyword");

        try
        {
            if (vb)
                RaccogliIdentVb(testo ?? "", Aggiungi);
            else if (ext.Equals(".cs", StringComparison.OrdinalIgnoreCase)
                     || string.IsNullOrEmpty(ext))
                RaccogliIdentCs(testo ?? "", Aggiungi);
        }
        catch
        {
            // parse fallito: solo keyword + indice
        }

        if (info != null)
        {
            try
            {
                var idx = SolutionRoslynIndex.OttieniOCostruisci(info, default);
                if (idx != null)
                {
                    foreach (var s in idx.ComeIndiceSimboli().Simboli)
                    {
                        if (s == null || string.IsNullOrWhiteSpace(s.Nome))
                            continue;
                        Aggiungi(s.Nome, string.IsNullOrWhiteSpace(s.Tipo) ? "simbolo" : s.Tipo);
                        if (lista.Count >= maxVoci * 3)
                            break;
                    }
                }
            }
            catch
            {
                // ignore
            }
        }

        return lista
            .OrderBy(v => v.Testo.Length)
            .ThenBy(v => v.Testo, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(8, maxVoci))
            .ToList();
    }

    public static string EstraiPrefisso(string testo, int offset)
    {
        if (string.IsNullOrEmpty(testo) || offset <= 0)
            return "";
        var i = Math.Min(offset, testo.Length) - 1;
        while (i >= 0 && (char.IsLetterOrDigit(testo[i]) || testo[i] == '_'))
            i--;
        var start = i + 1;
        var end = Math.Min(offset, testo.Length);
        if (start >= end)
            return "";
        return testo.Substring(start, end - start);
    }

    private static void RaccogliIdentCs(string testo, Action<string, string> aggiungi)
    {
        var tree = CSharpSyntaxTree.ParseText(testo);
        var root = tree.GetRoot();
        foreach (var id in root.DescendantNodes().OfType<Cs.IdentifierNameSyntax>())
            aggiungi(id.Identifier.ValueText, "locale");
        foreach (var t in root.DescendantNodes().OfType<Cs.TypeDeclarationSyntax>())
            aggiungi(t.Identifier.ValueText, "tipo");
        foreach (var e in root.DescendantNodes().OfType<Cs.EnumDeclarationSyntax>())
            aggiungi(e.Identifier.ValueText, "enum");
        foreach (var m in root.DescendantNodes().OfType<Cs.MethodDeclarationSyntax>())
            aggiungi(m.Identifier.ValueText, "metodo");
        foreach (var p in root.DescendantNodes().OfType<Cs.PropertyDeclarationSyntax>())
            aggiungi(p.Identifier.ValueText, "proprieta");
        foreach (var f in root.DescendantNodes().OfType<Cs.FieldDeclarationSyntax>())
        {
            foreach (var v in f.Declaration.Variables)
                aggiungi(v.Identifier.ValueText, "campo");
        }
        foreach (var v in root.DescendantNodes().OfType<Cs.VariableDeclaratorSyntax>())
            aggiungi(v.Identifier.ValueText, "locale");
    }

    private static void RaccogliIdentVb(string testo, Action<string, string> aggiungi)
    {
        var tree = VisualBasicSyntaxTree.ParseText(testo);
        var root = tree.GetRoot();
        foreach (var id in root.DescendantNodes().OfType<Vb.IdentifierNameSyntax>())
            aggiungi(id.Identifier.ValueText, "locale");
        foreach (var t in root.DescendantNodes().OfType<Vb.TypeBlockSyntax>())
        {
            var st = t.BlockStatement as Vb.TypeStatementSyntax;
            if (st != null)
                aggiungi(st.Identifier.ValueText, "tipo");
        }
        foreach (var m in root.DescendantNodes().OfType<Vb.MethodBlockSyntax>())
        {
            var st = m.BlockStatement as Vb.MethodStatementSyntax;
            if (st != null)
                aggiungi(st.Identifier.ValueText, "metodo");
        }
        foreach (var p in root.DescendantNodes().OfType<Vb.PropertyBlockSyntax>())
        {
            var st = p.PropertyStatement;
            if (st != null)
                aggiungi(st.Identifier.ValueText, "proprieta");
        }
    }
}

public sealed class VoceCompletamento
{
    public string Testo { get; }
    public string Categoria { get; }
    public VoceCompletamento(string testo, string categoria)
    {
        Testo = testo ?? "";
        Categoria = categoria ?? "";
    }
    public override string ToString() => Testo;
}
