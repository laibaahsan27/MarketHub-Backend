using System;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace NameSaverBackend.Models
{
    public class Product
    {
        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string Id { get; set; } = string.Empty;


        [BsonElement("name")]
        public string Name { get; set; } = default!;

        [BsonElement("description")]
        public string Description { get; set; } = string.Empty;

        [BsonElement("imageUrl")]
        public string ImageUrl { get; set; } = string.Empty;

        [BsonElement("price")]
        public double Price { get; set; }

        [BsonElement("category")]
        public string Category { get; set; } = "General";

        [BsonElement("inStock")]
        public bool InStock { get; set; } = true;

        [BsonElement("createdAt")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
    public record CreateProductInput(string Name, string Description, string ImageUrl, double Price, string Category, bool InStock);
}