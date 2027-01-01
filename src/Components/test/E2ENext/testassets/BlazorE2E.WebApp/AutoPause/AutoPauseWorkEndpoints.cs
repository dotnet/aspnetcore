// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios.AutoPause;

namespace BlazorE2E.WebApp.AutoPause;

/// <summary>
/// The work of the auto-pause scenarios that the browser does outside the circuit: a download, an upload, and the waits of
/// the JavaScript that .NET calls. Each stays in flight until <see cref="IAutoPauseWorkControl"/> releases it by name.
/// </summary>
internal static class AutoPauseWorkEndpoints
{
    public static void MapAutoPauseWorkEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("auto-pause/download/{work}", DownloadAsync);
        endpoints.MapPost("auto-pause/upload/{work}", UploadAsync);
        endpoints.MapGet("auto-pause/work/{work}", (string work, IAutoPauseWorkControl control) => control.WaitForReleaseAsync(work));
    }

    // Sends the first bytes, so that the browser starts the download, and the rest once the work is released.
    private static async Task DownloadAsync(string work, HttpContext context, IAutoPauseWorkControl control)
    {
        context.Response.ContentType = "application/octet-stream";
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.ContentDisposition = $"attachment; filename=\"{work}.bin\"";
        await context.Response.Body.WriteAsync(new byte[1024], context.RequestAborted);
        await context.Response.Body.FlushAsync(context.RequestAborted);
        await control.WaitForReleaseAsync(work);
        await context.Response.Body.WriteAsync(new byte[64], context.RequestAborted);
    }

    // Reads the first bytes, so that the upload has started, and the rest once the work is released.
    private static async Task UploadAsync(string work, HttpContext context, IAutoPauseWorkControl control)
    {
        var buffer = new byte[4096];
        await context.Request.Body.ReadAsync(buffer, context.RequestAborted);
        await control.WaitForReleaseAsync(work);
        while (await context.Request.Body.ReadAsync(buffer, context.RequestAborted) > 0)
        {
        }
    }
}
