namespace ChatGate.Models;

public class ChatMessage
{
    public required string Platform { get; set; }
    public required string Html { get; set; }
    public string? User { get; set; }
    public string? Message { get; set; }
    public string? Color { get; set; }

    // FNV-1a, not string.GetHashCode(): that one is randomized per process, so every
    // launch gave the same user a different colour. Shared with the Python sidecars.
    public static string GetUserColor(string username)
    {
        uint hash = 2166136261;
        foreach (char c in username)
        {
            hash ^= c;
            hash *= 16777619;
        }
        return $"hsl({hash % 360}, 80%, 75%)";
    }
}

public class StatsUpdate
{
    public required string Platform { get; set; }
    public double Mps { get; set; }
    public bool IsFiltering { get; set; }
}
