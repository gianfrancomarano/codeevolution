using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AnalysisLayerAI.Roslyn;

namespace CodeMasterAI.Helper;

/// <summary>Compilazione MSBuild del progetto scelto e avvio desktop/web (per EDP, senza VS).</summary>
public static class SoluzioneCompilaHelper
{
    public sealed class EseguibileVoce
    {
        public string Nome { get; set; } = "";
        public string PercorsoProj { get; set; } = "";
        public string PercorsoExe { get; set; } = "";
        /// <summary>WinExe / Exe / Web.</summary>
        public string Tipo { get; set; } = "";
        public bool EWeb { get; set; }
        public bool EWebSdk { get; set; }
        /// <summary>Etichetta UI: Desktop o Web (solo dove serve, non in elenco).</summary>
        public string EtichettaTipo => EWeb ? "Web" : "Desktop";
    }

    public sealed class EsitoCompila
    {
        public bool Ok { get; set; }
        public string Messaggio { get; set; } = "";
        public int ExitCode { get; set; }
    }

    public static string? TrovaSln(SolutionInfo? info)
    {
        if (info == null)
            return null;
        if (!string.IsNullOrWhiteSpace(info.SolutionPath)
            && (info.SolutionPath.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)
                || info.SolutionPath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
            && File.Exists(info.SolutionPath))
            return info.SolutionPath;
        var dir = info.SolutionDirectory;
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            return null;
        return Directory.GetFiles(dir, "*.sln", SearchOption.TopDirectoryOnly)
            .Concat(Directory.GetFiles(dir, "*.slnx", SearchOption.TopDirectoryOnly))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    public static string? TrovaMsBuild(string? solutionOrProjectPath = null)
    {
        var selezionato = MsBuildBootstrap.RisolviMsBuildExe(solutionOrProjectPath);
        if (!string.IsNullOrWhiteSpace(selezionato))
            return selezionato;
        var registrato = MsBuildBootstrap.NormalizzaBin(MsBuildBootstrap.RegisteredMsBuildPath);
        if (!string.IsNullOrWhiteSpace(registrato))
        {
            var exeRegistrato = Path.Combine(registrato, "MSBuild.exe");
            if (File.Exists(exeRegistrato))
                return exeRegistrato;
        }
        // Rispetta l'SDK del global.json cercando la solution dal working directory
        // impostato in CompilaAsync. Evita percorsi fissi verso installazioni obsolete.
        var istanze = MsBuildBootstrap.ElencaIstanze();
        var complete = istanze.Where(i => !i.IsBuildTools).ToList();
        var scelta = complete.FirstOrDefault(i => i.BinPath.IndexOf("\\2022\\", StringComparison.OrdinalIgnoreCase) >= 0)
                     ?? complete.FirstOrDefault()
                     ?? istanze.FirstOrDefault();
        return scelta != null && File.Exists(scelta.ExePath) ? scelta.ExePath : null;
    }

    /// <summary>Compila un .sln/.slnx oppure un singolo .csproj/.vbproj in Debug.</summary>
    public static async Task<EsitoCompila> CompilaAsync(
        string target,
        Action<string>? onRiga,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(target) || !File.Exists(target))
            return new EsitoCompila { Ok = false, Messaggio = "File da compilare non trovato.", ExitCode = -1 };
        var msbuild = TrovaMsBuild(target);
        if (string.IsNullOrWhiteSpace(msbuild))
            return new EsitoCompila
            {
                Ok = false,
                Messaggio = "Componente di compilazione non trovato sul PC.",
                ExitCode = -1
            };
        onRiga?.Invoke("MSBuild: " + msbuild);
        onRiga?.Invoke("SDK selector global.json: " + (TrovaGlobalJson(target) ?? "nessuno trovato; selezione automatica SDK"));
        var encodingMsBuild = Console.OutputEncoding ?? Encoding.GetEncoding(850);
        var psi = new ProcessStartInfo
        {
            FileName = msbuild,
            Arguments = "\"" + target + "\" /t:Build /p:Configuration=Debug /m /v:minimal /nologo",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = encodingMsBuild,
            StandardErrorEncoding = encodingMsBuild,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(target) ?? ""
        };
        using (var p = new Process { StartInfo = psi })
        {
            var sbErrori = new StringBuilder();
            p.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null)
                    return;
                onRiga?.Invoke(e.Data);
                if (e.Data.IndexOf("error ", StringComparison.OrdinalIgnoreCase) >= 0)
                    sbErrori.AppendLine(e.Data);
            };
            p.ErrorDataReceived += (_, e) =>
            {
                if (e.Data == null)
                    return;
                onRiga?.Invoke(e.Data);
                sbErrori.AppendLine(e.Data);
            };
            if (!p.Start())
                return new EsitoCompila { Ok = false, Messaggio = "Avvio compilazione non riuscito.", ExitCode = -1 };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            while (!p.HasExited)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(200, ct).ConfigureAwait(false);
            }
            var code = p.ExitCode;
            if (code == 0)
                return new EsitoCompila { Ok = true, Messaggio = "Compilazione riuscita.", ExitCode = 0 };
            var err = sbErrori.ToString().Trim();
            if (err.Length == 0)
                err = "Compilazione non riuscita (codice " + code + ").";
            else
            {
                var linee = err.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Take(8)
                    .ToArray();
                err = string.Join(Environment.NewLine, linee);
            }
            return new EsitoCompila { Ok = false, Messaggio = err, ExitCode = code };
        }
    }

    static string? TrovaGlobalJson(string target)
    {
        try
        {
            var dir = Directory.Exists(target) ? target : Path.GetDirectoryName(Path.GetFullPath(target));
            while (!string.IsNullOrWhiteSpace(dir))
            {
                var candidate = Path.Combine(dir, "global.json");
                if (File.Exists(candidate))
                    return candidate;
                var parent = Directory.GetParent(dir)?.FullName;
                if (string.Equals(parent, dir, StringComparison.OrdinalIgnoreCase))
                    break;
                dir = parent;
            }
        }
        catch
        {
            // La diagnostica non deve impedire la compilazione.
        }
        return null;
    }

    /// <summary>Progetti avviabili (Desktop WinExe/Exe e Web), senza librerie né test.</summary>
    public static IReadOnlyList<EseguibileVoce> ElencaAvviabili(SolutionInfo? info)
    {
        var res = new List<EseguibileVoce>();
        var voci = InventarioProgettiSolution.Elenca(info);
        foreach (var v in voci)
        {
            if (v == null || string.IsNullOrWhiteSpace(v.PercorsoProj))
                continue;
            if (EProgettoTest(v.Nome, v.PercorsoProj))
                continue;

            var tipo = v.Tipo ?? "";
            var eWeb = string.Equals(tipo, "Web", StringComparison.OrdinalIgnoreCase);
            var eDesktop = string.Equals(tipo, "WinExe", StringComparison.OrdinalIgnoreCase)
                           || string.Equals(tipo, "Exe", StringComparison.OrdinalIgnoreCase);
            if (!eWeb && !eDesktop)
                continue;

            var eWebSdk = false;
            if (eWeb)
            {
                try
                {
                    var xml = File.ReadAllText(v.PercorsoProj);
                    eWebSdk = xml.IndexOf("Sdk=\"Microsoft.NET.Sdk.Web\"", StringComparison.OrdinalIgnoreCase) >= 0
                              || xml.IndexOf("Sdk='Microsoft.NET.Sdk.Web'", StringComparison.OrdinalIgnoreCase) >= 0
                              || xml.IndexOf("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase) >= 0;
                }
                catch
                {
                    eWebSdk = true;
                }
            }

            res.Add(new EseguibileVoce
            {
                Nome = v.Nome,
                PercorsoProj = v.PercorsoProj,
                Tipo = tipo,
                EWeb = eWeb,
                EWebSdk = eWebSdk,
                PercorsoExe = eDesktop ? (TrovaExeProgetto(v.PercorsoProj, v.Nome) ?? "") : ""
            });
        }
        return res
            .OrderBy(x => x.EWeb)
            .ThenBy(x => x.Nome, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Compat: solo desktop con exe già presente (post-build).</summary>
    public static IReadOnlyList<EseguibileVoce> ElencaEseguibili(SolutionInfo? info)
    {
        return ElencaAvviabili(info)
            .Where(x => !x.EWeb && !string.IsNullOrWhiteSpace(x.PercorsoExe))
            .ToList();
    }

    /// <summary>Avvia il programma dalla solution di lavoro con variabili ambiente non produttive.</summary>
    public static bool AvviaEseguibile(string percorsoExe)
    {
        if (string.IsNullOrWhiteSpace(percorsoExe) || !File.Exists(percorsoExe))
            return false;
        var dir = Path.GetDirectoryName(percorsoExe) ?? "";
        var psi = new ProcessStartInfo
        {
            FileName = percorsoExe,
            WorkingDirectory = dir,
            UseShellExecute = false
        };
        psi.Environment["DOTNET_ENVIRONMENT"] = "Development";
        psi.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        using (var p = Process.Start(psi))
            return p != null;
    }

    /// <summary>Avvia il progetto scelto (desktop exe oppure web su localhost).</summary>
    public static async Task<(bool Ok, string Messaggio)> AvviaProgettoAsync(
        EseguibileVoce voce,
        Action<string>? onRiga,
        CancellationToken ct)
    {
        if (voce == null || string.IsNullOrWhiteSpace(voce.PercorsoProj))
            return (false, "Progetto non valido.");

        if (!voce.EWeb)
        {
            var exe = TrovaExeProgetto(voce.PercorsoProj, voce.Nome);
            if (string.IsNullOrWhiteSpace(exe))
                return (false, "Eseguibile (.exe) non trovato dopo la compilazione.");
            if (!AvviaEseguibile(exe))
                return (false, "Non è stato possibile avviare «" + voce.Nome + "».");
            return (true, "Avviato: " + voce.Nome);
        }

        if (voce.EWebSdk)
            return await AvviaWebSdkAsync(voce, onRiga, ct).ConfigureAwait(false);
        return AvviaWebFramework(voce, onRiga);
    }

    private static async Task<(bool Ok, string Messaggio)> AvviaWebSdkAsync(
        EseguibileVoce voce,
        Action<string>? onRiga,
        CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(voce.PercorsoProj) ?? "";
        var url = LeggiUrlLocalhost(dir);
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = "run --project \"" + voce.PercorsoProj + "\" --no-build --configuration Debug",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = dir
        };
        psi.Environment["DOTNET_ENVIRONMENT"] = "Development";
        psi.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        Process? p;
        try
        {
            p = new Process { StartInfo = psi };
            p.OutputDataReceived += (_, e) =>
            {
                if (e.Data != null)
                    onRiga?.Invoke(e.Data);
            };
            p.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null)
                    onRiga?.Invoke(e.Data);
            };
            if (!p.Start())
                return (false, "Avvio «dotnet run» non riuscito.");
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }
        catch (Exception ex)
        {
            return (false, "dotnet non disponibile: " + ex.Message);
        }

        // Attende un attimo che Kestrel parta, poi apre il browser.
        try
        {
            await Task.Delay(1800, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { /* ignore */ }
            p.Dispose();
            throw;
        }

        if (!string.IsNullOrWhiteSpace(url))
            ApriBrowser(url!);
        else
            onRiga?.Invoke("URL localhost non trovato in launchSettings.json: apri manualmente l’indirizzo mostrato nel log.");

        onRiga?.Invoke("Applicazione web avviata (dotnet run). Chiudi la console dal Task Manager se resta aperta.");
        // Non dispose: il processo web resta in vita.
        return (true, "Web avviato" + (string.IsNullOrWhiteSpace(url) ? "" : ": " + url));
    }

    private static (bool Ok, string Messaggio) AvviaWebFramework(EseguibileVoce voce, Action<string>? onRiga)
    {
        var iis = TrovaIisExpress();
        if (string.IsNullOrWhiteSpace(iis))
        {
            return (false,
                "Questa è un’applicazione web classica: serve IIS Express (come in Visual Studio) oppure aprila da Visual Studio.");
        }
        var dir = Path.GetDirectoryName(voce.PercorsoProj) ?? "";
        var port = 5000;
        var url = "http://localhost:" + port + "/";
        var psi = new ProcessStartInfo
        {
            FileName = iis,
            Arguments = "/path:\"" + dir + "\" /port:" + port,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = dir
        };
        try
        {
            var p = Process.Start(psi);
            if (p == null)
                return (false, "Avvio IIS Express non riuscito.");
            onRiga?.Invoke("IIS Express avviato su " + url);
            ApriBrowser(url);
            return (true, "Web avviato: " + url);
        }
        catch (Exception ex)
        {
            return (false, "IIS Express: " + ex.Message);
        }
    }

    public static string? LeggiUrlLocalhost(string dirProgetto)
    {
        var path = Path.Combine(dirProgetto, "Properties", "launchSettings.json");
        if (!File.Exists(path))
            return null;
        try
        {
            var json = File.ReadAllText(path);
            using (var doc = JsonDocument.Parse(json))
            {
                if (!doc.RootElement.TryGetProperty("profiles", out var profiles))
                    return null;
                foreach (var profile in profiles.EnumerateObject())
                {
                    if (profile.Value.TryGetProperty("applicationUrl", out var appUrl))
                    {
                        var raw = appUrl.GetString() ?? "";
                        var primo = raw.Split(';', StringSplitOptions.RemoveEmptyEntries)
                            .Select(s => s.Trim())
                            .FirstOrDefault(s => s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                                                 || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
                        if (string.IsNullOrWhiteSpace(primo))
                            continue;
                        var launch = "";
                        if (profile.Value.TryGetProperty("launchUrl", out var lu))
                            launch = (lu.GetString() ?? "").Trim().TrimStart('/');
                        if (string.IsNullOrWhiteSpace(launch))
                            return primo.TrimEnd('/');
                        return primo.TrimEnd('/') + "/" + launch;
                    }
                }
            }
        }
        catch
        {
            // fallback regex
            try
            {
                var m = Regex.Match(File.ReadAllText(path),
                    @"applicationUrl""\s*:\s*""([^""]+)""", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    var primo = m.Groups[1].Value.Split(';')[0].Trim();
                    if (primo.Length > 0)
                        return primo.TrimEnd('/');
                }
            }
            catch { /* ignore */ }
        }
        return null;
    }

    public static void ApriBrowser(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            // ignore
        }
    }

    private static string? TrovaIisExpress()
    {
        var candidati = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "IIS Express", "iisexpress.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "IIS Express", "iisexpress.exe")
        };
        foreach (var c in candidati)
        {
            if (File.Exists(c))
                return c;
        }
        return null;
    }

    private static bool EProgettoTest(string nome, string percorsoProj)
    {
        if (!string.IsNullOrWhiteSpace(nome)
            && (nome.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase)
                || nome.EndsWith(".Test", StringComparison.OrdinalIgnoreCase)
                || nome.IndexOf(".Tests.", StringComparison.OrdinalIgnoreCase) >= 0))
            return true;
        try
        {
            var xml = File.ReadAllText(percorsoProj);
            if (xml.IndexOf("<IsTestProject>true</IsTestProject>", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (xml.IndexOf("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        catch
        {
            // ignore
        }
        return false;
    }

    private static string? TrovaExeProgetto(string percorsoProj, string nomeProgetto)
    {
        var dirProj = Path.GetDirectoryName(percorsoProj);
        if (string.IsNullOrWhiteSpace(dirProj) || !Directory.Exists(dirProj))
            return null;

        var assemblyName = nomeProgetto;
        var radici = new List<string>();
        try
        {
            var xml = File.ReadAllText(percorsoProj);
            var mAsm = Regex.Match(xml, @"<AssemblyName>\s*([^<]+)\s*</AssemblyName>", RegexOptions.IgnoreCase);
            if (mAsm.Success && !string.IsNullOrWhiteSpace(mAsm.Groups[1].Value))
                assemblyName = mAsm.Groups[1].Value.Trim();

            // Preferisci OutputPath della config Debug se presente più volte.
            var outputPaths = new List<string>();
            foreach (Match m in Regex.Matches(xml, @"<OutputPath>\s*([^<]+)\s*</OutputPath>", RegexOptions.IgnoreCase))
            {
                var raw = (m.Groups[1].Value ?? "").Trim();
                if (raw.Length == 0)
                    continue;
                if (!outputPaths.Any(x => string.Equals(x, raw, StringComparison.OrdinalIgnoreCase)))
                    outputPaths.Add(raw);
            }
            foreach (var raw in outputPaths)
            {
                var resolved = Path.GetFullPath(Path.Combine(dirProj, raw));
                AggiungiRadice(radici, resolved);
            }
        }
        catch
        {
            // ignore parse
        }

        AggiungiRadice(radici, Path.Combine(dirProj, "bin"));
        // Fallback tipico solution legacy: ..\Bin accanto alla cartella progetto
        var parent = Directory.GetParent(dirProj)?.FullName;
        if (!string.IsNullOrWhiteSpace(parent))
            AggiungiRadice(radici, Path.Combine(parent, "Bin"));

        var candidati = new List<FileInfo>();
        foreach (var root in radici)
        {
            // Hit diretto: OutputPath piatto (es. ..\Bin\Accettazione.exe)
            var diretto = Path.Combine(root, assemblyName + ".exe");
            if (File.Exists(diretto))
            {
                try { candidati.Add(new FileInfo(diretto)); }
                catch { /* ignore */ }
            }
            if (!string.Equals(assemblyName, nomeProgetto, StringComparison.OrdinalIgnoreCase))
            {
                var direttoNome = Path.Combine(root, nomeProgetto + ".exe");
                if (File.Exists(direttoNome))
                {
                    try { candidati.Add(new FileInfo(direttoNome)); }
                    catch { /* ignore */ }
                }
            }

            if (!Directory.Exists(root))
                continue;
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(root, "*.exe", SearchOption.AllDirectories);
            }
            catch
            {
                continue;
            }
            foreach (var f in files)
            {
                var n = Path.GetFileName(f) ?? "";
                if (n.IndexOf("vshost", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                if (n.IndexOf(".Tests.", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.EndsWith(".Tests.exe", StringComparison.OrdinalIgnoreCase))
                    continue;
                try { candidati.Add(new FileInfo(f)); }
                catch { /* ignore */ }
            }
        }

        if (candidati.Count == 0)
            return null;

        // Dedup per path
        candidati = candidati
            .GroupBy(c => c.FullName, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        var matchNome = candidati
            .Where(c =>
            {
                var baseName = Path.GetFileNameWithoutExtension(c.Name);
                return string.Equals(baseName, assemblyName, StringComparison.OrdinalIgnoreCase)
                       || string.Equals(baseName, nomeProgetto, StringComparison.OrdinalIgnoreCase);
            })
            .OrderByDescending(c => c.LastWriteTimeUtc)
            .FirstOrDefault();
        if (matchNome != null)
            return matchNome.FullName;
        return candidati
            .OrderByDescending(c => c.LastWriteTimeUtc)
            .FirstOrDefault()?.FullName;
    }

    private static void AggiungiRadice(List<string> radici, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        try
        {
            path = Path.GetFullPath(path);
        }
        catch
        {
            return;
        }
        if (radici.Any(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase)))
            return;
        radici.Add(path);
    }
}
