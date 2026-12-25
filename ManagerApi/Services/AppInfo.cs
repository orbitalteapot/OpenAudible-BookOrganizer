using System.Reflection;

namespace ManagerApi.Services;

/// <summary>How this copy was installed, which decides how it is updated.</summary>
public enum AppEdition
{
    /// <summary>Run from the source code.</summary>
    Dev,

    /// <summary>The desktop app, which starts this program as its backend.</summary>
    Desktop,

    /// <summary>The standalone "book-organizer" program.</summary>
    Server,

    /// <summary>The container image.</summary>
    Docker
}

/// <summary>What this program is: its version, and the edition its build makes it.</summary>
public static class AppInfo
{
    /// <summary>The project's page, which every release address must be under (see <see cref="UpdateService"/>).</summary>
    public const string Repository = "orbitalteapot/OpenAudible-BookOrganizer";

    /// <summary>The name the standalone build gives the program.</summary>
    private const string StandaloneName = "book-organizer";

    /// <summary>
    /// The version the build was stamped with: "4.1.0", "4.1.0-beta.1", or "0.0.0-dev" for one that was
    /// not. Anything after a "+" is the commit, which says nothing to whoever reads it.
    /// </summary>
    public static readonly string Version = Assembly.GetExecutingAssembly()
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0-dev";

    /// <summary>The edition of a copy whose OABO_EDITION does not say.</summary>
    public static readonly AppEdition BuiltAs =
        string.Equals(Assembly.GetExecutingAssembly().GetName().Name, StandaloneName, StringComparison.OrdinalIgnoreCase)
            ? AppEdition.Server
            : AppEdition.Dev;
}
