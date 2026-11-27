namespace Playout;

public sealed class LiveEvent
{
    public string Name { get; set; } = "EN VIVO";
    public string Url { get; set; } = "";
    public DateTime Start { get; set; } = DateTime.Now;
    public int Minutes { get; set; } = 60;

    public string Label => $"{Start:dd/MM HH:mm} · {Name} · {Minutes} min";
}
