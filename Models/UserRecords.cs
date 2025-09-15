using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace NameSaverBackend.Models
{
    public class UserRecord
    {
        [BsonId]
        public ObjectId Id { get; set; } = ObjectId.GenerateNewId();

        [BsonElement("email")]
        public string Email { get; set; } = default!;

        [BsonElement("passwordHash")]
        public string PasswordHash { get; set; } = default!;

        [BsonElement("createdAt")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public record RegisterInput(string Email, string Password);
    public record LoginInput(string Email, string Password);
}
