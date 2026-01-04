namespace NotifyService.Models;

public class OrderMessage
{
    public int OrderId { get; set; }
    public string Title { get; set; } = string.Empty;   // tieu de thong bao
    public string Content { get; set; } = string.Empty; // noi dung thong bao
    public DateTime CreatedAt { get; set; }             // thoi gian tao notify
    public string? StatusOrder { get; set; }
    public string? StatusPay { get; set; }
    public string? PaymentMethod { get; set; }
    public int Items { get; set; }
    public string? OrderToken { get; set; }
}
