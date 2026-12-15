using System;
using System.IO;
using Microsoft.Data.Sqlite;
using SoftStoreHelper;

namespace CodeMasterAI.Helper;

/// <summary>Licenza SoftStore in SQLite; shadow file solo per <see cref="LicenseKeyFileStore"/> (sealed).</summary>
public static class LicenseDbStore
{
    public static void SalvaPayload(string codiceApp, string payload, bool eCifrato)
    {
        AppDatabase.EnsureInitialized();
        var code = (codiceApp ?? "").Trim();
        if (string.IsNullOrEmpty(code) || string.IsNullOrWhiteSpace(payload))
            return;
        using (var conn = AppDatabase.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
INSERT INTO licenza (codice_app, payload, e_cifrato, attivazione_rifiutata, rifiutata_utc, aggiornato_utc)
VALUES (@c, @p, @e, 0, NULL, @u)
ON CONFLICT(codice_app) DO UPDATE SET
  payload = excluded.payload,
  e_cifrato = excluded.e_cifrato,
  attivazione_rifiutata = 0,
  rifiutata_utc = NULL,
  aggiornato_utc = excluded.aggiornato_utc;";
            cmd.Parameters.AddWithValue("@c", code);
            cmd.Parameters.AddWithValue("@p", payload.Trim());
            cmd.Parameters.AddWithValue("@e", eCifrato ? 1 : 0);
            cmd.Parameters.AddWithValue("@u", AppDatabase.UtcNow());
            cmd.ExecuteNonQuery();
        }
    }

    public static void SegnaRifiutata(string codiceApp)
    {
        AppDatabase.EnsureInitialized();
        var code = (codiceApp ?? "").Trim();
        if (string.IsNullOrEmpty(code))
            return;
        using (var conn = AppDatabase.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
INSERT INTO licenza (codice_app, payload, e_cifrato, attivazione_rifiutata, rifiutata_utc, aggiornato_utc)
VALUES (@c, '', 1, 1, @r, @u)
ON CONFLICT(codice_app) DO UPDATE SET
  attivazione_rifiutata = 1,
  rifiutata_utc = excluded.rifiutata_utc,
  aggiornato_utc = excluded.aggiornato_utc;";
            cmd.Parameters.AddWithValue("@c", code);
            cmd.Parameters.AddWithValue("@r", AppDatabase.UtcNow());
            cmd.Parameters.AddWithValue("@u", AppDatabase.UtcNow());
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>DB → cartella shadow per SoftStoreHelper.</summary>
    public static void MaterializzaShadow(string codiceApp)
    {
        AppDatabase.EnsureInitialized();
        var code = (codiceApp ?? "").Trim();
        var dir = AppPaths.LicenseShadowDirectory;
        var keyPath = Path.Combine(dir, LicenseKeyFileNames.KeyFileName(code));
        var declinedPath = Path.Combine(dir, LicenseKeyFileNames.DeclinedMarkerFileName(code));
        try
        {
            if (File.Exists(keyPath))
                File.Delete(keyPath);
            if (File.Exists(declinedPath))
                File.Delete(declinedPath);
        }
        catch { /* ignore */ }

        using (var conn = AppDatabase.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"SELECT payload, e_cifrato, attivazione_rifiutata, rifiutata_utc
FROM licenza WHERE codice_app = @c LIMIT 1;";
            cmd.Parameters.AddWithValue("@c", code);
            using (var r = cmd.ExecuteReader())
            {
                if (!r.Read())
                    return;
                var rifiutata = r.GetInt32(2) != 0;
                var payload = r.IsDBNull(0) ? "" : r.GetString(0);
                if (rifiutata)
                {
                    var when = r.IsDBNull(3) ? AppDatabase.UtcNow() : r.GetString(3);
                    File.WriteAllText(declinedPath, when);
                    return;
                }
                if (!string.IsNullOrWhiteSpace(payload))
                    File.WriteAllText(keyPath, payload.Trim());
            }
        }
    }

    /// <summary>Cartella shadow → DB (dopo UI SoftStore).</summary>
    public static void PersistiDaShadow(string codiceApp)
    {
        AppDatabase.EnsureInitialized();
        var code = (codiceApp ?? "").Trim();
        var dir = AppPaths.LicenseShadowDirectory;
        var keyPath = Path.Combine(dir, LicenseKeyFileNames.KeyFileName(code));
        var declinedPath = Path.Combine(dir, LicenseKeyFileNames.DeclinedMarkerFileName(code));
        if (File.Exists(keyPath))
        {
            var payload = File.ReadAllText(keyPath).Trim();
            if (payload.Length > 0)
            {
                SalvaPayload(code, payload, eCifrato: payload.StartsWith("SS1:", StringComparison.Ordinal));
                return;
            }
        }
        if (File.Exists(declinedPath))
            SegnaRifiutata(code);
    }
}
