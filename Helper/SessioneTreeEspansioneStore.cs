using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

/// <summary>Nodi espansi dell'Explorer (percorsi) in SQLite host.</summary>
public static class SessioneTreeEspansioneStore
{
    public static List<string> Carica()
    {
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return new List<string>();
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT tree_espansi_json FROM impostazioni WHERE id = 1;";
                var o = cmd.ExecuteScalar();
                var json = o == null || o is DBNull ? "" : Convert.ToString(o) ?? "";
                if (string.IsNullOrWhiteSpace(json))
                    return new List<string>();
                var lista = JsonSerializer.Deserialize<List<string>>(json);
                if (lista == null || lista.Count == 0)
                    return new List<string>();
                return lista
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }
        catch
        {
            return new List<string>();
        }
    }

    public static void Salva(IList<string>? percorsi)
    {
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return;
            var lista = (percorsi ?? new List<string>())
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var json = JsonSerializer.Serialize(lista);
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    @"UPDATE impostazioni SET tree_espansi_json = @j, aggiornato_utc = @u WHERE id = 1;";
                cmd.Parameters.AddWithValue("@j", json);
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
