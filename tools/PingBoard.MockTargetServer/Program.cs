var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/endpoint/{id:int}", async (int id, int? delayMs, int? statusCode, CancellationToken ct) =>
{
    var delay = delayMs ?? (id % 5 == 0 ? 150 : 25);
    if (delay > 0)
    {
        await Task.Delay(Math.Min(delay, 30_000), ct);
    }

    var code = statusCode ?? 200;
    return Results.Json(new { endpointId = id, delayMs = delay, statusCode = code }, statusCode: code);
});

await app.RunAsync();
