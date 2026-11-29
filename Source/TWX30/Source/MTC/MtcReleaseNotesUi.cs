using Core = TWXProxy.Core;

namespace MTC;

public partial class MainWindow
{
    private void ShowReleaseNotesOnFirstRun()
    {
        string directory = Path.Combine(AppPaths.AppDataDir, "mtc-release-notes");
        string buildId = MtcReleaseNotes.BuildId;
        bool claimed = false;
        try
        {
            string notes = MtcReleaseNotes.LoadText();
            claimed = MtcReleaseNotes.TryClaimFirstRun(directory, buildId);
            if (!claimed)
                return;
            ShowOwnedChildWindow(new MtcReleaseNotesWindow(notes));
        }
        catch (Exception ex)
        {
            if (claimed)
            {
                try { File.Delete(MtcReleaseNotes.MarkerPath(directory, buildId)); }
                catch { }
            }
            Core.GlobalModules.DebugLog($"[MTC.ReleaseNotes] unable to show startup notes: {ex}\n");
        }
    }

    private void ShowReleaseNotes()
    {
        var window = new MtcReleaseNotesWindow(MtcReleaseNotes.LoadText());
        ShowOwnedChildWindow(window);
    }
}
