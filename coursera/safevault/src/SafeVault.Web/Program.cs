using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using SafeVault.Web.Data;
using SafeVault.Web.Security;
using SafeVault.Web.Services;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------------
// Services
// ---------------------------------------------------------------------------
builder.Services.AddControllers();

builder.Services.AddSingleton<Database>();
builder.Services.AddScoped<UserRepository>();
builder.Services.AddScoped<VaultRepository>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddSingleton<PasswordHasher>();
builder.Services.AddSingleton<JwtTokenService>();

// Authentication: JWT bearer tokens signed with HMAC-SHA256.
// The signing key is never stored in source control: it comes from configuration
// (user-secrets / appsettings.Development.json excluded from git) or the
// SAFEVAULT_JWT_KEY environment variable. JwtTokenService refuses to start
// when the key is missing or shorter than 32 bytes.
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();

builder.Services
    .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<JwtTokenService>((options, tokens) =>
    {
        // Signature, issuer, audience and lifetime are all validated, and the
        // parameters used for validation are exactly the ones used for signing.
        options.TokenValidationParameters = tokens.ValidationParameters;
        options.MapInboundClaims = true;
    });

// Authorization: every controller/action requires an authenticated user unless
// it is explicitly marked [AllowAnonymous] (only register and login are).
builder.Services.AddAuthorization();

var app = builder.Build();

// ---------------------------------------------------------------------------
// Pipeline
// ---------------------------------------------------------------------------
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();

// Exposed so integration tests (WebApplicationFactory<Program>) can host the app.
public partial class Program
{
}
