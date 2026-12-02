# Security policy

OHM Bench reads hardware sensors, can control fans and lighting,
runs a local web server when you turn it on, and installs its own updates. We
take reports about any of these seriously.

## Supported versions

| Version | Security fixes |
|---|---|
| The latest release | ✅ |
| Older releases | ❌ Update in the app (Settings › Updates) or from the [releases page](https://github.com/babuskaruska/ohm-bench/releases/latest) |

## Reporting a vulnerability

**Please do not open a public issue for a security problem.**

Report it privately through GitHub:
[Security › Report a vulnerability](https://github.com/babuskaruska/ohm-bench/security/advisories/new).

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
- Each release has `SHA256SUMS.txt` and its signature `SHA256SUMS.txt.sig`
  (ECDSA P-256 over SHA-256, DER, base64), made by the release workflow with
  a key only it holds. From 1.0.1 on the app verifies the signature against
  the public keys built into it and installs no later release without a
  valid one, then checks the download against `SHA256SUMS.txt`. It only
  accepts files from this repository's releases (under its old name
  `openhardwaremonitor-2026` or its new name `ohm-bench`). Details:
  [docs/code-signing.md](docs/code-signing.md).
- Every action in the workflows is pinned to a full commit, and Dependabot
  proposes updates.
- Each release also has a GitHub **build provenance attestation**. You can
  check that an executable was built by this repository's workflow with the
  [GitHub CLI](https://cli.github.com/):
  `gh attestation verify OHMBench.exe --repo babuskaruska/ohm-bench`
- The executable is **not code-signed yet**, so Windows SmartScreen may warn
  about it. The SignPath Foundation programme declined the first
  application because the project is not yet widely known; we will apply
  again ([docs/code-signing.md](docs/code-signing.md)).
- OHM Bench ships no kernel driver of its own.
