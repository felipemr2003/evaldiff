using EvalDiff.Api.Endpoints;
using EvalDiff.Api.Health;
using EvalDiff.Api.Middleware;
using EvalDiff.Application;
using EvalDiff.Application.Telemetry;
using EvalDiff.Infrastructure;
using EvalDiff.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

// Lightweight zero-curl Docker container healthcheck mode: dotnet EvalDiff.Api.dll --healthcheck
if (args.Any(a => string.Equals(a, "--healthcheck", StringComparison.OrdinalIgnoreCase)))
{
    var defaultPort = (Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS") ?? "8080")
        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .FirstOrDefault() ?? "8080";
    var rawUrl = Environment.GetEnvironmentVariable("EVALDIFF_HEALTHCHECK_URL") ?? $"http://127.0.0.1:{defaultPort}/health";

    if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var probeUri) ||
        (probeUri.Scheme != Uri.UriSchemeHttp && probeUri.Scheme != Uri.UriSchemeHttps) ||
        !probeUri.IsLoopback)
    {
        return 1;
    }

    try
    {
        using var handler = new SocketsHttpHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        using var resp = await http.GetAsync(probeUri);
        return resp.IsSuccessStatusCode ? 0 : 1;
    }
    catch
    {
        return 1;
    }
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("postgres", timeout: TimeSpan.FromSeconds(3));
builder.Services.AddCors(options =>
{
    options.AddPolicy("DevFrontend", policy =>
        policy.WithOrigins("http://localhost:4200", "http://127.0.0.1:4200")
            .AllowAnyHeader()
            .AllowAnyMethod());
});

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

// Optional containerized startup auto-migration (disabled by default locally; enabled in docker-compose.yml)
// Protected by a PostgreSQL advisory lock so concurrent replicas never race on DDL migrations.
if (app.Configuration.GetValue<bool>("Database:AutoMigrate"))
{
    const long migrationLockId = 739_184_625L;
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.OpenConnectionAsync();
    try
    {
        await db.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_lock({migrationLockId});");
        await db.Database.MigrateAsync();
    }
    finally
    {
        try
        {
            await db.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_unlock({migrationLockId});");
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}

// Eagerly attach the OpenTelemetry GenAI ActivityListener at host boot so request #1 is always captured.
_ = app.Services.GetRequiredService<IGenAiTelemetryCollector>();

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseCors("DevFrontend");
    app.MapOpenApi();
}

app.MapHealthChecks("/health");
app.MapEndpointModules();

await app.RunAsync();
return 0;
