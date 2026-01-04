namespace NotifyService.Models;

public class NotificationRecord
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string StatusOrder { get; set; } = string.Empty;
    public string StatusPay { get; set; } = string.Empty;
    public string PaymentMethod { get; set; } = string.Empty;
    public int Items { get; set; }
    public string OrderToken { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }
}
