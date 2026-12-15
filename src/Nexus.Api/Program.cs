// Project setup: the API host with a health check only. Features are built on the staging branch.
var builder = WebApplication.CreateBuilder(args);

var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrEmpty(port))
{
    // "*" listens on IPv6 and IPv4: Railway's private network (web -> api) uses IPv6.
    builder.WebHost.UseUrls($"http://*:{port}");
}

var app = builder.Build();

app.MapGet("/health", () => Results.Text("Healthy"));

app.Run();

public partial class Program;
