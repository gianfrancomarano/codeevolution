using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;
using Microsoft.Msagl.WpfGraphControl;

namespace CodeMasterAI.Pages;

/// <summary>
/// Anteprima grafo MSAGL: trascina i nodi, zoom, stampa; combo Tipo come in chat.
/// </summary>
public partial class AnteprimaMermaidWindow : Window
{
    private readonly string _sorgente;
    private readonly string? _tipoIniziale;
    private GrafoDiagramma? _modello;
    private GraphViewer? _viewer;
    private bool _silenziaTipo;

    public AnteprimaMermaidWindow(string sorgenteMermaid, string? tipoIniziale = null)
    {
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
        _sorgente = sorgenteMermaid ?? "";
        _tipoIniziale = string.IsNullOrWhiteSpace(tipoIniziale) ? null : tipoIniziale.Trim();
        Title = "Anteprima grafico — CodeMasterAI";
    }

    /// <summary>Bottone Anteprima in chat: diagramma (+ tipo già scelto in chat, se c’è).</summary>
    public static void ApriDaSorgente(Window? owner, string? sorgenteMermaid, string? tipo = null)
    {
        if (string.IsNullOrWhiteSpace(sorgenteMermaid))
            return;
        var w = new AnteprimaMermaidWindow(sorgenteMermaid!, tipo);
        if (owner != null)
            w.Owner = owner;
        w.Show();
    }

    private void Window_OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!MermaidFlowchartParser.ProvaAnalizza(_sorgente, out var modello, out var errParse))
        {
            MostraErrore(errParse);
            return;
        }
        if (!GrafoIgiene.ProvaNormalizza(modello, out var errIgiene))
        {
            MostraErrore(string.IsNullOrWhiteSpace(errIgiene)
                ? "Diagramma non utilizzabile (troppo frammentato)."
                : errIgiene);
            return;
        }

        _modello = modello;

        _silenziaTipo = true;
        CmbTipo.Items.Clear();
        foreach (var nome in MermaidSvgEsporta.DisposizioniChat)
            CmbTipo.Items.Add(nome);

        var scelto = TrovaTipoIniziale();
        CmbTipo.SelectedItem = scelto;
        _silenziaTipo = false;

        RicostruisciGrafo(scelto);
        PannelloErrore.Visibility = Visibility.Collapsed;
    }

    string TrovaTipoIniziale()
    {
        if (_tipoIniziale != null && CmbTipo.Items.Contains(_tipoIniziale))
            return _tipoIniziale;
        if (CmbTipo.Items.Contains("Flowchart"))
            return "Flowchart";
        return CmbTipo.Items.Count > 0 ? (string)CmbTipo.Items[0]! : "Flowchart";
    }

    void CmbTipo_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_silenziaTipo || CmbTipo.SelectedItem == null || _modello == null)
            return;
        RicostruisciGrafo(CmbTipo.SelectedItem.ToString() ?? "Flowchart");
    }

    void RicostruisciGrafo(string disposizione)
    {
        if (_modello == null)
            return;
        try
        {
            PannelloGrafo.SizeChanged -= PannelloGrafo_OnSizeChanged;
            PannelloGrafo.Children.Clear();
            _viewer = null;

            var graph = MsaglGrafoBuilder.Crea(_modello, disposizione);
            _viewer = new GraphViewer();
            _viewer.BindToPanel(PannelloGrafo);
            PreparaCanvasNelPannello();
            _viewer.Graph = graph;
            PannelloGrafo.SizeChanged += PannelloGrafo_OnSizeChanged;
            ProgrammaFitNellaVista();
            PannelloErrore.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            MostraErrore("Impossibile disegnare il grafico.\n" + ex.Message);
        }
    }

    private void PreparaCanvasNelPannello()
    {
        PannelloGrafo.ClipToBounds = true;
        var canvas = _viewer?.GraphCanvas;
        if (canvas == null)
            return;
        canvas.ClipToBounds = false;
        canvas.HorizontalAlignment = HorizontalAlignment.Stretch;
        canvas.VerticalAlignment = VerticalAlignment.Stretch;
        canvas.Width = double.NaN;
        canvas.Height = double.NaN;
        canvas.Margin = new Thickness(0);
    }

    private void PannelloGrafo_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width < 40 || e.NewSize.Height < 40)
            return;
        PreparaCanvasNelPannello();
        AdattaGrafoAllaVista();
    }

    private void ProgrammaFitNellaVista()
    {
        Dispatcher.BeginInvoke(new Action(AdattaGrafoAllaVista), DispatcherPriority.Loaded);
        Dispatcher.BeginInvoke(new Action(AdattaGrafoAllaVista), DispatcherPriority.ContextIdle);
        Dispatcher.BeginInvoke(new Action(AdattaGrafoAllaVista), DispatcherPriority.ApplicationIdle);
    }

    private void AdattaGrafoAllaVista()
    {
        if (_viewer == null || PannelloGrafo.ActualWidth < 40 || PannelloGrafo.ActualHeight < 40)
            return;
        try
        {
            PreparaCanvasNelPannello();
            _viewer.SetInitialTransform();
            var z = _viewer.ZoomFactor * 0.96;
            if (z < 0.05)
                z = 0.05;
            var centro = new Point(PannelloGrafo.ActualWidth / 2.0, PannelloGrafo.ActualHeight / 2.0);
            _viewer.ZoomAbout(z, centro);
        }
        catch
        {
        }
    }

    private void MostraErrore(string messaggio)
    {
        PannelloErrore.Visibility = Visibility.Visible;
        TxtErrore.Text = messaggio;
        PannelloGrafo.SizeChanged -= PannelloGrafo_OnSizeChanged;
        PannelloGrafo.Children.Clear();
        _viewer = null;
        CmbTipo.IsEnabled = false;
    }

    private void ZoomPiu_OnClick(object sender, RoutedEventArgs e) =>
        ApplicaZoom(1.2);

    private void ZoomMeno_OnClick(object sender, RoutedEventArgs e) =>
        ApplicaZoom(1.0 / 1.2);

    private void ZoomReset_OnClick(object sender, RoutedEventArgs e) =>
        AdattaGrafoAllaVista();

    private void ApplicaZoom(double fattore)
    {
        if (_viewer == null)
            return;
        try
        {
            var z = _viewer.ZoomFactor * fattore;
            if (z < 0.05)
                z = 0.05;
            if (z > 10)
                z = 10;
            var centro = new Point(PannelloGrafo.ActualWidth / 2.0, PannelloGrafo.ActualHeight / 2.0);
            _viewer.ZoomAbout(z, centro);
        }
        catch
        {
        }
    }

    private void Stampa_OnClick(object sender, RoutedEventArgs e)
    {
        if (_viewer == null)
        {
            MessageBox.Show(this, "Nessun grafico da stampare.",
                Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            var canvas = _viewer.GraphCanvas;
            if (canvas == null || canvas.ActualWidth < 2 || canvas.ActualHeight < 2)
            {
                MessageBox.Show(this, "Grafico non pronto. Attendi un istante.",
                    Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var w = (int)Math.Ceiling(canvas.ActualWidth);
            var h = (int)Math.Ceiling(canvas.ActualHeight);
            var dpi = 96.0;
            var rtb = new RenderTargetBitmap(w, h, dpi, dpi, PixelFormats.Pbgra32);
            rtb.Render(canvas);
            var vis = new Image { Source = rtb, Width = w, Height = h };
            var dlg = new PrintDialog();
            if (dlg.ShowDialog() != true)
                return;
            var area = dlg.PrintableAreaWidth;
            var scale = area > 0 ? Math.Min(1.0, area / w) : 1.0;
            var viewer = new Viewbox
            {
                Child = vis,
                Width = w * scale,
                Height = h * scale,
                Stretch = Stretch.Uniform
            };
            dlg.PrintVisual(viewer, Title);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Impossibile aprire la stampa.\n" + ex.Message,
                Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Chiudi_OnClick(object sender, RoutedEventArgs e) => Close();
}
