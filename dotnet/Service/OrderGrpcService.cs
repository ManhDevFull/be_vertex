using Grpc.Core;
using dotnet.Dtos;
using dotnet.Service.IService;
using Ecommerce.Ordering.Grpc;

namespace dotnet.Service;

public class OrderGrpcService : OrderRpc.OrderRpcBase
{
    private readonly IOrderService _orderService;
    private readonly ILogger<OrderGrpcService> _logger;

    public OrderGrpcService(IOrderService orderService, ILogger<OrderGrpcService> logger)
    {
        _orderService = orderService;
        _logger = logger;
    }

    public override async Task<CreateOrderFromPaymentResponse> CreateOrderFromPayment(
        CreateOrderFromPaymentRequest request,
        ServerCallContext context)
    {
        if (request == null || request.AccountId <= 0 || string.IsNullOrWhiteSpace(request.OrderId))
        {
            return new CreateOrderFromPaymentResponse
            {
                Success = false,
                Message = "Invalid request payload."
            };
        }

        try
        {
            var dto = new CreateOrderRequestDto
            {
                OrderId = request.OrderId,
                AccountId = request.AccountId,
                AddressId = request.AddressId > 0 ? request.AddressId : null,
                PaymentMethod = string.IsNullOrWhiteSpace(request.PaymentMethod)
                    ? "MOMO"
                    : request.PaymentMethod.Trim(),
                ClearCart = request.ClearCart,
                SelectedCartIds = request.SelectedCartIds?.Count > 0
                    ? request.SelectedCartIds.ToList()
                    : null
            };

            var result = await _orderService.CreateOrdersFromCartAsync(
                request.AccountId,
                dto,
                context.CancellationToken);

            return new CreateOrderFromPaymentResponse
            {
                Success = result.Success,
                Message = "Order created.",
                OrderId = result.OrderId
            };
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogWarning(ex, "Order creation failed: {Message}", ex.Message);
            return new CreateOrderFromPaymentResponse
            {
                Success = false,
                Message = ex.Message
            };
        }
        catch (KeyNotFoundException ex)
        {
            _logger.LogWarning(ex, "Order creation failed: {Message}", ex.Message);
            return new CreateOrderFromPaymentResponse
            {
                Success = false,
                Message = ex.Message
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled error creating order for payment {OrderId}", request.OrderId);
            return new CreateOrderFromPaymentResponse
            {
                Success = false,
                Message = "Internal error while creating order."
            };
        }
    }
}
