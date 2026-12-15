using System;

namespace CodeMasterAI.Helper;

public sealed class ChatCronologiaVoce
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime QuandoUtc { get; set; } = DateTime.UtcNow;
    public string Domanda { get; set; } = "";
    public string Risposta { get; set; } = "";
    public string Anteprima
    {
        get
        {
            var t = (Domanda ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (t.Length <= 80)
                return t;
            return t.Substring(0, 77) + "…";
        }
    }
}
