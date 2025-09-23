using System;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MongoDB.Bson;
using MongoDB.Driver;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using NameSaverBackend.Models;
using BCrypt.Net;

var builder = WebApplication.CreateBuilder(args);

var jwtKey = builder.Configuration["Jwt:Key"]
             ?? Environment.GetEnvironmentVariable("JWT_SECRET")
             ?? throw new Exception("JWT secret not configured");
var keyBytes = Encoding.UTF8.GetBytes(jwtKey);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(keyBytes)
        };
    });

builder.Services.AddAuthorization();

var connString = builder.Configuration["MongoDb:ConnectionString"]
                 ?? Environment.GetEnvironmentVariable("MONGODB_URI")
                 ?? "mongodb://localhost:27017";
var dbName = builder.Configuration["MongoDb:DatabaseName"]
             ?? Environment.GetEnvironmentVariable("MONGODB_DB")
             ?? "NameSaverDb";

builder.Services.AddSingleton<IMongoClient>(_ => new MongoClient(connString));
builder.Services.AddSingleton<IMongoCollection<UserRecord>>(sp =>
{
    var client = sp.GetRequiredService<IMongoClient>();
    var database = client.GetDatabase(dbName);
    return database.GetCollection<UserRecord>("Users");
});

builder.Services.AddSingleton<IMongoCollection<NameRecord>>(sp =>
{
    var client = sp.GetRequiredService<IMongoClient>();
    var database = client.GetDatabase(dbName);
    return database.GetCollection<NameRecord>("Names");
});

builder.Services.AddSingleton<IMongoCollection<Product>>(sp =>
{
    var client = sp.GetRequiredService<IMongoClient>();
    var database = client.GetDatabase(dbName);
    return database.GetCollection<Product>("Products");
});

builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

var port = Environment.GetEnvironmentVariable("PORT") ?? "5000";
app.Urls.Add($"http://0.0.0.0:{port}");

// app.Urls.Add("http://localhost:5000");

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();


app.MapPost("/api/auth/register", async (RegisterInput input, IMongoCollection<UserRecord> users) =>
{
    try
    {
        if (string.IsNullOrWhiteSpace(input.Email) || string.IsNullOrWhiteSpace(input.Password))
            return Results.BadRequest(new { error = "Email and password required." });

        var existing = await users.Find(u => u.Email == input.Email).FirstOrDefaultAsync();
        if (existing != null)
            return Results.BadRequest(new { error = "User already exists." });

        var hashed = BCrypt.Net.BCrypt.HashPassword(input.Password);
        var user = new UserRecord
        {
            Email = input.Email,
            PasswordHash = hashed
        };

        await users.InsertOneAsync(user);
        return Results.Ok(new { message = "User registered successfully." });
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Register error: {ex.Message}");
        return Results.Problem("Internal server error during registration.");
    }
});

app.MapPost("/api/auth/login", async (LoginInput input, IMongoCollection<UserRecord> users) =>
{
    try
    {
        if (string.IsNullOrWhiteSpace(input.Email) || string.IsNullOrWhiteSpace(input.Password))
            return Results.BadRequest(new { error = "Email and password required." });

        var user = await users.Find(u => u.Email == input.Email).FirstOrDefaultAsync();
        if (user == null || !BCrypt.Net.BCrypt.Verify(input.Password, user.PasswordHash))
            return Results.BadRequest(new { error = "Invalid credentials." });

        var claims = new[]
        {
            new Claim(ClaimTypes.Name, user.Email),
            new Claim("id", user.Id.ToString())
        };

        var creds = new SigningCredentials(new SymmetricSecurityKey(keyBytes), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            claims: claims,
            expires: DateTime.UtcNow.AddHours(2),
            signingCredentials: creds);

        var jwt = new JwtSecurityTokenHandler().WriteToken(token);
        return Results.Ok(new { token = jwt });
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Login error: {ex.Message}");
        return Results.Problem("Internal server error during login.");
    }
});

app.MapPost("/api/products", async (CreateProductInput input, IMongoCollection<Product> products) =>
{
    if (string.IsNullOrWhiteSpace(input.Name))
        return Results.BadRequest(new { error = "Name is required." });

    var p = new Product
    {
        Name = input.Name.Trim(),
        Description = input.Description ?? string.Empty,
        ImageUrl = input.ImageUrl ?? string.Empty,
        Price = input.Price,
        Category = string.IsNullOrWhiteSpace(input.Category) ? "General" : input.Category.Trim(),
        InStock = input.InStock
    };

    await products.InsertOneAsync(p);
    return Results.Ok(new { id = p.Id });
});

app.MapGet("/api/products", async (string? search, string? category, double? minPrice, double? maxPrice, bool? inStock, int? limit, IMongoCollection<Product> products) =>
{
    var filterBuilder = Builders<Product>.Filter;
    var filters = new List<FilterDefinition<Product>>();

    if (!string.IsNullOrWhiteSpace(search))
    {
        var regex = new BsonRegularExpression(search, "i");
        filters.Add(filterBuilder.Or(
            filterBuilder.Regex(p => p.Name, regex),
            filterBuilder.Regex(p => p.Description, regex)
        ));
    }

    if (!string.IsNullOrWhiteSpace(category))
    {
        filters.Add(filterBuilder.Eq(p => p.Category, category));
    }

    if (minPrice.HasValue)
    {
        filters.Add(filterBuilder.Gte(p => p.Price, minPrice.Value));
    }

    if (maxPrice.HasValue)
    {
        filters.Add(filterBuilder.Lte(p => p.Price, maxPrice.Value));
    }

    if (inStock.HasValue)
    {
        filters.Add(filterBuilder.Eq(p => p.InStock, inStock.Value));
    }

    var finalFilter = filters.Count > 0 ? filterBuilder.And(filters) : filterBuilder.Empty;
    var query = products.Find(finalFilter).SortByDescending(p => p.CreatedAt);

    if (limit.HasValue && limit.Value > 0)
    {
        var list = await query.Limit(limit.Value).ToListAsync();
        return Results.Ok(list);
    }
    else
    {
        var list = await query.ToListAsync();
        return Results.Ok(list);
    }
});

app.MapGet("/api/products/{id}", async (string id, IMongoCollection<Product> products) =>
{
    if (!ObjectId.TryParse(id, out var _))
        return Results.BadRequest(new { error = "Invalid product id." });

    var p = await products.Find(x => x.Id == id).FirstOrDefaultAsync();
    if (p == null) return Results.NotFound(new { error = "Product not found." });
    return Results.Ok(p);
});

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();

public class NameRecord
{
    [MongoDB.Bson.Serialization.Attributes.BsonId]
    public ObjectId Id { get; set; } = ObjectId.GenerateNewId();

    [MongoDB.Bson.Serialization.Attributes.BsonElement("name")]
    public string Name { get; set; } = default!;

    [MongoDB.Bson.Serialization.Attributes.BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public record NameInput(string Name);

public class UserRecord
{
    [MongoDB.Bson.Serialization.Attributes.BsonId]
    public ObjectId Id { get; set; } = ObjectId.GenerateNewId();

    [MongoDB.Bson.Serialization.Attributes.BsonElement("email")]
    public string Email { get; set; } = default!;

    [MongoDB.Bson.Serialization.Attributes.BsonElement("passwordHash")]
    public string PasswordHash { get; set; } = default!;
}

public record RegisterInput(string Email, string Password);
public record LoginInput(string Email, string Password);
