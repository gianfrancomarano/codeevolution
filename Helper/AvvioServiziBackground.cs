using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using CheckUpdate;

namespace CodeMasterAI.Helper;

/// <summary>Servizi avvio in parallelo (CheckUpdate, ecc.) senza bloccare splash/UI.</summary>
public static class AvvioServiziBackground
{
    private static Task? _checkUpdateTask;
    private static readonly object Sync = new object();

    public static void AvviaCheckUpdateInParallelo()
    {
        lock (Sync)
        {
            if (_checkUpdateTask != null)
                return;
            _checkUpdateTask = Task.Run(() =>
            {
                try
                {
                    // Packaging (CheckUpdate.Host.targets) copia exe+dll+Helper accanto all'host.
                    if (!CheckUpdateDllPresente())
                        return;
                    CheckUpdateClient.VerificaSilenziosa(Assembly.GetExecutingAssembly(), HostConfig.CodiceApp);
                }
                catch (FileNotFoundException)
                {
                    // deps.json chiede CheckUpdate.dll: senza packaging non è un crash utente.
                }
                catch (Exception ex)
                {
                    try
                    {
                        if (ex is FileNotFoundException || IsCheckUpdateAssemblyMissing(ex))
                            return;
                        RuntimeErrorHost.Segnala(ex, "CheckUpdate", mostraDialog: false, alertSoftStore: false);
                    }
                    catch
                    {
                        /* ignore */
                    }
                }
            });
        }
    }

    static bool CheckUpdateDllPresente()
    {
        try
        {
            var dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
            return File.Exists(Path.Combine(dir, "CheckUpdate.dll"))
                   || File.Exists(Path.Combine(dir, "CheckUpdate.exe"));
        }
        catch
        {
            return false;
        }
    }

    static bool IsCheckUpdateAssemblyMissing(Exception ex)
    {
        var t = ex.ToString();
        return t.IndexOf("CheckUpdate", StringComparison.OrdinalIgnoreCase) >= 0
               && (t.IndexOf("FileNotFound", StringComparison.OrdinalIgnoreCase) >= 0
                   || t.IndexOf("Could not load file", StringComparison.OrdinalIgnoreCase) >= 0);
    }

    public static void QuandoCheckUpdateCompletato(Dispatcher dispatcher, Action seDisponibile)
    {
        Task? t;
        lock (Sync)
            t = _checkUpdateTask;
        if (t == null)
        {
            AvviaCheckUpdateInParallelo();
            lock (Sync)
                t = _checkUpdateTask;
        }
        if (t == null)
            return;

        var cont = t.ContinueWith(
            task =>
            {
                try
                {
                    if (task.IsFaulted)
                    {
                        var baseEx = task.Exception?.GetBaseException() ?? task.Exception;
                        if (baseEx != null && !IsCheckUpdateAssemblyMissing(baseEx) && baseEx is not FileNotFoundException)
                            RuntimeErrorHost.Segnala(baseEx, "CheckUpdate", mostraDialog: false, alertSoftStore: false);
                        return;
                    }

                    if (task.IsCanceled)
                        return;

                    if (!CheckUpdateDllPresente())
                        return;

                    if (!CheckUpdateClient.AggiornamentoDisponibile)
                        return;

                    dispatcher.BeginInvoke(seDisponibile);
                }
                catch (FileNotFoundException)
                {
                    /* dll assente */
                }
                catch (Exception ex)
                {
                    if (!IsCheckUpdateAssemblyMissing(ex))
                        RuntimeErrorHost.Segnala(ex, "CheckUpdate", mostraDialog: false, alertSoftStore: false);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);

        _ = cont.ContinueWith(
            c =>
            {
                try
                {
                    var ex = c.Exception?.GetBaseException() ?? c.Exception;
                    if (ex != null)
                        RuntimeErrorHost.Segnala(ex, "CheckUpdate", mostraDialog: false, alertSoftStore: false);
                }
                catch
                {
                    /* ignore */
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
    }
}
