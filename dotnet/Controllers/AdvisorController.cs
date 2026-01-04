using Microsoft.AspNetCore.Mvc;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using dotnet.AI;
using be.Service.IService;
using dotnet.Dtos;
using System.Text;
using System.Text.RegularExpressions;

namespace dotnet.Controllers;

[ApiController]
[Route("ai/[controller]")]
public class AdvisorController : ControllerBase
{
    private readonly Kernel _kernel;
    private readonly IProductService _productService;

    public AdvisorController(Kernel kernel, ProductAdvisorPlugin plugin, IProductService productService)
    {
        _kernel = kernel;
        _productService = productService;
    }

    public record AdviceRequest(string Message);
    public record ProductResponse(int Id, string Name, int Price, string Thumbnail, string Url, string Brand, string Description);
    public record AdviceResponse(string Answer, IEnumerable<ProductResponse> Products);

    public class SearchIntent
    {
        public decimal Budget { get; set; }
        public List<string> Categories { get; set; } = new();
        public List<string> Brands { get; set; } = new();
        public string SortBy { get; set; } = "relevance";
        public bool IsComparison { get; set; }
    }

    [HttpPost]
    public async Task<IActionResult> Post([FromBody] AdviceRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Message))
            return BadRequest(new { message = "Bạn cần nhập nội dung tin nhắn." });

        var messageOriginal = req.Message;
        var messageLower = messageOriginal.ToLowerInvariant();

        // 1. Phân tích ý định (Intent Analysis)
        var intent = AnalyzeIntent(messageLower);
        var take = messageLower.Contains("xem thêm") || messageLower.Contains("nhiều") || messageLower.Contains("more") ? 10 : 6;

        // 2. Query DB (Lấy dữ liệu sản phẩm)
        var products = await _productService.SearchProductsAsync(intent.Budget, 20, intent.Categories, intent.Brands.FirstOrDefault());
        
        // Fallback: Nếu có tiền mà không ra sản phẩm -> Thử bỏ lọc giá
        if (!products.Any() && intent.Budget > 0)
        {
            products = await _productService.SearchProductsAsync(0, 20, intent.Categories, intent.Brands.FirstOrDefault());
        }

        // 3. Lọc & Sắp xếp In-memory bổ sung
        if (intent.Brands.Count > 1)
        {
            products = products.Where(p => intent.Brands.Any(b => (p.brand ?? "").ToLower().Contains(b) || (p.name ?? "").ToLower().Contains(b))).ToList();
        }

        if (intent.SortBy == "price_asc") products = products.OrderBy(p => p.variant?.Min(v => v.price) ?? 0).ToList();
        else if (intent.SortBy == "price_desc") products = products.OrderByDescending(p => p.variant?.Min(v => v.price) ?? 0).ToList();

        var finalProducts = products.Take(take).ToList();

        // Convert sang DTO Response
        var productList = finalProducts.Select(p =>
        {
            var price = p.variant?.Any() == true ? p.variant.Min(v => v.price) : 0;
            var thumb = p.imgUrls?.FirstOrDefault() ?? string.Empty;
            var url = $"/detail-product/{p.id}";
            return new ProductResponse(p.id, p.name ?? "Sản phẩm", price, thumb, url, p.brand ?? string.Empty, p.description ?? string.Empty);
        }).ToList();

        // 4. CHUẨN BỊ CONTEXT CHO AI (Prompt Engineering)
        var systemPrompt = """
        Bạn là "Trợ lý Công nghệ Vertex" - một tư vấn viên vui tính, am hiểu và nhiệt tình.
        QUY TẮC ỨNG XỬ:
        1. Nếu khách chào hỏi (VD: "bạn khỏe không", "hi"), hãy trả lời thân thiện, ngắn gọn.
        2. Nếu khách hỏi mua hàng:
           - Dựa CHẶT CHẼ vào danh sách sản phẩm được cung cấp (Context).
           - KHÔNG ĐƯỢC bịa ra sản phẩm không có trong danh sách.
           - Nếu có sản phẩm phù hợp: Hãy khen sản phẩm đó (VD: "Con này pin trâu lắm", "Chụp ảnh siêu nét").
           - Nếu không có sản phẩm phù hợp: Hãy khéo léo xin lỗi và gợi ý sản phẩm gần giống nhất.
        3. Sử dụng Emoji (😄, 📱, 💻, 🚀) để cuộc hội thoại sinh động hơn.
        4. Trình bày câu trả lời thoáng, dễ đọc (gạch đầu dòng).
        """;

        var chatHistory = new ChatHistory();
        chatHistory.AddSystemMessage(systemPrompt);
        chatHistory.AddUserMessage($"Khách hỏi: \"{messageOriginal}\"");

        if (productList.Any())
        {
            var ctx = new StringBuilder();
            ctx.AppendLine("Danh sách sản phẩm hiện có:");
            foreach (var p in productList)
            {
                ctx.AppendLine($"- Tên: {p.Name} | Giá: {p.Price:N0}đ | Hãng: {p.Brand} | Link: {p.Url}");
            }
            chatHistory.AddSystemMessage(ctx.ToString());
        }
        else
        {
            chatHistory.AddSystemMessage("Hệ thống: Không tìm thấy sản phẩm nào khớp trong Database.");
        }

        // =================================================================================
        // 5. CHIẾN THUẬT FALLBACK: THỬ LẦN LƯỢT 5 MODEL (Primary -> Backups)
        // =================================================================================
        
        // Danh sách model ưu tiên (khớp với ServiceId đã đăng ký trong Program.cs)
        string[] modelPriorities = { "primary", "backup1", "backup2", "backup3", "backup4" };

        string finalAnswer = "";
        bool aiSuccess = false;

        foreach (var serviceId in modelPriorities)
        {
            try
            {
                // Lấy service cụ thể theo tên (VD: lấy ông "backup1" ra dùng)
                var chatService = _kernel.GetRequiredService<IChatCompletionService>(serviceId);

                // Gọi AI
                var result = await chatService.GetChatMessageContentAsync(chatHistory);

                if (!string.IsNullOrWhiteSpace(result.Content))
                {
                    finalAnswer = result.Content;
                    aiSuccess = true;
                    // Console.WriteLine($"[AI SUCCESS] Đã trả lời bằng model: {serviceId}"); // Uncomment để debug xem model nào đang chạy
                    break; // Thành công rồi thì thoát vòng lặp ngay!
                }
            }
            catch (Exception ex)
            {
                // Console.WriteLine($"[AI FAIL] Model '{serviceId}' gặp lỗi: {ex.Message}. Đang thử model tiếp theo...");
                // Lỗi thì cứ lẳng lặng bỏ qua, để vòng lặp chạy sang model kế tiếp
            }
        }

        // 6. TRẢ VỀ KẾT QUẢ CUỐI CÙNG
        if (aiSuccess)
        {
            return Ok(new AdviceResponse(finalAnswer, productList));
        }
        else
        {
            // Nếu cả 5 model đều chết (rất hiếm), dùng câu trả lời mặc định
            var fallbackAnswer = productList.Any() 
                ? "Mạng bên mình đang hơi lag xíu, nhưng mình đã tìm được mấy món này hợp với bạn nè 👇" 
                : "Chào bạn, mình có thể giúp gì cho bạn không? (Hệ thống đang bảo trì một chút, bạn thử lại sau nhé! 😅)";

            return Ok(new AdviceResponse(fallbackAnswer, productList));
        }
    }

    // --- CÁC HÀM HELPER (GIỮ NGUYÊN) ---

    private SearchIntent AnalyzeIntent(string message)
    {
        return new SearchIntent
        {
            Budget = ExtractBudget(message),
            Categories = ExtractCategories(message),
            Brands = ExtractBrands(message),
            SortBy = ExtractSortOrder(message),
            IsComparison = message.Contains("so sánh") || message.Contains("khác nhau") || message.Contains("hay là")
        };
    }

    private static decimal ExtractBudget(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return 0;
        var matches = Regex.Matches(message, @"(\d+)\s*(triệu|tr|m|k)?");
        foreach (Match match in matches)
        {
            if (decimal.TryParse(match.Groups[1].Value, out decimal val))
            {
                var unit = match.Groups[2].Value;
                if (unit == "k") val *= 1000;
                else if (unit == "triệu" || unit == "tr" || unit == "m") val *= 1_000_000;
                else if (val < 1000) val *= 1_000_000;
                return val;
            }
        }
        return 0;
    }

    private static List<string> ExtractBrands(string message)
    {
        var brands = new[] { "iphone", "apple", "samsung", "oppo", "xiaomi", "asus", "dell", "hp", "macbook", "ipad", "lenovo", "acer", "sony", "lg", "vivo", "anker" };
        return brands.Where(b => message.Contains(b)).ToList();
    }

    private static string ExtractSortOrder(string message)
    {
        if (message.Contains("rẻ nhất") || message.Contains("thấp nhất") || message.Contains("giá rẻ")) return "price_asc";
        if (message.Contains("đắt nhất") || message.Contains("cao nhất") || message.Contains("xịn nhất")) return "price_desc";
        return "relevance";
    }

    private static List<string> ExtractCategories(string message)
    {
        var categoryMap = new Dictionary<string, string[]>
        {
            { "Smartphones", new[]{"điện thoại","smartphone","đt","mobile","android phone","iphone","ios phone","ios"} },
            { "Laptops", new[]{"laptop","máy tính xách tay","notebook","macbook","máy tính"} },
            { "Tablets", new[]{"tablet","máy tính bảng","ipad"} },
            { "Accessories", new[]{"phụ kiện","tai nghe","headphone","earbuds","sạc","charger","cable","cáp","case","ốp"} },
            { "Gaming Laptops", new[]{"gaming laptop","laptop gaming"} },
            { "Ultrabooks", new[]{"ultrabook","mỏng nhẹ"} },
            { "Headphones", new[]{"tai nghe","headphone","earbuds"} },
            { "Chargers", new[]{"sạc","charger","cục sạc"} },
            { "Android Tablets", new[]{"android tablet"} },
            { "iPads", new[]{"ipad"} },
            { "iOS Phones", new[]{"iphone","ios","apple"} },
            { "Android Phone", new[]{"android","samsung","oppo","xiaomi","vivo"} }
        };

        var result = new List<string>();
        foreach (var kv in categoryMap)
        {
            if (kv.Value.Any(v => message.Contains(v)))
            {
                result.Add(kv.Key);
            }
        }
        if (message.Contains("iphone") || message.Contains("samsung")) result.Add("Smartphones");
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}