using System;
using System.Windows;
using CodeMasterAI.AppCode;
using CustomWPFControls.Controls;

namespace CodeMasterAI.Pages;

/// <summary>Popup riusabile con ProgressPercentOverlay (CustomWPFControls) per sync/configurazione ambiente.</summary>
public partial class ProgressoOperazioneWindow : Window
{
    private readonly ProgressPercentOverlay _overlay;

    public ProgressoOperazioneWindow(string titolo)
    {
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
        Title = string.IsNullOrWhiteSpace(titolo) ? "Operazione in corso" : titolo;
        _overlay = new ProgressPercentOverlay
        {
            IsBusy = true,
            DimBackground = false,
            AllowCancel = false
        };
        _overlay.SetPercent(0, "Avvio…");
        HostOverlay.Children.Add(_overlay);
    }

    public void ImpostaProgresso(int percent, string? messaggio)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => ImpostaProgresso(percent, messaggio)));
            return;
        }
        _overlay.SetPercent(percent, messaggio);
    }

    public void ChiudiSicuro()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(ChiudiSicuro));
            return;
        }
        try
        {
            _overlay.Hide();
            Close();
        }
        catch
        {
            // ignore
        }
    }
}
