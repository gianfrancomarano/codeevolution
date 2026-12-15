using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AgentAiHelper.Models;

namespace CodeMasterAI.Helper;

/// <summary>Allegato sull'input della domanda: path (file/cartella) o immagine.</summary>
public sealed class ChatAllegato
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Nome { get; set; } = "immagine.png";
    public string? Percorso { get; set; }
    public string MimeType { get; set; } = "image/png";
    public byte[] Bytes { get; set; } = Array.Empty<byte>();
    public BitmapSource? Anteprima { get; set; }

    public bool EPercorso => !string.IsNullOrWhiteSpace(Percorso);

    public string Base64 => Convert.ToBase64String(Bytes ?? Array.Empty<byte>());

    public AllegatoImmagineConsultaAi ComeImmagine() =>
        new AllegatoImmagineConsultaAi { MimeType = MimeType, Base64 = Base64 };
}

/// <summary>Allegati della domanda in corso (path + immagini); si azzerano all'invio.</summary>
public sealed class ChatAllegatiStore
{
    private const int MaxLatoImmagine = 1600;

    private readonly ObservableCollection<ChatAllegato> _voci = new ObservableCollection<ChatAllegato>();

    public ObservableCollection<ChatAllegato> Voci => _voci;

    public bool HaAllegati => _voci.Count > 0;

    public bool HaPercorsi => _voci.Any(v => v != null && v.EPercorso);

    /// <summary>Prova a incollare un'immagine dagli appunti. Gestito=true se ha aggiunto un allegato.</summary>
    public bool ProvaIncollaAppunti(out string? errore, out bool gestito)
    {
        errore = null;
        gestito = false;
        try
        {
            if (Clipboard.ContainsImage())
            {
                var bmp = Clipboard.GetImage();
                if (bmp == null)
                {
                    errore = "Nessuna immagine leggibile negli appunti.";
                    return false;
                }
                AggiungiBitmap(bmp);
                gestito = true;
                return true;
            }
            errore = "Nessuna immagine negli appunti.";
            return false;
        }
        catch (Exception ex)
        {
            errore = "Incolla immagine non riuscita: " + ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Salva testo incollato come file .txt sotto cartellaDest e lo aggiunge come allegato path.
    /// </summary>
    public bool AggiungiTestoIncollato(string? testo, string? cartellaDest, out string? errore, out string? percorsoCreato)
    {
        errore = null;
        percorsoCreato = null;
        var t = testo ?? "";
        if (t.Length == 0)
        {
            errore = "Nessun testo da allegare.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(cartellaDest))
        {
            errore = "Cartella allegati non disponibile (apri una solution).";
            return false;
        }

        try
        {
            Directory.CreateDirectory(cartellaDest);
            var n = _voci.Count(v => v != null && v.EPercorso
                && (v.Nome ?? "").StartsWith("incolla_", StringComparison.OrdinalIgnoreCase)) + 1;
            var nome = "incolla_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + n + ".txt";
            var full = Path.Combine(cartellaDest, nome);
            File.WriteAllText(full, t, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (_voci.Any(v => v != null && v.EPercorso
                               && string.Equals(v.Percorso, full, StringComparison.OrdinalIgnoreCase)))
            {
                percorsoCreato = full;
                return true;
            }

            var anteprimaNome = t.Length > 40 ? t.Substring(0, 40).Replace('\r', ' ').Replace('\n', ' ') + "…" : t.Replace('\r', ' ').Replace('\n', ' ');
            _voci.Add(new ChatAllegato
            {
                Nome = "Testo: " + anteprimaNome,
                Percorso = full,
                MimeType = "text/plain",
                Bytes = Array.Empty<byte>(),
                Anteprima = null
            });
            percorsoCreato = full;
            return true;
        }
        catch (Exception ex)
        {
            errore = "Allegato testo non riuscito: " + ex.Message;
            return false;
        }
    }

    public void AggiungiBitmap(BitmapSource bmp)
    {
        if (bmp == null)
            return;
        var bytes = CodificaPng(bmp);
        var n = _voci.Count(v => v != null && !v.EPercorso) + 1;
        _voci.Add(new ChatAllegato
        {
            Nome = "immagine_" + n + ".png",
            MimeType = "image/png",
            Bytes = bytes,
            Anteprima = CreaAnteprima(bytes)
        });
    }

    /// <summary>Aggiunge path file/cartella (già normalizzati e ammessi dal caller). Ritorna quanti nuovi.</summary>
    public int AggiungiPercorsi(IEnumerable<string>? percorsi, Func<string, string> etichetta)
    {
        if (percorsi == null)
            return 0;
        var aggiunti = 0;
        foreach (var p in percorsi)
        {
            if (string.IsNullOrWhiteSpace(p))
                continue;
            string full;
            try { full = Path.GetFullPath(p); }
            catch { continue; }
            if (!File.Exists(full) && !Directory.Exists(full))
                continue;
            if (_voci.Any(v => v != null && v.EPercorso
                               && string.Equals(v.Percorso, full, StringComparison.OrdinalIgnoreCase)))
                continue;
            var nome = etichetta != null ? etichetta(full) : (Path.GetFileName(full) ?? full);
            if (string.IsNullOrWhiteSpace(nome))
                nome = full;
            _voci.Add(new ChatAllegato
            {
                Nome = nome,
                Percorso = full,
                MimeType = "",
                Bytes = Array.Empty<byte>(),
                Anteprima = null
            });
            aggiunti++;
        }
        return aggiunti;
    }

    public IReadOnlyList<string> PercorsiPath()
    {
        var list = new List<string>();
        var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in _voci)
        {
            if (v == null || string.IsNullOrWhiteSpace(v.Percorso))
                continue;
            if (!File.Exists(v.Percorso) && !Directory.Exists(v.Percorso))
                continue;
            string full;
            try { full = Path.GetFullPath(v.Percorso); }
            catch { full = v.Percorso; }
            if (!visti.Add(full))
                continue;
            list.Add(full);
        }
        return list;
    }

    public void Rimuovi(ChatAllegato allegato) => _voci.Remove(allegato);

    public void Pulisci() => _voci.Clear();

    public IReadOnlyList<AllegatoImmagineConsultaAi> ImmaginiDaInviare() =>
        _voci.Where(a => a != null && a.Bytes != null && a.Bytes.Length > 0).Select(a => a.ComeImmagine()).ToList();

    private static byte[] CodificaPng(BitmapSource bmp)
    {
        var src = bmp;
        if (bmp.PixelWidth > MaxLatoImmagine || bmp.PixelHeight > MaxLatoImmagine)
        {
            var scala = Math.Min(1.0, (double)MaxLatoImmagine / Math.Max(bmp.PixelWidth, bmp.PixelHeight));
            src = new TransformedBitmap(bmp, new ScaleTransform(scala, scala));
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static BitmapSource CreaAnteprima(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = ms;
        img.DecodePixelWidth = 96;
        img.EndInit();
        img.Freeze();
        return img;
    }
}
