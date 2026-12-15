using System;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace CodeMasterAI.Helper;

/// <summary>Environment WebView2 condiviso (warm nello splash, riuso in Main).</summary>
public static class WebView2HostCache
{
    private static readonly object Sync = new object();
    private static Task<CoreWebView2Environment>? _task;
    private static CoreWebView2Environment? _env;

    public static void AvviaWarmInParallelo()
    {
        lock (Sync)
        {
            if (_task != null || _env != null)
                return;
            _task = CreaAsync();
        }
    }

    public static async Task<CoreWebView2Environment> OttieniOCreaAsync()
    {
        Task<CoreWebView2Environment> t;
        lock (Sync)
        {
            if (_env != null)
                return _env;
            if (_task == null)
                _task = CreaAsync();
            t = _task;
        }
        var env = await t.ConfigureAwait(false);
        lock (Sync)
            _env = env;
        return env;
    }

    private static async Task<CoreWebView2Environment> CreaAsync()
    {
        var userData = AppPaths.WebView2UserDataFolder;
        return await CoreWebView2Environment.CreateAsync(null, userData).ConfigureAwait(false);
    }
}
