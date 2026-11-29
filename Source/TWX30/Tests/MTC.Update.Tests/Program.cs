using System.Runtime.InteropServices;
using System.Text.Json;
using MTC;

var manifest = JsonSerializer.Deserialize<MtcUpdateManifest>(
    File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "mtc-updates.example.json")))!;

void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

string arm64 = MtcUpdateService.GetWindowsPlatformKey(Architecture.Arm64);
string x64 = MtcUpdateService.GetWindowsPlatformKey(Architecture.X64);
Check(arm64 == "win-arm64" && x64 == "win-x64", "Windows installer architecture mismatch.");

foreach (string lane in new[] { "stable", "beta", "dev" })
{
    var release = manifest.Releases[lane];
    Check(release.Version == MtcVersion.PackageVersion && release.BuildNumber != null,
        $"The {lane} manifest must have release and build metadata.");
    foreach (string platform in new[] { "osx-arm64", "osx-x64", "linux-x64", "linux-rpm-x64", x64, arm64 })
    {
        var upgrade = MtcUpdateService.EvaluateManifest(manifest, lane, platform, "1.1.0", "0184");
        Check(upgrade.Status == MtcUpdateCheckStatus.UpdateAvailable && upgrade.DownloadUrl != null,
            $"1.1 build 0184 must see 1.2 on {lane}/{platform} even though the build number reset.");

        var current = MtcUpdateService.EvaluateManifest(manifest, lane, platform, release.Version, release.BuildNumber!);
        Check(current.Status == MtcUpdateCheckStatus.UpToDate,
            $"{lane}/{platform} must not offer an update to the same installed build.");
        Check(upgrade.AvailableVersion == release.Version && upgrade.AvailableBuild == release.BuildNumber,
            $"The {lane}/{platform} upgrade must report the release version and build.");
    }
}

var beta = manifest.Releases["beta"];
beta.BuildNumber = "0102";
beta.Assets[arm64].BuildNumber = "0101";
var native = MtcUpdateService.EvaluateManifest(manifest, "beta", arm64, "1.2.0", "0100");
Check(native.Status == MtcUpdateCheckStatus.UpdateAvailable && native.AvailableBuild == "0101" &&
    native.AssetName == "twx30-win-arm64.msi" && native.Message.Contains("build 0101"),
    "ARM64 must select its installer and its own build number.");
var intel = MtcUpdateService.EvaluateManifest(manifest, "beta", x64, "1.2.0", "0101");
Check(intel.Status == MtcUpdateCheckStatus.UpdateAvailable && intel.AvailableBuild == "0102" &&
    intel.AssetName == "twx30-win-x64.msi", "x64 must fall back to the release build number.");
Check(MtcUpdateService.EvaluateManifest(manifest, "beta", arm64, "1.2.0", "0101").Status == MtcUpdateCheckStatus.UpToDate,
    "The newer x64 build must not cause a repeat prompt for Windows ARM64.");
Check(MtcUpdateService.EvaluateManifest(manifest, "beta", x64, "1.2.1", "0100").Status == MtcUpdateCheckStatus.UpToDate,
    "An older version must not win on build number.");
beta.Assets.Remove(arm64);
Check(MtcUpdateService.EvaluateManifest(manifest, "beta", arm64, "1.2.0", "0100").Status == MtcUpdateCheckStatus.Failed,
    "A missing native installer must not be silently replaced by an x64 installer.");

beta.BuildNumber = null;
Check(MtcUpdateService.EvaluateManifest(manifest, "beta", x64, "1.2.0", "0100").Status == MtcUpdateCheckStatus.UpToDate,
    "A legacy manifest must not repeat a same-version update prompt.");
Check(MtcUpdateService.EvaluateManifest(manifest, "beta", x64, "1.1.0", "0184").Status == MtcUpdateCheckStatus.UpdateAvailable,
    "A legacy manifest can still advertise a newer version.");

Console.WriteLine("PASS update manifest lanes, platform assets, version ordering, and same-version build selection");
