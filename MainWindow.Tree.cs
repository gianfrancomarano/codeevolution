using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;

namespace CodeMasterAI;

/// <summary>Delega tree a TreeManager (stato selezione unico, niente campi duplicati).</summary>
public partial class MainWindow
{
    /// <summary>Ricarica tree solution corrente.</summary>
    private void RicaricaTree()
        => _treeManager?.RicaricaTree(_solutionInfo, _gitIgnore);

    /// <summary>Ricarica tree da cartella.</summary>
    private void RicaricaTreeCartella(string folder)
        => _treeManager?.RicaricaTreeCartella(folder);

    /// <summary>Persiste selezione tree.</summary>
    private void SalvaSelezioneTreePersistita()
        => _treeManager?.SalvaSelezioneTreePersistita();

    /// <summary>Ripristina selezione tree da DB.</summary>
    private void ProvaRipristinoSelezioneTreeDaDb()
        => _treeManager?.ProvaRipristinoSelezioneTreeDaDb();

    /// <summary>Nodo tree corrente.</summary>
    private FileItem? NodoTreeCorrente()
        => _treeManager?.NodoTreeCorrente();
}
