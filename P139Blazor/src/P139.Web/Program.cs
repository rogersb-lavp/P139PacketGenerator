using P139.Web.Components;
using P139.Web.Services;

var builder = WebApplication.CreateBuilder(args);

// Serve the framework scripts when run straight from the project folder (dotnet run) in any environment;
// a published copy carries them in wwwroot and this does nothing.
builder.WebHost.UseStaticWebAssets();

builder.Services.AddRazorComponents().AddInteractiveServerComponents();

// One node per PC: it owns the UDP port and runs in the background, page or no page.
builder.Services.AddSingleton<P139Node>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<P139Node>());

var app = builder.Build();

if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/Error", createScopeForErrors: true);
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();
