using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using PlanningPoker.Api.Auth;
using PlanningPoker.Api.Hosting;
using PlanningPoker.Api.Realtime;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Rooms.GitHub;
using PlanningPoker.Api.Voting;
using PlanningPoker.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddPlanningPokerInfrastructure();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<RoomService>();
builder.Services.AddScoped<FacilitatorService>();
builder.Services.AddSingleton<FacilitatorChangeLimiter>();
builder.Services.AddScoped<VoteService>();
builder.Services.AddScoped<StoryService>();
builder.Services.AddScoped<GitHubStoryService>();
builder.Services.AddSingleton<GitHubIssueReader>();
builder.Services.AddSingleton<GitHubFetchLimiter>();
builder.Services.AddScoped<TimerService>();
builder.Services.AddScoped<HistoryService>();
builder.Services.AddHostedService<TimerExpiryWorker>();
builder.Services.AddProblemDetails();
builder.Services.AddPlanningPokerHardening();
builder.Services.AddPlanningPokerHealthChecks();

// Real time: one in-process hub on a single instance (no Azure SignalR). Hub connections authenticate with the
// GitHub sign-in session and must be a participant of the room. REST checks the session itself; the room handler
// ignores every other path (it is the default scheme, so ASP.NET Core also runs it for each request).
builder.Services
    .AddSignalR()
    .AddJsonProtocol(options =>
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));
// The GitHub session cookie is a second scheme that REST and the room handler read through SessionService.
builder.Services
    .AddAuthentication(options => options.DefaultScheme = RoomMemberAuthentication.Scheme)
    .AddScheme<AuthenticationSchemeOptions, RoomMemberHandler>(RoomMemberAuthentication.Scheme, null)
    .AddPlanningPokerGitHub();
builder.Services.AddPlanningPokerGitHubServices();
builder.Services.AddAuthorization();
builder.Services.AddSingleton<PresenceService>();
builder.Services.AddSingleton<UserConnections>();
builder.Services.AddSingleton<ISessionRevocationListener>(provider => provider.GetRequiredService<UserConnections>());
builder.Services.AddHostedService<PresenceReset>();
builder.Services.AddOpenApi();

// Malformed requests (bad JSON, unknown enum names) answer 400 in every environment. By default Development
// throws instead, which the exception handler below would turn into a 500.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));

var app = builder.Build();

app.UsePlanningPokerForwardedHeaders();
app.UseExceptionHandler();
app.UseSecurityHeaders();
app.UseRequestLogging();
app.UsePlanningPokerHttps();
app.UseStatusCodePages();
app.UseAngularApp();
app.UseRateLimiter();
app.UseCsrfProtection();
app.UseHubOriginCheck();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    // The OpenAPI document: http://localhost:5080/openapi/v1.json
    app.MapOpenApi();
}

app.MapPlanningPokerHealth();
app.MapAuthEndpoints();
app.MapRoomEndpoints();
app.MapVoteEndpoints();
app.MapStoryEndpoints();
app.MapTimerEndpoints();
app.MapHistoryEndpoints();
app.MapHub<RoomHub>(RoomMemberAuthentication.HubPath);

app.CheckProductionSettings();

await app.RunAsync();

/// <summary>Entry point type, exposed so integration tests can use <c>WebApplicationFactory</c>.</summary>
public partial class Program
{
    protected Program()
    {
    }
}
