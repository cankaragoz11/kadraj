using System.Text.Json;
using Xunit;

namespace Kadraj.Tests;

public class UpdateCheckTests
{
    static string Answer(string tag) => $$"""{"tag_name":"{{tag}}","name":"x"}""";

    [Theory]
    [InlineData("v1.3.0", "1.3.0")]
    [InlineData("v1.2.1", "1.2.1")]
    [InlineData("v1.10.0", "1.10.0")]
    [InlineData("2.0.0", "2.0.0")]
    [InlineData("v1.2.0", null)]
    [InlineData("v1.1.9", null)]
    [InlineData("v0.9.9", null)]
    public void Tells_only_about_newer_versions(string tag, string? expected) =>
        Assert.Equal(expected, UpdateCheck.Newer(new Version(1, 2, 0, 0), Answer(tag))?.ToString());

    [Theory]
    [InlineData("""{"message":"Not Found"}""")]
    [InlineData("""{"tag_name":7}""")]
    [InlineData("""{"tag_name":"nightly"}""")]
    [InlineData("""{"tag_name":"v2"}""")]
    [InlineData("[]")]
    [InlineData("<html>sign in to this Wi-Fi</html>")]
    public void Anything_else_is_an_error_and_not_up_to_date(string json) =>
        Assert.ThrowsAny<JsonException>(() => UpdateCheck.Newer(new Version(1, 2, 0), json));
}
