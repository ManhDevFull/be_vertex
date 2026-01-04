using System.Security.Claims;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using dotnet.Dtos.Cart;

namespace dotnet.Controllers;

[ApiController]
[Route("payment")]
public class PaymentController : ControllerBase
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<PaymentController> _logger;

    public PaymentController(IServiceProvider serviceProvider, ILogger<PaymentController> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    private Payment.Grpc.PaymentRpc.PaymentRpcClient GetPaymentClient()
    {
        var factory = _serviceProvider.GetRequiredService<Grpc.Net.ClientFactory.GrpcClientFactory>();
        return factory.CreateClient<Payment.Grpc.PaymentRpc.PaymentRpcClient>("PaymentServiceClient");
    }

    [Authorize]
    [HttpPost("create")]
    public async Task<IActionResult> CreatePayment([FromBody] CreatePaymentRequestDto request)
    {
        try
        {
            var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userIdStr) || !int.TryParse(userIdStr, out var accountId))
            {
                return Unauthorized();
            }

            var orderId = string.IsNullOrWhiteSpace(request.OrderId)
                ? $"ORDER_{accountId}_{DateTime.UtcNow:yyyyMMddHHmmss}"
                : request.OrderId!;

            var normalizedAmount = NormalizeAmount(request.Amount);
            if (normalizedAmount <= 0)
            {
                return BadRequest(new { error = "Amount must be greater than zero" });
            }

            var paymentClient = GetPaymentClient();

            var grpcRequest = new Payment.Grpc.CreatePaymentRequest
            {
                OrderId = orderId,
                AccountId = accountId,
                Amount = normalizedAmount,
                OrderInfo = request.OrderInfo ?? $"Payment for order {orderId}",
                ReturnUrl = request.ReturnUrl ?? "http://localhost:3000/my-cart/customer-info/shipping-payments/product-confirm",
                AddressId = request.AddressId ?? 0,
                PaymentMethod = request.PaymentMethod ?? string.Empty
            };
            
            if (request.SelectedCartIds != null && request.SelectedCartIds.Count > 0)
            {
                grpcRequest.SelectedCartIds.AddRange(request.SelectedCartIds);
            }

            var response = await paymentClient.CreatePaymentAsync(grpcRequest);

            if (!response.Success)
            {
                return BadRequest(new { error = response.Message });
            }

            return Ok(new
            {
                success = true,
                orderId,
                paymentUrl = response.PaymentUrl,
                qrCode = response.QrCode,
                requestId = response.RequestId,
                message = response.Message
            });
        }
        catch (RpcException rpcEx)
        {
            _logger.LogError(rpcEx, "gRPC error creating payment");
            return StatusCode(500, new
            {
                error = "PaymentService connection failed",
                details = rpcEx.Status.Detail,
                statusCode = rpcEx.StatusCode.ToString()
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating payment");
            return StatusCode(500, new { error = ex.Message, stackTrace = ex.StackTrace });
        }
    }

    [Authorize]
    [HttpGet("status/{orderId}")]
    public async Task<IActionResult> GetPaymentStatus(string orderId)
    {
        try
        {
            var paymentClient = GetPaymentClient();
            var response = await paymentClient.GetPaymentStatusAsync(new Payment.Grpc.GetPaymentStatusRequest
            {
                OrderId = orderId
            });

            return Ok(new
            {
                orderId = response.OrderId,
                status = response.Status,
                momoTransactionId = response.MomoTransactionId,
                responseCode = response.ResponseCode,
                message = response.Message,
                amount = response.Amount
            });
        }
        catch (RpcException rpcEx)
        {
            _logger.LogError(rpcEx, "gRPC error getting payment status");
            return StatusCode(500, new
            {
                error = "PaymentService connection failed",
                details = rpcEx.Status.Detail,
                statusCode = rpcEx.StatusCode.ToString()
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting payment status");
            return StatusCode(500, new { error = ex.Message });
        }
    }

    // POST /payment/manual-create-order/{orderId} - Proxy to PaymentService to trigger order creation
    [HttpPost("manual-create-order/{orderId}")]
    [AllowAnonymous]
    public async Task<IActionResult> ManualCreateOrder(string orderId)
    {
        try
        {
            var paymentClient = GetPaymentClient();
            var response = await paymentClient.ConfirmPaymentAsync(new Payment.Grpc.ConfirmPaymentRequest
            {
                OrderId = orderId
            });

            if (!response.Success && response.Status == "NOT_FOUND")
            {
                return NotFound(new { error = response.Message });
            }

            if (!response.Success)
            {
                return StatusCode(500, new { error = response.Message });
            }

            return Ok(new
            {
                success = true,
                orderCreated = response.OrderCreated,
                message = string.IsNullOrWhiteSpace(response.Message)
                    ? "Order created successfully"
                    : response.Message
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating order for {OrderId}", orderId);
            return StatusCode(500, new { error = ex.Message });
        }
    }

    // POST /payment/verify-and-confirm/{orderId} - Verify payment status and create order if successful
    [HttpPost("verify-and-confirm/{orderId}")]
    [AllowAnonymous]
    public async Task<IActionResult> VerifyAndConfirmOrder(string orderId)
    {
        const int maxRetries = 5;
        const int retryDelayMs = 2000; // 2 giay

        var paymentClient = GetPaymentClient();

        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                var statusResponse = await paymentClient.GetPaymentStatusAsync(
                    new Payment.Grpc.GetPaymentStatusRequest { OrderId = orderId });

                var status = statusResponse.Status?.ToUpperInvariant() ?? "UNKNOWN";
                _logger.LogInformation(
                    "Payment status check (attempt {Attempt}/{MaxRetries}): OrderId={OrderId}, Status={Status}",
                    attempt, maxRetries, orderId, status);

                if (status == "SUCCESS")
                {
                    _logger.LogInformation("Payment successful, creating order for {OrderId}", orderId);

                    var confirmResponse = await paymentClient.ConfirmPaymentAsync(
                        new Payment.Grpc.ConfirmPaymentRequest { OrderId = orderId });

                    if (confirmResponse.Success)
                    {
                        return Ok(new
                        {
                            success = true,
                            orderCreated = confirmResponse.OrderCreated,
                            status = "SUCCESS",
                            message = confirmResponse.Message ?? "Order created successfully.",
                            orderId = orderId
                        });
                    }

                    _logger.LogWarning("Failed to create order via gRPC: {Message}", confirmResponse.Message);
                    return Ok(new
                    {
                        success = true,
                        orderCreated = false,
                        status = "SUCCESS",
                        message = confirmResponse.Message ?? "Payment succeeded. Order might already exist.",
                        orderId = orderId
                    });
                }

                if (status == "PENDING")
                {
                    if (attempt == maxRetries)
                    {
                        _logger.LogInformation(
                            "Max retries reached. User redirected to ReturnUrl, forcing order creation for {OrderId}",
                            orderId);

                        var confirmResponse = await paymentClient.ConfirmPaymentAsync(
                            new Payment.Grpc.ConfirmPaymentRequest { OrderId = orderId });

                        if (confirmResponse.Success)
                        {
                            return Ok(new
                            {
                                success = true,
                                orderCreated = confirmResponse.OrderCreated,
                                status = "SUCCESS",
                                message = confirmResponse.Message ?? "Order created successfully.",
                                orderId = orderId
                            });
                        }
                    }

                    if (attempt < maxRetries)
                    {
                        _logger.LogInformation(
                            "Payment status is PENDING, retrying in {Delay}ms (attempt {Attempt}/{MaxRetries})",
                            retryDelayMs, attempt, maxRetries);
                        await Task.Delay(retryDelayMs);
                        continue;
                    }
                }

                if (status == "FAILED")
                {
                    return Ok(new
                    {
                        success = false,
                        orderCreated = false,
                        status = "FAILED",
                        message = statusResponse.Message ?? "Payment failed.",
                        orderId = orderId
                    });
                }

                if (attempt < maxRetries)
                {
                    _logger.LogWarning("Unknown payment status: {Status}, retrying...", status);
                    await Task.Delay(retryDelayMs);
                    continue;
                }

                return StatusCode(500, new
                {
                    success = false,
                    orderCreated = false,
                    status = "UNKNOWN",
                    message = "Unable to confirm payment status.",
                    orderId = orderId
                });
            }
            catch (RpcException rpcEx)
            {
                _logger.LogError(rpcEx, "gRPC error verifying payment (attempt {Attempt}/{MaxRetries})", attempt, maxRetries);

                if (attempt < maxRetries)
                {
                    await Task.Delay(retryDelayMs);
                    continue;
                }

                return StatusCode(500, new
                {
                    error = "PaymentService connection failed",
                    details = rpcEx.Status.Detail,
                    statusCode = rpcEx.StatusCode.ToString()
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error verifying payment (attempt {Attempt}/{MaxRetries})", attempt, maxRetries);

                if (attempt < maxRetries)
                {
                    await Task.Delay(retryDelayMs);
                    continue;
                }

                return StatusCode(500, new { error = ex.Message });
            }
        }

        return StatusCode(500, new
        {
            success = false,
            orderCreated = false,
            status = "ERROR",
            message = "Unable to confirm payment status after retries.",
            orderId = orderId
        });
    }

    private static long NormalizeAmount(decimal amount)
    {
        return (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero);
    }
}
