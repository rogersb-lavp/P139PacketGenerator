using System.Text.RegularExpressions;
using P139.Web.Components;
using P139.Web.Services;

var builder = WebApplication.CreateBuilder(args);

// Serve the framework scripts when run straight from the project folder (dotnet run) in any environment;
// a published copy carries them in wwwroot and this does nothing.
builder.WebHost.UseStaticWebAssets();

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddHttpClient("dashboard", c => c.Timeout = TimeSpan.FromSeconds(5));

// Node (default): a PC next to the cable or radio. It owns the UDP ports and runs in the background, page or no page.
// Dashboard: the cloud copy. No UDP; it shows simulated tests and the runs the nodes send in.
var role = Enum.TryParse<AppRole>(builder.Configuration["P139:Role"], true, out var r) ? r : AppRole.Node;
builder.Services.AddSingleton<RunStore>();
builder.Services.AddSingleton<SoakService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SoakService>());
builder.Services.AddSingleton<P139Node>();
if (role == AppRole.Node) builder.Services.AddHostedService(sp => sp.GetRequiredService<P139Node>());

var app = builder.Build();

if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/Error", createScopeForErrors: true);
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

// A node sends its runs here. Needs the shared key in the X-P139-Key header; with no key set, nothing is accepted.
app.MapPost("/api/runs", (HttpRequest req, RunSnapshot run, RunStore store, IConfiguration config) =>
{
    var key = config["P139:DashboardKey"];
    if (string.IsNullOrEmpty(key)) return Results.Problem("This copy takes no runs: P139:DashboardKey is not set.", statusCode: 403);
    if (req.Headers["X-P139-Key"] != key) return Results.Unauthorized();
    if (string.IsNullOrWhiteSpace(run.Id) || string.IsNullOrWhiteSpace(run.Node) || run.Id.Length > 40 || run.Node.Length > 64)
        return Results.BadRequest("A run needs an id and a node name.");
    store.Put(run with { FromOtherNode = true, LogName = "", Records = run.Records.TakeLast(300).ToList(), Updated = DateTimeOffset.Now });
    return Results.Ok();
}).DisableAntiforgery();

app.MapGet("/api/runs", (RunStore store) => store.All().Select(x => x with { Records = [] }));

// Full logs written on this machine. Only names the app itself makes are served.
app.MapGet("/logs/{name}", (string name, SoakService soak) =>
{
    if (!Regex.IsMatch(name, @"^P139_TestLog_\d{8}_\d{6}(_\d+)?\.txt$")) return Results.NotFound();
    var path = Path.Combine(soak.LogFolder, name);
    return File.Exists(path) ? Results.File(path, "text/plain", name) : Results.NotFound();
});

app.Run();
