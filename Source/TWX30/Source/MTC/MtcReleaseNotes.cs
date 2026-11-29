using System.Reflection;
using System.Text;

namespace MTC;

internal static class MtcReleaseNotes
{
    private const string ResourceName = "MTC.ReleaseNotes.txt";

    public static string BuildId => $"{MtcVersion.PackageVersion}-{MtcVersion.BuildNumber}";

    public static string LoadText()
    {
        using Stream stream = typeof(MtcReleaseNotes).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Missing embedded release notes: {ResourceName}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Trim();
    }

    public static bool TryClaimFirstRun(string directory, string buildId)
    {
        Directory.CreateDirectory(directory);
        string path = MarkerPath(directory, buildId);
        try
        {
            using var marker = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            return true;
        }
        catch (IOException) when (File.Exists(path))
        {
            return false;
        }
    }

    public static string MarkerPath(string directory, string buildId)
        => Path.Combine(directory, $"{buildId}.shown");
}
