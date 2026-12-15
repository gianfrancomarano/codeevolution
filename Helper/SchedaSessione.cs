using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
// Memoria strutturata per-solution (.cmai-host): obiettivo, decisioni, vincoli, punti aperti, file.
// Iniettata in testa al contesto; aggiornata in background; editabile dall'utente.

namespace CodeMasterAI.Helper
{
    // ------------------------------------------------------------------ modello dati

    public sealed class SchedaSessione
    {
        public const int MaxCarObiettivo = 400;
        public const int MaxCarVoce = 200;
        public const int MaxDecisioni = 12;
        public const int MaxVincoli = 8;
        public const int MaxAperti = 8;
        public const int MaxFile = 10;

        public string Obiettivo { get; set; } = "";
        public List<string> Decisioni { get; set; } = new List<string>();
        public List<string> Vincoli { get; set; } = new List<string>();
        public List<string> PuntiAperti { get; set; } = new List<string>();
        public List<string> FileInLavoro { get; set; } = new List<string>();
        public DateTime AggiornataUtc { get; set; }

        [JsonIgnore]
        public bool Vuota
        {
            get
            {
                return string.IsNullOrWhiteSpace(Obiettivo)
                       && (Decisioni == null || Decisioni.Count == 0)
                       && (Vincoli == null || Vincoli.Count == 0)
                       && (PuntiAperti == null || PuntiAperti.Count == 0)
                       && (FileInLavoro == null || FileInLavoro.Count == 0);
            }
        }

        public SchedaSessione Clona()
        {
            return new SchedaSessione
            {
                Obiettivo = Obiettivo ?? "",
                Decisioni = new List<string>(Decisioni ?? new List<string>()),
                Vincoli = new List<string>(Vincoli ?? new List<string>()),
                PuntiAperti = new List<string>(PuntiAperti ?? new List<string>()),
                FileInLavoro = new List<string>(FileInLavoro ?? new List<string>()),
                AggiornataUtc = AggiornataUtc
            };
        }

        /// <summary>Trim, redazione segreti, deduplica, tetti di lunghezza e di numero voci.</summary>
        public void Normalizza()
        {
            Obiettivo = Pulisci(Obiettivo, MaxCarObiettivo);
            Decisioni = PulisciLista(Decisioni, MaxDecisioni, MaxCarVoce, tieniUltime: true);
            Vincoli = PulisciLista(Vincoli, MaxVincoli, MaxCarVoce, tieniUltime: true);
            PuntiAperti = PulisciLista(PuntiAperti, MaxAperti, MaxCarVoce, tieniUltime: true);
            FileInLavoro = PulisciLista(FileInLavoro, MaxFile, 260, tieniUltime: false);
        }

        private static string Pulisci(string? s, int max)
        {
            if (string.IsNullOrWhiteSpace(s))
                return "";
            var t = SecretRedactor.Redigi(s);
            t = t.Replace("\r", " ").Replace("\n", " ").Trim();
            while (t.Contains("  "))
                t = t.Replace("  ", " ");
            if (t.Length > max)
                t = t.Substring(0, max - 1).TrimEnd() + "…";
            return t;
        }

        private static List<string> PulisciLista(IEnumerable<string>? src, int maxVoci, int maxCar, bool tieniUltime)
        {
            var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var lista = new List<string>();
            if (src != null)
            {
                foreach (var v in src)
                {
                    var p = Pulisci(v, maxCar);
                    if (p.Length == 0 || !visti.Add(p))
                        continue;
                    lista.Add(p);
                }
            }
            if (lista.Count <= maxVoci)
                return lista;
            return tieniUltime
                ? lista.Skip(lista.Count - maxVoci).ToList()
                : lista.Take(maxVoci).ToList();
        }

        /// <summary>Blocco inviato al modello in testa al contesto. Vuoto se la scheda è vuota.</summary>
        public string BloccoPerModello()
        {
            if (Vuota)
                return "";
            var sb = new StringBuilder();
            sb.AppendLine("## Scheda di sessione (memoria del lavoro in corso)");
            sb.AppendLine("Fa fede insieme alla richiesta corrente. Non contraddire le decisioni senza dirlo "
                          + "esplicitamente. I messaggi brevi dell'utente (\"ok\", \"fallo\", \"e l'altro?\") "
                          + "riguardano l'ultimo argomento di questa scheda.");
            if (!string.IsNullOrWhiteSpace(Obiettivo))
                sb.AppendLine("Obiettivo: " + Obiettivo);
            Elenco(sb, "Decisioni prese", Decisioni);
            Elenco(sb, "Vincoli dell'utente", Vincoli);
            Elenco(sb, "Punti aperti", PuntiAperti);
            Elenco(sb, "File in lavoro", FileInLavoro);
            return sb.ToString().TrimEnd();
        }

        private static void Elenco(StringBuilder sb, string titolo, List<string>? voci)
        {
            if (voci == null || voci.Count == 0)
                return;
            sb.AppendLine(titolo + ":");
            foreach (var v in voci)
                sb.AppendLine("- " + v);
        }

        // ---- testo modificabile dall'utente (per una finestra di modifica) ----

        /// <summary>Markdown editabile: solo sezioni con contenuto (niente titoli vuoti).</summary>
        public string ToMarkdown()
        {
            if (Vuota)
                return "";
            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(Obiettivo))
            {
                sb.AppendLine("## Obiettivo");
                sb.AppendLine(Obiettivo.Trim());
            }
            SezioneSePiena(sb, "Decisioni", Decisioni);
            SezioneSePiena(sb, "Vincoli", Vincoli);
            SezioneSePiena(sb, "Punti aperti", PuntiAperti);
            SezioneSePiena(sb, "File in lavoro", FileInLavoro);
            return sb.ToString().TrimEnd();
        }

        private static void SezioneSePiena(StringBuilder sb, string titolo, List<string>? voci)
        {
            if (voci == null || voci.Count == 0)
                return;
            var conTesto = false;
            foreach (var v in voci)
            {
                if (!string.IsNullOrWhiteSpace(v))
                {
                    conTesto = true;
                    break;
                }
            }
            if (!conTesto)
                return;
            if (sb.Length > 0)
                sb.AppendLine();
            sb.AppendLine("## " + titolo);
            foreach (var v in voci)
            {
                if (string.IsNullOrWhiteSpace(v))
                    continue;
                sb.AppendLine("- " + v.Trim());
            }
        }

        public static SchedaSessione FromMarkdown(string? testo)
        {
            var s = new SchedaSessione();
            var corrente = "";
            var obiettivo = new StringBuilder();
            foreach (var riga0 in (testo ?? "").Replace("\r", "").Split('\n'))
            {
                var riga = riga0.TrimEnd();
                if (riga.StartsWith("## ", StringComparison.Ordinal))
                {
                    corrente = riga.Substring(3).Trim().ToLowerInvariant();
                    continue;
                }
                if (riga.Trim().Length == 0)
                    continue;
                var voce = riga.TrimStart();
                if (voce.StartsWith("- ", StringComparison.Ordinal))
                    voce = voce.Substring(2).Trim();
                switch (corrente)
                {
                    case "obiettivo":
                        if (obiettivo.Length > 0)
                            obiettivo.Append(' ');
                        obiettivo.Append(voce);
                        break;
                    case "decisioni":
                        s.Decisioni.Add(voce);
                        break;
                    case "vincoli":
                        s.Vincoli.Add(voce);
                        break;
                    case "punti aperti":
                        s.PuntiAperti.Add(voce);
                        break;
                    case "file in lavoro":
                        s.FileInLavoro.Add(voce);
                        break;
                }
            }
            s.Obiettivo = obiettivo.ToString();
            s.AggiornataUtc = DateTime.UtcNow;
            s.Normalizza();
            return s;
        }
    }

    // ------------------------------------------------------------------ persistenza

    /// <summary>Un file JSON per solution in <c>.cmai/scheda-sessione.json</c>.</summary>
    public static class SchedaSessioneStore
    {
        private static readonly JsonSerializerOptions Opzioni = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private static string? Percorso(SolutionInfo? info)
        {
            if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
                return null;
            try
            {
                var dir = SolutionManualStore.EnsureCmaiDir(info);
                return Path.Combine(dir, "scheda-sessione.json");
            }
            catch
            {
                return null;
            }
        }

        public static SchedaSessione Carica(SolutionInfo? info)
        {
            try
            {
                var p = Percorso(info);
                if (p == null || !File.Exists(p))
                    return new SchedaSessione();
                var s = JsonSerializer.Deserialize<SchedaSessione>(File.ReadAllText(p, Encoding.UTF8), Opzioni);
                if (s == null)
                    return new SchedaSessione();
                s.Normalizza();
                return s;
            }
            catch (Exception ex)
            {
                AppLogger.Warn("SchedaSessioneStore.Carica: " + ex.Message);
                return new SchedaSessione();
            }
        }

        public static void Salva(SolutionInfo? info, SchedaSessione scheda)
        {
            try
            {
                var p = Percorso(info);
                if (p == null)
                    return;
                var tmp = p + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(scheda, Opzioni), new UTF8Encoding(false));
                if (File.Exists(p))
                    File.Delete(p);
                File.Move(tmp, p);
            }
            catch (Exception ex)
            {
                AppLogger.Warn("SchedaSessioneStore.Salva: " + ex.Message);
            }
        }

        public static void Elimina(SolutionInfo? info)
        {
            try
            {
                var p = Percorso(info);
                if (p != null && File.Exists(p))
                    File.Delete(p);
            }
            catch (Exception ex)
            {
                AppLogger.Warn("SchedaSessioneStore.Elimina: " + ex.Message);
            }
        }
    }

    // ------------------------------------------------------------------ runtime

    /// <summary>
    /// Stato corrente della scheda + aggiornamento in background.
    /// Thread-safe. L'evento <see cref="Cambiata"/> può arrivare da un thread di background:
    /// la UI deve passare dal Dispatcher.
    /// </summary>
    public static class SchedaSessioneRuntime
    {
        /// <summary>Ogni quanti turni utili richiamare il modello per aggiornare la scheda.</summary>
        public const int AggiornaOgniNTurni = 2;

        private static readonly object Sync = new object();
        private static SchedaSessione _corrente = new SchedaSessione();
        private static int _turniDallAggiornamento;
        private static int _versione; // cambia a ogni modifica manuale/azzeramento

        /// <summary>Impostala da MainWindow: () =&gt; _invioInCorso. Evita di competere con la chat.</summary>
        public static Func<bool>? ChatOccupata { get; set; }

        public static event Action? Cambiata;

        public static void Carica(SolutionInfo? info)
        {
            var s = SchedaSessioneStore.Carica(info);
            lock (Sync)
            {
                _corrente = s;
                _turniDallAggiornamento = 0;
                _versione++;
            }
            Cambiata?.Invoke();
        }

        public static void Azzera(SolutionInfo? info)
        {
            lock (Sync)
            {
                _corrente = new SchedaSessione();
                _turniDallAggiornamento = 0;
                _versione++;
            }
            SchedaSessioneStore.Elimina(info);
            Cambiata?.Invoke();
        }

        /// <summary>Correzione manuale dell'utente (da finestra di modifica).</summary>
        public static void Imposta(SolutionInfo? info, SchedaSessione scheda)
        {
            scheda.Normalizza();
            scheda.AggiornataUtc = DateTime.UtcNow;
            lock (Sync)
            {
                _corrente = scheda.Clona();
                _versione++;
            }
            SchedaSessioneStore.Salva(info, scheda);
            Cambiata?.Invoke();
        }

        public static SchedaSessione Istantanea()
        {
            lock (Sync)
                return _corrente.Clona();
        }

        public static bool HaPuntiAperti()
        {
            lock (Sync)
                return _corrente.PuntiAperti != null && _corrente.PuntiAperti.Count > 0;
        }

        static string _ultimaPropostaAi = "";

        /// <summary>Ultima risposta AI utile (per ack «ok» sui punti aperti).</summary>
        public static void MemorizzaUltimaProposta(string? risposta)
        {
            var t = (risposta ?? "").Trim();
            if (t.Length < 40)
                return;
            if (t.StartsWith("Non c’è una modifica", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("## Problema con l'AI", StringComparison.OrdinalIgnoreCase))
                return;
            if (t.Length > 4000)
                t = t.Substring(0, 4000) + "…";
            lock (Sync)
                _ultimaPropostaAi = t;
        }

        public static string? PrendiUltimaProposta()
        {
            lock (Sync)
                return string.IsNullOrWhiteSpace(_ultimaPropostaAi) ? null : _ultimaPropostaAi;
        }

        /// <summary>Testo da anteporre al contesto inviato al modello.</summary>
        public static string Blocco()
        {
            lock (Sync)
                return _corrente.BloccoPerModello();
        }

        public static void RimuoviPuntoApertoSeMatch(SolutionInfo? info, string? testoUtente)
        {
            var t = (testoUtente ?? "").Trim();
            if (t.Length == 0)
                return;
            SchedaSessione copia;
            lock (Sync)
            {
                if (_corrente.PuntiAperti == null || _corrente.PuntiAperti.Count == 0)
                    return;
                var rimossi = _corrente.PuntiAperti
                    .Where(p => p.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0
                                || t.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0)
                    .ToList();
                if (rimossi.Count == 0
                    && (t.Equals("a", StringComparison.OrdinalIgnoreCase)
                        || t.Equals("b", StringComparison.OrdinalIgnoreCase)
                        || t.Equals("schema a", StringComparison.OrdinalIgnoreCase)
                        || t.Equals("schema b", StringComparison.OrdinalIgnoreCase)))
                {
                    rimossi = _corrente.PuntiAperti
                        .Where(p => p.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)
                        .Take(1)
                        .ToList();
                    if (rimossi.Count == 0 && _corrente.PuntiAperti.Count > 0)
                        rimossi.Add(_corrente.PuntiAperti[0]);
                }

                foreach (var r in rimossi)
                    _corrente.PuntiAperti.Remove(r);
                if (rimossi.Count > 0)
                {
                    _corrente.Decisioni.Add("Scelta utente: " + t);
                    _corrente.Normalizza();
                    _corrente.AggiornataUtc = DateTime.UtcNow;
                }

                copia = _corrente.Clona();
            }

            if (info != null)
                SchedaSessioneStore.Salva(info, copia);
            Cambiata?.Invoke();
        }

        /// <summary>Decisione certa e deterministica (es. patch applicata dopo conferma): niente chiamata al modello.</summary>
        public static void AggiungiDecisione(SolutionInfo? info, string testo)
            => AggiungiVoceLista(info, testo, (s, t) => s.Decisioni.Add(t));

        /// <summary>Sostituisce l’obiettivo (stato chat Obiettivo).</summary>
        public static void ImpostaObiettivo(SolutionInfo? info, string testo)
        {
            if (string.IsNullOrWhiteSpace(testo))
                return;
            SchedaSessione copia;
            lock (Sync)
            {
                _corrente.Obiettivo = testo.Trim();
                _corrente.Normalizza();
                _corrente.AggiornataUtc = DateTime.UtcNow;
                copia = _corrente.Clona();
            }
            SchedaSessioneStore.Salva(info, copia);
            Cambiata?.Invoke();
        }

        public static void AggiungiVincolo(SolutionInfo? info, string testo)
            => AggiungiVoceLista(info, testo, (s, t) => s.Vincoli.Add(t));

        public static void AggiungiPuntoAperto(SolutionInfo? info, string testo)
            => AggiungiVoceLista(info, testo, (s, t) => s.PuntiAperti.Add(t));

        public static void AggiungiFileInLavoro(SolutionInfo? info, string testo)
            => AggiungiVoceLista(info, testo, (s, t) =>
            {
                s.FileInLavoro ??= new List<string>();
                s.FileInLavoro.Insert(0, t);
            });

        /// <summary>Applica l’input chat allo stato scheda selezionato. Restituisce messaggio conferma.</summary>
        public static string? ApplicaDaStatoChat(SolutionInfo? info, StatoComunicazione stato, string testo)
        {
            if (info == null || string.IsNullOrWhiteSpace(testo) || !StatoComunicazioneHelper.EStatoScheda(stato))
                return null;
            var t = testo.Trim();
            switch (stato)
            {
                case StatoComunicazione.Obiettivo:
                    ImpostaObiettivo(info, t);
                    return "Obiettivo aggiornato nella sessione attiva.";
                case StatoComunicazione.Decisioni:
                    AggiungiDecisione(info, t);
                    return "Aggiunto a Decisioni.";
                case StatoComunicazione.Vincoli:
                    AggiungiVincolo(info, t);
                    return "Aggiunto a Vincoli.";
                case StatoComunicazione.PuntiAperti:
                    AggiungiPuntoAperto(info, t);
                    return "Aggiunto a Punti aperti.";
                case StatoComunicazione.FileInLavoro:
                    AggiungiFileInLavoro(info, t);
                    return "Aggiunto a File in lavoro.";
                default:
                    return null;
            }
        }

        private static void AggiungiVoceLista(
            SolutionInfo? info,
            string testo,
            Action<SchedaSessione, string> aggiungi)
        {
            if (string.IsNullOrWhiteSpace(testo))
                return;
            SchedaSessione copia;
            lock (Sync)
            {
                aggiungi(_corrente, testo.Trim());
                _corrente.Normalizza();
                _corrente.AggiornataUtc = DateTime.UtcNow;
                copia = _corrente.Clona();
            }
            SchedaSessioneStore.Salva(info, copia);
            Cambiata?.Invoke();
        }

        /// <summary>Estrae promesse «se fornisci… / nel prossimo passaggio…» → PuntiAperti (chiamare sotto lock).</summary>
        static void AggiungiPromesseDaRispostaLocked(string risposta)
        {
            if (string.IsNullOrWhiteSpace(risposta))
                return;

            var lower = risposta.ToLowerInvariant();
            // Pattern tipici IT: se fornisci / se mi dai / nel prossimo passaggio posso…
            var indizi = new[]
            {
                "se fornisci", "se mi dai", "se alleghi", "se mi fornisci",
                "nel prossimo passaggio", "al prossimo passo", "nel turno successivo",
                "posso redigere", "posso fare la tabella", "tabella elemento-per-elemento"
            };
            var hit = false;
            foreach (var i in indizi)
            {
                if (lower.Contains(i))
                {
                    hit = true;
                    break;
                }
            }

            if (!hit)
                return;

            // Snippet breve intorno alla prima occorrenza utile.
            var idx = -1;
            string? chiave = null;
            foreach (var i in indizi)
            {
                var p = lower.IndexOf(i, StringComparison.Ordinal);
                if (p < 0) continue;
                if (idx < 0 || p < idx)
                {
                    idx = p;
                    chiave = i;
                }
            }

            if (idx < 0 || chiave == null)
                return;

            var start = Math.Max(0, idx - 20);
            var len = Math.Min(risposta.Length - start, 180);
            var snippet = risposta.Substring(start, len).Replace("\r", " ").Replace("\n", " ").Trim();
            while (snippet.Contains("  "))
                snippet = snippet.Replace("  ", " ");
            if (snippet.Length > SchedaSessione.MaxCarVoce)
                snippet = snippet.Substring(0, SchedaSessione.MaxCarVoce - 1).TrimEnd() + "…";

            var voce = "Promessa: " + snippet;
            _corrente.PuntiAperti ??= new List<string>();
            if (_corrente.PuntiAperti.Any(x => string.Equals(x, voce, StringComparison.OrdinalIgnoreCase)))
                return;
            _corrente.PuntiAperti.Add(voce);
            _corrente.Normalizza();
            _corrente.AggiornataUtc = DateTime.UtcNow;
        }

        /// <summary>
        /// Da chiamare a fine turno riuscito. Non blocca: l'eventuale chiamata al modello parte in background.
        /// </summary>
        public static void RegistraTurno(
            SolutionInfo? info,
            string domanda,
            string risposta,
            IEnumerable<string>? fileFocus,
            bool forza,
            Action<string>? log)
        {
            if (info == null || string.IsNullOrWhiteSpace(domanda) || string.IsNullOrWhiteSpace(risposta))
                return;

            var file = (fileFocus ?? new List<string>())
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .Select(f => Relativo(info, f))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(SchedaSessione.MaxFile)
                .ToList();

            lock (Sync)
            {
                // I file del turno entrano subito, in modo deterministico, in testa all'elenco.
                if (file.Count > 0)
                {
                    var nuovi = new List<string>(file);
                    nuovi.AddRange(_corrente.FileInLavoro ?? new List<string>());
                    _corrente.FileInLavoro = nuovi;
                    _corrente.Normalizza();
                }

                // Debito tra turni: promesse tipo «se fornisci X farò Y».
                AggiungiPromesseDaRispostaLocked(risposta);
                _turniDallAggiornamento++;
                // Aggiornamento LLM della scheda sospeso (agente in rifacimento).
                _ = forza;
            }

            SchedaSessioneStore.Salva(info, Istantanea());
            Cambiata?.Invoke();
            log?.Invoke("Scheda di sessione: aggiornamento locale (senza modello).");
        }

        private static string Relativo(SolutionInfo info, string percorso)
        {
            try
            {
                var full = Path.GetFullPath(percorso);
                var radice = (info.SolutionDirectory ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (radice.Length > 0
                    && full.StartsWith(radice + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    return full.Substring(radice.Length + 1);
                return full;
            }
            catch
            {
                return percorso;
            }
        }
    }
}
