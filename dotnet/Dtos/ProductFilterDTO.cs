
using dotnet.Model;

namespace dotnet.Dtos
{
    public class ProductFilterDTO
    {
        public int id { get; set; }
        public string? name { get; set; }
        public string? description { get; set; }
        public string? brand { get; set; }
        public int categoryId { get; set; }
        public string? categoryName { get; set; }
        public List<string>? imgUrls { get; set; }
        //public int totalStock { get; set; }
        public List<VariantDTO>? variant { get; set; }
        public int rating { get; set; }
        public int order { get; set; }
        public int wishlistCount { get; set; }
    }
}
