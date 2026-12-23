var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddHttpClient("TalksOpsApi", client =>
{
    var apiBaseAddress = builder.Configuration["TalksOpsApi:BaseAddress"]
        ?? throw new InvalidOperationException("TalksOpsApi:BaseAddress must be configured.");
    client.BaseAddress = new Uri(apiBaseAddress, UriKind.Absolute);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

var app = builder.Build();

app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";
    await next();
});

app.UseStaticFiles();
app.MapRazorPages();

app.Run();

/// <summary>Entry point for hosting and integration tests.</summary>
public partial class Program;
