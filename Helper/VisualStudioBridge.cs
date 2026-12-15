using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace CodeMasterAI.Helper;

public sealed class VsIstanza
{
    public string Nome { get; set; } = "";
    public int ProcessId { get; set; }
    public string SoluzionePath { get; set; } = "";
    public string Display { get; set; } = "";
    internal object? Dte { get; set; }
}

/// <summary>
/// Aggancio a Visual Studio in esecuzione tramite ROT + EnvDTE (late binding, nessun riferimento COM).
/// Usato per aprire un file a riga (risultati ricerca).
/// </summary>
public static class VisualStudioBridge
{
    [DllImport("ole32.dll")]
    private static extern int GetRunningObjectTable(uint reserved, out IRunningObjectTable pprot);

    [DllImport("ole32.dll")]
    private static extern int CreateBindCtx(uint reserved, out IBindCtx ppbc);

    public static IReadOnlyList<VsIstanza> TrovaIstanze()
    {
        var lista = new List<VsIstanza>();
        IRunningObjectTable? rot = null;
        IEnumMoniker? en = null;
        try
        {
            if (GetRunningObjectTable(0, out rot) != 0 || rot == null)
                return lista;
            rot.EnumRunning(out en);
            if (en == null)
                return lista;
            en.Reset();
            var monikers = new IMoniker[1];
            while (en.Next(1, monikers, IntPtr.Zero) == 0)
            {
                IBindCtx? ctx = null;
                try
                {
                    if (CreateBindCtx(0, out ctx) != 0 || ctx == null)
                        continue;
                    monikers[0].GetDisplayName(ctx, null, out var nome);
                    if (nome == null || nome.IndexOf("!VisualStudio.DTE", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    rot.GetObject(monikers[0], out var dte);
                    if (dte == null)
                        continue;
                    var ist = new VsIstanza { Nome = nome, Dte = dte };
                    var pid = nome.LastIndexOf(':');
                    if (pid >= 0 && int.TryParse(nome.Substring(pid + 1), out var p))
                        ist.ProcessId = p;
                    ist.SoluzionePath = LeggiSoluzione(dte);
                    ist.Display = "VS " + ist.ProcessId + " · "
                                  + (string.IsNullOrWhiteSpace(ist.SoluzionePath) ? "(nessuna soluzione)" : Path.GetFileName(ist.SoluzionePath));
                    lista.Add(ist);
                }
                catch
                {
                    // istanza non accessibile
                }
                finally
                {
                    if (ctx != null)
                        Marshal.ReleaseComObject(ctx);
                    if (monikers[0] != null)
                        Marshal.ReleaseComObject(monikers[0]);
                }
            }
        }
        catch
        {
            // ROT non disponibile
        }
        finally
        {
            if (en != null)
                Marshal.ReleaseComObject(en);
            if (rot != null)
                Marshal.ReleaseComObject(rot);
        }
        return lista.Where(i => !string.IsNullOrWhiteSpace(i.SoluzionePath))
            .OrderBy(i => i.ProcessId).ToList();
    }

    public static VsIstanza? PrimaIstanza() => TrovaIstanze().FirstOrDefault();

    private static string LeggiSoluzione(object dte)
    {
        try
        {
            var sol = Get(dte, "Solution");
            return sol == null ? "" : (Get(sol, "FullName") as string ?? "");
        }
        catch
        {
            return "";
        }
    }

    public static bool ApriARiga(VsIstanza vs, string file, int riga, int colonna = 1)
    {
        try
        {
            var ops = Get(vs.Dte, "ItemOperations");
            Call(ops, "OpenFile", file, Type.Missing);
            var doc = Get(vs.Dte, "ActiveDocument");
            var textDoc = Call(doc, "Object", "TextDocument");
            var sel = Get(textDoc, "Selection");
            Call(sel, "MoveToLineAndOffset", Math.Max(1, riga), Math.Max(1, colonna), false);
            Call(sel, "SelectLine");
            var win = Get(vs.Dte, "MainWindow");
            Call(win, "Activate");
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void Rilascia(IEnumerable<VsIstanza> istanze)
    {
        foreach (var i in istanze)
        {
            try
            {
                if (i.Dte != null && Marshal.IsComObject(i.Dte))
                    Marshal.ReleaseComObject(i.Dte);
            }
            catch
            {
                // ignora
            }
        }
    }

    private static object? Get(object? target, string name)
    {
        if (target == null)
            return null;
        return target.GetType().InvokeMember(name,
            System.Reflection.BindingFlags.GetProperty, null, target, null);
    }

    private static object? Call(object? target, string name, params object?[] args)
    {
        if (target == null)
            return null;
        return target.GetType().InvokeMember(name,
            System.Reflection.BindingFlags.InvokeMethod | System.Reflection.BindingFlags.GetProperty,
            null, target, args.Length == 0 ? null : args!);
    }
}
