// Anil Prajapati - 2026-04-15
using RtspStreamer.Services;
using Serilog;
using Microsoft.AspNetCore.StaticFiles;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, services, configuration) =>
{
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .WriteTo.Console();
});

builder.Services.AddControllersWithViews();
builder.Services.AddSingleton<StreamManagerService>();

var app = builder.Build();

PrepareStreamsDirectory(app.Environment);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler(errorApp =>
    {
        errorApp.Run(async context =>
        {
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "text/plain";
            await context.Response.WriteAsync("An unexpected error occurred.");
        });
    });
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = BuildContentTypeProvider()
});
app.UseWebSockets();
app.UseRouting();
app.UseAuthorization();

app.Map("/ws", async context =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsync("WebSocket connections only.");
        return;
    }

    using var webSocket = await context.WebSockets.AcceptWebSocketAsync();
    var streamManager = context.RequestServices.GetRequiredService<StreamManagerService>();
    await streamManager.HandleWebSocketAsync(context, webSocket);
});

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

try
{
    Log.Information("Starting RTSP streamer application");
    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Application terminated unexpectedly");
}
finally
{
    Log.CloseAndFlush();
}

static void PrepareStreamsDirectory(IWebHostEnvironment environment)
{
    var streamsRoot = Path.Combine(environment.WebRootPath, "streams");

    if (Directory.Exists(streamsRoot))
    {
        Directory.Delete(streamsRoot, recursive: true);
    }

    Directory.CreateDirectory(streamsRoot);
}

static FileExtensionContentTypeProvider BuildContentTypeProvider()
{
    var provider = new FileExtensionContentTypeProvider();
    provider.Mappings[".m3u8"] = "application/vnd.apple.mpegurl";
    provider.Mappings[".ts"] = "video/mp2t";
    return provider;
}
