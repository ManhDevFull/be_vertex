namespace NotifyService.Options;

public class RedisOptions
{
    // Chuoi ket noi Redis: host:port,user=...,password=...
    public string ConnectionString { get; set; } = string.Empty;

    // Ten key list trong Redis dung lam queue
    public string QueueKey { get; set; } = "queue:orders";
}
