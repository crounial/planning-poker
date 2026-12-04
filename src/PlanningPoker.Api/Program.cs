var builder = WebApplication.CreateBuilder(args);

var app = builder.Build();

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

await app.RunAsync();

/// <summary>Entry point type, exposed so integration tests can use <c>WebApplicationFactory</c>.</summary>
public partial class Program
{
    protected Program()
    {
    }
}
