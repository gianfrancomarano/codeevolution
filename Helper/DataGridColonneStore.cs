using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

/// <summary>Larghezze colonne DataGrid persistite in SQLite host (regola datagrid-autoridimensionabile).</summary>
public static class DataGridColonneStore
{
    public static void AssicuraTabella(SqliteConnection conn)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS datagrid_colonna (
  griglia_key TEXT NOT NULL,
  col_index INTEGER NOT NULL,
  width REAL NOT NULL,
  PRIMARY KEY (griglia_key, col_index)
);";
            cmd.ExecuteNonQuery();
        }
    }

    public static void Collega(DataGrid? grid, string chiaveGriglia)
    {
        if (grid == null || string.IsNullOrWhiteSpace(chiaveGriglia))
            return;
        var key = chiaveGriglia.Trim();
        RoutedEventHandler? onLoaded = null;
        onLoaded = (_, __) =>
        {
            grid.Loaded -= onLoaded;
            Applica(grid, key);
        };
        grid.Loaded += onLoaded;
        grid.Unloaded += (_, __) => Salva(grid, key);
    }

    public static void Applica(DataGrid grid, string chiaveGriglia)
    {
        if (grid == null || grid.Columns == null || grid.Columns.Count == 0)
            return;
        var salvate = Carica(chiaveGriglia);
        if (salvate.Count == 0)
            return;
        for (var i = 0; i < grid.Columns.Count; i++)
        {
            if (!salvate.TryGetValue(i, out var w) || w < 24)
                continue;
            grid.Columns[i].Width = new DataGridLength(w);
        }
    }

    public static void Salva(DataGrid grid, string chiaveGriglia)
    {
        if (grid == null || grid.Columns == null || grid.Columns.Count == 0
            || string.IsNullOrWhiteSpace(chiaveGriglia))
            return;
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized()) return;
            using (var conn = SolutionDatabase.Open())
            using (var tx = conn.BeginTransaction())
            {
                using (var del = conn.CreateCommand())
                {
                    del.Transaction = tx;
                    del.CommandText = "DELETE FROM datagrid_colonna WHERE griglia_key = @k;";
                    del.Parameters.AddWithValue("@k", chiaveGriglia.Trim());
                    del.ExecuteNonQuery();
                }
                for (var i = 0; i < grid.Columns.Count; i++)
                {
                    var col = grid.Columns[i];
                    var w = col.ActualWidth;
                    if (col.Width.IsAbsolute && col.Width.Value > 0)
                        w = col.Width.Value;
                    if (w < 24)
                        continue;
                    using (var ins = conn.CreateCommand())
                    {
                        ins.Transaction = tx;
                        ins.CommandText = @"INSERT INTO datagrid_colonna (griglia_key, col_index, width)
VALUES (@k, @i, @w);";
                        ins.Parameters.AddWithValue("@k", chiaveGriglia.Trim());
                        ins.Parameters.AddWithValue("@i", i);
                        ins.Parameters.AddWithValue("@w", Math.Round(w, 1));
                        ins.ExecuteNonQuery();
                    }
                }
                tx.Commit();
            }
        }
        catch
        {
            // non critico
        }
    }

    private static Dictionary<int, double> Carica(string chiaveGriglia)
    {
        var map = new Dictionary<int, double>();
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return map;
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"SELECT col_index, width FROM datagrid_colonna
WHERE griglia_key = @k ORDER BY col_index;";
                cmd.Parameters.AddWithValue("@k", chiaveGriglia.Trim());
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        var i = r.GetInt32(0);
                        var w = r.GetDouble(1);
                        if (w >= 24)
                            map[i] = w;
                    }
                }
            }
        }
        catch
        {
            // ignore
        }
        return map;
    }
}
