# Windows Installer Build

This folder contains the Windows MSI installer setup for:

- `MTC`
- `TWXP`
- `TWXC`
- `TWXD`

The installer layout matches the TWX27-style split between the application binaries
and the configurable TWX `ProgramDir`:

- `MTC` and `TWXP` install under `Program Files\TWXProxy`
- `TWXC` and `TWXD` install under the configurable `ProgramDir`
- the default `ProgramDir` is `C:\twxproxy`
- the installer creates `scripts`, `data`, `logs`, and `modules` under `ProgramDir`

The MSI writes these registry values to:

- `HKLM\Software\TWXProxy\TWX30\ProgramDir`
- `HKLM\Software\TWXProxy\TWX30\InstallDir`

At runtime, TWX30 uses the stored `ProgramDir` value on Windows to derive:

- the default scripts directory: `ProgramDir\scripts`
- `twxp.cfg`: `ProgramDir\twxp.cfg`

The installer ships only the Mombot script tree under `ProgramDir\scripts\mombot`.
That payload is staged from the same `mombot5.0\Release\mombot` tree used to
build `mombot.zip`.

## Prerequisites

Run the Windows installer build scripts on Windows with:

- The [.NET SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) pinned in TWX30's `global.json`: `10.0.115` (runtime `10.0.15`)
- Windows SDK and Visual Studio C++ Build Tools for NativeAOT builds of `TWXC` and `TWXD`; the installer script can fall back to self-contained builds of the tools
- internet access for first-time NuGet restore of the WiX SDK packages

## Build One Installer

```powershell
pwsh .\Build-WindowsInstaller.ps1 -Architecture x64
pwsh .\Build-WindowsInstaller.ps1 -Architecture arm64
```

Optional arguments:

- `-Configuration Release`
- `-ProgramDirDefault C:\twxproxy`
- `-MombotReleaseSource C:\tw2002\mombot\mombot5.0\Release\mombot`

`MOMBOT_RELEASE_SOURCE` can also be set in the environment when the release
tree lives somewhere else.

## Build Both Installers

```powershell
pwsh .\Build-AllWindowsInstallers.ps1
```

Both MSIs use the MTC version and build stamp committed in `Source/MTC/MtcBuildInfo.cs`.
For the `1.2.0` build `0101` release, keep the macOS and Linux builds on the same stamp
by setting `MTC_BUILD_NUMBER=0101` when building their standalone payloads.
Publish the update manifest only once all six installers have been verified and uploaded.

## Output

The generated installers are written to:

- `artifacts\x64\TWXProxy-x64.msi`
- `artifacts\arm64\TWXProxy-arm64.msi`

The staged publish payload used by WiX is written under:

- `artifacts\<arch>\payload\`
