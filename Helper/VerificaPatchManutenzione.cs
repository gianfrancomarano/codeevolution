using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Vb = Microsoft.CodeAnalysis.VisualBasic;
using VbSyntax = Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace CodeMasterAI.Helper;

/// <summary>Verifica che una correzione conservi la struttura dei file esistenti.</summary>
public static class VerificaPatchManutenzione
{
    /// <summary>Restituisce il motivo del blocco oppure null per una modifica ammessa.</summary>
    public static string? Controlla(string file, string? prima, string dopo)
    {
        if (prima == null)
            return "La proposta crea un file.";
        if (string.Equals(prima, dopo, StringComparison.Ordinal))
            return null;

        var estensione = Path.GetExtension(file).ToLowerInvariant();
        switch (estensione)
        {
            case ".cs":
                return StrutturaCSharp(prima).SequenceEqual(StrutturaCSharp(dopo), StringComparer.Ordinal)
                    ? null : "La proposta cambia le dichiarazioni o le direttive C#.";
            case ".vb":
                return StrutturaVisualBasic(prima).SequenceEqual(StrutturaVisualBasic(dopo), StringComparer.OrdinalIgnoreCase)
                    ? null : "La proposta cambia le dichiarazioni o le direttive Visual Basic.";
            case ".xaml":
                try
                {
                    return StrutturaXaml(XDocument.Parse(prima).Root!).SequenceEqual(StrutturaXaml(XDocument.Parse(dopo).Root!))
                        ? null : "La proposta cambia la struttura XAML.";
                }
                catch (System.Xml.XmlException)
                {
                    return "La struttura XAML non è verificabile.";
                }
            default:
                return "In Manutenzione questa modifica richiede una struttura verificabile (C#, Visual Basic o XAML).";
        }
    }

    /// <summary>Estrae intestazioni e direttive senza includere le istruzioni dei corpi.</summary>
    private static IEnumerable<string> StrutturaCSharp(string testo)
    {
        var root = CSharpSyntaxTree.ParseText(testo).GetRoot();
        foreach (var direttiva in root.DescendantTrivia().Where(t => t.IsDirective || t.IsKind(SyntaxKind.DisabledTextTrivia)))
            yield return "direttiva:" + direttiva.ToString().Trim();

        foreach (var nodo in root.DescendantNodes())
        {
            switch (nodo)
            {
                case BaseTypeDeclarationSyntax or BaseNamespaceDeclarationSyntax:
                    yield return Firma(nodo, nodo.ChildNodes()
                        .Where(n => n is not MemberDeclarationSyntax and not UsingDirectiveSyntax).SelectMany(n => n.DescendantTokens())
                        .Concat(nodo.ChildTokens()));
                    break;
                case BaseFieldDeclarationSyntax campo:
                    yield return Firma(nodo, campo.Modifiers.Concat(campo.Declaration.Type.DescendantTokens())
                        .Concat(campo.Declaration.Variables.Select(v => v.Identifier)));
                    break;
                case BaseMethodDeclarationSyntax or BasePropertyDeclarationSyntax or DelegateDeclarationSyntax
                    or LocalFunctionStatementSyntax or AccessorDeclarationSyntax or UsingDirectiveSyntax or ExternAliasDirectiveSyntax:
                    yield return Firma(nodo, nodo.ChildNodes()
                        .Where(n => n is not BlockSyntax and not ArrowExpressionClauseSyntax and not EqualsValueClauseSyntax and not AccessorListSyntax)
                        .SelectMany(n => n.DescendantTokens()).Concat(nodo.ChildTokens().Where(t => !t.IsKind(SyntaxKind.SemicolonToken))));
                    break;
                case EnumMemberDeclarationSyntax membro:
                    yield return Firma(nodo, new[] { membro.Identifier });
                    break;
            }
        }
    }

    /// <summary>Estrae le dichiarazioni Visual Basic e ignora le istruzioni nei metodi.</summary>
    private static IEnumerable<string> StrutturaVisualBasic(string testo)
    {
        var root = Vb.VisualBasicSyntaxTree.ParseText(testo).GetRoot();
        foreach (var direttiva in root.DescendantTrivia().Where(t => t.IsDirective || t.RawKind == (int)Vb.SyntaxKind.DisabledTextTrivia))
            yield return "direttiva:" + direttiva.ToString().Trim();

        foreach (var nodo in root.DescendantNodes())
        {
            if (nodo is VbSyntax.FieldDeclarationSyntax campo)
            {
                yield return Firma(nodo, campo.Modifiers.Concat(campo.Declarators.SelectMany(d =>
                    d.Names.Select(n => n.Identifier).Concat(d.AsClause?.DescendantTokens() ?? Enumerable.Empty<SyntaxToken>()))));
            }
            else if (nodo is VbSyntax.TypeStatementSyntax or VbSyntax.NamespaceStatementSyntax
                     or VbSyntax.EnumStatementSyntax or VbSyntax.EnumMemberDeclarationSyntax
                     or VbSyntax.MethodBaseSyntax or VbSyntax.ImportsStatementSyntax
                     or VbSyntax.InheritsStatementSyntax or VbSyntax.ImplementsStatementSyntax)
            {
                yield return Firma(nodo, nodo.DescendantTokens());
            }
        }
    }

    /// <summary>Identifica una dichiarazione e il tipo o namespace che la contiene.</summary>
    private static string Firma(SyntaxNode nodo, IEnumerable<SyntaxToken> tokens)
    {
        var contenitori = nodo.Ancestors().Reverse().Select(n => n switch
        {
            BaseNamespaceDeclarationSyntax spazio => spazio.Name.ToString(),
            BaseTypeDeclarationSyntax tipo => tipo.Identifier.ValueText,
            VbSyntax.NamespaceBlockSyntax spazio => spazio.NamespaceStatement.Name.ToString(),
            VbSyntax.TypeBlockSyntax tipo => tipo.BlockStatement.Identifier.ValueText,
            VbSyntax.EnumBlockSyntax tipo => tipo.EnumStatement.Identifier.ValueText,
            _ => null
        }).Where(n => n != null);
        return string.Join("/", contenitori) + ":" + nodo.RawKind + ":" + string.Join(" ", tokens.Select(t => t.Text));
    }

    /// <summary>Confronta elementi, attributi e identità XAML, consentendo correzioni ai valori.</summary>
    private static IEnumerable<string> StrutturaXaml(XElement elemento)
    {
        yield return "+" + elemento.Name;
        foreach (var attributo in elemento.Attributes().OrderBy(a => a.Name.ToString(), StringComparer.Ordinal))
        {
            var protetto = attributo.IsNamespaceDeclaration || attributo.Name.LocalName is "Class" or "Name" or "Key";
            yield return attributo.Name + (protetto ? "=" + attributo.Value : "");
        }
        foreach (var figlio in elemento.Elements())
        foreach (var voce in StrutturaXaml(figlio))
            yield return voce;
        yield return "-" + elemento.Name;
    }
}
