namespace Playout;

public sealed class StreamDestination
{
    public string Name { get; set; } = "";
    public string Platform { get; set; } = "YouTube";
    public string Server { get; set; } = "";
    public string Key { get; set; } = "";
    public bool Enabled { get; set; } = true;

    public override string ToString() => Name;
}
