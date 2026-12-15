using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Msagl.WpfGraphControl;

namespace CodeMasterAI.Helper;

/// <summary>
/// Render off-screen MSAGL → PNG base64 per embed in chat (thread UI).
/// Crop al contenuto con margine minimo rispetto al container.
/// </summary>
public static class MsaglGrafoImmagine
{
    private const int LarghezzaFinestra = 1280;
    private const int AltezzaFinestra = 960;
    private const int MaxLatoPng = 2400;
    private const int MargineCropPx = 10;
    private const double ZoomRiempimento = 0.96;

    /// <summary>True se PNG pronto in <paramref name="base64"/> (senza prefisso data:).</summary>
    public static bool ProvaPngBase64(string? sorgenteMermaid, out string base64, out string errore)
    {
        base64 = "";
        errore = "";
        var t = (sorgenteMermaid ?? "").Trim();
        if (t.Length == 0)
        {
            errore = "Sorgente vuota.";
            return false;
        }
        var app = Application.Current;
        if (app?.Dispatcher == null)
        {
            errore = "Nessun Dispatcher WPF.";
            return false;
        }
        if (app.Dispatcher.CheckAccess())
            return ProvaPngCore(t, out base64, out errore);
        string b = "", e = "";
        var ok = false;
        app.Dispatcher.Invoke(() => { ok = ProvaPngCore(t, out b, out e); });
        base64 = b;
        errore = e;
        return ok;
    }

    private static bool ProvaPngCore(string sorgente, out string base64, out string errore)
    {
        base64 = "";
        errore = "";
        if (!MermaidFlowchartParser.ProvaAnalizza(sorgente, out var modello, out var errParse))
        {
            errore = string.IsNullOrWhiteSpace(errParse) ? "Parse Mermaid fallito." : errParse;
            return false;
        }
        if (!GrafoIgiene.ProvaNormalizza(modello, out var errIgiene))
        {
            errore = string.IsNullOrWhiteSpace(errIgiene)
                ? "Diagramma non utilizzabile."
                : errIgiene;
            return false;
        }
        Window? win = null;
        try
        {
            var graph = MsaglGrafoBuilder.Crea(modello);
            graph.Attr.Margin = 20;
            var panel = new DockPanel
            {
                Width = LarghezzaFinestra,
                Height = AltezzaFinestra,
                Background = Brushes.White
            };
            win = new Window
            {
                Title = "cmai-msagl-render",
                Width = LarghezzaFinestra,
                Height = AltezzaFinestra,
                WindowStyle = WindowStyle.ToolWindow,
                ShowInTaskbar = false,
                ShowActivated = false,
                ResizeMode = ResizeMode.NoResize,
                Left = -16000,
                Top = -16000,
                Background = Brushes.White,
                Content = panel
            };
            var viewer = new GraphViewer();
            viewer.BindToPanel(panel);
            win.Show();
            viewer.Graph = graph;
            win.UpdateLayout();
            panel.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(
                DispatcherPriority.ApplicationIdle, new Action(() => { }));
            try
            {
                viewer.SetInitialTransform();
                var z = viewer.ZoomFactor * ZoomRiempimento;
                if (z < 0.05) z = 0.05;
                viewer.ZoomAbout(z, new Point(LarghezzaFinestra / 2.0, AltezzaFinestra / 2.0));
            }
            catch { /* layout già applicato */ }
            Dispatcher.CurrentDispatcher.Invoke(
                DispatcherPriority.ApplicationIdle, new Action(() => { }));
            var canvas = viewer.GraphCanvas;
            if (canvas == null)
            {
                errore = "Canvas grafo assente.";
                return false;
            }
            canvas.UpdateLayout();
            var aw = canvas.ActualWidth;
            var ah = canvas.ActualHeight;
            if (aw < 2 || ah < 2)
            {
                aw = LarghezzaFinestra;
                ah = AltezzaFinestra;
                canvas.Measure(new Size(aw, ah));
                canvas.Arrange(new Rect(0, 0, aw, ah));
                canvas.UpdateLayout();
                aw = Math.Max(aw, canvas.ActualWidth);
                ah = Math.Max(ah, canvas.ActualHeight);
            }
            var w = (int)Math.Ceiling(Math.Min(MaxLatoPng, Math.Max(320, aw)));
            var h = (int)Math.Ceiling(Math.Min(MaxLatoPng, Math.Max(240, ah)));
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(canvas);
            var cropped = RitagliaContenuto(rtb, MargineCropPx) ?? rtb;
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(cropped));
            using (var ms = new MemoryStream())
            {
                encoder.Save(ms);
                if (ms.Length < 32)
                {
                    errore = "PNG vuoto.";
                    return false;
                }
                base64 = Convert.ToBase64String(ms.ToArray());
            }
            return base64.Length > 0;
        }
        catch (Exception ex)
        {
            errore = ex.Message;
            return false;
        }
        finally
        {
            try { win?.Close(); }
            catch { /* ignore */ }
        }
    }

    /// <summary>Ritaglia ai pixel non-bianchi + padding; null se fallisce.</summary>
    private static BitmapSource? RitagliaContenuto(BitmapSource src, int padding)
    {
        if (src == null || src.PixelWidth < 2 || src.PixelHeight < 2)
            return null;
        BitmapSource bgra = src;
        if (src.Format != PixelFormats.Bgra32 && src.Format != PixelFormats.Pbgra32)
            bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        var w = bgra.PixelWidth;
        var h = bgra.PixelHeight;
        var stride = w * 4;
        var pixels = new byte[stride * h];
        bgra.CopyPixels(pixels, stride, 0);
        var minX = w;
        var minY = h;
        var maxX = -1;
        var maxY = -1;
        for (var y = 0; y < h; y++)
        {
            var row = y * stride;
            for (var x = 0; x < w; x++)
            {
                var i = row + x * 4;
                var b = pixels[i];
                var g = pixels[i + 1];
                var r = pixels[i + 2];
                var a = pixels[i + 3];
                // ignora bianco / quasi bianco / trasparente
                if (a < 8)
                    continue;
                if (r >= 248 && g >= 248 && b >= 248)
                    continue;
                if (x < minX) minX = x;
                if (y < minY) minY = y;
                if (x > maxX) maxX = x;
                if (y > maxY) maxY = y;
            }
        }
        if (maxX < minX || maxY < minY)
            return src;
        minX = Math.Max(0, minX - padding);
        minY = Math.Max(0, minY - padding);
        maxX = Math.Min(w - 1, maxX + padding);
        maxY = Math.Min(h - 1, maxY + padding);
        var cw = maxX - minX + 1;
        var ch = maxY - minY + 1;
        if (cw < 8 || ch < 8)
            return src;
        return new CroppedBitmap(bgra, new Int32Rect(minX, minY, cw, ch));
    }
}
