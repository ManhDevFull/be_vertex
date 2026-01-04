namespace PaymentService.Dtos;

public class VnPayPaymentResult
{
    public bool Success { get; set; }
    public string? PaymentUrl { get; set; }
    public string? Message { get; set; }
}
