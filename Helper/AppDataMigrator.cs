using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SoftStoreHelper;

namespace CodeMasterAI.Helper;

/// <summary>Migrazione una tantum da %AppData%\CodeMasterAI e da {exe}\AppUser.</summary>
public static class AppDataMigrator
{
    public static void ProvaMigrazioneUnaTantum()
    {
        try
        {
            using (var conn = AppDatabase.Open())
            {
                if (GiaMigrato(conn))
                    return;
                var legacyAppData = AppPaths.LegacyAppDataRoot;
                var legacyExe = Path.Combine(AppPaths.ExeDirectory, "AppUser");
                MigraAccesso(conn, legacyAppData, legacyExe);
                MigraWorkspace(conn, legacyAppData, legacyExe);
                MigraAi(conn, legacyAppData, legacyExe);
                MigraLicenza(conn, legacyAppData, legacyExe);
                MigraChat(conn, legacyAppData, legacyExe);
                SegnaMigrato(conn);
            }
        }
        catch
        {
            // best effort
        }
    }

    private static bool GiaMigrato(SqliteConnection conn)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT migrato_da_appdata_utc FROM schema_info WHERE id = 1;";
            var v = cmd.ExecuteScalar() as string;
            return !string.IsNullOrWhiteSpace(v);
        }
    }

    private static void SegnaMigrato(SqliteConnection conn)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE schema_info SET migrato_da_appdata_utc = @u WHERE id = 1;";
            cmd.Parameters.AddWithValue("@u", AppDatabase.UtcNow());
            cmd.ExecuteNonQuery();
        }
    }

    private static void MigraAccesso(SqliteConnection conn, string appData, string exeUser)
    {
        var path = PrimoFileEsistente(
            Path.Combine(appData, "access.dat"),
            Path.Combine(exeUser, "access.dat"));
        if (path == null)
            return;
        using (var check = conn.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(1) FROM accesso WHERE id = 1;";
            if (Convert.ToInt32(check.ExecuteScalar()) > 0)
                return;
        }
        try
        {
            var old = File.ReadAllBytes(path);
            if (old.Length == 0)
                return;
            var plain = ProtectedData.Unprotect(old, optionalEntropy: null, DataProtectionScope.CurrentUser);
            var blob = Crypto.ProtectBytes(plain);
            var now = AppDatabase.UtcNow();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"INSERT INTO accesso (id, password_dpapi, creato_utc, aggiornato_utc)
VALUES (1, @b, @c, @a);";
                cmd.Parameters.AddWithValue("@b", blob);
                cmd.Parameters.AddWithValue("@c", now);
                cmd.Parameters.AddWithValue("@a", now);
                cmd.ExecuteNonQuery();
            }
        }
        catch { /* ignore */ }
    }

    private static void MigraWorkspace(SqliteConnection conn, string appData, string exeUser)
    {
        var path = PrimoFileEsistente(
            Path.Combine(appData, "workspace.json"),
            Path.Combine(exeUser, "workspace.json"));
        if (path == null)
            return;
        try
        {
            var dto = JsonSerializer.Deserialize<SessioneWorkspaceDto>(File.ReadAllText(path, Encoding.UTF8));
            if (dto == null || string.IsNullOrWhiteSpace(dto.Percorso))
                return;
            var tipo = string.Equals(dto.Tipo, nameof(TipoWorkspace.Cartella), StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"UPDATE impostazioni SET workspace_percorso = @p, workspace_tipo = @t, aggiornato_utc = @u WHERE id = 1;";
                cmd.Parameters.AddWithValue("@p", Path.GetFullPath(dto.Percorso.Trim()));
                cmd.Parameters.AddWithValue("@t", tipo);
                cmd.Parameters.AddWithValue("@u", AppDatabase.UtcNow());
                cmd.ExecuteNonQuery();
            }
        }
        catch { /* ignore */ }
    }

    private static void MigraAi(SqliteConnection conn, string appData, string exeUser)
    {
        var path = PrimoFileEsistente(
            Path.Combine(appData, "ai", "preferenze-ai.json"),
            Path.Combine(exeUser, "ai", "preferenze-ai.json"));
        if (path == null)
            return;
        try
        {
            var dto = JsonSerializer.Deserialize<AgentAiHelper.Wpf.ConsultaAiPreferenzeDto>(File.ReadAllText(path));
            if (dto?.Servizio == null)
                return;
            byte[]? keyBlob = null;
            var api = dto.Servizio.ApiKey ?? "";
            if (api.StartsWith("enc:", StringComparison.OrdinalIgnoreCase))
            {
                try { keyBlob = Convert.FromBase64String(api.Substring(4)); }
                catch { keyBlob = null; }
            }
            else if (!string.IsNullOrWhiteSpace(api))
                keyBlob = Crypto.ProtectBytes(Encoding.UTF8.GetBytes(api.Trim()));
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"UPDATE ai_servizio SET
  usa_personalizzato = @u, provider_type = @p, base_url = @b, model_id = @m,
  api_key_dpapi = @k, temperature = @t, max_tokens = @mt, timeout_secondi = @to, aggiornato_utc = @utc
WHERE id = 1;";
                cmd.Parameters.AddWithValue("@u", dto.UsaServizioPersonalizzato ? 1 : 0);
                cmd.Parameters.AddWithValue("@p", dto.Servizio.ProviderType ?? "");
                cmd.Parameters.AddWithValue("@b", dto.Servizio.BaseUrl ?? "");
                cmd.Parameters.AddWithValue("@m", dto.Servizio.ModelId ?? "");
                cmd.Parameters.AddWithValue("@k", (object?)keyBlob ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@t", dto.Servizio.Temperature);
                cmd.Parameters.AddWithValue("@mt", (object?)dto.Servizio.MaxTokens ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@to", dto.Servizio.TimeoutSeconds);
                cmd.Parameters.AddWithValue("@utc", AppDatabase.UtcNow());
                cmd.ExecuteNonQuery();
            }
        }
        catch { /* ignore */ }
    }

    private static void MigraLicenza(SqliteConnection conn, string appData, string exeUser)
    {
        foreach (var dir in new[] { Path.Combine(appData, "licenza"), Path.Combine(exeUser, "licenza") })
        {
            if (!Directory.Exists(dir))
                continue;
            var codice = HostConfig.CodiceApp;
            var keyPath = Path.Combine(dir, LicenseKeyFileNames.KeyFileName(codice));
            var declined = Path.Combine(dir, LicenseKeyFileNames.DeclinedMarkerFileName(codice));
            if (File.Exists(keyPath))
            {
                var payload = File.ReadAllText(keyPath).Trim();
                if (payload.Length == 0)
                    continue;
                var eCifrato = payload.StartsWith("SS1:", StringComparison.Ordinal) ? 1 : 0;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
INSERT INTO licenza (codice_app, payload, e_cifrato, attivazione_rifiutata, rifiutata_utc, aggiornato_utc)
VALUES (@c, @p, @e, 0, NULL, @u)
ON CONFLICT(codice_app) DO UPDATE SET payload = excluded.payload, e_cifrato = excluded.e_cifrato,
  attivazione_rifiutata = 0, rifiutata_utc = NULL, aggiornato_utc = excluded.aggiornato_utc;";
                    cmd.Parameters.AddWithValue("@c", codice);
                    cmd.Parameters.AddWithValue("@p", payload);
                    cmd.Parameters.AddWithValue("@e", eCifrato);
                    cmd.Parameters.AddWithValue("@u", AppDatabase.UtcNow());
                    cmd.ExecuteNonQuery();
                }
                return;
            }
            if (File.Exists(declined))
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
INSERT INTO licenza (codice_app, payload, e_cifrato, attivazione_rifiutata, rifiutata_utc, aggiornato_utc)
VALUES (@c, '', 1, 1, @r, @u)
ON CONFLICT(codice_app) DO UPDATE SET attivazione_rifiutata = 1, rifiutata_utc = excluded.rifiutata_utc, aggiornato_utc = excluded.aggiornato_utc;";
                    cmd.Parameters.AddWithValue("@c", codice);
                    cmd.Parameters.AddWithValue("@r", AppDatabase.UtcNow());
                    cmd.Parameters.AddWithValue("@u", AppDatabase.UtcNow());
                    cmd.ExecuteNonQuery();
                }
                return;
            }
        }
    }

    private static void MigraChat(SqliteConnection conn, string appData, string exeUser)
    {
        foreach (var dir in new[] { Path.Combine(appData, "chat"), Path.Combine(exeUser, "chat") })
        {
            if (!Directory.Exists(dir))
                continue;
            foreach (var file in Directory.GetFiles(dir, "*.json"))
            {
                try
                {
                    var dto = JsonSerializer.Deserialize<SessioneChatDto>(File.ReadAllText(file, Encoding.UTF8));
                    if (dto == null || string.IsNullOrWhiteSpace(dto.PercorsoSoluzione))
                        continue;
                    InserisciSessioneChat(conn, dto);
                }
                catch { /* ignore file */ }
            }
            break;
        }
    }

    private static void InserisciSessioneChat(SqliteConnection conn, SessioneChatDto dto)
    {
        var percorso = Path.GetFullPath(dto.PercorsoSoluzione.Trim());
        long sessioneId;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"INSERT INTO chat_sessione (percorso_soluzione, aggiornato_utc)
VALUES (@p, @u)
ON CONFLICT(percorso_soluzione) DO UPDATE SET aggiornato_utc = excluded.aggiornato_utc;";
            cmd.Parameters.AddWithValue("@p", percorso);
            cmd.Parameters.AddWithValue("@u", AppDatabase.UtcNow());
            cmd.ExecuteNonQuery();
            cmd.CommandText = "SELECT id FROM chat_sessione WHERE percorso_soluzione = @p;";
            sessioneId = Convert.ToInt64(cmd.ExecuteScalar());
        }
        using (var del = conn.CreateCommand())
        {
            del.CommandText = "DELETE FROM chat_messaggio WHERE sessione_id = @s; DELETE FROM chat_cronologia WHERE sessione_id = @s;";
            del.Parameters.AddWithValue("@s", sessioneId);
            del.ExecuteNonQuery();
        }
        var ordine = 0;
        if (dto.Messaggi != null)
        {
            foreach (var m in dto.Messaggi)
            {
                if (m == null || string.IsNullOrWhiteSpace(m.Testo))
                    continue;
                var mid = string.IsNullOrWhiteSpace(m.Id) ? Guid.NewGuid().ToString("N") : m.Id;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"INSERT OR REPLACE INTO chat_messaggio
(id, sessione_id, autore, testo, is_user, ordine, creato_utc, percorsi_allegati)
VALUES (@id, @s, @a, @t, @u, @o, @c, @pa);";
                    cmd.Parameters.AddWithValue("@id", mid);
                    cmd.Parameters.AddWithValue("@s", sessioneId);
                    cmd.Parameters.AddWithValue("@a", m.Autore ?? "");
                    cmd.Parameters.AddWithValue("@t", m.Testo ?? "");
                    cmd.Parameters.AddWithValue("@u", m.IsUser ? 1 : 0);
                    cmd.Parameters.AddWithValue("@o", ordine++);
                    cmd.Parameters.AddWithValue("@c", AppDatabase.UtcNow());
                    cmd.Parameters.AddWithValue("@pa", m.PercorsiAllegati ?? "");
                    cmd.ExecuteNonQuery();
                }
            }
        }
        var ordC = 0;
        if (dto.Cronologia != null)
        {
            foreach (var c in dto.Cronologia)
            {
                if (c == null || string.IsNullOrWhiteSpace(c.Domanda))
                    continue;
                var cid = string.IsNullOrWhiteSpace(c.Id) ? Guid.NewGuid().ToString("N") : c.Id;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"INSERT OR REPLACE INTO chat_cronologia
(id, sessione_id, domanda, quando_utc, ordine)
VALUES (@id, @s, @d, @q, @o);";
                    cmd.Parameters.AddWithValue("@id", cid);
                    cmd.Parameters.AddWithValue("@s", sessioneId);
                    cmd.Parameters.AddWithValue("@d", c.Domanda ?? "");
                    cmd.Parameters.AddWithValue("@q", (c.QuandoUtc == default ? DateTime.UtcNow : c.QuandoUtc).ToString("o"));
                    cmd.Parameters.AddWithValue("@o", ordC++);
                    cmd.ExecuteNonQuery();
                }
            }
        }
    }

    private static string? PrimoFileEsistente(params string[] paths)
    {
        foreach (var p in paths)
        {
            if (!string.IsNullOrWhiteSpace(p) && File.Exists(p))
                return p;
        }
        return null;
    }
}
