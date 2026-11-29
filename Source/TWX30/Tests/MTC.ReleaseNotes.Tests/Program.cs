using MTC;

string notes = MtcReleaseNotes.LoadText();
if (string.IsNullOrWhiteSpace(notes) || !notes.Contains("What's new", StringComparison.Ordinal))
    throw new InvalidOperationException("The published MTC assembly has no release notes.");

string directory = Path.Combine(Path.GetTempPath(), "mtc-release-notes-test-" + Guid.NewGuid().ToString("N"));
try
{
    if (!MtcReleaseNotes.TryClaimFirstRun(directory, "1.1.0-0001") ||
        MtcReleaseNotes.TryClaimFirstRun(directory, "1.1.0-0001") ||
        !MtcReleaseNotes.TryClaimFirstRun(directory, "1.1.0-0002"))
        throw new InvalidOperationException("Release notes must display once for each build.");
}
finally
{
    if (Directory.Exists(directory))
        Directory.Delete(directory, recursive: true);
}

Console.WriteLine("PASS release notes resource and once-per-build marker");
