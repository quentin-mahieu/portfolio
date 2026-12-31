using EventEase.Components;
using EventEase.Services;

var builder = WebApplication.CreateBuilder(args);

// Razor Components with the Interactive Server render mode (SignalR circuit).
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// In-memory application services. Singletons hold the shared event catalogue,
// registrations and attendance records; UserSession is scoped to one user
// circuit so it behaves as per-user session state.
builder.Services.AddSingleton<IEventService, InMemoryEventService>();
builder.Services.AddSingleton<IRegistrationService, InMemoryRegistrationService>();
builder.Services.AddSingleton<IAttendanceService, InMemoryAttendanceService>();
builder.Services.AddScoped<UserSession>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
