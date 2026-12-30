using System.Reflection;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using TalksOps.Web.Components.Layout;
using TalksOps.Web.Security;

namespace TalksOps.Web.Tests;

public sealed class MainLayoutTests
{
    [Fact]
    public void Footer_ShowsTheWebAssemblyVersionBesideTheRepository()
    {
        using var context = new BunitContext();
        context.AddAuthorization();
        context.Services.AddScoped<WebCurrentUserContext>();

        var component = context.Render<MainLayout>();
        var footer = component.Find("footer");
        var repository = footer.QuerySelector("a[href='https://github.com/massimobonanni/TalksOps']");
        var version = footer.QuerySelector(".app-version");
        var versionAttribute = typeof(MainLayout).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>();
        Assert.NotNull(versionAttribute);
        var expectedVersion = versionAttribute.InformationalVersion.Split('+')[0];

        Assert.NotNull(repository);
        Assert.NotNull(version);
        Assert.Equal($"v{expectedVersion}", version.TextContent);
        Assert.Equal("Application version", version.GetAttribute("aria-label"));
        Assert.Same(repository.NextElementSibling, version);
    }
}
