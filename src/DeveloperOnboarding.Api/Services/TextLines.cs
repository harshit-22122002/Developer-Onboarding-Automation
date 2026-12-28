namespace DeveloperOnboarding.Api.Services;

/// <summary>Splits stored newline-separated notes such as secrets and compliance issues.</summary>
public static class TextLines
{
    public static List<string> Split(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}
