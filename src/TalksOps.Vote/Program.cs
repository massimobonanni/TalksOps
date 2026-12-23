var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddHttpClient("TalksOpsApi", client =>
{
    var apiBaseAddress = builder.Configuration["TalksOpsApi:BaseAddress"]
        ?? throw new InvalidOperationException("TalksOpsApi:BaseAddress must be configured.");
    client.BaseAddress = new Uri(apiBaseAddress, UriKind.Absolute);
});

var app = builder.Build();

app.MapRazorPages();

app.Run();

/// <summary>Entry point for hosting and integration tests.</summary>
public partial class Program;
