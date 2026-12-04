using System.Text.Json.Serialization;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddPlanningPokerInfrastructure();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<RoomService>();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

// Malformed requests (bad JSON, unknown enum names) answer 400 in every environment. By default Development
// throws instead, which the exception handler below would turn into a 500.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    // The OpenAPI document: http://localhost:5080/openapi/v1.json
    app.MapOpenApi();
}

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
app.MapRoomEndpoints();

await app.RunAsync();

/// <summary>Entry point type, exposed so integration tests can use <c>WebApplicationFactory</c>.</summary>
public partial class Program
{
    protected Program()
    {
    }
}
