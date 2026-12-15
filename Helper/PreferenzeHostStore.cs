using System;
using AgentAiHelper.Profile;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

/// <summary>Dove aprire i sorgenti da tree/chat/ricerca.</summary>
public enum ApriSorgentiDestinazione
{
    /// <summary>Associazione Windows (app predefinita).</summary>
    Sistema = 0,
    /// <summary>Editor interno CodeMasterAI.</summary>
    EditorInterno = 1
}

/// <summary>IDE esterno per debug (CMAI orchestra, IDE esegue).</summary>
public enum AmbienteIde
{
    VisualStudio = 0,
    VisualStudioCode = 1
}

/// <summary>
/// Preferenze: apertura sorgenti sul DB host; modalità/regole di lavoro sulla solution (<c>.cmai</c>).
/// </summary>
public static class PreferenzeHostStore
{
    public const int ModalitaNonScelta = -1;

    public static bool EModalitaLavoroScelta()
    {
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return false;
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT modalita_lavoro_scelta FROM impostazioni WHERE id = 1;";
                var o = cmd.ExecuteScalar();
                if (o == null || o == DBNull.Value)
                    return false;
                return Convert.ToInt32(o) == 1;
            }
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Modalità di lavoro della solution aperta. Se non scelta: Analisi solo come fallback tecnico. La modalità salvata è limitata dalla licenza.</summary>
    public static ModalitaLavoro CaricaModalitaLavoro()
    {
        ModalitaLavoro grezza = ModalitaLavoro.Analisi;
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return HostLivelloOperativo.Clampa(ModalitaLavoro.Analisi);
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT modalita_lavoro, modalita_lavoro_scelta FROM impostazioni WHERE id = 1;";
                using (var r = cmd.ExecuteReader())
                {
                    if (!r.Read())
                        return HostLivelloOperativo.Clampa(ModalitaLavoro.Analisi);
                    var scelto = !r.IsDBNull(1) && Convert.ToInt32(r.GetValue(1)) == 1;
                    if (!scelto)
                        return HostLivelloOperativo.Clampa(ModalitaLavoro.Analisi);
                    if (r.IsDBNull(0))
                        return HostLivelloOperativo.Clampa(ModalitaLavoro.Analisi);
                    var v = Convert.ToInt32(r.GetValue(0));
                    if (v == ModalitaNonScelta)
                        grezza = ModalitaLavoro.Analisi;
                    else if (v == (int)ModalitaLavoro.Manutenzione)
                        grezza = ModalitaLavoro.Manutenzione;
                    else if (v == (int)ModalitaLavoro.Sviluppo)
                        grezza = ModalitaLavoro.Sviluppo;
                    else
                        grezza = ModalitaLavoro.Analisi;
                }
            }
        }
        catch
        {
            return HostLivelloOperativo.Clampa(ModalitaLavoro.Analisi);
        }

        var clampata = HostLivelloOperativo.Clampa(grezza);
        if (clampata != grezza && EModalitaLavoroScelta())
            SalvaModalitaLavoroInterno(clampata);
        return clampata;
    }

    public static void SalvaModalitaLavoro(ModalitaLavoro livello)
    {
        SalvaModalitaLavoroInterno(HostLivelloOperativo.Clampa(livello));
    }

    private static void SalvaModalitaLavoroInterno(ModalitaLavoro livello)
    {
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return;
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    @"UPDATE impostazioni SET modalita_lavoro = @a, modalita_lavoro_scelta = 1,
  aggiornato_utc = @u WHERE id = 1;";
                cmd.Parameters.AddWithValue("@a", (int)livello);
                cmd.Parameters.AddWithValue("@u", SolutionDatabase.UtcNow());
                cmd.ExecuteNonQuery();
            }
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>Compat AAH / transcript: mappa modalità → ChatOutputLevel.</summary>
    public static ChatOutputLevel CaricaLivelloOutputChat()
        => ModalitaLavoroPolicy.AahCompat(CaricaModalitaLavoro());

    public static bool ELivelloScelto() => EModalitaLavoroScelta();

    public static ApriSorgentiDestinazione CaricaApriSorgenti()
    {
        try
        {
            AppDatabase.EnsureInitialized();
            using (var conn = AppDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT apri_sorgenti FROM impostazioni WHERE id = 1;";
                var o = cmd.ExecuteScalar();
                if (o == null || o == DBNull.Value)
                    return ApriSorgentiDestinazione.Sistema;
                var v = Convert.ToInt32(o);
                if (v == (int)ApriSorgentiDestinazione.EditorInterno)
                    return ApriSorgentiDestinazione.EditorInterno;
                return ApriSorgentiDestinazione.Sistema;
            }
        }
        catch
        {
            return ApriSorgentiDestinazione.Sistema;
        }
    }

    public static void SalvaApriSorgenti(ApriSorgentiDestinazione mode)
    {
        try
        {
            AppDatabase.EnsureInitialized();
            using (var conn = AppDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    "UPDATE impostazioni SET apri_sorgenti = @a, aggiornato_utc = @u WHERE id = 1;";
                cmd.Parameters.AddWithValue("@a", (int)mode);
                cmd.Parameters.AddWithValue("@u", AppDatabase.UtcNow());
                cmd.ExecuteNonQuery();
            }
        }
        catch
        {
            // ignore
        }
    }

    public static AmbienteIde CaricaAmbienteIde()
    {
        try
        {
            AppDatabase.EnsureInitialized();
            using (var conn = AppDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT ambiente_ide FROM impostazioni WHERE id = 1;";
                var o = cmd.ExecuteScalar();
                if (o == null || o == DBNull.Value)
                    return AmbienteIde.VisualStudio;
                var v = Convert.ToInt32(o);
                if (v == (int)AmbienteIde.VisualStudioCode)
                    return AmbienteIde.VisualStudioCode;
                return AmbienteIde.VisualStudio;
            }
        }
        catch
        {
            return AmbienteIde.VisualStudio;
        }
    }

    public static void SalvaAmbienteIde(AmbienteIde ambiente)
    {
        try
        {
            AppDatabase.EnsureInitialized();
            using (var conn = AppDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    "UPDATE impostazioni SET ambiente_ide = @a, aggiornato_utc = @u WHERE id = 1;";
                cmd.Parameters.AddWithValue("@a", (int)ambiente);
                cmd.Parameters.AddWithValue("@u", AppDatabase.UtcNow());
                cmd.ExecuteNonQuery();
            }
        }
        catch
        {
            // ignore
        }
    }

    public static string CaricaIdeVsPercorso() => CaricaTestoHost("ide_vs_percorso");
    public static void SalvaIdeVsPercorso(string percorso) => SalvaTestoHost("ide_vs_percorso", percorso);

    public static string CaricaIdeVsCodePercorso() => CaricaTestoHost("ide_vscode_percorso");
    public static void SalvaIdeVsCodePercorso(string percorso) => SalvaTestoHost("ide_vscode_percorso", percorso);

    public static string CaricaProduzionePercorso() => CaricaTestoHost("produzione_percorso");
    public static string CaricaLavoroPercorso() => CaricaTestoHost("lavoro_percorso");

    /// <summary>Radice della copia temporanea. Vuota = si lavora sulla produzione. Nessun percorso predefinito.</summary>
    public static string CaricaCartellaLavoroTemporanea() => CaricaTestoHost("cartella_lavoro_temporanea");

    public static void SalvaCartellaLavoroTemporanea(string percorso) => SalvaTestoHost("cartella_lavoro_temporanea", percorso);

    /// <summary>Radice degli ZIP di backup. Vuota finché l’utente non la indica in Preferenze.</summary>
    public static string CaricaCartellaBackup() => CaricaTestoHost("cartella_backup");

    public static void SalvaCartellaBackup(string percorso) => SalvaTestoHost("cartella_backup", percorso);
    public static string CaricaImportFingerprintUtc() => CaricaTestoHost("import_fingerprint_utc");

    public static void SalvaProduzionePercorso(string percorso) => SalvaTestoHost("produzione_percorso", percorso);
    public static void SalvaLavoroPercorso(string percorso) => SalvaTestoHost("lavoro_percorso", percorso);
    public static void SalvaImportFingerprintUtc(string utc) => SalvaTestoHost("import_fingerprint_utc", utc);

    private static string CaricaTestoHost(string colonna)
    {
        try
        {
            AppDatabase.EnsureInitialized();
            using (var conn = AppDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT " + colonna + " FROM impostazioni WHERE id = 1;";
                var o = cmd.ExecuteScalar();
                if (o == null || o == DBNull.Value)
                    return "";
                return Convert.ToString(o)?.Trim() ?? "";
            }
        }
        catch
        {
            return "";
        }
    }

    private static void SalvaTestoHost(string colonna, string valore)
    {
        try
        {
            AppDatabase.EnsureInitialized();
            using (var conn = AppDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    "UPDATE impostazioni SET " + colonna + " = @p, aggiornato_utc = @u WHERE id = 1;";
                cmd.Parameters.AddWithValue("@p", (valore ?? "").Trim());
                cmd.Parameters.AddWithValue("@u", AppDatabase.UtcNow());
                cmd.ExecuteNonQuery();
            }
        }
        catch
        {
            // ignore
        }
    }
}
