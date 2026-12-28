namespace Kadraj;

/// <summary>
/// Where Kadraj keeps its settings, secrets and model: %LocalAppData%\Kadraj.
/// KADRAJ_DATA points it at another folder, so a development run leaves the real one alone.
/// </summary>
static class AppFolder
{
    public static readonly string Path =
        Environment.GetEnvironmentVariable("KADRAJ_DATA") is { Length: > 0 } other
            ? other
            : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kadraj");

    public static string File(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);
}
