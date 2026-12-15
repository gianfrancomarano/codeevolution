using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// Copertura file nel contesto e lettura sorgenti robusta.

namespace CodeMasterAI.Helper
{
    // ------------------------------------------------------------------ copertura

    public enum EsitoCopertura
    {
        Incluso,
        Parziale,          // incluso a parti, ma almeno una parte non è stata valutata
        NonLetto,          // errore di I/O o di decodifica
        Binario,
        Sensibile,         // escluso per policy (segreti)
        CartellaIgnorata,  // cartella saltata dall'enumerazione
        ErroreServizio     // il modello non ha risposto per quel blocco
    }

    public sealed class VoceCopertura
    {
        public string Percorso = "";
        public EsitoCopertura Esito;
        public string Dettaglio = "";
        public int Caratteri;
    }

    /// <summary>Registro thread-safe di ciò che è stato (o non è stato) valutato.</summary>
    public sealed class RegistroCopertura
    {
        private readonly object _sync = new object();
        private readonly List<VoceCopertura> _voci = new List<VoceCopertura>();

        public void Registra(string percorso, EsitoCopertura esito, string dettaglio = "", int caratteri = 0)
        {
            lock (_sync)
            {
                _voci.Add(new VoceCopertura
                {
                    Percorso = percorso ?? "",
                    Esito = esito,
                    Dettaglio = dettaglio ?? "",
                    Caratteri = caratteri
                });
            }
        }

        /// <summary>Declassa a errore un file già registrato come incluso (es. blocco fallito).</summary>
        public void Declassa(string percorso, EsitoCopertura nuovo, string dettaglio)
        {
            lock (_sync)
            {
                foreach (var v in _voci)
                {
                    if (string.Equals(v.Percorso, percorso, StringComparison.OrdinalIgnoreCase)
                        && v.Esito == EsitoCopertura.Incluso)
                    {
                        v.Esito = nuovo;
                        v.Dettaglio = dettaglio ?? "";
                    }
                }
            }
        }

        public int Inclusi
        {
            get { lock (_sync) return _voci.Count(v => v.Esito == EsitoCopertura.Incluso); }
        }

        public int NonValutati
        {
            get { lock (_sync) return NonValutatiElenco().Count; }
        }

        public bool Completa { get { return NonValutati == 0; } }

        /// <summary>
        /// Non valutati da mostrare in chat/pack: esclude <see cref="EsitoCopertura.CartellaIgnorata"/>
        /// (OLD/Appoggio/BUTTA restano saltate in FS, senza rumore in inventario).
        /// </summary>
        public List<VoceCopertura> NonValutatiElenco()
        {
            lock (_sync)
            {
                return _voci
                    .Where(v => v.Esito != EsitoCopertura.Incluso
                                && v.Esito != EsitoCopertura.CartellaIgnorata)
                    .ToList();
            }
        }

        /// <summary>Testo per l'utente (UI/log/chat). Senza cartelle da elenco ignora.</summary>
        public string Riepilogo(int maxElencati = 60)
        {
            var nv = NonValutatiElenco();
            var sb = new StringBuilder();
            sb.AppendLine("Copertura: " + Inclusi + " file valutati, " + nv.Count + " non valutati.");
            foreach (var v in nv.Take(maxElencati))
                sb.AppendLine("  - " + v.Percorso + " [" + v.Esito + "] " + v.Dettaglio);
            if (nv.Count > maxElencati)
                sb.AppendLine("  … e altri " + (nv.Count - maxElencati) + " (vedi log).");
            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// Blocco da aggiungere al contesto: il modello sa cosa NON ha visto e deve dirlo.
        /// Compatto quando la copertura è completa. Niente CartellaIgnorata.
        /// </summary>
        public string BloccoPerModello(int maxElencati = 60)
        {
            var nv = NonValutatiElenco();
            var sb = new StringBuilder();
            sb.AppendLine("File sorgente inclusi integralmente nel contesto: " + Inclusi + ".");
            if (nv.Count == 0)
            {
                sb.AppendLine("Nessun file escluso o illeggibile.");
                return sb.ToString().TrimEnd();
            }
            sb.AppendLine("File NON valutati: " + nv.Count + ".");
            foreach (var v in nv.Take(maxElencati))
                sb.AppendLine("- " + v.Percorso + " (" + v.Esito + (v.Dettaglio.Length > 0 ? ": " + v.Dettaglio : "") + ")");
            if (nv.Count > maxElencati)
                sb.AppendLine("- … altri " + (nv.Count - maxElencati) + " file non valutati.");
            sb.AppendLine("Istruzione: dichiara nella risposta cosa non hai potuto esaminare; "
                          + "non trarre conclusioni sui file elencati qui.");
            return sb.ToString().TrimEnd();
        }
    }

    // ------------------------------------------------------------------ lettura robusta

    public sealed class TestoFile
    {
        public string Testo = "";
        public Encoding Codifica = new UTF8Encoding(false);
        public bool HaBom;
    }

    /// <summary>
    /// Lettura che non perde file né caratteri: condivisione ReadWrite|Delete (file aperti in VS),
    /// riconoscimento BOM, UTF-8 rigoroso e ripiego su Windows-1252 per i file ANSI (frequenti nei
    /// progetti VB/C# storici). Ogni fallimento viene registrato e loggato, mai ingoiato.
    /// </summary>
    public static class LettoreSorgenti
    {
        private static readonly UTF8Encoding Utf8Rigoroso = new UTF8Encoding(false, true);

        public static TestoFile? Leggi(string percorso, RegistroCopertura? registro)
        {
            byte[] bytes;
            try
            {
                using (var fs = new FileStream(percorso, FileMode.Open, FileAccess.Read,
                           FileShare.ReadWrite | FileShare.Delete))
                using (var ms = new MemoryStream())
                {
                    fs.CopyTo(ms);
                    bytes = ms.ToArray();
                }
            }
            catch (Exception ex)
            {
                var motivo = ex.GetType().Name + ": " + ex.Message;
                AppLogger.Warn("Lettura fallita " + percorso + " | " + motivo);
                if (registro != null)
                    registro.Registra(percorso, EsitoCopertura.NonLetto, motivo);
                return null;
            }

            if (ContieneNul(bytes))
            {
                if (registro != null)
                    registro.Registra(percorso, EsitoCopertura.Binario, "contiene byte NUL");
                return null;
            }

            var t = Decodifica(bytes);
            if (registro != null)
                registro.Registra(percorso, EsitoCopertura.Incluso, t.Codifica.WebName, t.Testo.Length);
            return t;
        }

        /// <summary>Solo decodifica (nessuna registrazione).</summary>
        public static TestoFile Decodifica(byte[] b)
        {
            var r = new TestoFile();
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF)
            {
                r.Codifica = new UTF8Encoding(true);
                r.HaBom = true;
                r.Testo = Encoding.UTF8.GetString(b, 3, b.Length - 3);
                return r;
            }
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE)
            {
                r.Codifica = new UnicodeEncoding(false, true);
                r.HaBom = true;
                r.Testo = Encoding.Unicode.GetString(b, 2, b.Length - 2);
                return r;
            }
            if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF)
            {
                r.Codifica = new UnicodeEncoding(true, true);
                r.HaBom = true;
                r.Testo = Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
                return r;
            }
            try
            {
                r.Testo = Utf8Rigoroso.GetString(b);
                r.Codifica = new UTF8Encoding(false);
            }
            catch (DecoderFallbackException)
            {
                var ansi = Encoding.GetEncoding(1252);
                r.Testo = ansi.GetString(b);
                r.Codifica = ansi;
            }
            return r;
        }

        /// <summary>Scrive mantenendo codifica e BOM originali (evita di corrompere i file ANSI).</summary>
        public static void Scrivi(string percorso, string testo, TestoFile? originale)
        {
            var enc = originale != null ? originale.Codifica : new UTF8Encoding(true);
            var corpo = enc.GetBytes(testo ?? "");
            var preambolo = originale != null && originale.HaBom ? enc.GetPreamble() : Array.Empty<byte>();
            using (var fs = new FileStream(percorso, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                if (preambolo.Length > 0)
                    fs.Write(preambolo, 0, preambolo.Length);
                fs.Write(corpo, 0, corpo.Length);
            }
        }

        private static bool ContieneNul(byte[] b)
        {
            var n = Math.Min(b.Length, 8000);
            // UTF-16 contiene NUL legittimi: se c'è un BOM UTF-16 non è binario.
            if (b.Length >= 2 && ((b[0] == 0xFF && b[1] == 0xFE) || (b[0] == 0xFE && b[1] == 0xFF)))
                return false;
            for (var i = 0; i < n; i++)
                if (b[i] == 0)
                    return true;
            return false;
        }
    }

    // ------------------------------------------------------------------ file testo

    public sealed class FileTesto
    {
        public string Percorso = "";
        public string Testo = "";
        public int RigaIniziale = 1;
        public int RigaFinale;
        public int Parte = 1;
        public int TotaleParti = 1;
        public bool EParziale { get { return TotaleParti > 1; } }
    }

    public static class FinestraContesto
    {
        /// <summary>Finestra del modello in token (preferenze AI / sessione).</summary>
        public static int TokenFinestra = 32768;
    }

    public static class PianificatoreAnalisi
    {
        public static string FormattaFile(FileTesto f)
        {
            var sb = new StringBuilder();
            sb.Append("### File: ").Append(f.Percorso);
            if (f.EParziale)
                sb.Append(" (parte ").Append(f.Parte).Append('/').Append(f.TotaleParti)
                  .Append(", righe ").Append(f.RigaIniziale).Append('-').Append(f.RigaFinale).Append(')');
            sb.Append('\n').Append("```\n").Append(f.Testo).Append("\n```\n\n");
            return sb.ToString();
        }
    }
}
