using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CodeMasterAI.Helper;

/// <summary>
/// Copia temporanea sotto la cartella indicata in Preferenze, una sottocartella per produzione.
/// Se la preferenza è vuota, Manutenzione e Sviluppo lavorano direttamente sulla produzione.
/// </summary>
public static class CopiaLavoroSync
{
    private static readonly HashSet<string> CartelleEscluse = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", ".vs", ".git", "packages", ".cmai", ".cmai-host"
    };

    public sealed class EsitoSync
    {
        public bool Ok { get; set; }
        public string Messaggio { get; set; } = "";
        public string PercorsoLavoro { get; set; } = "";
        public string PercorsoSoluzioneLavoro { get; set; } = "";
        public int FileCopiati { get; set; }
    }

    /// <summary>Radice salvata in Preferenze. Vuota se la gestione copia è spenta.</summary>
    public static string RadiceAreaLavoro()
    {
        var configurata = PreferenzeHostStore.CaricaCartellaLavoroTemporanea();
        if (string.IsNullOrWhiteSpace(configurata))
            return "";
        try
        {
            return Path.GetFullPath(configurata);
        }
        catch
        {
            return configurata.Trim();
        }
    }

    public static bool EGestioneAttiva()
        => !string.IsNullOrWhiteSpace(RadiceAreaLavoro());

    public static string NomeDaProduzione(string percorsoProduzione)
    {
        var dir = Directory.Exists(percorsoProduzione)
            ? percorsoProduzione
            : (Path.GetDirectoryName(percorsoProduzione) ?? percorsoProduzione);
        dir = Path.GetFullPath(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return Path.GetFileName(dir) ?? "Progetto";
    }

    public static string CalcolaPercorsoLavoro(string percorsoProduzione)
    {
        var radice = RadiceAreaLavoro();
        if (string.IsNullOrWhiteSpace(radice))
            return "";
        var prodDir = CartellaProduzioneDaPath(percorsoProduzione);
        // Se ci sono ProjectReference fuori dalla cartella solution, la copia
        // rispecchia la radice comune (es. …\CSharp\CodeMasterAI + …\CSharp\CommonLibrary).
        var piano = CalcolaPianoCopia(prodDir, percorsoProduzione);
        if (piano != null && !string.IsNullOrWhiteSpace(piano.RelProduzione))
            return Path.Combine(radice, piano.RelProduzione);
        var nome = NomeDaProduzione(prodDir);
        return Path.Combine(radice, nome);
    }

    /// <summary>Manutenzione o Sviluppo, e cartella temporanea indicata in Preferenze.</summary>
    public static bool EAreaLavoroRichiesta(ModalitaLavoro modalita)
        => EGestioneAttiva()
           && (modalita == ModalitaLavoro.Manutenzione || modalita == ModalitaLavoro.Sviluppo);

    public static string? RisolviSlnInCartella(string cartella)
    {
        if (string.IsNullOrWhiteSpace(cartella) || !Directory.Exists(cartella))
            return null;
        var sln = Directory.GetFiles(cartella, "*.sln", SearchOption.TopDirectoryOnly)
            .Concat(Directory.GetFiles(cartella, "*.slnx", SearchOption.TopDirectoryOnly))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        return sln;
    }

    public static string CartellaProduzioneDaPath(string pathSlnOCartella)
    {
        if (Directory.Exists(pathSlnOCartella))
            return Path.GetFullPath(pathSlnOCartella);
        var dir = Path.GetDirectoryName(pathSlnOCartella);
        return string.IsNullOrWhiteSpace(dir) ? pathSlnOCartella : Path.GetFullPath(dir);
    }

    public static async Task<EsitoSync> ImportaDaProduzioneAsync(
        string percorsoProduzioneSlnOCartella,
        IProgress<(int Percent, string Msg)>? progress,
        CancellationToken ct)
    {
        var prodDir = CartellaProduzioneDaPath(percorsoProduzioneSlnOCartella);
        if (!Directory.Exists(prodDir))
            return new EsitoSync { Ok = false, Messaggio = "Cartella di produzione non trovata." };

        var lavoro = CalcolaPercorsoLavoro(prodDir);
        if (string.IsNullOrWhiteSpace(lavoro))
            return new EsitoSync { Ok = false, Messaggio = "Cartella di Lavoro Temporanea non impostata. Indicala in Preferenze, oppure lavora sulla produzione." };

        var radice = RadiceAreaLavoro();
        if (File.Exists(radice))
            return new EsitoSync { Ok = false, Messaggio = "La Cartella di Lavoro Temporanea indica un file, non una cartella.", PercorsoLavoro = lavoro };

        if (PercorsiSiSovrappongono(prodDir, lavoro))
            return new EsitoSync
            {
                Ok = false,
                Messaggio = "La Cartella di Lavoro Temporanea coincide con la produzione o ci sta dentro. Scegli una cartella separata.",
                PercorsoLavoro = lavoro
            };

        if (!GitHelper.Disponibile())
            return new EsitoSync
            {
                Ok = false,
                Messaggio = "Git è obbligatorio per creare punti di ripristino. Installa Git e ripeti l'importazione.",
                PercorsoLavoro = lavoro
            };

        if (Directory.Exists(lavoro))
        {
            var radiceRepo = GitHelper.RadiceRepo(lavoro);
            bool areaNonVuota = false;
            try { areaNonVuota = Directory.EnumerateFileSystemEntries(lavoro).Any(); }
            catch (Exception ex)
            {
                return new EsitoSync { Ok = false, Messaggio = "Non riesco a controllare l'area di lavoro: " + ex.Message, PercorsoLavoro = lavoro };
            }
            if (string.IsNullOrWhiteSpace(radiceRepo) && areaNonVuota)
                return new EsitoSync
                {
                    Ok = false,
                    Messaggio = "L'area di lavoro contiene file ma non un repository Git. Non la sovrascrivo: ripristina o salva i file prima di reimportare.",
                    PercorsoLavoro = lavoro
                };

            if (!string.IsNullOrWhiteSpace(radiceRepo))
            {
                var lavoroFull = Path.GetFullPath(lavoro).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var repoFull = Path.GetFullPath(radiceRepo).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (!string.Equals(lavoroFull, repoFull, StringComparison.OrdinalIgnoreCase))
                    return new EsitoSync
                    {
                        Ok = false,
                        Messaggio = "L'area di lavoro è dentro un repository esterno; non sovrascrivo i suoi file durante l'importazione.",
                        PercorsoLavoro = lavoro
                    };

                var modificheLocali = GitHelper.EseguiTesto(lavoro, "status --porcelain --untracked-files=normal");
                if (!string.IsNullOrWhiteSpace(modificheLocali))
                    return new EsitoSync
                    {
                        Ok = false,
                        Messaggio = "L'area di lavoro contiene modifiche locali. Esportale o ripristinale prima di reimportare la produzione.",
                        PercorsoLavoro = lavoro
                    };
            }
        }

        Directory.CreateDirectory(RadiceAreaLavoro());

        progress?.Report((2, "Preparazione area di lavoro…"));
        var piano = CalcolaPianoCopia(prodDir, percorsoProduzioneSlnOCartella);
        var radiceLavoro = RadiceAreaLavoro();
        var lavoroEffettivo = lavoro;
        var fileCopiati = 0;

        if (piano != null
            && !string.IsNullOrWhiteSpace(piano.CommonRoot)
            && !string.IsNullOrWhiteSpace(piano.RelProduzione))
        {
            lavoroEffettivo = Path.Combine(radiceLavoro, piano.RelProduzione);
            Directory.CreateDirectory(lavoroEffettivo);

            // 1) Copia cartella solution/produzione
            var esitoProd = await MirrorAsync(
                    prodDir, lavoroEffettivo, escludiCmaiDestinazione: false, progress, ct)
                .ConfigureAwait(false);
            if (!esitoProd.Ok)
                return esitoProd;
            fileCopiati += esitoProd.FileCopiati;

            // 2) Copia progetti di riferimento fuori dalla cartella solution
            foreach (var relExt in piano.RelEsterni)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(relExt))
                    continue;
                var srcExt = Path.Combine(piano.CommonRoot, relExt);
                var destExt = Path.Combine(radiceLavoro, relExt);
                if (!Directory.Exists(srcExt))
                    continue;
                if (ESottoAlbero(srcExt, prodDir))
                    continue;
                progress?.Report((8, "Copia riferimento: " + relExt));
                Directory.CreateDirectory(destExt);
                var esitoExt = await MirrorAsync(
                        srcExt, destExt, escludiCmaiDestinazione: false, progress, ct)
                    .ConfigureAwait(false);
                if (!esitoExt.Ok)
                    return esitoExt;
                fileCopiati += esitoExt.FileCopiati;
            }

            SalvaMappaExtRefs(piano);
        }
        else
        {
            Directory.CreateDirectory(lavoroEffettivo);
            var esito = await MirrorAsync(
                    prodDir, lavoroEffettivo, escludiCmaiDestinazione: false, progress, ct)
                .ConfigureAwait(false);
            if (!esito.Ok)
                return esito;
            fileCopiati = esito.FileCopiati;
            CancellaMappaExtRefs();
        }

        PreferenzeHostStore.SalvaProduzionePercorso(prodDir);
        PreferenzeHostStore.SalvaLavoroPercorso(lavoroEffettivo);
        PreferenzeHostStore.SalvaImportFingerprintUtc(DateTime.UtcNow.ToString("o"));

        var slnOrig = File.Exists(percorsoProduzioneSlnOCartella)
            ? Path.GetFileName(percorsoProduzioneSlnOCartella)
            : null;
        string? slnLavoro = null;
        if (!string.IsNullOrWhiteSpace(slnOrig))
        {
            var candidato = Path.Combine(lavoroEffettivo, slnOrig);
            if (File.Exists(candidato))
                slnLavoro = candidato;
        }
        slnLavoro ??= RisolviSlnInCartella(lavoroEffettivo);

        var git = GitLavoroBranch.Assicura(lavoroEffettivo);
        if (!git.Ok)
            return new EsitoSync
            {
                Ok = false,
                Messaggio = "Area di lavoro non pronta perché Git non ha creato un ripristino affidabile: " + git.Messaggio,
                PercorsoLavoro = lavoroEffettivo,
                PercorsoSoluzioneLavoro = slnLavoro ?? lavoroEffettivo,
                FileCopiati = fileCopiati
            };

        var nExt = piano?.RelEsterni.Count ?? 0;
        var msg = "Area di lavoro pronta (" + fileCopiati + " file"
                  + (nExt > 0 ? ", " + nExt + " progetti di riferimento" : "")
                  + ").";
        if (!git.Saltato)
            msg += git.Ok
                ? " Git: " + (git.Messaggio ?? git.Branch)
                : " Git (avviso): " + git.Messaggio;
        if (!git.Saltato && !git.Ok)
            AppLogger.Warn("Git area lavoro: " + git.Messaggio);
        else if (git.Ok)
            AppLogger.Info("Git area lavoro: " + git.Messaggio);

        return new EsitoSync
        {
            Ok = true,
            Messaggio = msg,
            PercorsoLavoro = lavoroEffettivo,
            PercorsoSoluzioneLavoro = slnLavoro ?? lavoroEffettivo,
            FileCopiati = fileCopiati
        };
    }

    public static async Task<EsitoSync> EsportaVersoProduzioneAsync(
        IProgress<(int Percent, string Msg)>? progress,
        CancellationToken ct)
    {
        var prodDir = PreferenzeHostStore.CaricaProduzionePercorso();
        var lavoro = PreferenzeHostStore.CaricaLavoroPercorso();
        if (string.IsNullOrWhiteSpace(prodDir) || !Directory.Exists(prodDir))
            return new EsitoSync { Ok = false, Messaggio = "Cartella di produzione non impostata o assente." };
        if (string.IsNullOrWhiteSpace(lavoro) || !Directory.Exists(lavoro))
            return new EsitoSync { Ok = false, Messaggio = "Area di lavoro non trovata. Apri di nuovo la soluzione di produzione." };

        if (ProduzioneModificataDopoImport(prodDir))
        {
            // Il caller UI chiede conferma; qui flag via messaggio speciale.
            return new EsitoSync
            {
                Ok = false,
                Messaggio = "CONFERMA_CONFLITTO",
                PercorsoLavoro = lavoro
            };
        }

        progress?.Report((2, "Esportazione verso produzione…"));
        return await EsportaInternoAsync(lavoro, prodDir, progress, ct).ConfigureAwait(false);
    }

    /// <summary>Seconda chiamata dopo conferma conflitto utente.</summary>
    public static async Task<EsitoSync> EsportaForzaAsync(
        IProgress<(int Percent, string Msg)>? progress,
        CancellationToken ct)
    {
        var prodDir = PreferenzeHostStore.CaricaProduzionePercorso();
        var lavoro = PreferenzeHostStore.CaricaLavoroPercorso();
        if (string.IsNullOrWhiteSpace(prodDir) || string.IsNullOrWhiteSpace(lavoro))
            return new EsitoSync { Ok = false, Messaggio = "Percorsi produzione/lavoro mancanti." };

        progress?.Report((2, "Esportazione (forzata) verso produzione…"));
        return await EsportaInternoAsync(lavoro, prodDir, progress, ct).ConfigureAwait(false);
    }

    /// <summary>Esporta produzione + eventuali progetti di riferimento esterni (mappa).</summary>
    static async Task<EsitoSync> EsportaInternoAsync(
        string lavoro,
        string prodDir,
        IProgress<(int Percent, string Msg)>? progress,
        CancellationToken ct)
    {
        var fileTot = 0;
        var esito = await MirrorAsync(lavoro, prodDir, escludiCmaiDestinazione: true, progress, ct)
            .ConfigureAwait(false);
        if (!esito.Ok)
            return esito;
        fileTot += esito.FileCopiati;

        var mappa = CaricaMappaExtRefs();
        if (mappa != null
            && !string.IsNullOrWhiteSpace(mappa.CommonRoot)
            && mappa.RelEsterni.Count > 0)
        {
            var radiceLavoro = RadiceAreaLavoro();
            foreach (var relExt in mappa.RelEsterni)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(relExt))
                    continue;
                var srcExt = Path.Combine(radiceLavoro, relExt);
                var destExt = Path.Combine(mappa.CommonRoot, relExt);
                if (!Directory.Exists(srcExt))
                    continue;
                progress?.Report((70, "Esporto riferimento: " + relExt));
                Directory.CreateDirectory(destExt);
                var esitoExt = await MirrorAsync(
                        srcExt, destExt, escludiCmaiDestinazione: true, progress, ct)
                    .ConfigureAwait(false);
                if (!esitoExt.Ok)
                    return esitoExt;
                fileTot += esitoExt.FileCopiati;
            }
        }

        PreferenzeHostStore.SalvaImportFingerprintUtc(DateTime.UtcNow.ToString("o"));
        return new EsitoSync
        {
            Ok = true,
            Messaggio = "Esportazione completata (" + fileTot + " file).",
            PercorsoLavoro = lavoro,
            FileCopiati = fileTot
        };
    }

    /// <summary>Anteprima Esporta: file che differiscono (o esistono solo in lavoro) verso produzione.</summary>
    public sealed class AnteprimaEsporta
    {
        public bool Ok { get; set; }
        public string Messaggio { get; set; } = "";
        public int FileDaCopiare { get; set; }
        public int FileIdentici { get; set; }
        public List<string> RelativiCampione { get; set; } = new List<string>();
    }

    public static AnteprimaEsporta CalcolaAnteprimaEsporta(int maxCampione = 40)
    {
        var prodDir = PreferenzeHostStore.CaricaProduzionePercorso();
        var lavoro = PreferenzeHostStore.CaricaLavoroPercorso();
        if (string.IsNullOrWhiteSpace(prodDir) || !Directory.Exists(prodDir))
            return new AnteprimaEsporta { Ok = false, Messaggio = "Cartella di produzione non impostata o assente." };
        if (string.IsNullOrWhiteSpace(lavoro) || !Directory.Exists(lavoro))
            return new AnteprimaEsporta { Ok = false, Messaggio = "Area di lavoro non trovata." };

        var daCopiare = 0;
        var identici = 0;
        var campione = new List<string>();
        try
        {
            foreach (var src in EnumeraFileSorgente(lavoro))
            {
                var rel = Path.GetRelativePath(lavoro, src);
                if (RelIniziaConCmai(rel))
                    continue;
                var dest = Path.Combine(prodDir, rel);
                var diverso = !File.Exists(dest) || FileDiverso(src, dest);
                if (diverso)
                {
                    daCopiare++;
                    if (campione.Count < Math.Max(1, maxCampione))
                        campione.Add(rel.Replace('\\', '/'));
                }
                else
                {
                    identici++;
                }
            }
        }
        catch (Exception ex)
        {
            return new AnteprimaEsporta { Ok = false, Messaggio = "Anteprima: " + ex.Message };
        }

        return new AnteprimaEsporta
        {
            Ok = true,
            FileDaCopiare = daCopiare,
            FileIdentici = identici,
            RelativiCampione = campione,
            Messaggio = daCopiare == 0
                ? "Nessuna differenza: produzione già allineata all’area di lavoro."
                : daCopiare + " file da esportare (produzione verrebbe aggiornata)."
        };
    }

    static bool PercorsiSiSovrappongono(string a, string b)
    {
        string Normale(string p)
        {
            return Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        try
        {
            var sinistra = Normale(a);
            var destra = Normale(b);
            if (string.Equals(sinistra, destra, StringComparison.OrdinalIgnoreCase))
                return true;
            var sep = Path.DirectorySeparatorChar.ToString();
            if (destra.StartsWith(sinistra + sep, StringComparison.OrdinalIgnoreCase))
                return true;
            if (sinistra.StartsWith(destra + sep, StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }
        catch
        {
            return true;
        }
    }

    static bool FileDiverso(string a, string b)
    {
        try
        {
            var ia = new FileInfo(a);
            var ib = new FileInfo(b);
            if (ia.Length != ib.Length)
                return true;
            if (Math.Abs((ia.LastWriteTimeUtc - ib.LastWriteTimeUtc).TotalSeconds) > 2)
                return true;
            // Stessa lunghezza e timestamp ≈ uguale: considera identico (evita hash costoso su mirror).
            return false;
        }
        catch
        {
            return true;
        }
    }

    public static bool ProduzioneModificataDopoImport(string prodDir)
    {
        var fp = PreferenzeHostStore.CaricaImportFingerprintUtc();
        if (string.IsNullOrWhiteSpace(fp) || !DateTime.TryParse(fp, null,
                System.Globalization.DateTimeStyles.RoundtripKind, out var importUtc))
            return false;
        try
        {
            foreach (var f in EnumeraFileSorgente(prodDir))
            {
                if (File.GetLastWriteTimeUtc(f) > importUtc.AddSeconds(2))
                    return true;
            }
        }
        catch
        {
            return false;
        }
        return false;
    }

    /// <summary>
    /// Piano di copia: radice comune + relative path produzione e progetti fuori cartella solution.
    /// Null se non servono riferimenti esterni (copia semplice).
    /// </summary>
    sealed class PianoCopia
    {
        public string CommonRoot { get; set; } = "";
        public string RelProduzione { get; set; } = "";
        public List<string> RelEsterni { get; set; } = new();
    }

    static PianoCopia? CalcolaPianoCopia(string prodDir, string percorsoProduzione)
    {
        try
        {
            prodDir = Path.GetFullPath(prodDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            string? sln = null;
            if (!string.IsNullOrWhiteSpace(percorsoProduzione)
                && File.Exists(percorsoProduzione))
            {
                var ext = Path.GetExtension(percorsoProduzione);
                if (ext.Equals(".sln", StringComparison.OrdinalIgnoreCase)
                    || ext.Equals(".slnx", StringComparison.OrdinalIgnoreCase))
                    sln = Path.GetFullPath(percorsoProduzione);
            }
            sln ??= RisolviSlnInCartella(prodDir);
            if (string.IsNullOrWhiteSpace(sln) || !File.Exists(sln))
                return null;

            var info = SolutionExplorerService.LoadSolution(sln);
            var dirsComuni = new List<string> { prodDir };
            var esterniAbs = new List<string>();

            foreach (var proj in info.ProjectPaths)
            {
                if (string.IsNullOrWhiteSpace(proj) || !File.Exists(proj))
                    continue;
                string pdir;
                try
                {
                    pdir = Path.GetDirectoryName(Path.GetFullPath(proj)) ?? "";
                    pdir = pdir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                }
                catch
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(pdir))
                    continue;
                if (ESottoAlbero(pdir, prodDir))
                    continue;

                esterniAbs.Add(pdir);
                dirsComuni.Add(pdir);
            }

            if (esterniAbs.Count == 0)
                return null;

            var common = TrovaRadiceComune(dirsComuni);
            if (string.IsNullOrWhiteSpace(common))
                return null;

            string relProd;
            try { relProd = Path.GetRelativePath(common, prodDir); }
            catch { return null; }
            if (string.IsNullOrWhiteSpace(relProd)
                || relProd == "."
                || relProd.StartsWith("..", StringComparison.Ordinal))
                return null;

            var relEsterni = new List<string>();
            var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var abs in esterniAbs)
            {
                string rel;
                try { rel = Path.GetRelativePath(common, abs); }
                catch { continue; }
                if (string.IsNullOrWhiteSpace(rel)
                    || rel == "."
                    || rel.StartsWith("..", StringComparison.Ordinal))
                    continue;
                if (!visti.Add(rel))
                    continue;
                relEsterni.Add(rel);
            }

            if (relEsterni.Count == 0)
                return null;

            relEsterni.Sort(StringComparer.OrdinalIgnoreCase);
            return new PianoCopia
            {
                CommonRoot = common,
                RelProduzione = relProd,
                RelEsterni = relEsterni
            };
        }
        catch (Exception ex)
        {
            AppLogger.Warn("CalcolaPianoCopia: " + ex.Message);
            return null;
        }
    }

    /// <summary>Radice comune di più cartelle; null se troppo alta (solo drive) o incoerente.</summary>
    static string? TrovaRadiceComune(IReadOnlyList<string> dirs)
    {
        if (dirs == null || dirs.Count == 0)
            return null;

        List<string[]> parti = new();
        foreach (var d in dirs)
        {
            string full;
            try
            {
                full = Path.GetFullPath(d)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                continue;
            }
            var pezzi = full.Split(
                new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                StringSplitOptions.RemoveEmptyEntries);
            if (pezzi.Length == 0)
                continue;
            parti.Add(pezzi);
        }

        if (parti.Count == 0)
            return null;

        var primo = parti[0];
        var n = primo.Length;
        for (var i = 1; i < parti.Count; i++)
        {
            var p = parti[i];
            var m = Math.Min(n, p.Length);
            var k = 0;
            while (k < m && string.Equals(primo[k], p[k], StringComparison.OrdinalIgnoreCase))
                k++;
            n = k;
            if (n <= 1)
                return null;
        }

        // n <= 1 → solo lettera drive (es. D:) — troppo alto per la copia area lavoro.
        if (n <= 1)
            return null;

        return string.Join(Path.DirectorySeparatorChar.ToString(), primo.Take(n));
    }

    static bool ESottoAlbero(string path, string radice)
    {
        try
        {
            var a = Path.GetFullPath(path)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var b = Path.GetFullPath(radice)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
                return true;
            var sep = Path.DirectorySeparatorChar.ToString();
            return a.StartsWith(b + sep, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    static string PercorsoFileMappaExtRefs()
    {
        var radice = RadiceAreaLavoro();
        if (string.IsNullOrWhiteSpace(radice))
            return "";
        return Path.Combine(radice, ".cmai-host", "ext_refs_mappa.txt");
    }

    static void SalvaMappaExtRefs(PianoCopia piano)
    {
        var path = PercorsoFileMappaExtRefs();
        if (string.IsNullOrWhiteSpace(path) || piano == null)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var linee = new List<string>
            {
                "CommonRoot=" + piano.CommonRoot,
                "RelProduzione=" + piano.RelProduzione
            };
            foreach (var r in piano.RelEsterni)
            {
                if (!string.IsNullOrWhiteSpace(r))
                    linee.Add("RelEsterno=" + r);
            }
            File.WriteAllLines(path, linee);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("SalvaMappaExtRefs: " + ex.Message);
        }
    }

    static void CancellaMappaExtRefs()
    {
        var path = PercorsoFileMappaExtRefs();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;
        try { File.Delete(path); }
        catch { /* ignore */ }
    }

    static PianoCopia? CaricaMappaExtRefs()
    {
        var path = PercorsoFileMappaExtRefs();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;
        try
        {
            var piano = new PianoCopia();
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = (raw ?? "").Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                    continue;
                var eq = line.IndexOf('=');
                if (eq <= 0)
                    continue;
                var chiave = line.Substring(0, eq).Trim();
                var valore = line.Substring(eq + 1).Trim();
                if (chiave.Equals("CommonRoot", StringComparison.OrdinalIgnoreCase))
                    piano.CommonRoot = valore;
                else if (chiave.Equals("RelProduzione", StringComparison.OrdinalIgnoreCase))
                    piano.RelProduzione = valore;
                else if (chiave.Equals("RelEsterno", StringComparison.OrdinalIgnoreCase)
                         && !string.IsNullOrWhiteSpace(valore))
                    piano.RelEsterni.Add(valore);
            }

            if (string.IsNullOrWhiteSpace(piano.CommonRoot)
                || string.IsNullOrWhiteSpace(piano.RelProduzione))
                return null;
            return piano;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<EsitoSync> MirrorAsync(
        string sorgente,
        string destinazione,
        bool escludiCmaiDestinazione,
        IProgress<(int Percent, string Msg)>? progress,
        CancellationToken ct)
    {
        List<string> files;
        try
        {
            files = EnumeraFileSorgente(sorgente).ToList();
        }
        catch (Exception ex)
        {
            return new EsitoSync { Ok = false, Messaggio = "Lettura sorgente: " + ex.Message };
        }

        var totale = Math.Max(1, files.Count);
        var copiati = 0;
        await Task.Run(() =>
        {
            for (var i = 0; i < files.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var src = files[i];
                var rel = Path.GetRelativePath(sorgente, src);
                if (escludiCmaiDestinazione && RelIniziaConCmai(rel))
                    continue;
                var dest = Path.Combine(destinazione, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(src, dest, overwrite: true);
                copiati++;
                if (i % 8 == 0 || i == files.Count - 1)
                {
                    var pct = (int)Math.Round(5 + (90.0 * (i + 1) / totale));
                    progress?.Report((pct, "Copia: " + rel));
                }
            }
        }, ct).ConfigureAwait(false);

        progress?.Report((100, "Completato."));
        return new EsitoSync { Ok = true, FileCopiati = copiati, Messaggio = "Ok" };
    }

    private static bool RelIniziaConCmai(string rel)
    {
        var n = rel.Replace('/', '\\');
        return n.StartsWith(".cmai\\", StringComparison.OrdinalIgnoreCase)
               || string.Equals(n, ".cmai", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> EnumeraFileSorgente(string root)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            string[] sub;
            try { sub = Directory.GetDirectories(dir); }
            catch { continue; }
            foreach (var d in sub)
            {
                var name = Path.GetFileName(d);
                if (CartelleEscluse.Contains(name ?? ""))
                    continue;
                stack.Push(d);
            }
            string[] files;
            try { files = Directory.GetFiles(dir); }
            catch { continue; }
            foreach (var f in files)
            {
                if (f.EndsWith(".user", StringComparison.OrdinalIgnoreCase))
                    continue;
                yield return f;
            }
        }
    }
}
