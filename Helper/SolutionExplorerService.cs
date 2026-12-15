using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media;
using CodeMasterAI.AppCode;

namespace CodeMasterAI.Helper;

public enum ExplorerNodeKind
{
    Solution,
    Project,
    Folder,
    File
}

public sealed class SolutionInfo
{
    public string SolutionPath { get; set; } = "";
    public string SolutionDirectory { get; set; } = "";
    public string SolutionName { get; set; } = "";
    public List<string> ProjectPaths { get; set; } = new();
}

public static class SolutionExplorerService
{
    private static readonly Regex SlnProjectLineRegex = new(
        @"Project\s*\(\s*""\{[^""]+\}""\s*\)\s*=\s*""[^""]*""\s*,\s*""([^""]+)""\s*,\s*""\{[^""]+\}""",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SlnxPathRegex = new(
        @"Path\s*=\s*""([^""]+\.(?:csproj|vbproj))""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> DefaultSkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", "bin", "obj", "node_modules", "packages", ".idea", "TestResults", ".cmai"
    };

    private static readonly string[] SourceExtensions =
    {
        ".cs", ".xaml", ".xml", ".json", ".csproj", ".vbproj", ".props", ".targets",
        ".config", ".resx", ".md", ".txt", ".razor", ".cshtml"
    };

    public static SolutionInfo LoadSolution(string solutionPath)
    {
        var full = Path.GetFullPath(solutionPath);
        if (!File.Exists(full))
            throw new FileNotFoundException("Solution non trovata.", full);

        var dir = Path.GetDirectoryName(full) ?? "";
        var info = new SolutionInfo
        {
            SolutionPath = full,
            SolutionDirectory = dir,
            SolutionName = Path.GetFileName(full)
        };

        var ext = Path.GetExtension(full);
        if (ext.Equals(".slnx", StringComparison.OrdinalIgnoreCase))
            info.ProjectPaths.AddRange(DiscoverProjectsFromSlnx(full, dir));
        else
            info.ProjectPaths.AddRange(DiscoverProjectsFromSln(full, dir));

        // Anche i .csproj/.vbproj citati da ProjectReference (fuori o dentro la .sln).
        AggiungiProjectReferenceMancanti(info);

        return info;
    }

    /// <summary>
    /// Aggiunge a ProjectPaths i progetti raggiungibili via ProjectReference
    /// e non ancora presenti nella solution (BFS, profondità limitata).
    /// </summary>
    public static void AggiungiProjectReferenceMancanti(SolutionInfo info)
    {
        if (info?.ProjectPaths == null || info.ProjectPaths.Count == 0)
            return;

        var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var coda = new Queue<string>();
        foreach (var p in info.ProjectPaths)
        {
            if (string.IsNullOrWhiteSpace(p))
                continue;
            string full;
            try { full = Path.GetFullPath(p); }
            catch { continue; }
            if (!visti.Add(full))
                continue;
            coda.Enqueue(full);
        }

        const int maxProgetti = 400;
        const int maxProfondita = 8;
        var profondita = 0;
        while (coda.Count > 0 && visti.Count < maxProgetti && profondita < maxProfondita)
        {
            var nLivello = coda.Count;
            for (var i = 0; i < nLivello; i++)
            {
                var proj = coda.Dequeue();
                foreach (var rif in EnumeraProjectReferenceAssoluti(proj))
                {
                    if (!File.Exists(rif))
                        continue;
                    if (!visti.Add(rif))
                        continue;
                    info.ProjectPaths.Add(rif);
                    coda.Enqueue(rif);
                    if (visti.Count >= maxProgetti)
                        break;
                }
                if (visti.Count >= maxProgetti)
                    break;
            }
            profondita++;
        }
    }

    /// <summary>Risolve gli Include ProjectReference di un .csproj/.vbproj in path assoluti.</summary>
    public static IEnumerable<string> EnumeraProjectReferenceAssoluti(string projectPath)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            yield break;

        string xml;
        try { xml = File.ReadAllText(projectPath); }
        catch { yield break; }

        var baseDir = Path.GetDirectoryName(projectPath) ?? "";
        var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(
                     xml,
                     @"<ProjectReference[^>]*Include\s*=\s*""([^""]+)""",
                     RegexOptions.IgnoreCase))
        {
            var inc = (m.Groups[1].Value ?? "").Trim().Replace('/', Path.DirectorySeparatorChar);
            if (inc.Length == 0)
                continue;
            if (!inc.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                && !inc.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase))
                continue;

            string full;
            try
            {
                full = Path.IsPathRooted(inc)
                    ? Path.GetFullPath(inc)
                    : Path.GetFullPath(Path.Combine(baseDir, inc));
            }
            catch
            {
                continue;
            }

            if (visti.Add(full))
                yield return full;
        }
    }

    public static FileItem BuildSolutionTree(SolutionInfo info)
    {
        var root = new FileItem
        {
            Name = info.SolutionName,
            FullPath = info.SolutionPath,
            IsDirectory = true,
            ChildrenLoaded = true,
            Kind = ExplorerNodeKind.Solution,
            Icon = IconHelper.GetSystemIcon(info.SolutionPath, false)
        };

        foreach (var projectPath in info.ProjectPaths.OrderBy(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(projectPath))
                continue;

            var projectDir = Path.GetDirectoryName(projectPath) ?? "";
            var projectNode = new FileItem
            {
                Name = Path.GetFileNameWithoutExtension(projectPath),
                FullPath = projectPath,
                IsDirectory = true,
                ChildrenLoaded = false,
                Kind = ExplorerNodeKind.Project,
                ProjectDirectory = projectDir,
                Icon = IconHelper.GetProjectIcon(projectPath, projectDir)
            };
            projectNode.Children.Add(new FileItem { Name = "…", IsPlaceholder = true });
            root.Children.Add(projectNode);
        }

        return root;
    }

    public static void LoadProjectChildren(
        FileItem projectOrFolder,
        GitIgnoreFilter? gitIgnore,
        TreeEsclusiStore? treeEsclusi = null,
        string? solutionDirectory = null)
    {
        if (projectOrFolder == null)
            return;

        var dir = projectOrFolder.Kind == ExplorerNodeKind.Project
            ? (projectOrFolder.ProjectDirectory ?? Path.GetDirectoryName(projectOrFolder.FullPath) ?? "")
            : projectOrFolder.FullPath;

        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            projectOrFolder.ChildrenLoaded = true;
            return;
        }

        projectOrFolder.Children.Clear();
        LoadDirectoryLevel(
            dir,
            projectOrFolder.Children,
            gitIgnore,
            projectOrFolder.Kind == ExplorerNodeKind.Project ? projectOrFolder.FullPath : null,
            treeEsclusi,
            solutionDirectory);
        projectOrFolder.ChildrenLoaded = true;
    }

    public static IReadOnlyList<string> EnumerateSourceFiles(SolutionInfo info, GitIgnoreFilter gitIgnore)
    {
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var projectPath in info.ProjectPaths)
        {
            if (!File.Exists(projectPath))
                continue;
            if (seen.Add(projectPath))
                files.Add(projectPath);

            var projectDir = Path.GetDirectoryName(projectPath);
            if (string.IsNullOrEmpty(projectDir) || !Directory.Exists(projectDir))
                continue;

            foreach (var file in FileSorgente.ElencaSe(projectDir, file =>
            {
                var ext = Path.GetExtension(file) ?? "";
                for (var i = 0; i < SourceExtensions.Length; i++)
                {
                    if (ext.Equals(SourceExtensions[i], StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            }))
            {
                if (gitIgnore != null && gitIgnore.IsIgnored(file))
                    continue;
                if (seen.Add(file))
                    files.Add(file);
            }
        }

        return files;
    }

    public static GitIgnoreFilter CreateGitIgnore(string solutionDirectory)
    {
        return GitIgnoreFilter.LoadFromDirectory(solutionDirectory);
    }

    private static IEnumerable<string> DiscoverProjectsFromSln(string solutionPath, string baseDir)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawLine in File.ReadAllLines(solutionPath))
        {
            var line = rawLine.Trim();
            var m = SlnProjectLineRegex.Match(line);
            if (!m.Success)
                continue;
            var rel = m.Groups[1].Value.Trim().Replace('/', Path.DirectorySeparatorChar);
            if (rel.StartsWith("http:", StringComparison.OrdinalIgnoreCase) ||
                rel.StartsWith("https:", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!rel.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) &&
                !rel.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase))
                continue;
            var full = Path.IsPathRooted(rel) ? Path.GetFullPath(rel) : Path.GetFullPath(Path.Combine(baseDir, rel));
            if (seen.Add(full))
                yield return full;
        }
    }

    private static IEnumerable<string> DiscoverProjectsFromSlnx(string solutionPath, string baseDir)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var text = File.ReadAllText(solutionPath);
        foreach (Match m in SlnxPathRegex.Matches(text))
        {
            var rel = m.Groups[1].Value.Trim().Replace('/', Path.DirectorySeparatorChar);
            var full = Path.IsPathRooted(rel) ? Path.GetFullPath(rel) : Path.GetFullPath(Path.Combine(baseDir, rel));
            if (seen.Add(full))
                yield return full;
        }
    }

    private static void LoadDirectoryLevel(
        string sourcePath,
        ObservableCollection<FileItem> collection,
        GitIgnoreFilter? gitIgnore,
        string? projectFileToPin,
        TreeEsclusiStore? treeEsclusi = null,
        string? solutionDirectory = null)
    {
        try
        {
            var rootInfo = new DirectoryInfo(sourcePath);
            foreach (var dir in rootInfo.EnumerateDirectories().OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
            {
                if ((dir.Attributes & FileAttributes.Hidden) != 0)
                    continue;
                if (DefaultSkipDirs.Contains(dir.Name))
                    continue;
                if (gitIgnore != null && gitIgnore.IsIgnored(dir.FullName))
                    continue;
                var dirEscluso = treeEsclusi != null
                    && treeEsclusi.EEscluso(dir.FullName, solutionDirectory);
                if (dirEscluso && treeEsclusi!.NascondiInTree(dir.FullName, solutionDirectory))
                    continue;

                var dirItem = new FileItem
                {
                    Name = dir.Name,
                    FullPath = dir.FullName,
                    IsDirectory = true,
                    ChildrenLoaded = false,
                    Kind = ExplorerNodeKind.Folder,
                    IsEscluso = dirEscluso,
                    Icon = IconHelper.GetSystemIcon(dir.FullName, true)
                };
                dirItem.Children.Add(new FileItem { Name = "…", IsPlaceholder = true });
                collection.Add(dirItem);
            }

            if (!string.IsNullOrEmpty(projectFileToPin) && File.Exists(projectFileToPin)
                && string.Equals(Path.GetDirectoryName(projectFileToPin), sourcePath, StringComparison.OrdinalIgnoreCase))
            {
                // Project file already represented by node name; still list it as file for open/edit
            }

            foreach (var file in rootInfo.EnumerateFiles().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                if ((file.Attributes & FileAttributes.Hidden) != 0)
                    continue;
                if (gitIgnore != null && gitIgnore.IsIgnored(file.FullName))
                    continue;
                var fileEscluso = treeEsclusi != null
                    && treeEsclusi.EEscluso(file.FullName, solutionDirectory);
                if (fileEscluso && treeEsclusi!.NascondiInTree(file.FullName, solutionDirectory))
                    continue;

                collection.Add(new FileItem
                {
                    Name = file.Name,
                    FullPath = file.FullName,
                    IsDirectory = false,
                    ChildrenLoaded = true,
                    Kind = ExplorerNodeKind.File,
                    IsEscluso = fileEscluso,
                    Icon = IconHelper.GetSystemIcon(file.FullName, false)
                });
            }
        }
        catch (UnauthorizedAccessException) { }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("LoadDirectoryLevel: " + ex.Message);
        }
    }

}

/// <summary>Filtro .gitignore minimale (pattern comuni: cartelle, *, prefissi).</summary>
public sealed class GitIgnoreFilter
{
    private readonly List<string> _patterns = new();
    private readonly string _root;

    private GitIgnoreFilter(string root)
    {
        _root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static GitIgnoreFilter LoadFromDirectory(string directory)
    {
        var filter = new GitIgnoreFilter(directory);
        var gitIgnorePath = Path.Combine(directory, ".gitignore");
        if (!File.Exists(gitIgnorePath))
            return filter;

        foreach (var raw in File.ReadAllLines(gitIgnorePath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal) || line.StartsWith("!", StringComparison.Ordinal))
                continue;
            filter._patterns.Add(line.Replace('/', Path.DirectorySeparatorChar));
        }
        return filter;
    }

    public bool IsIgnored(string fullPath)
    {
        var full = Path.GetFullPath(fullPath);
        if (!full.StartsWith(_root, StringComparison.OrdinalIgnoreCase))
            return false;

        var rel = full.Length == _root.Length
            ? ""
            : full.Substring(_root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (string.IsNullOrEmpty(rel))
            return false;

        foreach (var pattern in _patterns)
        {
            if (MatchPattern(rel, pattern))
                return true;
        }
        return false;
    }

    private static bool MatchPattern(string relativePath, string pattern)
    {
        var pat = pattern.Trim();
        if (pat.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
            || pat.EndsWith("/", StringComparison.Ordinal)
            || pat.EndsWith("\\", StringComparison.Ordinal))
        {
            var dirPat = pat.TrimEnd(Path.DirectorySeparatorChar, '/', '\\');
            return relativePath.Equals(dirPat, StringComparison.OrdinalIgnoreCase)
                   || relativePath.StartsWith(dirPat + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        if (pat.StartsWith("**/", StringComparison.Ordinal) || pat.StartsWith("**\\", StringComparison.Ordinal))
        {
            var suffix = pat.Substring(3);
            return relativePath.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                   || relativePath.IndexOf(Path.DirectorySeparatorChar + suffix, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        if (pat.Contains('*'))
        {
            var regex = "^" + Regex.Escape(pat).Replace("\\*", ".*") + "$";
            return Regex.IsMatch(relativePath, regex, RegexOptions.IgnoreCase)
                   || Regex.IsMatch(Path.GetFileName(relativePath), regex, RegexOptions.IgnoreCase);
        }

        return relativePath.Equals(pat, StringComparison.OrdinalIgnoreCase)
               || relativePath.StartsWith(pat + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
               || Path.GetFileName(relativePath).Equals(pat, StringComparison.OrdinalIgnoreCase);
    }
}
