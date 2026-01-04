using System.Text.Json;
using dotnet.Dtos;
using dotnet.Options;
using dotnet.Service.IService;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace dotnet.Service;

public class OrderNotificationPublisher : IOrderNotificationPublisher
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
    private readonly IConnectionMultiplexer _connection;
    private readonly RedisOptions _options;
    private readonly ILogger<OrderNotificationPublisher> _logger;

    public OrderNotificationPublisher(
        IConnectionMultiplexer connection,
        IOptions<RedisOptions> options,
        ILogger<OrderNotificationPublisher> logger)
    {
        _connection = connection;
        _options = options.Value;
        _logger = logger;
    }

    public async Task PublishOrderCreatedAsync(CreateOrderResponseDto response, CancellationToken cancellationToken = default)
    {
        if (response == null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_options.QueueKey))
        {
            _logger.LogWarning("Redis queue key is not configured; skipping order notification.");
            return;
        }

        var title = $"Order #{response.OrderId} created";
        var content =
            $"Items: {response.Items} | Payment: {response.PaymentMethod} ({response.StatusPay})";

        var message = new OrderNotificationMessage
        {
            OrderId = response.OrderId,
            Title = title,
            Content = content,
            CreatedAt = DateTime.UtcNow,
            StatusOrder = response.StatusOrder,
            StatusPay = response.StatusPay,
            PaymentMethod = response.PaymentMethod,
            Items = response.Items,
            OrderToken = response.OrderToken
        };

        try
        {
            var payload = JsonSerializer.Serialize(message, SerializerOptions);
            var db = _connection.GetDatabase();
            await db.ListRightPushAsync(_options.QueueKey, payload);
            _logger.LogInformation("Queued order notification for OrderId {OrderId}", response.OrderId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to enqueue order notification for OrderId {OrderId}", response.OrderId);
        }
    }
}
