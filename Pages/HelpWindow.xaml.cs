using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using CodeMasterAI.AppCode;

namespace CodeMasterAI.Pages;

public partial class HelpWindow : Window
{
    public HelpWindow()
    {
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
        Loaded += (_, __) => CaricaManuale();
    }

    private void CaricaManuale()
    {
        try
        {
            var path = TrovaManualeHtml();
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                BrowserHelp.Navigate(new Uri(path));
                return;
            }
            var embedded = CaricaEmbedded();
            if (!string.IsNullOrWhiteSpace(embedded))
            {
                BrowserHelp.NavigateToString(embedded);
                return;
            }
            BrowserHelp.NavigateToString(
                "<html><body><p>Manuale non trovato. Reinstalla l'applicazione.</p></body></html>");
        }
        catch (Exception ex)
        {
            BrowserHelp.NavigateToString(
                "<html><body><p>Impossibile aprire il manuale.</p><pre>"
                + System.Security.SecurityElement.Escape(ex.Message)
                + "</pre></body></html>");
        }
    }

    private static string? TrovaManualeHtml()
    {
        var baseDir = AppDomain.CurrentDomain.BaseDirectory ?? "";
        var candidati = new[]
        {
            Path.Combine(baseDir, "Help", "manuale-operativo.html"),
            Path.Combine(baseDir, "Resources", "Help", "manuale-operativo.html")
        };
        foreach (var p in candidati)
        {
            if (File.Exists(p))
                return Path.GetFullPath(p);
        }
        return null;
    }

    private static string? CaricaEmbedded()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            foreach (var name in asm.GetManifestResourceNames())
            {
                if (name.IndexOf("manuale-operativo.html", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                using (var s = asm.GetManifestResourceStream(name))
                {
                    if (s == null)
                        return null;
                    using (var r = new StreamReader(s, Encoding.UTF8))
                        return r.ReadToEnd();
                }
            }
        }
        catch
        {
            // ignore
        }
        return null;
    }
}
