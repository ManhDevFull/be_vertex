using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using PaymentService.Dtos;
using PaymentService.Models;

namespace PaymentService.Services
{
    public class VnPayPaymentProvider
    {
        private const string DefaultPaymentUrl = "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html";
        private readonly ILogger<VnPayPaymentProvider> _logger;
        private readonly string _tmnCode;
        private readonly string _hashSecret;
        private readonly string _paymentUrl;
        private readonly string? _returnUrl;
        private readonly string? _ipnUrl;
        private readonly string? _bankCode;

        public string TmnCode => _tmnCode;

        public VnPayPaymentProvider(IConfiguration config, ILogger<VnPayPaymentProvider> logger)
        {
            _logger = logger;

            var vnPayConfig = config.GetSection("VnPay");
            _tmnCode = (vnPayConfig["TmnCode"] ?? string.Empty).Trim();
            _hashSecret = (vnPayConfig["HashSecret"] ?? string.Empty).Trim();
            _paymentUrl = (vnPayConfig["BaseUrl"] ?? vnPayConfig["Url"] ?? DefaultPaymentUrl).Trim();
            _returnUrl = string.IsNullOrWhiteSpace(vnPayConfig["ReturnUrl"]) ? null : vnPayConfig["ReturnUrl"]!.Trim();
            _ipnUrl = string.IsNullOrWhiteSpace(vnPayConfig["IpnUrl"]) ? null : vnPayConfig["IpnUrl"]!.Trim();
            _bankCode = string.IsNullOrWhiteSpace(vnPayConfig["BankCode"]) ? null : vnPayConfig["BankCode"]!.Trim();
        }

        public Task<VnPayPaymentResult> CreatePaymentAsync(
            PaymentTransaction transaction,
            string returnUrl,
            string ipAddress)
        {
            if (transaction == null)
            {
                throw new ArgumentNullException(nameof(transaction));
            }

            if (string.IsNullOrWhiteSpace(_tmnCode) || string.IsNullOrWhiteSpace(_hashSecret))
            {
                _logger.LogWarning("VNPAY credentials not configured");
                return Task.FromResult(new VnPayPaymentResult
                {
                    Success = false,
                    Message = "VNPAY payment gateway not configured"
                });
            }

            var resolvedReturnUrl = string.IsNullOrWhiteSpace(returnUrl) ? _returnUrl : returnUrl.Trim();
            if (string.IsNullOrWhiteSpace(resolvedReturnUrl))
            {
                _logger.LogWarning("VNPAY return URL is missing");
                return Task.FromResult(new VnPayPaymentResult
                {
                    Success = false,
                    Message = "VNPAY return URL is required"
                });
            }

            var safeIp = string.IsNullOrWhiteSpace(ipAddress) ? "127.0.0.1" : ipAddress;
            var orderInfo = string.IsNullOrWhiteSpace(transaction.OrderInfo)
                ? $"Order {transaction.OrderId}"
                : transaction.OrderInfo;

            var now = DateTime.UtcNow.AddHours(7);
            var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["vnp_Version"] = "2.1.0",
                ["vnp_Command"] = "pay",
                ["vnp_TmnCode"] = _tmnCode,
                ["vnp_Amount"] = checked(transaction.Amount * 100).ToString(CultureInfo.InvariantCulture),
                ["vnp_CurrCode"] = "VND",
                ["vnp_TxnRef"] = transaction.OrderId,
                ["vnp_OrderInfo"] = orderInfo,
                ["vnp_OrderType"] = "other",
                ["vnp_Locale"] = "vn",
                ["vnp_ReturnUrl"] = resolvedReturnUrl,
                ["vnp_IpAddr"] = safeIp,
                ["vnp_CreateDate"] = now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
                ["vnp_ExpireDate"] = now.AddMinutes(15).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
            };

            if (!string.IsNullOrWhiteSpace(_ipnUrl))
            {
                parameters["vnp_IpnUrl"] = _ipnUrl!;
            }

            if (!string.IsNullOrWhiteSpace(_bankCode))
            {
                parameters["vnp_BankCode"] = _bankCode!;
            }

            var hashData = BuildQueryString(parameters);
            var secureHash = ComputeHmacSha512(hashData, _hashSecret);
            var queryString = BuildQueryString(parameters);
            var paymentUrl = $"{_paymentUrl}?{queryString}&vnp_SecureHash={secureHash}";

            return Task.FromResult(new VnPayPaymentResult
            {
                Success = true,
                PaymentUrl = paymentUrl,
                Message = "VNPAY payment created successfully"
            });
        }

        public bool VerifySignature(IDictionary<string, string> vnpParams, string receivedSignature)
        {
            if (string.IsNullOrWhiteSpace(receivedSignature))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(_hashSecret))
            {
                _logger.LogWarning("VNPAY hash secret not configured");
                return false;
            }

            var filtered = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var kvp in vnpParams)
            {
                if (string.IsNullOrWhiteSpace(kvp.Value))
                {
                    continue;
                }

                if (kvp.Key.Equals("vnp_SecureHash", StringComparison.OrdinalIgnoreCase)
                    || kvp.Key.Equals("vnp_SecureHashType", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                filtered[kvp.Key] = kvp.Value;
            }

            var hashData = BuildQueryString(filtered);
            var computed = ComputeHmacSha512(hashData, _hashSecret);
            return string.Equals(computed, receivedSignature, StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildQueryString(SortedDictionary<string, string> parameters)
        {
            var items = new List<string>(parameters.Count);
            foreach (var kvp in parameters)
            {
                if (string.IsNullOrWhiteSpace(kvp.Value))
                {
                    continue;
                }

                var key = WebUtility.UrlEncode(kvp.Key);
                var value = WebUtility.UrlEncode(kvp.Value);
                items.Add($"{key}={value}");
            }

            return string.Join("&", items);
        }

        private static string ComputeHmacSha512(string message, string secretKey)
        {
            var keyBytes = Encoding.UTF8.GetBytes(secretKey);
            var messageBytes = Encoding.UTF8.GetBytes(message);

            using var hmac = new HMACSHA512(keyBytes);
            var hashBytes = hmac.ComputeHash(messageBytes);
            return BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant();
        }
    }
}
