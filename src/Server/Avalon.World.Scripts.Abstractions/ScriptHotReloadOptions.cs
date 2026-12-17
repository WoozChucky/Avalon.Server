namespace Avalon.World.Scripts.Abstractions;

/// <summary>
/// Script hot reload (section <c>Scripts:HotReload</c>): <see cref="ScriptCompiler" /> compiles every C# file in
/// <see cref="Directory" /> and loads it into the running world, so it is a development feature. On in Development,
/// off in every other environment; <see cref="Enabled" /> overrides either way. Off, nothing is created or watched on
/// disk and no script is compiled or loaded at runtime. Read once, when the world server starts.
/// </summary>
public sealed class ScriptHotReloadOptions
{
    public const string Section = "Scripts:HotReload";

    /// <summary>
    /// True or false to turn hot reload on or off; unset (the default), on only when the host environment is
    /// Development. The world server's registration fills it in from the environment.
    /// </summary>
    public bool? Enabled { get; set; }

    /// <summary>The directory watched, relative to the working directory unless absolute.</summary>
    public string Directory { get; set; } = Path.Combine("Scripts", "HotReload");

    /// <summary><see cref="Directory" /> resolved against the working directory.</summary>
    public string FullDirectory => Path.Combine(System.IO.Directory.GetCurrentDirectory(), Directory);
}
