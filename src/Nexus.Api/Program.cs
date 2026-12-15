// Project setup: the API host with a health check only. Features are built on the staging branch.
var builder = WebApplication.CreateBuilder(args);

var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrEmpty(port))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

var app = builder.Build();

app.MapGet("/health", () => Results.Text("Healthy"));

app.Run();

public partial class Program;
