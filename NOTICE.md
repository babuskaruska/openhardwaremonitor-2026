# Notice

**OHM Bench** (called Open Hardware Monitor 2026 until version 1.0.1) is maintained by
[babuskaruska](https://github.com/babuskaruska) and contributors at
<https://github.com/babuskaruska/openhardwaremonitor-2026>.

It is free software under the [Mozilla Public License 2.0](LICENSE) (MPL 2.0).
Parts are under other licences; see [Licenses/](Licenses/) and the notices in
the source files.

## Where the code comes from

| Part | Copyright | Licence |
|---|---|---|
| Open Hardware Monitor 0.9.6, the original application this fork modernises | © 2009–2020 Michael Möller and contributors | MPL 2.0 |
| Hardware support ported from [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) since 0.14 (AMD Zen, Super I/O boards, embedded controllers, GPUs, network, battery, USB devices) | © LibreHardwareMonitor and contributors | MPL 2.0 |
| [HidSharp](https://www.zer7.com/software/hidsharp) (USB HID access) | © James F. Bellinger | Apache 2.0, [Licenses/HidSharp.txt](Licenses/HidSharp.txt) |
| Aga.Controls (TreeViewAdv) | © Andrey Gliznetsov | BSD, [External/Aga.Controls/license.txt](External/Aga.Controls/license.txt) |
| Everything new in OHM Bench, formerly Open Hardware Monitor 2026 (the interface, fan control, lighting, cooling health, energy, stability tests, reports and more) | © 2026 OHM Bench contributors | MPL 2.0 |

Low-level hardware access uses the separately installed, signed
[PawnIO](https://pawnio.eu) driver and its modules, which are not part of this
repository.

## Forking and redistributing

You are welcome to fork, modify and redistribute this project under the MPL
2.0. In short (the licence text is what counts):

- **Keep the licence and the notices.** Every source file keeps its MPL header
  and its copyright lines; add your own line to files you change. Keep this
  file and the `Licenses/` folder.
- **Share your changes to these files.** If you distribute a build, the source
  of every MPL-covered file you changed must be available under the MPL 2.0.
  Your own new files can use another licence.
- **Say where it comes from.** We kindly ask forks to state in their README
  and About box that they are based on OHM Bench (formerly Open Hardware
  Monitor 2026), with a link
  to <https://github.com/babuskaruska/openhardwaremonitor-2026>.
- **Use your own name and icon** for a fork that is distributed separately, so
  users can tell the projects apart and know whom to ask for support. The MPL
  does not grant rights to names or logos.
- **No warranty.** As section 6 of the licence says, the software is provided
  "as is". A fork must not suggest that its builds come from this project.
