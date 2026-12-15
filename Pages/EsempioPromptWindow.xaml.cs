using System.Windows;

namespace CodeMasterAI.Pages;

public partial class EsempioPromptWindow : Window
{
    public bool UsaNelCampo { get; private set; }

    public EsempioPromptWindow(string testo)
    {
        InitializeComponent();
        CampoEsempio.Text = testo ?? "";
    }

    public string TestoEsempio => CampoEsempio.Text ?? "";

    private void Copia_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(TestoEsempio);
            MessageBox.Show(this, "Esempio copiato negli appunti.", Title,
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch
        {
            MessageBox.Show(this, "Impossibile copiare negli appunti.", Title,
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Usa_OnClick(object sender, RoutedEventArgs e)
    {
        UsaNelCampo = true;
        DialogResult = true;
        Close();
    }

    private void Chiudi_OnClick(object sender, RoutedEventArgs e)
    {
        UsaNelCampo = false;
        DialogResult = false;
        Close();
    }
}

