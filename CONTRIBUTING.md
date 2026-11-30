# Contributing

Thank you for helping. The most valuable contributions right now:

1. **Hardware reports.** Use the
   [hardware report form](https://github.com/babuskaruska/openhardwaremonitor-2026/issues/new?template=hardware-report.yml).
   A report where everything reads right moves your hardware to "verified" in
   [docs/HARDWARE.md](docs/HARDWARE.md); one where something is wrong helps
   even more.
2. **Bug reports** with steps to reproduce. In the app, ⋯ › Report a problem
   collects the useful details without personal data.
3. **Code**, especially support for hardware we cannot test ourselves.

Security problems: please do not open an issue; see [SECURITY.md](SECURITY.md).

## Building

- Windows 10 or 11, the [.NET 10 SDK](https://dotnet.microsoft.com/download).
- `dotnet build OpenHardwareMonitor.slnx -c Release` (must give 0 warnings).
- `dotnet test tests/OpenHardwareMonitor.Tests/OpenHardwareMonitor.Tests.csproj -c Release`.
- `dotnet run --project tools/SensorDump -c Release` lists every sensor
  without starting the interface.

## Principles for changes

These come from the [roadmap](ROADMAP.md) and are checked in review:

- **Accurate and honest.** A value that is estimated or worked out must say
  so (`ISensor.Source`). A diagnostic conclusion shows its evidence,
  confidence and limits, and never calls a part faulty on too little data.
- **Safe.** Nothing is written to hardware (fans, lighting, embedded
  controllers, SMBus) without an explicit user action. No kernel driver of our
  own; low-level access goes through PawnIO only.
- **Private.** Nothing leaves the PC unless the user turns that feature on.
  No user names, computer names, paths or serial numbers in code, tests,
  fixtures, screenshots or exports.
- **Light.** The sensor thread allocates nothing in steady state; idle CPU use
  stays around 1 % of one core. There are allocation tests; keep them green.
- **Tested.** New logic comes with unit tests. Say plainly what was tested on
  real hardware and what was not.

## Style

- MPL 2.0 header and `#nullable enable` in new files; keep existing copyright
  lines and add yours to files you change substantially.
- Two-space indentation, XML documentation on public members.
- Interface text in plain words; see [docs/design-language.md](docs/design-language.md).
- The application is called **OHM Bench** in everything a user sees; the
  executable, namespaces, data folder and settings keys keep the technical
  name `OpenHardwareMonitor` on purpose. See [docs/naming.md](docs/naming.md).

## Licence

Contributions are accepted under the [Mozilla Public License 2.0](LICENSE).
See [NOTICE.md](NOTICE.md) for where the code comes from.
