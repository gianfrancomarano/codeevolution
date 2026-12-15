using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace CodeMasterAI.Helper;

/// <summary>Conserva le copie di una patch e riprende i ripristini interrotti.</summary>
public static class GitPatchTransactionStore
{
    private const string CartellaTransazioni = "patch-transactions";
    private static readonly object Sync = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Descrive una correzione applicata e i file che coinvolge.</summary>
    public sealed class Dettagli
    {
        public string Id { get; init; } = "";
        public string Stato { get; init; } = "";
        public IReadOnlyList<string> File { get; init; } = Array.Empty<string>();
    }

    /// <summary>Descrive lo stato persistito e le copie della transazione.</summary>
    private sealed class Manifesto
    {
        public string Id { get; set; } = "";
        public string Radice { get; set; } = "";
        public string CommitGit { get; set; } = "";
        public string Stato { get; set; } = "Preparata";
        public List<FileTransazione> File { get; set; } = new();
    }

    /// <summary>Registra le impronte iniziali e attese per un file.</summary>
    private sealed class FileTransazione
    {
        public string Relativo { get; set; } = "";
        public bool EsistevaPrima { get; set; }
        public bool EsisteDopo { get; set; }
        public string HashPrima { get; set; } = "";
        public string HashDopo { get; set; } = "";
        public string PrimaFile { get; set; } = "";
        public string DopoFile { get; set; } = "";
    }

    /// <summary>Salva le copie iniziali e i byte attesi prima di iniziare una patch.</summary>
    public static bool CreaPreparata(
        string radiceSolution,
        string commitGit,
        IReadOnlyDictionary<string, byte[]?> originali,
        IReadOnlyDictionary<string, byte[]> modificati,
        out string id,
        out string errore)
    {
        id = "";
        errore = "";
        lock (Sync)
        {
            try
            {
                var root = Path.GetFullPath(radiceSolution);
                if (!Directory.Exists(root) || originali == null || originali.Count == 0)
                    throw new InvalidOperationException("La solution o l'elenco dei file non è valido.");

                id = Guid.NewGuid().ToString("N");
                var cartella = Cartella(root, id);
                Directory.CreateDirectory(Path.Combine(cartella, "prima"));
                Directory.CreateDirectory(Path.Combine(cartella, "dopo"));
                var manifesto = new Manifesto { Id = id, Radice = root, CommitGit = commitGit ?? "" };
                var indice = 0;
                foreach (var voce in originali)
                {
                    var relativo = Path.GetRelativePath(root, Path.GetFullPath(voce.Key));
                    var full = PercorsoFile(root, relativo);
                    var dopo = modificati[full];
                    var item = new FileTransazione
                    {
                        Relativo = relativo,
                        EsistevaPrima = voce.Value != null,
                        EsisteDopo = true,
                        HashDopo = Hash(dopo),
                        DopoFile = Path.Combine("dopo", indice.ToString("D4") + ".bin"),
                        PrimaFile = voce.Value == null ? "" : Path.Combine("prima", indice.ToString("D4") + ".bin"),
                        HashPrima = voce.Value == null ? "" : Hash(voce.Value)
                    };
                    if (voce.Value != null)
                        File.WriteAllBytes(Path.Combine(cartella, item.PrimaFile), voce.Value);
                    File.WriteAllBytes(Path.Combine(cartella, item.DopoFile), dopo);
                    manifesto.File.Add(item);
                    indice++;
                }
                Salva(cartella, manifesto);
                return true;
            }
            catch (Exception ex)
            {
                if (!string.IsNullOrWhiteSpace(id))
                    ProvaElimina(Cartella(radiceSolution, id));
                id = "";
                errore = ex.Message;
                return false;
            }
        }
    }

    /// <summary>Verifica i byte scritti prima di registrare l’esito della patch.</summary>
    public static bool Completa(string radiceSolution, string id, bool recuperoNecessario, out string errore)
    {
        errore = "";
        lock (Sync)
        {
            try
            {
                var (cartella, manifesto) = Carica(radiceSolution, id);
                foreach (var item in manifesto.File)
                {
                    var full = PercorsoFile(manifesto.Radice, item.Relativo);
                    var attuale = File.Exists(full) ? Hash(File.ReadAllBytes(full)) : null;
                    var coincidePrima = attuale == (item.EsistevaPrima ? item.HashPrima : null);
                    if (attuale != item.HashDopo && (!recuperoNecessario || !coincidePrima))
                        throw new IOException("Il file " + item.Relativo + " differisce dalla modifica preparata.");
                }
                manifesto.Stato = recuperoNecessario ? "Ripristino necessario" : "Applicata";
                Salva(cartella, manifesto);
                return true;
            }
            catch (Exception ex)
            {
                errore = ex.Message;
                return false;
            }
        }
    }

    /// <summary>Annulla o riprende un ripristino verificando le copie e lo stato dei file.</summary>
    public static (bool Ok, string Messaggio) Ripristina(string radiceSolution, string id)
    {
        lock (Sync)
        {
            Manifesto? manifesto = null;
            string cartella = "";
            var modificati = new List<(string Percorso, FileTransazione File, byte[]? Precedente)>();
            var copieDopo = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            var statoIniziale = "";
            try
            {
                (cartella, manifesto) = Carica(radiceSolution, id);
                if (manifesto.Stato == "Ripristinata")
                    return (true, "La correzione è già stata ripristinata.");
                if (manifesto.Stato != "Applicata" && manifesto.Stato != "Ripristino necessario"
                    && manifesto.Stato != "Test superato" && manifesto.Stato != "Ripristino incompleto"
                    && manifesto.Stato != "Ripristino in corso" && manifesto.Stato != "Preparata")
                    return (false, "Questa correzione non è in uno stato ripristinabile (stato: " + manifesto.Stato + ").");

                statoIniziale = manifesto.Stato;

                // Verifica tutti i file prima di toccarne uno: niente rollback parziale per conflitti noti.
                foreach (var item in manifesto.File)
                {
                    var full = PercorsoFile(manifesto.Radice, item.Relativo);
                    var esiste = File.Exists(full);
                    var hashCorrente = esiste ? Hash(File.ReadAllBytes(full)) : "";
                    var ePrima = esiste == item.EsistevaPrima
                                 && (!esiste || string.Equals(hashCorrente, item.HashPrima, StringComparison.OrdinalIgnoreCase));
                    var eDopo = esiste == item.EsisteDopo
                                && (!esiste || string.Equals(hashCorrente, item.HashDopo, StringComparison.OrdinalIgnoreCase));
                    if (!ePrima && !eDopo)
                        return (false, "Non ho ripristinato nulla: " + item.Relativo + " è cambiato dopo la correzione.");
                    if (eDopo && item.EsisteDopo)
                    {
                        var backupDopo = PercorsoBackup(cartella, item.DopoFile);
                        if (!File.Exists(backupDopo))
                            return (false, "Non ho ripristinato nulla: manca la copia di sicurezza per " + item.Relativo + ".");
                        var bytesDopo = File.ReadAllBytes(backupDopo);
                        if (!string.Equals(Hash(bytesDopo), item.HashDopo, StringComparison.OrdinalIgnoreCase))
                            return (false, "Non ho ripristinato nulla: la copia successiva di " + item.Relativo + " non è verificabile.");
                        copieDopo[full] = bytesDopo;
                    }
                }

                foreach (var item in manifesto.File.Where(x => x.EsistevaPrima))
                {
                    var backupPrima = PercorsoBackup(cartella, item.PrimaFile);
                    if (!File.Exists(backupPrima) || !string.Equals(Hash(File.ReadAllBytes(backupPrima)), item.HashPrima, StringComparison.OrdinalIgnoreCase))
                        return (false, "Non ho ripristinato nulla: la copia iniziale di " + item.Relativo + " non è verificabile.");
                }

                manifesto.Stato = "Ripristino in corso";
                Salva(cartella, manifesto);
                foreach (var item in manifesto.File)
                {
                    var full = PercorsoFile(manifesto.Radice, item.Relativo);
                    var hashAttuale = File.Exists(full) ? Hash(File.ReadAllBytes(full)) : null;
                    if (hashAttuale == (item.EsistevaPrima ? item.HashPrima : null))
                        continue;
                    if (hashAttuale != (item.EsisteDopo ? item.HashDopo : null))
                        throw new IOException("Il file " + item.Relativo + " è cambiato durante il ripristino.");

                    copieDopo.TryGetValue(full, out var precedente);
                    if (item.EsisteDopo && precedente == null)
                        throw new IOException("Manca la copia verificata del file " + item.Relativo + ".");
                    modificati.Add((full, item, precedente));
                    if (!item.EsistevaPrima)
                    {
                        File.Delete(full);
                        continue;
                    }

                    var prima = File.ReadAllBytes(PercorsoBackup(cartella, item.PrimaFile));
                    if (Hash(prima) != item.HashPrima)
                        throw new IOException("La copia iniziale di " + item.Relativo + " è cambiata.");
                    ScriviAtomico(full, prima);
                    if (!File.Exists(full) || !string.Equals(Hash(File.ReadAllBytes(full)), item.HashPrima, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Il file " + item.Relativo + " non coincide con la copia iniziale.");
                }

                manifesto.Stato = "Ripristinata";
                Salva(cartella, manifesto);
                return (true, "Correzione ripristinata per intero (" + manifesto.File.Count + " file). Le copie byte per byte sono state verificate.");
            }
            catch (Exception ex)
            {
                if (manifesto != null && modificati.Count > 0)
                {
                    var problemi = new List<string>();
                    for (var i = modificati.Count - 1; i >= 0; i--)
                    {
                        var (percorso, file, precedente) = modificati[i];
                        try
                        {
                            _ = PercorsoFile(manifesto.Radice, file.Relativo);
                            var hash = File.Exists(percorso) ? Hash(File.ReadAllBytes(percorso)) : null;
                            if (hash == (file.EsisteDopo ? file.HashDopo : null))
                                continue;
                            if (hash != (file.EsistevaPrima ? file.HashPrima : null))
                                throw new IOException("File modificato durante il ripristino.");
                            if (precedente == null)
                                File.Delete(percorso);
                            else
                                ScriviAtomico(percorso, precedente);
                        }
                        catch (Exception recupero) { problemi.Add(file.Relativo + ": " + recupero.Message); }
                    }
                    manifesto.Stato = problemi.Count == 0 ? statoIniziale : "Ripristino incompleto";
                    try { Salva(cartella, manifesto); }
                    catch (Exception salvataggio) { problemi.Add("stato transazione: " + salvataggio.Message); }
                    return problemi.Count == 0
                        ? (false, "Ripristino non completato; ho rimesso tutti i file allo stato precedente al tentativo. " + ex.Message)
                        : (false, "Ripristino incompleto. Copie di sicurezza conservate; file da controllare: " + string.Join("; ", problemi));
                }
                return (false, "Ripristino non completato: " + ex.Message);
            }
        }
    }

    /// <summary>Legge etichetta e file di una transazione per il pulsante nella chat.</summary>
    public static Dettagli? LeggiDettagli(string radiceSolution, string id)
    {
        try
        {
            var (_, manifesto) = Carica(radiceSolution, id);
            return new Dettagli
            {
                Id = manifesto.Id,
                Stato = manifesto.Stato,
                File = manifesto.File.Select(f => f.Relativo).ToList()
            };
        }
        catch { return null; }
    }

    /// <summary>Trova le transazioni da recuperare, anche se la chat non è stata salvata.</summary>
    public static IReadOnlyList<Dettagli> TrovaDaRecuperare(string root)
    {
        var risultato = new List<Dettagli>();
        lock (Sync)
        {
            var percorso = Path.Combine(root, ".cmai", CartellaTransazioni);
            if (!Directory.Exists(percorso))
                return risultato;

            foreach (var cartella in Directory.GetDirectories(percorso).OrderBy(p => Directory.GetCreationTimeUtc(p)))
            {
                var id = Path.GetFileName(cartella);
                try
                {
                    var (_, manifesto) = Carica(root, id);
                    var sospesa = manifesto.Stato is "Applicata" or "Ripristino necessario" or "Ripristino in corso" or "Ripristino incompleto";
                    if (manifesto.Stato == "Preparata")
                        sospesa = manifesto.File.Any(item => !CoincideConOriginale(root, item));
                    if (sospesa)
                        risultato.Add(new Dettagli { Id = id, Stato = manifesto.Stato, File = manifesto.File.Select(f => f.Relativo).ToList() });
                }
                catch (IOException) { /* Una singola transazione illeggibile non blocca la chat. */ }
                catch (UnauthorizedAccessException) { }
                catch (InvalidOperationException) { }
                catch (JsonException) { }
            }
        }
        return risultato;
    }

    /// <summary>Verifica se il file è rimasto nello stato precedente alla patch.</summary>
    private static bool CoincideConOriginale(string root, FileTransazione item)
    {
        var full = PercorsoFile(root, item.Relativo);
        var hash = File.Exists(full) ? Hash(File.ReadAllBytes(full)) : null;
        return hash == (item.EsistevaPrima ? item.HashPrima : null);
    }

    /// <summary>Registra che l'utente ha superato il test richiesto per questa correzione.</summary>
    public static bool SegnaTestSuperato(string radiceSolution, string id, out string errore)
    {
        errore = "";
        lock (Sync)
        {
            try
            {
                var (cartella, manifesto) = Carica(radiceSolution, id);
                if (manifesto.Stato != "Applicata")
                    throw new InvalidOperationException("La correzione non è in attesa del test.");
                manifesto.Stato = "Test superato";
                Salva(cartella, manifesto);
                return true;
            }
            catch (Exception ex)
            {
                errore = ex.Message;
                return false;
            }
        }
    }

    /// <summary>Rimuove solo una transazione preparata che non ha scritto file.</summary>
    public static bool EliminaPreparata(string radiceSolution, string id)
    {
        lock (Sync)
        {
            try
            {
                var (cartella, manifesto) = Carica(radiceSolution, id);
                if (manifesto.Stato != "Preparata" || !manifesto.File.All(item => CoincideConOriginale(manifesto.Radice, item)))
                    return false;
                ProvaElimina(cartella);
                return true;
            }
            catch { return false; }
        }
    }

    /// <summary>Carica il manifesto solo se appartiene alla solution e l'ID è valido.</summary>
    private static (string Cartella, Manifesto Manifesto) Carica(string root, string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length != 32 || id.Any(c => !Uri.IsHexDigit(c)))
            throw new InvalidOperationException("Identificativo transazione non valido.");
        var radice = Path.GetFullPath(root);
        var cartella = Cartella(radice, id);
        var path = Path.Combine(cartella, "transazione.json");
        if (!File.Exists(path))
            throw new FileNotFoundException("La transazione di ripristino non esiste più.");
        var manifesto = JsonSerializer.Deserialize<Manifesto>(File.ReadAllText(path))
                        ?? throw new InvalidDataException("Manifesto transazione non valido.");
        if (!string.Equals(Path.GetFullPath(manifesto.Radice), radice, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(manifesto.Id, id, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("La transazione non appartiene alla solution attiva.");
        foreach (var file in manifesto.File)
        {
            _ = PercorsoFile(radice, file.Relativo);
            if (!string.IsNullOrWhiteSpace(file.PrimaFile))
                _ = PercorsoBackup(cartella, file.PrimaFile);
            if (!string.IsNullOrWhiteSpace(file.DopoFile))
                _ = PercorsoBackup(cartella, file.DopoFile);
        }
        return (cartella, manifesto);
    }

    /// <summary>Sostituisce atomicamente il manifesto con la versione aggiornata.</summary>
    private static void Salva(string cartella, Manifesto manifesto)
    {
        Directory.CreateDirectory(cartella);
        var path = Path.Combine(cartella, "transazione.json");
        var json = JsonSerializer.SerializeToUtf8Bytes(manifesto, JsonOptions);
        ScriviAtomico(path, json);
    }

    /// <summary>Rimpiazza un file usando un temporaneo nella stessa cartella.</summary>
    private static void ScriviAtomico(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".cmai-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    /// <summary>Calcola un'impronta SHA-256 per rilevare modifiche successive dell'utente.</summary>
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    /// <summary>Costruisce il percorso privato della transazione sotto .cmai.</summary>
    private static string Cartella(string root, string id) =>
        Path.Combine(Path.GetFullPath(root), ".cmai", CartellaTransazioni, id);

    /// <summary>Risolve un percorso relativo e rifiuta qualsiasi uscita dalla solution.</summary>
    private static string PercorsoFile(string root, string relativo)
    {
        if (Path.IsPathRooted(relativo))
            throw new InvalidDataException("Il manifesto contiene un percorso assoluto.");
        var full = Path.GetFullPath(Path.Combine(root, relativo));
        if (!Dentro(root, full))
            throw new InvalidDataException("Il manifesto contiene un file fuori dalla solution.");
        VerificaNessunCollegamentoDirectory(root, full);
        return full;
    }

    /// <summary>Rifiuta collegamenti simbolici che potrebbero portare il ripristino fuori dalla solution.</summary>
    private static void VerificaNessunCollegamentoDirectory(string root, string full)
    {
        var relative = Path.GetRelativePath(root, full);
        var current = Path.GetFullPath(root);
        foreach (var part in relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if (!File.Exists(current) && !Directory.Exists(current))
                continue;
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Il percorso contiene un collegamento, ripristino bloccato per sicurezza.");
        }
    }

    /// <summary>Risolve una copia di sicurezza e impedisce riferimenti esterni alla cartella transazione.</summary>
    private static string PercorsoBackup(string cartella, string relativo)
    {
        if (string.IsNullOrWhiteSpace(relativo) || Path.IsPathRooted(relativo))
            throw new InvalidDataException("Percorso copia di sicurezza non valido.");
        var full = Path.GetFullPath(Path.Combine(cartella, relativo));
        var basePath = Path.GetFullPath(cartella).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                       + Path.DirectorySeparatorChar;
        if (!full.StartsWith(basePath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Copia di sicurezza fuori dalla cartella transazione.");
        return full;
    }

    /// <summary>Controlla che il percorso resti dentro la cartella radice.</summary>
    private static bool Dentro(string root, string file)
    {
        var basePath = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                       + Path.DirectorySeparatorChar;
        return file.StartsWith(basePath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Elimina una directory transazione durante la pulizia sicura.</summary>
    private static void ProvaElimina(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch { /* il manifesto resta recuperabile se il disco rifiuta la pulizia */ }
    }
}
