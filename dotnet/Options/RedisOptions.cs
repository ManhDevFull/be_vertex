namespace dotnet.Options;

public class RedisOptions
{
    public string ConnectionString { get; set; } = "localhost:6379";
    public string QueueKey { get; set; } = "queue:orders";
    public string DashboardSummaryKey { get; set; } = "cache:admin:dashboard:summary";
    public int DashboardSummaryTtlSeconds { get; set; } = 60;
}
