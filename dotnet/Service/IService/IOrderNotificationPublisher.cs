using dotnet.Dtos;

namespace dotnet.Service.IService;

public interface IOrderNotificationPublisher
{
    Task PublishOrderCreatedAsync(CreateOrderResponseDto response, CancellationToken cancellationToken = default);
}
