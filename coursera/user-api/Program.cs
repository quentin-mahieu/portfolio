using Microsoft.OpenApi.Models;
using UserApi.Middleware;
using UserApi.Repositories;
using UserApi.Services;

var builder = WebApplication.CreateBuilder(args);

// ---- Services -------------------------------------------------------------
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "User API",
        Version = "v1",
        Description = "Simple CRUD API for managing users, built for the peer-graded assignment " +
                      "\"Project: Building a Simple API with Copilot\" (course: Back-End Development with .NET)."
    });

    // Adds an "Authorize" button to the Swagger UI page so the X-Api-Key header can be sent from the browser.
    options.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        Name = ApiKeyAuthenticationMiddleware.ApiKeyHeaderName,
        Type = SecuritySchemeType.ApiKey,
        In = ParameterLocation.Header,
        Description = "API key sent in the X-Api-Key header."
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "ApiKey" }
            },
            Array.Empty<string>()
        }
    });
});

// The in-memory repository is a singleton so that data survives between requests.
builder.Services.AddSingleton<IUserRepository, InMemoryUserRepository>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddSingleton(TimeProvider.System);

var app = builder.Build();

// ---- Middleware pipeline --------------------------------------------------
// 1. Logging (outermost): logs every request with its final status code and duration,
//    and adds an X-Request-Id header to the response.
app.UseMiddleware<RequestLoggingMiddleware>();

// 2. Error handling: converts exceptions into RFC 7807 ProblemDetails responses.
app.UseMiddleware<ExceptionHandlingMiddleware>();

// 3. Authentication: every /api route requires a valid X-Api-Key header.
//    Non-API routes (Swagger UI, /health) stay public.
app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/api"),
    apiBranch => apiBranch.UseMiddleware<ApiKeyAuthenticationMiddleware>());

app.UseSwagger();
app.UseSwaggerUI();

app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

app.Run();
