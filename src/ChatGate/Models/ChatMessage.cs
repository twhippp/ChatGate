namespace ChatGate.Models;

public class ChatMessage
{
    public required string Platform { get; set; }
    public required string Html { get; set; }
    public string? User { get; set; }
    public string? Message { get; set; }
    public string? Color { get; set; }

    public static string GetUserColor(string username)
    {
        int hash = Math.Abs(username.GetHashCode());
        int hue = hash % 360;
        return $"hsl({hue}, 80%, 75%)";
    }
}

public class StatsUpdate
{
    public required string Platform { get; set; }
    public double Mps { get; set; }
    public bool IsFiltering { get; set; }
}
