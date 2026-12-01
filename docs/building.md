# Building from source

How to build, test and publish OHM Bench.

[Back to the README](../README.md)

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet build OpenHardwareMonitor.slnx -c Release
```

```bash
dotnet test tests/OpenHardwareMonitor.Tests/OpenHardwareMonitor.Tests.csproj -c Release
```

Self-contained single-file build. The output goes to `artifacts/publish/win-x64/`;
it runs on a PC without .NET installed and is precompiled (ReadyToRun) and
uncompressed (about 120 MB), so it starts quickly:

```bash
dotnet publish OpenHardwareMonitor.csproj -c Release -p:PublishProfile=SelfContained-win-x64
```

A `SelfContained-win-arm64` profile also exists. It is **experimental and
untested** on ARM hardware.

`tools/SensorDump` is a console tool that prints every detected sensor. It is
useful for bug reports and for checking hardware support without the GUI:

```bash
dotnet run --project tools/SensorDump/SensorDump.csproj -c Release
```

GitHub Actions (`.github/workflows/build.yml`) builds, tests and publishes both
architectures, checks for driver files, and attaches the executable and zipped
builds with SHA-256 checksums to releases tagged `v*`. `packaging/winget` holds
winget manifests for the portable executable; `update-manifest.ps1` fills in a
release's download address and checksum before submission.
