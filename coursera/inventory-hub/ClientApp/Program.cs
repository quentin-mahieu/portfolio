using System;
using ClientApp;
using ClientApp.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// The API base URL comes from wwwroot/appsettings.json so the back-end address is not hard-coded.
var apiBaseUrl = builder.Configuration["ApiBaseUrl"] ?? "http://localhost:5180/";

builder.Services.AddScoped(_ => new HttpClient
{
    BaseAddress = new Uri(apiBaseUrl),
    // Copilot: a finite timeout keeps the UI responsive when the API hangs; the client turns
    // the resulting cancellation into a friendly ApiException.
    Timeout = TimeSpan.FromSeconds(10),
});

builder.Services.AddScoped<ProductApiClient>();

await builder.Build().RunAsync();
