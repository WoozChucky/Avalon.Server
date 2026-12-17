using Avalon.Server.World.Extensions;
using Avalon.World.Scripts.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Avalon.Server.World.UnitTests.Scripts;

/// <summary>
/// Script hot reload compiles and loads every C# file put in its directory, so it is a development feature: on in
/// Development, off in every other environment, and <c>Scripts:HotReload:Enabled</c> overrides either way. Off, nothing
/// is created or watched on disk, so a world runs on a read-only root filesystem, and the reloader the world server
/// starts and stops still works.
/// </summary>
public class ScriptHotReloadOptInShould
{
    [Theory]
    [InlineData("Production", null, false)]
    [InlineData("Staging", null, false)]
    [InlineData("Development", null, true)]
    [InlineData("Development", "false", false)]
    [InlineData("Production", "true", true)]
    public void Watch_the_scripts_directory_only_in_Development_unless_configured(string environment, string? enabled,
        bool watches)
    {
        string directory = Path.Combine(Path.GetTempPath(), $"avalon-hot-reload-{Guid.NewGuid():N}");
        Dictionary<string, string?> settings = new(StringComparer.Ordinal) { ["Scripts:HotReload:Directory"] = directory };
        if (enabled is not null)
            settings["Scripts:HotReload:Enabled"] = enabled;

        try
        {
            using (ServiceProvider services = Services(environment, settings))
            {
                var compiler = (ScriptCompiler)services.GetRequiredService<IScriptCompiler>();
                IScriptHotReloader reloader = services.GetRequiredService<IScriptHotReloader>();

                // As WorldServer does at its start; and the tick's poll, which finds nothing to reload.
                reloader.Start();
                reloader.Update(out List<Type> reloaded);
                reloader.Stop();

                Assert.Empty(reloaded);
                Assert.Equal(watches, Directory.Exists(directory));
                Assert.Equal(watches ? directory : null, compiler.WatchedDirectory);
            }
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Resolve_the_default_directory_under_the_working_directory_with_the_platform_separator()
    {
        Assert.Equal(Path.Combine(Directory.GetCurrentDirectory(), "Scripts", "HotReload"),
            new ScriptHotReloadOptions().FullDirectory);
    }

    private static ServiceProvider Services(string environment, Dictionary<string, string?> settings)
    {
        IHostEnvironment host = Substitute.For<IHostEnvironment>();
        host.EnvironmentName.Returns(environment);

        return new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .AddSingleton(host)
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .AddScriptHotReload()
            .BuildServiceProvider();
    }
}
