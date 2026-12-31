using Microsoft.AspNetCore.Http;

internal static class S9InterfaceAssetEndpoint
{
    public const long DefaultMaxBytes = 32L * 1024 * 1024;

    public static async Task HandleAsync(HttpContext context, GameFiles? s9Files, string? fileName, long maxBytes = DefaultMaxBytes)
    {
        if (s9Files is null
            || string.IsNullOrWhiteSpace(fileName)
            || fileName.Contains("..", StringComparison.Ordinal)
            || fileName.IndexOfAny(['/', '\\', '%']) >= 0
            || !(fileName.EndsWith(".ozg", StringComparison.OrdinalIgnoreCase)
                 || fileName.EndsWith(".ozd", StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var relativePath = "Interface/GFx/" + fileName;
        if (!s9Files.TryGetSize(relativePath, out var size))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (size > maxBytes)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }

        if (!await s9Files.TryServeAsync(context, relativePath).ConfigureAwait(false))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
        }
    }

    public static async Task HandleNaviMapAsync(HttpContext context, GameFiles? s9Files, string? fileName, long maxBytes = DefaultMaxBytes)
    {
        if (s9Files is null
            || string.IsNullOrWhiteSpace(fileName)
            || fileName.Contains("..", StringComparison.Ordinal)
            || fileName.IndexOfAny(['/', '\\', '%']) >= 0
            || !(fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                 || fileName.EndsWith(".ozp", StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var relativePath = "Interface/GFx/NaviMap/" + fileName;
        var hasSize = s9Files.TryGetSize(relativePath, out var size)
            || (relativePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                && s9Files.TryGetSize(relativePath[..^4] + ".ozp", out size));
        if (!hasSize)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (size > maxBytes)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }

        if (!await s9Files.TryServeAsync(context, relativePath).ConfigureAwait(false))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
        }
    }
}
