using System.Text.Json;

namespace dotnet.Dtos;

public class CartItemDto
{
    public int cartId { get; set; }
    public int variantId { get; set; }
    public int productId { get; set; }
    public string productName { get; set; } = string.Empty;
    public string? imageUrl { get; set; }
    public string? color { get; set; }
    public Dictionary<string, string>? variantAttributes { get; set; }
    public int unitPrice { get; set; }
    public int quantity { get; set; }

    public static string? ExtractColor(string? valueVariantJson)
    {
        return ExtractColor(ExtractAttributes(valueVariantJson));
    }

    public static string? ExtractColor(Dictionary<string, string>? attributes)
    {
        if (attributes == null || attributes.Count == 0)
        {
            return null;
        }

        foreach (var pair in attributes)
        {
            if (string.Equals(pair.Key, "color", StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value;
            }
        }

        return null;
    }

    public static Dictionary<string, string>? ExtractAttributes(string? valueVariantJson)
    {
        if (string.IsNullOrWhiteSpace(valueVariantJson))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(valueVariantJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var value = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString(),
                    JsonValueKind.Number => prop.Value.ToString(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => prop.Value.ToString()
                };

                if (!string.IsNullOrWhiteSpace(value))
                {
                    result[prop.Name] = value;
                }
            }

            return result.Count > 0 ? result : null;
        }
        catch
        {
            return null;
        }
    }
}

public class CartSummaryDto
{
    public decimal itemsPrice { get; set; }
    public decimal shipping { get; set; }
    public decimal tax { get; set; }
    public decimal discountPrice { get; set; }
    public decimal giftBoxPrice { get; set; } = 10.90m;
    public decimal totalPrice { get; set; }
}

public class CartResponseDto
{
    public List<CartItemDto> items { get; set; } = new();
    public CartSummaryDto summary { get; set; } = new();
}

public class CartAddDto
{
    public int variantId { get; set; }
    public int quantity { get; set; } = 1;
}

public class CartUpdateQtyDto
{
    public int cartId { get; set; }
    public int quantity { get; set; }
}

