using EvalDiff.Api.Endpoints;
using EvalDiff.Api.Middleware;
using EvalDiff.Application;
using EvalDiff.Application.Telemetry;
using EvalDiff.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddHealthChecks();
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

app.Run();
