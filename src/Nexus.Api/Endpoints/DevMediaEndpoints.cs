using Nexus.Infrastructure.Storage;

namespace Nexus.Api.Endpoints;

/// <summary>Serves <see cref="LocalMediaStorage"/> in development: signed PUT/GET, public GET for images.</summary>
public static class DevMediaEndpoints
{
    public const string CorsPolicy = "dev-media";

    public static void MapDevMediaEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/dev-media").AllowAnonymous().ExcludeFromDescription().RequireCors(CorsPolicy);

        group.MapPut("/{**key}", async (string key, long expires, string sig, HttpRequest request, LocalMediaStorage storage, CancellationToken ct) =>
        {
            if (!storage.Verify("PUT", key, expires, sig))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            await storage.PutAsync(key, request.Body, request.ContentType ?? "application/octet-stream", ct);
            return Results.Ok();
        });

        group.MapGet("/{**key}", (string key, long? expires, string? sig, LocalMediaStorage storage) =>
        {
            // Image variants are public like the R2 public bucket; everything else needs a signed link.
            var isPublicImage = key.Contains("/images/", StringComparison.Ordinal) && key.EndsWith(".webp", StringComparison.Ordinal);
            if (!isPublicImage && !(expires is { } e && sig is not null && storage.Verify("GET", key, e, sig)))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            string path;
            try
            {
                path = storage.PathFor(key);
            }
            catch (ArgumentException)
            {
                return Results.NotFound();
            }

            if (!File.Exists(path))
            {
                return Results.NotFound();
            }

            var type = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".webp" => "image/webp",
                ".jpg" => "image/jpeg",
                ".png" => "image/png",
                ".mp4" => "video/mp4",
                ".mov" => "video/quicktime",
                _ => "application/octet-stream",
            };
            return Results.File(path, type, enableRangeProcessing: true);
        });
    }
}
