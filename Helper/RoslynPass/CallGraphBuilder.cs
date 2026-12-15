using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeMasterAI.Helper.RoslynPass;

/// <summary>
/// Call graph sintattico + cache edge originati per file (hash contenuto).
/// File F cambiato → ricalcola solo edge originati da F.
/// Edge entranti: validi se il target (nome/firma) è ancora nell'indice membri.
/// </summary>
public static class CallGraphBuilder
{
    static readonly object Sync = new object();
    static readonly Dictionary<string, FileEdgeCache> Cache =
        new Dictionary<string, FileEdgeCache>(StringComparer.OrdinalIgnoreCase);

    sealed class FileEdgeCache
    {
        public string ContentHash = "";
        public List<CallEdgeDto> Originated = new List<CallEdgeDto>();
    }

    public static CallGraphDto Build(
        IReadOnlyList<string> files,
        IReadOnlyDictionary<string, MemberSheetEntry> membersById,
        IReadOnlyList<string> entryPoints,
        List<string> loadErrors)
    {
        var edges = new List<CallEdgeDto>();
        var csFiles = files
            .Where(f => !string.IsNullOrWhiteSpace(f)
                        && f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                        && File.Exists(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var file in csFiles)
        {
            string testo;
            string hash;
            try
            {
                testo = File.ReadAllText(file);
                hash = Sha16(testo);
            }
            catch (Exception ex)
            {
                loadErrors.Add("CallGraph read " + Path.GetFileName(file) + ": " + ex.Message);
                continue;
            }

            FileEdgeCache? cached;
            lock (Sync)
                Cache.TryGetValue(file, out cached);

            if (cached != null && string.Equals(cached.ContentHash, hash, StringComparison.Ordinal))
            {
                edges.AddRange(FiltraEdgeValidi(cached.Originated, membersById));
                continue;
            }

            var originated = EstraiEdgeDaFile(file, testo, membersById);
            lock (Sync)
            {
                Cache[file] = new FileEdgeCache { ContentHash = hash, Originated = originated };
            }
            edges.AddRange(FiltraEdgeValidi(originated, membersById));
        }

        var reachable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        foreach (var ep in entryPoints)
        {
            if (string.IsNullOrWhiteSpace(ep)) continue;
            queue.Enqueue(ep);
            reachable.Add(ep);
        }
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            foreach (var e in edges)
            {
                if (!string.Equals(e.FromId, cur, StringComparison.OrdinalIgnoreCase)) continue;
                var to = RisolviToId(e.ToName, membersById) ?? e.ToName;
                if (reachable.Add(to))
                    queue.Enqueue(to);
            }
        }

        var unreachable = membersById.Keys.Where(m => !reachable.Contains(m)).Take(40).ToList();
        return new CallGraphDto
        {
            Edges = edges,
            EntryPoints = entryPoints.Where(e => !string.IsNullOrWhiteSpace(e)).Distinct().ToList(),
            Unreachable = unreachable,
            EmptyResult = edges.Count == 0 && csFiles.Count > 0
        };
    }

    static List<CallEdgeDto> FiltraEdgeValidi(
        List<CallEdgeDto> originated, IReadOnlyDictionary<string, MemberSheetEntry> membersById)
    {
        // Edge entranti verso target: se non external, il nome deve risolvere a un membro ancora presente (firma viva).
        return originated.Where(e =>
        {
            if (e.External) return true;
            return RisolviToId(e.ToName, membersById) != null
                   || membersById.Values.Any(m =>
                       string.Equals(m.Name, e.ToName, StringComparison.OrdinalIgnoreCase));
        }).ToList();
    }

    static string? RisolviToId(string toName, IReadOnlyDictionary<string, MemberSheetEntry> membersById)
    {
        if (string.IsNullOrWhiteSpace(toName)) return null;
        if (membersById.ContainsKey(toName)) return toName;
        foreach (var kv in membersById)
        {
            if (string.Equals(kv.Value.Name, toName, StringComparison.OrdinalIgnoreCase)
                || kv.Key.EndsWith("." + toName, StringComparison.OrdinalIgnoreCase))
                return kv.Key;
        }
        return null;
    }

    static List<CallEdgeDto> EstraiEdgeDaFile(
        string file, string testo, IReadOnlyDictionary<string, MemberSheetEntry> membersById)
    {
        var list = new List<CallEdgeDto>();
        try
        {
            var tree = CSharpSyntaxTree.ParseText(testo);
            var root = tree.GetRoot();
            foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                var line = method.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                var fromId = TrovaMemberId(file, method.Identifier.Text, line, membersById);
                if (fromId == null) continue;
                foreach (var inv in method.DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    var name = NomeInvocazione(inv);
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var invLine = inv.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                    var external = RisolviToId(name, membersById) == null;
                    list.Add(new CallEdgeDto
                    {
                        FromId = fromId,
                        ToName = name,
                        Kind = "call",
                        File = file,
                        Line = invLine,
                        External = external
                    });
                }
                foreach (var cre in method.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
                {
                    var name = cre.Type.ToString();
                    var creLine = cre.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                    list.Add(new CallEdgeDto
                    {
                        FromId = fromId,
                        ToName = name,
                        Kind = "new",
                        File = file,
                        Line = creLine,
                        External = RisolviToId(name, membersById) == null
                    });
                }
            }
        }
        catch
        {
            /* skip file */
        }
        return list;
    }

    static string? TrovaMemberId(string file, string name, int line, IReadOnlyDictionary<string, MemberSheetEntry> map)
    {
        MemberSheetEntry? best = null;
        foreach (var m in map.Values)
        {
            if (!string.Equals(m.File, file, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (best == null || Math.Abs(m.Line - line) < Math.Abs(best.Line - line))
                best = m;
        }
        return best?.Id;
    }

    static string NomeInvocazione(InvocationExpressionSyntax inv)
    {
        if (inv.Expression is IdentifierNameSyntax id)
            return id.Identifier.Text;
        if (inv.Expression is MemberAccessExpressionSyntax ma)
            return ma.Name.Identifier.Text;
        return inv.Expression.ToString();
    }

    static string Sha16(string testo)
    {
        using (var sha = SHA256.Create())
        {
            var b = sha.ComputeHash(Encoding.UTF8.GetBytes(testo ?? ""));
            var sb = new StringBuilder(16);
            for (var i = 0; i < 8; i++)
                sb.Append(b[i].ToString("x2"));
            return sb.ToString();
        }
    }
}
