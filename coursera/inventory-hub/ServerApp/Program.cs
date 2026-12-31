using System.Text.Json;
using System.Text.Json.Serialization;
using ServerApp.Data;
using ServerApp.Endpoints;
using ServerApp.Services;

var builder = WebApplication.CreateBuilder(args);

// RFC 7807 problem details for unhandled exceptions and status-only responses.
builder.Services.AddProblemDetails();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<InventoryStore>();
builder.Services.AddSingleton<ProductService>();

// CORS: the Blazor client runs on its own origin (http://localhost:5190 in development).
const string CorsPolicy = "InventoryHubClient";
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
    options.AddPolicy(CorsPolicy, policy =>
    {
        // Copilot: Activity 2 used AllowAnyOrigin()/AllowAnyMethod()/AllowAnyHeader() to get the
        // local client working. The consolidated project keeps the wildcard only when configured
        // ("*"); otherwise it restricts origins to the Blazor client URLs.
        if (allowedOrigins.Length == 0 || allowedOrigins.Contains("*"))
        {
            policy.AllowAnyOrigin();
        }
        else
        {
            policy.WithOrigins(allowedOrigins);
        }

        policy.AllowAnyMethod().AllowAnyHeader();
    });
});

// One JSON convention for every endpoint: camelCase names, null fields omitted.
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors(CorsPolicy);

app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "InventoryHub.ServerApp" }));
app.MapProductEndpoints();

app.Run();

// Exposes the implicit Program class so integration tests can use WebApplicationFactory<Program>.
public partial class Program { }
