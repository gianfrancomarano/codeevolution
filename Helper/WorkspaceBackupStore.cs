using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CodeMasterAI.Helper;

/// <summary>
/// Copie di sicurezza locali: ZIP timestampati nella Cartella di Backup delle Preferenze,
/// una sottocartella per solution. Gli ZIP già presenti in .cmai/workspace-backup restano elencati.
/// Nome: {soluzione}_yyyyMMddHHmmss.zip. Pulizia ZIP: manuale (nessuna retention automatica).
/// </summary>
public static class WorkspaceBackupStore
{
    public const string NomeCartella = "workspace-backup";
    private const string FormatoStamp = "yyyyMMddHHmmss";

    /// <summary>Cartella legacy backup file-per-file (patch apply rimossa).</summary>
    public const string CartellaBackupPatchLegacy = "patch-backup";

    private static readonly HashSet<string> CartelleEscluse = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", "bin", "obj", "node_modules", "packages", ".idea", "TestResults",
        NomeCartella, CartellaBackupPatchLegacy
    };

    /// <summary>Sottocartella della Cartella di Backup per questa solution. Vuota se la preferenza non è indicata.</summary>
    public static string CartellaBackup(SolutionInfo info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            throw new ArgumentException("Area di lavoro non valida.");
        var radice = RadiceBackupPreferenza();
        if (string.IsNullOrWhiteSpace(radice))
            return "";
        return Path.Combine(radice, NomeSottocartella(info));
    }

    public static string CartellaBackupLegacy(SolutionInfo info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return "";
        return Path.Combine(info.SolutionDirectory, ".cmai", NomeCartella);
    }

    private static string RadiceBackupPreferenza()
    {
        var percorso = PreferenzeHostStore.CaricaCartellaBackup();
        if (string.IsNullOrWhiteSpace(percorso))
            return "";
        try
        {
            return Path.GetFullPath(percorso);
        }
        catch
        {
            return "";
        }
    }

    private static string NomeSottocartella(SolutionInfo info)
    {
        var nome = SanitizzaNome(info.SolutionName);
        if (string.IsNullOrWhiteSpace(nome))
            nome = SanitizzaNome(Path.GetFileName(info.SolutionDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
        if (string.IsNullOrWhiteSpace(nome))
            nome = "solution";
        return nome;
    }

    public sealed class VoceBackup
    {
        public string PercorsoZip { get; set; } = "";
        public string Nome { get; set; } = "";
        public DateTime DataLocale { get; set; }
        public long DimensioneBytes { get; set; }
        public string Etichetta
        {
            get
            {
                var mb = DimensioneBytes / (1024.0 * 1024.0);
                return Nome + " · " + DataLocale.ToString("dd/MM/yyyy HH:mm:ss")
                       + " · " + mb.ToString("0.0") + " MB";
            }
        }
    }

    public static bool EsisteAlmenoUnBackup(SolutionInfo? info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return false;
        try
        {
            return Elenca(info).Count > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Testo avviso rosso in chat prima della conferma patch, se manca il backup di questa chat.</summary>
    public const string MessaggioAvvisoPrimaConferma =
        "Manca il Backup di questa chat. Un click sul bottone Backup (ZIP della soluzione), "
        + "poi conferma le modifiche («Va bene così?» / sì / ok / confermo).";

    /// <summary>True se esiste almeno uno ZIP con giorno calendario = oggi (nome o LastWriteTime).</summary>
    public static bool EsisteBackupDiOggi(SolutionInfo? info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return false;
        try
        {
            var oggi = DateTime.Today;
            foreach (var v in Elenca(info))
            {
                if (v.DataLocale.Date == oggi)
                    return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Cartella backup da percorso soluzione/cartella (senza SolutionInfo).</summary>
    public static string CartellaBackupDaPercorsoSoluzione(string? percorsoSoluzione)
    {
        if (string.IsNullOrWhiteSpace(percorsoSoluzione))
            return "";
        try
        {
            var full = Path.GetFullPath(percorsoSoluzione!.Trim());
            var dir = Directory.Exists(full) && !File.Exists(full)
                ? full
                : (Path.GetDirectoryName(full) ?? "");
            if (string.IsNullOrWhiteSpace(dir))
                return "";
            var radice = RadiceBackupPreferenza();
            if (string.IsNullOrWhiteSpace(radice))
                return "";
            var nome = SanitizzaNome(Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
            if (string.IsNullOrWhiteSpace(nome))
                nome = "solution";
            return Path.Combine(radice, nome);
        }
        catch
        {
            return "";
        }
    }

    /// <summary>Elenco ZIP, più recenti prima (decrescente).</summary>
    public static IReadOnlyList<VoceBackup> Elenca(SolutionInfo? info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return new List<VoceBackup>();
        var uniti = new List<VoceBackup>();
        var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AggiungiElenco(uniti, visti, CartellaBackup(info));
        AggiungiElenco(uniti, visti, CartellaBackupLegacy(info));
        return uniti
            .OrderByDescending(v => v.DataLocale)
            .ThenByDescending(v => v.Nome, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void AggiungiElenco(List<VoceBackup> uniti, HashSet<string> visti, string dir)
    {
        foreach (var voce in ElencaInCartella(dir))
        {
            if (voce == null || string.IsNullOrWhiteSpace(voce.PercorsoZip))
                continue;
            string chiave;
            try { chiave = Path.GetFullPath(voce.PercorsoZip); }
            catch { chiave = voce.PercorsoZip; }
            if (visti.Add(chiave))
                uniti.Add(voce);
        }
    }

    public static IReadOnlyList<VoceBackup> ElencaDaPercorsoSoluzione(string? percorsoSoluzione)
    {
        var dir = CartellaSoluzioneDaPercorso(percorsoSoluzione);
        if (string.IsNullOrWhiteSpace(dir))
            return new List<VoceBackup>();
        var info = new SolutionInfo
        {
            SolutionPath = percorsoSoluzione ?? dir,
            SolutionDirectory = dir,
            SolutionName = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        };
        return Elenca(info);
    }

    private static string CartellaSoluzioneDaPercorso(string? percorsoSoluzione)
    {
        if (string.IsNullOrWhiteSpace(percorsoSoluzione))
            return "";
        try
        {
            var full = Path.GetFullPath(percorsoSoluzione.Trim());
            if (Directory.Exists(full) && !File.Exists(full))
                return full;
            return Path.GetDirectoryName(full) ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static IReadOnlyList<VoceBackup> ElencaInCartella(string dir)
    {
        var lista = new List<VoceBackup>();
        try
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return lista;
            foreach (var zip in Directory.EnumerateFiles(dir, "*.zip", SearchOption.TopDirectoryOnly))
            {
                var fi = new FileInfo(zip);
                lista.Add(new VoceBackup
                {
                    PercorsoZip = zip,
                    Nome = fi.Name,
                    DataLocale = DataDaNomeOFile(fi),
                    DimensioneBytes = fi.Length
                });
            }
            return lista;
        }
        catch
        {
            return lista;
        }
    }

    /// <summary>Elimina ZIP (+ .meta.json) con data locale &lt; giorno. Restituisce quanti ZIP eliminati.</summary>
    public static int EliminaPrecedentiA(string? percorsoSoluzione, DateTime giornoLocale)
    {
        var soglia = giornoLocale.Date;
        var n = 0;
        foreach (var v in ElencaDaPercorsoSoluzione(percorsoSoluzione))
        {
            if (v == null || v.DataLocale.Date >= soglia)
                continue;
            if (EliminaZipEMeta(v.PercorsoZip))
                n++;
        }
        return n;
    }

    /// <summary>Elimina ZIP (+ meta) i cui giorni calendario coincidono con quelli indicati.</summary>
    public static int EliminaNeiGiorni(string? percorsoSoluzione, IEnumerable<DateTime> giorniLocale)
    {
        if (giorniLocale == null)
            return 0;
        var set = new HashSet<DateTime>();
        foreach (var g in giorniLocale)
            set.Add(g.Date);
        if (set.Count == 0)
            return 0;
        var n = 0;
        foreach (var v in ElencaDaPercorsoSoluzione(percorsoSoluzione))
        {
            if (v == null || !set.Contains(v.DataLocale.Date))
                continue;
            if (EliminaZipEMeta(v.PercorsoZip))
                n++;
        }
        return n;
    }

    public static int ContaPrecedentiA(string? percorsoSoluzione, DateTime giornoLocale)
    {
        var soglia = giornoLocale.Date;
        var n = 0;
        foreach (var v in ElencaDaPercorsoSoluzione(percorsoSoluzione))
        {
            if (v != null && v.DataLocale.Date < soglia)
                n++;
        }
        return n;
    }

    public static int ContaNeiGiorni(string? percorsoSoluzione, IEnumerable<DateTime> giorniLocale)
    {
        if (giorniLocale == null)
            return 0;
        var set = new HashSet<DateTime>();
        foreach (var g in giorniLocale)
            set.Add(g.Date);
        if (set.Count == 0)
            return 0;
        var n = 0;
        foreach (var v in ElencaDaPercorsoSoluzione(percorsoSoluzione))
        {
            if (v != null && set.Contains(v.DataLocale.Date))
                n++;
        }
        return n;
    }

    /// <summary>Elimina uno ZIP e il relativo .meta.json se presenti.</summary>
    public static bool Elimina(string? percorsoZip) => EliminaZipEMeta(percorsoZip);

    private static bool EliminaZipEMeta(string? percorsoZip)
    {
        if (string.IsNullOrWhiteSpace(percorsoZip))
            return false;
        try
        {
            var ok = false;
            if (File.Exists(percorsoZip))
            {
                File.Delete(percorsoZip);
                ok = true;
            }
            var meta = percorsoZip + ".meta.json";
            if (File.Exists(meta))
                File.Delete(meta);
            return ok;
        }
        catch
        {
            return false;
        }
    }

    public static Task RipristinaAsync(SolutionInfo info, string percorsoZip, CancellationToken ct = default)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            throw new ArgumentException("Area di lavoro non valida.");
        if (string.IsNullOrWhiteSpace(percorsoZip) || !File.Exists(percorsoZip))
            throw new FileNotFoundException("Copia di sicurezza non trovata.", percorsoZip);
        var radice = Path.GetFullPath(info.SolutionDirectory);
        var zipPath = Path.GetFullPath(percorsoZip);
        return Task.Run(() => RipristinaSync(radice, zipPath, ct), ct);
    }

    private static void RipristinaSync(string radice, string zipPath, CancellationToken ct)
    {
        var dirBackup = Path.Combine(radice, ".cmai", NomeCartella);
        using (var zip = ZipFile.OpenRead(zipPath))
        {
            foreach (var entry in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(entry.FullName) || entry.FullName.EndsWith("/"))
                    continue;
                var rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                var dest = Path.GetFullPath(Path.Combine(radice, rel));
                if (!dest.StartsWith(radice, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (dest.StartsWith(dirBackup + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dest, dirBackup, StringComparison.OrdinalIgnoreCase))
                    continue;
                var parent = Path.GetDirectoryName(dest);
                if (!string.IsNullOrWhiteSpace(parent))
                    Directory.CreateDirectory(parent);
                try
                {
                    entry.ExtractToFile(dest, overwrite: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    public static string NomeFileZipNuovo(SolutionInfo info, DateTime? quandoLocale = null)
    {
        var nome = SanitizzaNome(info?.SolutionName);
        if (string.IsNullOrWhiteSpace(nome))
            nome = "area-lavoro";
        var t = quandoLocale ?? DateTime.Now;
        return nome + "_" + t.ToString(FormatoStamp) + ".zip";
    }

    public static Task<string> CreaAsync(
        SolutionInfo info,
        CancellationToken ct = default,
        IProgress<(int Fatto, int Totale, string Msg)>? progress = null)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            throw new ArgumentException("Apri prima una soluzione o una cartella.");
        var radice = Path.GetFullPath(info.SolutionDirectory);
        if (!Directory.Exists(radice))
            throw new DirectoryNotFoundException("Area di lavoro non trovata: " + radice);
        return Task.Run(() => CreaSync(info, radice, ct, progress), ct);
    }

    private static string CreaSync(
        SolutionInfo info,
        string radice,
        CancellationToken ct,
        IProgress<(int Fatto, int Totale, string Msg)>? progress)
    {
        var destDir = CartellaBackup(info);
        if (string.IsNullOrWhiteSpace(destDir))
            throw new InvalidOperationException("Indica la Cartella di Backup in Preferenze.");
        if (PercorsoDentro(radice, destDir) || PercorsoDentro(destDir, radice))
            throw new InvalidOperationException("La Cartella di Backup deve stare fuori dalla solution aperta.");
        Directory.CreateDirectory(destDir);
        var quando = DateTime.Now;
        var nomeZip = NomeFileZipNuovo(info, quando);
        var pathFinale = Path.Combine(destDir, nomeZip);
        if (File.Exists(pathFinale))
        {
            nomeZip = NomeFileZipNuovo(info, quando.AddSeconds(1));
            pathFinale = Path.Combine(destDir, nomeZip);
        }
        var pathTemp = Path.Combine(destDir, nomeZip + ".tmp-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (File.Exists(pathTemp))
                File.Delete(pathTemp);
            progress?.Report((0, 0, "Scansione file…"));
            var files = EnumeraFile(radice, destDir).ToList();
            var totale = files.Count;
            if (totale <= 0)
                progress?.Report((0, 1, "Nessun file da copiare"));
            else
                progress?.Report((0, totale, "Backup…"));
            using (var zip = ZipFile.Open(pathTemp, ZipArchiveMode.Create))
            {
                var i = 0;
                var lastPct = -1;
                foreach (var file in files)
                {
                    ct.ThrowIfCancellationRequested();
                    var rel = file.Substring(radice.Length)
                        .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        .Replace('\\', '/');
                    if (string.IsNullOrWhiteSpace(rel))
                        continue;
                    try
                    {
                        zip.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                    i++;
                    if (totale <= 0)
                        continue;
                    var pct = i >= totale ? 100 : (i * 100) / totale;
                    if (pct != lastPct || i == totale)
                    {
                        lastPct = pct;
                        progress?.Report((i, totale, "Backup…"));
                    }
                }
            }
            progress?.Report((Math.Max(1, totale), Math.Max(1, totale), "Finalizzo copia…"));
            if (File.Exists(pathFinale))
                File.Delete(pathFinale);
            File.Move(pathTemp, pathFinale);
            return pathFinale;
        }
        finally
        {
            try
            {
                if (File.Exists(pathTemp))
                    File.Delete(pathTemp);
            }
            catch
            {
            }
        }
    }

    private static DateTime DataDaNomeOFile(FileInfo fi)
    {
        if (ProvaLeggiStampDaNome(fi.Name, out var stamp))
            return stamp;
        return fi.LastWriteTime;
    }

    private static bool ProvaLeggiStampDaNome(string nomeFile, out DateTime stamp)
    {
        stamp = default;
        if (string.IsNullOrWhiteSpace(nomeFile))
            return false;
        var baseName = Path.GetFileNameWithoutExtension(nomeFile);
        var idx = baseName.LastIndexOf('_');
        if (idx < 0 || idx + 1 + FormatoStamp.Length > baseName.Length)
            return false;
        var coda = baseName.Substring(idx + 1);
        if (coda.Length < FormatoStamp.Length)
            return false;
        var pezzo = coda.Substring(0, FormatoStamp.Length);
        return DateTime.TryParseExact(pezzo, FormatoStamp, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out stamp);
    }

    private static bool PercorsoDentro(string contenitore, string percorso)
    {
        try
        {
            var a = Path.GetFullPath(contenitore).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var b = Path.GetFullPath(percorso).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
                return true;
            return b.StartsWith(a + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return true;
        }
    }

    private static IEnumerable<string> EnumeraFile(string radice, string destBackup)
    {
        var stack = new Stack<string>();
        stack.Push(radice);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            IEnumerable<string> sotto;
            try { sotto = Directory.EnumerateDirectories(dir); }
            catch { continue; }
            foreach (var d in sotto)
            {
                var nome = Path.GetFileName(d);
                if (string.IsNullOrEmpty(nome) || CartelleEscluse.Contains(nome))
                    continue;
                if (ESottoCartellaBackupCmai(radice, d))
                    continue;
                if (PercorsoDentro(destBackup, d))
                    continue;
                stack.Push(d);
            }
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir); }
            catch { continue; }
            foreach (var f in files)
                yield return f;
        }
    }

    private static bool ESottoCartellaBackupCmai(string radice, string dir)
    {
        try
        {
            var full = Path.GetFullPath(dir);
            var cmai = Path.Combine(Path.GetFullPath(radice), ".cmai");
            var wb = Path.Combine(cmai, NomeCartella);
            var pb = Path.Combine(cmai, CartellaBackupPatchLegacy);
            return full.StartsWith(wb + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(full, wb, StringComparison.OrdinalIgnoreCase)
                   || full.StartsWith(pb + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(full, pb, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string SanitizzaNome(string? nome)
    {
        if (string.IsNullOrWhiteSpace(nome))
            return "";
        var invalidi = Path.GetInvalidFileNameChars();
        var chars = nome!.Trim().ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (invalidi.Contains(chars[i]) || chars[i] == ' ')
                chars[i] = '-';
        }
        var s = new string(chars).Trim('-');
        while (s.Contains("--"))
            s = s.Replace("--", "-");
        return s.Length > 80 ? s.Substring(0, 80).Trim('-') : s;
    }
}
