using System;
using System.Threading.Tasks;
using System.Windows;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;

namespace CodeMasterAI.Pages;

public partial class SplashAvvioWindow : Window
{
    public Exception? Errore { get; private set; }

    public SplashAvvioWindow()
    {
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
    }

    /// <summary>Esegue SoftStore senza chiudere la finestra (la chiude App dopo Show della Main).</summary>
    public async Task EseguiAvvioAsync()
    {
        AggiornaProgresso(2, "Avvio: database e preferenze locali…");
        try
        {
            // CheckUpdate + warm WebView2 in parallelo a SoftStore/AI (non bloccano lo splash).
            AvvioServiziBackground.AvviaCheckUpdateInParallelo();
            WebView2HostCache.AvviaWarmInParallelo();
            var progress = new Progress<(int Pct, string Msg)>(p => AggiornaProgresso(p.Pct, p.Msg));
            using (var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(12)))
                await AvvioSessioneHost.EseguiAsync(cts.Token, progress).ConfigureAwait(true);
            AggiornaProgresso(92, "Apertura finestra principale…");
            await Task.Delay(120).ConfigureAwait(true);
            AggiornaProgresso(100, "Pronto.");
        }
        catch (Exception ex)
        {
            Errore = ex;
            AggiornaProgresso(100, "Avvio non riuscito: " + ex.Message);
            await Task.Delay(600).ConfigureAwait(true);
        }
    }

    private void AggiornaProgresso(int pct, string msg)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => AggiornaProgresso(pct, msg)));
            return;
        }
        var v = Math.Max(0, Math.Min(100, pct));
        BarSplash.Value = v;
        TxtSplashPct.Text = v + "%";
        if (!string.IsNullOrWhiteSpace(msg))
            TxtSplashMsg.Text = msg;
    }
}
