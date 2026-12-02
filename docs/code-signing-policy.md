# Code signing policy

The executable and the installer are **not Authenticode-signed yet**. The
SignPath Foundation's free programme for open-source projects declined the
first application in December 2026: it signs only projects that are already
widely known, and OHM Bench is new. We will apply again once more people use
it (see [Signing OHM Bench releases](code-signing.md)). This policy applies
from the first signed release, whoever issues the certificate.

## What is signed

Only files built by this repository's release workflow
([.github/workflows/build.yml](../.github/workflows/build.yml)) from the
public source at the tagged commit: `OHMBench.exe` and
`OHM-Bench-Setup.exe`. Every signing request is approved by hand. Nothing
built outside GitHub Actions is signed, and no third-party binaries are
signed as ours.

Independently of Authenticode, every release's `SHA256SUMS.txt` is signed
with the project's update key, and the application checks that signature
before it installs an update.

## Team roles

| Role | Members |
|---|---|
| Committers and reviewers | [babuskaruska](https://github.com/babuskaruska) |
| Approvers | [babuskaruska](https://github.com/babuskaruska) (repository owner) |

Changes from people who are not committers (pull requests) are reviewed by a
committer before they are merged. All team members use multi-factor
authentication for GitHub and for the signing service.

## Privacy

This program will not transfer any information to other networked systems
unless specifically requested by the user or the person installing or
operating it, with one exception: once a day it asks GitHub whether a new
version exists (no data about the PC is sent), which can be turned off under
Settings › Updates.

Features that contact other services only do so after the user turns them on
and configures them: phone notifications (ntfy, Discord, Home Assistant or a
webhook the user enters), exchange electricity prices (Energy-Charts, Elering)
and carbon intensity (Energy-Charts), MQTT, the local web server, and
downloading the signed PawnIO modules when the user sets up full sensor
access. The privacy
policies of those services apply to what the user sends them, for example
[GitHub's privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement)
for update checks.
