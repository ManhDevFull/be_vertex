using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PaymentService.Data;
using PaymentService.Services;
using PaymentService.Models;
using PaymentService.Dtos;

namespace PaymentService.Controllers
{
    [ApiController]
    [Route("[controller]")]
    public class PaymentController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly MoMoService _momoService;
        private readonly VnPayPaymentProvider _vnPayProvider;
        private readonly ILogger<PaymentController> _logger;
        private readonly PaymentOrderService _orderService;

        public PaymentController(
            AppDbContext db, 
            MoMoService momoService,
            VnPayPaymentProvider vnPayProvider,
            ILogger<PaymentController> logger,
            PaymentOrderService orderService)
        {
            _db = db;
            _momoService = momoService;
            _vnPayProvider = vnPayProvider;
            _logger = logger;
            _orderService = orderService;
        }

        // POST /payment/create - create payment (MoMo/VNPAY)
        [HttpPost("create")]
        public async Task<IActionResult> CreatePayment([FromBody] CreatePaymentRequestDto request)
        {
            if (request == null)
            {
                return BadRequest(new { success = false, message = "Request body is required" });
            }

            var normalizedAmount = NormalizeAmount(request.Amount);
            if (normalizedAmount <= 0)
            {
                return BadRequest(new { success = false, message = "Amount must be greater than zero" });
            }

            var orderId = string.IsNullOrWhiteSpace(request.OrderId)
                ? Guid.NewGuid().ToString("N")
                : request.OrderId.Trim();

            var accountId = request.AccountId ?? 0;
            var orderInfo = string.IsNullOrWhiteSpace(request.OrderInfo)
                ? $"Order {orderId}"
                : request.OrderInfo.Trim();

            var existing = await _db.PaymentTransactions
                .FirstOrDefaultAsync(t => t.OrderId == orderId);

            if (existing != null && existing.Status.Equals("SUCCESS", StringComparison.OrdinalIgnoreCase))
            {
                return Conflict(new
                {
                    success = false,
                    message = "Order already paid",
                    orderId = existing.OrderId,
                    paymentUrl = existing.PaymentUrl,
                    requestId = existing.RequestId
                });
            }

            var requestId = Guid.NewGuid().ToString("N");
            var paymentMethod = NormalizePaymentMethod(request.PaymentMethod);
            if (paymentMethod == null)
            {
                return BadRequest(new
                {
                    success = false,
                    message = "Unsupported payment method. Use 'momo' or 'vnpay'."
                });
            }

            var extraData = request.SelectedCartIds != null && request.SelectedCartIds.Count > 0
                ? string.Join(",", request.SelectedCartIds.Distinct())
                : string.Empty;

            var transaction = existing ?? new PaymentTransaction
            {
                CreatedAt = DateTime.UtcNow
            };

            transaction.OrderId = orderId;
            transaction.AccountId = accountId;
            transaction.RequestId = requestId;
            transaction.Amount = normalizedAmount;
            transaction.OrderInfo = orderInfo;
            transaction.SelectedCartIds = string.IsNullOrWhiteSpace(extraData) ? null : extraData;
            transaction.AddressId = request.AddressId;
            transaction.UpdatedAt = DateTime.UtcNow;

            string? paymentUrl;
            string? qrCode;
            string? message;
            if (paymentMethod == "vnpay")
            {
                var vnPayResult = await _vnPayProvider.CreatePaymentAsync(
                    transaction,
                    request.ReturnUrl ?? string.Empty,
                    GetClientIp());

                if (!vnPayResult.Success)
                {
                    return BadRequest(new
                    {
                        success = false,
                        message = vnPayResult.Message ?? "Failed to create payment"
                    });
                }

                transaction.PartnerCode = _vnPayProvider.TmnCode;
                paymentUrl = vnPayResult.PaymentUrl;
                qrCode = null;
                message = vnPayResult.Message ?? "Payment created successfully";
            }
            else
            {
                var momoResult = await _momoService.CreatePaymentAsync(
                    requestId: requestId,
                    orderId: orderId,
                    amount: normalizedAmount,
                    orderInfo: orderInfo,
                    returnUrl: request.ReturnUrl ?? string.Empty,
                    extraData: extraData
                );

                if (!momoResult.Success)
                {
                    return BadRequest(new
                    {
                        success = false,
                        message = momoResult.Message ?? "Failed to create payment"
                    });
                }

                transaction.PartnerCode = _momoService.PartnerCode;
                paymentUrl = momoResult.PaymentUrl;
                qrCode = momoResult.QrCode;
                message = momoResult.Message ?? "Payment created successfully";
            }

            transaction.PaymentUrl = paymentUrl;
            transaction.QrCode = qrCode;
            transaction.Status = "PENDING";

            if (existing == null)
            {
                _db.PaymentTransactions.Add(transaction);
            }
            else
            {
                _db.PaymentTransactions.Update(transaction);
            }

            await _db.SaveChangesAsync();

            return Ok(new
            {
                success = true,
                orderId,
                paymentUrl = paymentUrl ?? string.Empty,
                qrCode = qrCode ?? string.Empty,
                requestId,
                message = message ?? "Payment created successfully"
            });
        }

        // POST /payment/callback - MoMo IPN (Instant Payment Notification)
        [HttpPost("callback")]
        public async Task<IActionResult> Callback([FromBody] MoMoCallbackRequest request)
        {
            _logger.LogInformation("MoMo callback received: OrderId={OrderId}, ResultCode={ResultCode}, Amount={Amount}", 
                request?.orderId, request?.resultCode, request?.amount);
            
            try
            {
                if (request == null)
                {
                    _logger.LogWarning("MoMo callback request is null");
                    return BadRequest(new { error = "Request body is required" });
                }

                // Verify signature
                var rawData = $"accessKey={_momoService.AccessKey}&amount={request.amount}&extraData={request.extraData}&message={request.message}&orderId={request.orderId}&orderInfo={request.orderInfo}&orderType={request.orderType}&partnerCode={request.partnerCode}&payType={request.payType}&requestId={request.requestId}&responseTime={request.responseTime}&resultCode={request.resultCode}&transId={request.transId}";
                if (!_momoService.VerifySignature(rawData, request.signature))
                {
                    _logger.LogWarning("Invalid signature in MoMo callback for order {OrderId}", request.orderId);
                    return BadRequest(new { error = "Invalid signature" });
                }

                // Find transaction
                var transaction = await _db.PaymentTransactions
                    .FirstOrDefaultAsync(t => t.OrderId == request.orderId);

                if (transaction == null)
                {
                    _logger.LogWarning("Transaction not found for order {OrderId}", request.orderId);
                    return NotFound(new { error = "Transaction not found" });
                }

                // Update transaction status
                transaction.MoMoTransactionId = request.transId.ToString();
                transaction.ResponseCode = request.resultCode.ToString();
                transaction.Message = request.message;
                transaction.Signature = request.signature;
                transaction.UpdatedAt = DateTime.UtcNow;

                if (request.resultCode == 0)
                {
                    transaction.Status = "SUCCESS";
                    transaction.PaidAt = DateTime.UtcNow;
                    _logger.LogInformation("Payment successful for order {OrderId}, transaction {TransId}", request.orderId, request.transId);
                }
                else
                {
                    transaction.Status = "FAILED";
                    _logger.LogWarning("Payment failed for order {OrderId}: {Message}", request.orderId, request.message);
                }

                await _db.SaveChangesAsync();

                if (request.resultCode == 0)
                {
                    var result = await _orderService.ConfirmAndCreateOrderAsync(
                        transaction.OrderId,
                        HttpContext.RequestAborted);
                    if (!result.Success)
                    {
                        _logger.LogError("Order creation failed for {OrderId}: {Message}", request.orderId, result.Message);
                    }
                }

                // Return success response to MoMo
                return Ok(new
                {
                    resultCode = 0,
                    message = "Success"
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing MoMo callback");
                return StatusCode(500, new { error = "Internal server error" });
            }
        }

        // GET /payment/vnpay-ipn - VNPAY IPN (Instant Payment Notification)
        [HttpGet("vnpay-ipn")]
        public async Task<IActionResult> VnPayIpn()
        {
            var queryParams = Request.Query
                .Where(q => q.Key.StartsWith("vnp_", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(q => q.Key, q => q.Value.ToString(), StringComparer.OrdinalIgnoreCase);

            queryParams.TryGetValue("vnp_TxnRef", out var orderId);
            queryParams.TryGetValue("vnp_ResponseCode", out var responseCode);

            _logger.LogInformation("VNPAY IPN received: OrderId={OrderId}, ResponseCode={ResponseCode}",
                orderId, responseCode);

            try
            {
                if (queryParams.Count == 0)
                {
                    _logger.LogWarning("VNPAY IPN request is empty");
                    return BadRequest(new { error = "Query parameters are required" });
                }

                queryParams.TryGetValue("vnp_SecureHash", out var secureHash);
                if (!_vnPayProvider.VerifySignature(queryParams, secureHash ?? string.Empty))
                {
                    _logger.LogWarning("Invalid signature in VNPAY IPN for order {OrderId}", orderId);
                    return Ok(new { RspCode = "97", Message = "Invalid signature" });
                }

                if (string.IsNullOrWhiteSpace(orderId))
                {
                    return Ok(new { RspCode = "01", Message = "Transaction not found" });
                }

                var transaction = await _db.PaymentTransactions
                    .FirstOrDefaultAsync(t => t.OrderId == orderId);

                if (transaction == null)
                {
                    _logger.LogWarning("Transaction not found for order {OrderId}", orderId);
                    return Ok(new { RspCode = "01", Message = "Transaction not found" });
                }

                queryParams.TryGetValue("vnp_TransactionStatus", out var transactionStatus);
                queryParams.TryGetValue("vnp_TransactionNo", out var transactionNo);
                queryParams.TryGetValue("vnp_Message", out var vnpMessage);

                var isSuccess = string.Equals(responseCode, "00", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(transactionStatus, "00", StringComparison.OrdinalIgnoreCase);

                transaction.MoMoTransactionId = string.IsNullOrWhiteSpace(transactionNo)
                    ? transaction.MoMoTransactionId
                    : transactionNo;
                transaction.ResponseCode = !string.IsNullOrWhiteSpace(responseCode)
                    ? responseCode
                    : transactionStatus;
                transaction.Message = !string.IsNullOrWhiteSpace(vnpMessage)
                    ? vnpMessage
                    : isSuccess ? "VNPAY payment successful" : "VNPAY payment failed";
                transaction.Signature = secureHash;
                transaction.UpdatedAt = DateTime.UtcNow;

                if (isSuccess)
                {
                    transaction.Status = "SUCCESS";
                    transaction.PaidAt = DateTime.UtcNow;
                    _logger.LogInformation("VNPAY payment successful for order {OrderId}", orderId);
                }
                else
                {
                    transaction.Status = "FAILED";
                    _logger.LogWarning("VNPAY payment failed for order {OrderId}", orderId);
                }

                await _db.SaveChangesAsync();

                if (isSuccess)
                {
                    var result = await _orderService.ConfirmAndCreateOrderAsync(
                        transaction.OrderId,
                        HttpContext.RequestAborted);
                    if (!result.Success)
                    {
                        _logger.LogError("Order creation failed for {OrderId}: {Message}", orderId, result.Message);
                    }
                }

                return Ok(new { RspCode = "00", Message = "Confirm Success" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing VNPAY IPN");
                return StatusCode(500, new { error = "Internal server error" });
            }
        }

        // POST /payment/manual-create-order/{orderId} - Trigger order creation when payment callback cannot reach localhost
        [HttpPost("verify-and-confirm/{orderId}")]
        public async Task<IActionResult> ManualCreateOrder(string orderId)
        {
            try
            {
                _logger.LogInformation("Manual order creation requested for order {OrderId}", orderId);

                var result = await _orderService.ConfirmAndCreateOrderAsync(
                    orderId,
                    HttpContext.RequestAborted);

                if (!result.Success && result.Status == "NOT_FOUND")
                {
                    return NotFound(new { error = result.Message });
                }

                if (!result.Success)
                {
                    return StatusCode(500, new { error = result.Message });
                }

                return Ok(new
                {
                    success = true,
                    message = result.Message,
                    orderId = orderId
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error manually creating order for {OrderId}", orderId);
                return StatusCode(500, new { error = ex.Message });
            }
        }

        // GET /payment/status/{orderId} - Check payment status
        [HttpGet("status/{orderId}")]
        public async Task<IActionResult> GetStatus(string orderId)
        {
            try
            {
                var transaction = await _db.PaymentTransactions
                    .FirstOrDefaultAsync(t => t.OrderId == orderId);

                if (transaction == null)
                {
                    return NotFound(new { error = "Transaction not found" });
                }

                return Ok(new
                {
                    orderId = transaction.OrderId,
                    status = transaction.Status,
                amount = transaction.Amount,
                momoTransactionId = transaction.MoMoTransactionId,
                responseCode = transaction.ResponseCode,
                message = transaction.Message,
                paidAt = transaction.PaidAt
            });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting payment status");
                return StatusCode(500, new { error = ex.Message });
            }
        }

        private static string? NormalizePaymentMethod(string? paymentMethod)
        {
            if (string.IsNullOrWhiteSpace(paymentMethod))
            {
                return "momo";
            }

            var normalized = paymentMethod.Trim().ToLowerInvariant();
            return normalized is "momo" or "vnpay" ? normalized : null;
        }

        private string GetClientIp()
        {
            var remoteIp = HttpContext.Connection.RemoteIpAddress;
            if (remoteIp == null)
            {
                return "127.0.0.1";
            }

            if (remoteIp.IsIPv4MappedToIPv6)
            {
                remoteIp = remoteIp.MapToIPv4();
            }

            return remoteIp.ToString();
        }

        private static long NormalizeAmount(decimal amount)
        {
            return (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero);
        }
    }
}

