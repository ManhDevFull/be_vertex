using System;
using System.Collections.Generic;

namespace dotnet.Dtos
{
    public class ReviewPublicDTO
    {
        public int Id { get; set; }
        public int Rating { get; set; }
        public string Content { get; set; } = string.Empty;
        public IReadOnlyList<string> ImageUrls { get; set; } = Array.Empty<string>();
        public DateTime? CreateDate { get; set; }
        public string CustomerName { get; set; } = string.Empty;
        public string CustomerAvatar { get; set; } = string.Empty;
        public Dictionary<string, string> VariantAttributes { get; set; } = new();
    }
}
