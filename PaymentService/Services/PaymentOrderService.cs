using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Ecommerce.Ordering.Grpc;
using PaymentService.Data;
using PaymentService.Models;

namespace PaymentService.Services;

public class PaymentOrderResult
{
    public bool Success { get; set; }
    public bool OrderCreated { get; set; }
    public string Status { get; set; } = "UNKNOWN";
    public string Message { get; set; } = string.Empty;
}

public class PaymentOrderService
{
    private readonly AppDbContext _db;
    private readonly OrderRpc.OrderRpcClient _orderClient;
    private readonly ILogger<PaymentOrderService> _logger;
    private readonly string _vnPayTmnCode;

    public PaymentOrderService(
        AppDbContext db,
        OrderRpc.OrderRpcClient orderClient,
        ILogger<PaymentOrderService> logger,
        IConfiguration config)
    {
        _db = db;
        _orderClient = orderClient;
        _logger = logger;
        _vnPayTmnCode = config.GetSection("VnPay")["TmnCode"] ?? string.Empty;
    }

    public async Task<PaymentOrderResult> ConfirmAndCreateOrderAsync(
        string orderId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(orderId))
        {
            return new PaymentOrderResult
            {
                Success = false,
                Status = "INVALID",
                Message = "OrderId is required."
            };
        }

        var transaction = await _db.PaymentTransactions
            .FirstOrDefaultAsync(t => t.OrderId == orderId, cancellationToken);

        if (transaction == null)
        {
            return new PaymentOrderResult
            {
                Success = false,
                Status = "NOT_FOUND",
                Message = "Transaction not found."
            };
        }

        var alreadyCreated = transaction.OrderCreatedAt.HasValue;

        if (!string.Equals(transaction.Status, "SUCCESS", StringComparison.OrdinalIgnoreCase))
        {
            transaction.Status = "SUCCESS";
            transaction.PaidAt = DateTime.UtcNow;
            transaction.UpdatedAt = DateTime.UtcNow;
        }

        if (alreadyCreated)
        {
            await _db.SaveChangesAsync(cancellationToken);
            return new PaymentOrderResult
            {
                Success = true,
                Status = transaction.Status,
                OrderCreated = true,
                Message = "Order already created."
            };
        }

        var selectedIds = ParseSelectedCartIds(transaction.SelectedCartIds);
        var paymentMethod = ResolvePaymentMethod(transaction);
        var request = new CreateOrderFromPaymentRequest
        {
            OrderId = transaction.OrderId,
            AccountId = transaction.AccountId,
            AddressId = transaction.AddressId ?? 0,
            PaymentMethod = paymentMethod,
            ClearCart = true
        };
        if (selectedIds.Count > 0)
        {
            request.SelectedCartIds.AddRange(selectedIds);
        }

        try
        {
            var response = await _orderClient.CreateOrderFromPaymentAsync(
                request,
                cancellationToken: cancellationToken);

            if (response.Success)
            {
                transaction.OrderCreatedAt = DateTime.UtcNow;
                transaction.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(cancellationToken);

                return new PaymentOrderResult
                {
                    Success = true,
                    Status = transaction.Status,
                    OrderCreated = true,
                    Message = "Order created successfully."
                };
            }

            if (response.Message.Contains("Cart is empty", StringComparison.OrdinalIgnoreCase))
            {
                transaction.OrderCreatedAt = DateTime.UtcNow;
                transaction.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(cancellationToken);

                return new PaymentOrderResult
                {
                    Success = true,
                    Status = transaction.Status,
                    OrderCreated = true,
                    Message = "Order was already created."
                };
            }

            await _db.SaveChangesAsync(cancellationToken);
            return new PaymentOrderResult
            {
                Success = false,
                Status = transaction.Status,
                OrderCreated = false,
                Message = string.IsNullOrWhiteSpace(response.Message)
                    ? "Failed to create order."
                    : response.Message
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create order via gRPC for {OrderId}", orderId);
            await _db.SaveChangesAsync(cancellationToken);
            return new PaymentOrderResult
            {
                Success = false,
                Status = transaction.Status,
                OrderCreated = false,
                Message = "Error creating order."
            };
        }
    }

    private static List<int> ParseSelectedCartIds(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new List<int>();
        }

        var ids = new List<int>();
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
                && id > 0)
            {
                ids.Add(id);
            }
        }
        return ids;
    }

    private string ResolvePaymentMethod(PaymentTransaction transaction)
    {
        if (string.Equals(transaction.PartnerCode, "VNPAY", StringComparison.OrdinalIgnoreCase))
        {
            return "VNPAY";
        }

        if (!string.IsNullOrWhiteSpace(_vnPayTmnCode)
            && string.Equals(transaction.PartnerCode, _vnPayTmnCode, StringComparison.OrdinalIgnoreCase))
        {
            return "VNPAY";
        }

        return "MOMO";
    }
}
