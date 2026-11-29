# Security policy

Open Hardware Monitor reads hardware sensors, can control fans and lighting,
runs a local web server when you turn it on, and installs its own updates. We
take reports about any of these seriously.

## Supported versions

| Version | Security fixes |
|---|---|
| The latest release | ✅ |
| Older releases | ❌ Update in the app (Settings › Updates) or from the [releases page](https://github.com/babuskaruska/openhardwaremonitor-2026/releases/latest) |

## Reporting a vulnerability

**Please do not open a public issue for a security problem.**

Report it privately through GitHub:
[Security › Report a vulnerability](https://github.com/babuskaruska/openhardwaremonitor-2026/security/advisories/new).

Please include:
- the version (Settings › About) and Windows build;
- what an attacker could do, and what they need first (local user, same
  network, a crafted file...);
- steps to reproduce, or a proof of concept;
- whether the problem needs administrator rights or the PawnIO driver.

What to expect:
- an answer within **7 days**;
- a fix, or a plan with a timeline, within **30 days** for confirmed problems,
  sooner for serious ones;
- a published GitHub security advisory once a fixed release is out, crediting
  you unless you prefer otherwise.

## In scope

- The application and `tools/SensorDump` in this repository.
- The update pipeline: checksum verification, installing, roll-back.
- The web server and its API, Prometheus and MQTT integrations.
- Alert actions (programs started by alert rules), backup and restore, report
  and diagnostic bundle files.
- Data written to disk and anything that leaves the PC.

## Out of scope

- The [PawnIO](https://pawnio.eu) driver and its modules: please report those
  to the PawnIO project.
- OpenRGB, RivaTuner Statistics Server, MQTT brokers and other third-party
  software.
- Problems that need an attacker who is already administrator on the PC.

## How releases are protected

- Releases are built by GitHub Actions from this repository, never on a
  personal computer.
- Each release has `SHA256SUMS.txt`; the app checks the download against it
  before installing, and only accepts files from this repository's releases.
- Each release also has a GitHub **build provenance attestation**. You can
  check that an executable was built by this repository's workflow with the
  [GitHub CLI](https://cli.github.com/):
  `gh attestation verify OpenHardwareMonitor.exe --repo babuskaruska/openhardwaremonitor-2026`
- The executable is **not code-signed yet**, so Windows SmartScreen may warn
  about it. Code signing for open-source projects is on the
  [roadmap](ROADMAP.md).
- Open Hardware Monitor ships no kernel driver of its own.
