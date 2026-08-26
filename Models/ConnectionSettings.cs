namespace BlindBop.Models;

public sealed class ConnectionSettings
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 6600;
    public string Password { get; set; } = string.Empty;
    public bool Remember { get; set; } = true;
}
