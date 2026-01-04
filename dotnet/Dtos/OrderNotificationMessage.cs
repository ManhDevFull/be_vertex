namespace dotnet.Dtos;

public class OrderNotificationMessage
{
    public int OrderId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string? StatusOrder { get; set; }
    public string? StatusPay { get; set; }
    public string? PaymentMethod { get; set; }
    public int Items { get; set; }
    public string? OrderToken { get; set; }
}
