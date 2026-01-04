using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using NotifyService.Hubs;
using NotifyService.Models;
using NotifyService.Options;
using NotifyService.Repositories;
using StackExchange.Redis;

namespace NotifyService.Services;

public class OrderQueueWorker : BackgroundService
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
    private readonly IConnectionMultiplexer _connection;
    private readonly IServiceProvider _serviceProvider;
    private readonly RedisOptions _redisOptions;
    private readonly ILogger<OrderQueueWorker> _logger;
    private readonly IHubContext<NotificationHub> _hubContext;

    public OrderQueueWorker(
        IConnectionMultiplexer connection,
        IServiceProvider serviceProvider,
        IOptions<RedisOptions> redisOptions,
        ILogger<OrderQueueWorker> logger,
        IHubContext<NotificationHub> hubContext)
    {
        _connection = connection;
        _serviceProvider = serviceProvider;
        _redisOptions = redisOptions.Value;
        _logger = logger;
        _hubContext = hubContext;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var db = _connection.GetDatabase();
        _logger.LogInformation("Bat dau lang nghe Redis queue {Queue}", _redisOptions.QueueKey);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var raw = await db.ListLeftPopAsync(_redisOptions.QueueKey);
                if (!raw.HasValue)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                    continue;
                }

                var rawString = raw.ToString();
                var order = JsonSerializer.Deserialize<OrderMessage>(rawString, SerializerOptions);
                if (order is null)
                {
                    _logger.LogWarning("Bo qua ban ghi vi parse loi: {Payload}", rawString);
                    // tra lai queue de khong mat message
                    await db.ListRightPushAsync(_redisOptions.QueueKey, rawString);
                    continue;
                }

                await HandleOrderAsync(order, rawString, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Loi khi doc Redis queue");
                // khi co loi, khong mat message: day tra ve queue chinh
                // (khong co rawString o day, nen chi delay de tranh loop nhanh)
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
    }

    private async Task HandleOrderAsync(OrderMessage order, string rawPayload, CancellationToken cancellationToken)
    {
        // Xu ly 1 don: luu DB notify va push realtime
        using var scope = _serviceProvider.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<INotifyRepository>();

        if (order.OrderId <= 0)
        {
            _logger.LogWarning("orderId khong phai so hop le, tra lai queue. Payload: {Payload}", rawPayload);
            await _connection.GetDatabase().ListRightPushAsync(_redisOptions.QueueKey, rawPayload);
            return;
        }

        var fallbackContent =
            $"Items: {order.Items} | Payment: {order.PaymentMethod ?? "Unknown"} ({order.StatusPay ?? ""})";

        var notification = new NotificationRecord
        {
            OrderId = order.OrderId,
            Title = string.IsNullOrWhiteSpace(order.Title) ? $"Don hang {order.OrderId}" : order.Title,
            Content = string.IsNullOrWhiteSpace(order.Content) ? fallbackContent : order.Content,
            StatusOrder = order.StatusOrder ?? string.Empty,
            StatusPay = order.StatusPay ?? string.Empty,
            PaymentMethod = order.PaymentMethod ?? string.Empty,
            Items = order.Items,
            OrderToken = order.OrderToken ?? string.Empty,
            IsRead = false,
            CreatedAt = order.CreatedAt == default ? DateTime.UtcNow : order.CreatedAt
        };

        var id = await repository.InsertNotificationAsync(notification);
        notification.Id = id;

        await _hubContext.Clients.All.SendAsync("orderCreated", new
        {
            notification.Id,
            notification.OrderId,
            notification.Title,
            notification.Content,
            notification.StatusOrder,
            notification.StatusPay,
            notification.PaymentMethod,
            notification.Items,
            notification.OrderToken,
            notification.IsRead,
            notification.CreatedAt
        }, cancellationToken: cancellationToken);

        _logger.LogInformation("Da luu notify {NotificationId} cho order {OrderId}", id, order.OrderId);
    }
}
