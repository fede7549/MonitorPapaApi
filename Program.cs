using MonitorPapa.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseWindowsService();

builder.Services.AddSingleton<MonitorStateStore>();

builder.Services.AddHostedService<OximetroWorker>();
builder.Services.AddHostedService<Wt901Worker>();

// Comentar o eliminar este:
//builder.Services.AddHostedService<BleScannerWorker>();


var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

// Quita o comenta esta línea:
// app.MapGet("/", () => "Monitor Papá API funcionando");

app.MapGet("/api", () => "Monitor Papá API funcionando");

app.MapGet("/estado", (MonitorStateStore store) =>
{
    return Results.Ok(store.GetSnapshot());
});

app.MapGet("/oximetro", (MonitorStateStore store) =>
{
    return Results.Ok(store.GetSnapshot().Oximetro);
});

app.MapGet("/test", (MonitorStateStore store) =>
{
    store.UpdateOximetro(99, 60);
    return Results.Ok("OK");
});

app.MapGet("/postura", (MonitorStateStore store) =>
{
    return Results.Ok(store.GetSnapshot().Wt901);
});

app.Run();