using System.Net.Http;
using System.Text.Json;

namespace Kadraj;

/// <summary>
/// "Is there a newer version?" Asked only when the user presses the link in the window;
/// nothing is sent but the request itself.
/// </summary>
static class UpdateCheck
{
    const string Api = "https://api.github.com/repos/cankaragoz11/kadraj/releases/latest";
    public const string ReleasePage = "https://github.com/cankaragoz11/kadraj/releases/latest";

    /// <summary>The newer version, or null when this one is the newest. Throws when GitHub can't be reached.</summary>
    public static async Task<Version?> FindAsync(Version current)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Kadraj"); // GitHub refuses requests without one
        return Newer(current, await http.GetStringAsync(Api));
    }

    /// <summary>Reads GitHub's answer. Throws <see cref="JsonException"/> when it isn't one.</summary>
    internal static Version? Newer(Version current, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var tag = doc.RootElement.ValueKind == JsonValueKind.Object
                  && doc.RootElement.TryGetProperty("tag_name", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : "";
        if (!Version.TryParse(tag.TrimStart('v'), out var latest) || latest.Build < 0)
            throw new JsonException("no version in the answer");
        var here = new Version(current.Major, current.Minor, Math.Max(0, current.Build));
        latest = new Version(latest.Major, latest.Minor, latest.Build);
        return latest > here ? latest : null;
    }
}
