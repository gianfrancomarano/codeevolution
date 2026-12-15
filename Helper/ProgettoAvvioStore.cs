using System;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

/// <summary>Progetto di avvio (debug IDE) per la solution corrente in .cmai.</summary>
public static class ProgettoAvvioStore
{
    public static string Carica()
    {
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return "";
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT progetto_avvio_percorso FROM impostazioni WHERE id = 1;";
                var o = cmd.ExecuteScalar();
                if (o == null || o is DBNull)
                    return "";
                return Convert.ToString(o)?.Trim() ?? "";
            }
        }
        catch
        {
            return "";
        }
    }

    public static void Salva(string? percorsoProj)
    {
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return;
            var path = (percorsoProj ?? "").Trim();
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    @"UPDATE impostazioni SET progetto_avvio_percorso = @p, aggiornato_utc = @u WHERE id = 1;";
                cmd.Parameters.AddWithValue("@p", path);
                cmd.Parameters.AddWithValue("@u", SolutionDatabase.UtcNow());
                cmd.ExecuteNonQuery();
            }
        }
        catch
        {
            // ignore
        }
    }
}
