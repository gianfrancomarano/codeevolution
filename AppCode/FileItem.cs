using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using CodeMasterAI.Helper;

namespace CodeMasterAI.AppCode;

public class FileItem : INotifyPropertyChanged
{
    private bool _isExpanded;
    private bool _isMultiSelected;
    private bool _isEscluso;
    private bool _isProgettoAvvio;

    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public bool IsDirectory { get; set; }
    public bool IsPlaceholder { get; set; }
    public bool ChildrenLoaded { get; set; }
    public ExplorerNodeKind Kind { get; set; } = ExplorerNodeKind.File;
    public string? ProjectDirectory { get; set; }
    public ImageSource? Icon { get; set; }
    public ObservableCollection<FileItem> Children { get; set; } = new();

    /// <summary>True se in .cmai/esclusi-tree.txt e «Mostra esclusi» è attivo (stile attenuato).</summary>
    public bool IsEscluso
    {
        get => _isEscluso;
        set
        {
            if (_isEscluso == value)
                return;
            _isEscluso = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Progetto di avvio per debug nell’IDE esterno (grassetto in tree).</summary>
    public bool IsProgettoAvvio
    {
        get => _isProgettoAvvio;
        set
        {
            if (_isProgettoAvvio == value)
                return;
            _isProgettoAvvio = value;
            OnPropertyChanged();
        }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value)
                return;
            _isExpanded = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Selezione multipla (Ctrl/Shift); indipendente da TreeView.SelectedItem.</summary>
    public bool IsMultiSelected
    {
        get => _isMultiSelected;
        set
        {
            if (_isMultiSelected == value)
                return;
            _isMultiSelected = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
