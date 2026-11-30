/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  Adapted from LibreHardwareMonitor (MPL-2.0):
  LibreHardwareMonitorLib/Hardware/Motherboard/Lpc/IGigabyteController.cs,
  IsaBridgeGigabyteController.cs, LpcIO.cs (FindGigabyteEC) and
  LibreHardwareMonitorLib/PawnIo/IsaBridgeEc.cs.

*/

using System;
using System.Text;
using System.Threading;
using OpenHardwareMonitor.Hardware.LowLevel;

namespace OpenHardwareMonitor.Hardware.LPC {

  /// <summary>
  /// A fan controller in custom firmware on the second ITE chip of some
  /// Gigabyte boards. While enabled it overrides the duty cycles written to
  /// that chip, so software fan control disables it and restores it when all
  /// of its fans are handed back.
  /// </summary>
  internal interface IGigabyteController : IDisposable {
    /// <summary>Enables or disables the controller. True on success.</summary>
    bool Enable(bool enabled);

    /// <summary>Puts the controller back into the state it was found in.</summary>
    void Restore();
  }

  /// <summary>
  /// Whether the controller was enabled before this process first changed it
  /// (null while unknown), so the fan watchdog can restore it from another
  /// process (see ISuperIODefaults).
  /// </summary>
  internal interface IGigabyteInitialState {
    bool? InitialEnabled { get; }
  }

  internal static class GigabyteController {

    /// <summary>
    /// Finds the controller behind a candidate chip (a Gigabyte board's ITE
    /// IT8790E, IT879xE or IT87952E at 0x4E). The ISA bridge route needs
    /// the chip's SMFI device to be active; the ECIO route only exists on
    /// AMD boards with an IT879xE.
    /// </summary>
    public static IGigabyteController TryCreate(LPCPort port, Chip chip,
      LPCBoardInfo board, bool smfiEnabled, StringBuilder report)
    {
      IGigabyteController controller = null;
      if (smfiEnabled)
        controller = IsaBridgeGigabyteController.TryCreate(
          PawnIoModules.TryOpen(PawnIoModules.IsaBridgeEc));

      if (controller == null && chip == Chip.IT879XE && board != null &&
        board.IsAmdProcessor)
        controller = EcioPortGigabyteController.TryCreate(port);

      if (controller != null && report != null) {
        report.Append("Gigabyte fan controller expected on the chip at 0x");
        report.AppendLine(port.RegisterPort.ToString("X2",
          System.Globalization.CultureInfo.InvariantCulture) + " (" +
          controller.GetType().Name + (controller is IsaBridgeGigabyteController
            ? ", checked when fan control first needs it" : "") + ").");
        report.AppendLine();
      }
      return controller;
    }
  }

  /// <summary>
  /// The memory-mapped I/O states of the IsaBridgeEC module.
  /// </summary>
  internal enum MmioState : long {
    Unknown = -999,
    Original = -1,
    Disabled = 0,
    Enabled2E = 1,
    Enabled4E = 2,
    EnabledBoth = 3
  }

  /// <summary>
  /// The IsaBridgeEC PawnIO module, which maps the RAM of the Super I/O
  /// embedded controllers into memory through the ISA bridge.
  /// </summary>
  internal sealed class IsaBridgeEc : IDisposable {

    public const string FindMmioFunction = "ioctl_find_superio_mmio";
    public const string AccessMmioFunction = "ioctl_access_superio_mmio";
    public const string MapFunction = "ioctl_map_superio_mmio";
    public const string UnmapFunction = "ioctl_unmap_superio_mmio";
    public const string GetOriginalStateFunction =
      "ioctl_iomem_mmio_get_org_state";
    public const string SetStateFunction = "ioctl_iomem_mmio_set_state";

    private static readonly ulong[] NoData = Array.Empty<ulong>();

    private IPawnIoModule module;

    public IsaBridgeEc(IPawnIoModule module) {
      this.module = module ?? throw new ArgumentNullException(nameof(module));
    }

    private bool Execute(string function, ulong[] input, ulong[] output) {
      IPawnIoModule current = module;
      return current != null && current.Execute(function, input, output, out _);
    }

    /// <summary>
    /// Finds the memory windows of both Super I/O chips. Index 1 is the
    /// chip at 0x4E.
    /// </summary>
    public bool FindSuperIoMmio(out long secondBaseAddress) {
      ulong[] output = new ulong[6];
      secondBaseAddress = 0;
      if (!Execute(FindMmioFunction, NoData, output))
        return false;
      secondBaseAddress = (long)output[3];
      return output[0] != 0 || output[3] != 0;
    }

    public bool ReadMmio(int superIoIndex, long offset, out byte value) {
      ulong[] output = new ulong[1];
      bool ok = Execute(AccessMmioFunction,
        new ulong[] { (ulong)superIoIndex, (ulong)offset, 1, 0, 0 }, output);
      value = (byte)output[0];
      return ok;
    }

    public bool WriteMmio(int superIoIndex, long offset, byte value) {
      return Execute(AccessMmioFunction,
        new ulong[] { (ulong)superIoIndex, (ulong)offset, 1, 1, value },
        new ulong[1]);
    }

    public bool Map() {
      return Execute(MapFunction, NoData, NoData);
    }

    public bool Unmap() {
      return Execute(UnmapFunction, NoData, NoData);
    }

    public bool GetOriginalState(out MmioState state) {
      ulong[] output = new ulong[1];
      state = MmioState.Unknown;
      if (!Execute(GetOriginalStateFunction, NoData, output))
        return false;
      state = (MmioState)(long)output[0];
      return true;
    }

    public bool SetState(MmioState state) {
      return Execute(SetStateFunction,
        new ulong[] { unchecked((ulong)(long)state) }, NoData);
    }

    public void Dispose() {
      IPawnIoModule current = module;
      module = null;
      current?.Dispose();
    }
  }

  /// <summary>
  /// The Gigabyte controller reached through the ISA bridge (Intel and AMD
  /// boards).
  /// </summary>
  internal sealed class IsaBridgeGigabyteController : IGigabyteController, IGigabyteInitialState {

    private const int SecondSuperIo = 1;
    internal const int ControllerEnableRegister = 0x47;
    internal const uint ControllerFanControlArea = 0x900;
    private const long EnableOffset =
      ControllerFanControlArea + ControllerEnableRegister;

    private readonly IsaBridgeEc isaBridgeEc;
    private bool? enabled;
    private bool? restoreEnabled;
    private bool absent;

    /// <summary>Delay after changing the controller state.</summary>
    internal static int SettleMilliseconds = 500;

    private IsaBridgeGigabyteController(IsaBridgeEc isaBridgeEc) {
      this.isaBridgeEc = isaBridgeEc;
    }

    /// <summary>
    /// Prepares the controller behind <paramref name="module"/>, taking
    /// ownership of it. Returns null (and disposes the module) when the
    /// Super I/O memory windows cannot be found.
    ///
    /// Detection only reads here. Reaching the controller's RAM means
    /// switching the ISA bridge's memory decoding to the second chip (a
    /// chipset register write), so that, and the check that the controller
    /// is really there, wait until fan control first needs the controller.
    /// LibreHardwareMonitor probes at start-up instead, which wrote to the
    /// chipset on every launch of every user of these boards.
    /// </summary>
    public static IsaBridgeGigabyteController TryCreate(IPawnIoModule module) {
      if (module == null)
        return null;

      IsaBridgeEc ec = new IsaBridgeEc(module);
      if (!ec.FindSuperIoMmio(out _) || !ec.GetOriginalState(out _)) {
        ec.Dispose();
        return null;
      }

      return new IsaBridgeGigabyteController(ec);
    }

    public bool Enable(bool enable) {
      if (absent)
        return false;

      bool entered = false;
      try {
        if (enabled == null) {
          entered = EnterMmio(isaBridgeEc, null);
          if (!entered ||
            !isaBridgeEc.ReadMmio(SecondSuperIo, EnableOffset, out byte value))
            return false;

          // 0xFF means the controller's RAM is not there: never write.
          if (value == 0xFF) {
            absent = true;
            return false;
          }

          restoreEnabled ??= value != 0;
          enabled = value != 0;
        }

        if (enabled == enable)
          return true;

        if (!entered) {
          entered = EnterMmio(isaBridgeEc, null);
          if (!entered)
            return false;
        }

        if (!isaBridgeEc.WriteMmio(SecondSuperIo, EnableOffset,
          enable ? (byte)1 : (byte)0))
          return false;

        if (SettleMilliseconds > 0)
          Thread.Sleep(SettleMilliseconds);
        enabled = enable;
        return true;
      } finally {
        if (entered)
          ExitMmio(isaBridgeEc);
      }
    }

    public bool? InitialEnabled {
      get { return restoreEnabled; }
    }

    public void Restore() {
      if (restoreEnabled.HasValue)
        Enable(restoreEnabled.Value);
    }

    public void Dispose() {
      Restore();
      isaBridgeEc.Dispose();
    }

    private static bool EnterMmio(IsaBridgeEc ec, MmioState? currentState) {
      if (!ec.Map())
        return false;

      if (currentState != MmioState.Enabled4E &&
        currentState != MmioState.EnabledBoth)
      {
        if (!ec.SetState(MmioState.Enabled4E)) {
          ec.Unmap();
          return false;
        }
      }
      return true;
    }

    private static bool ExitMmio(IsaBridgeEc ec) {
      return ec.SetState(MmioState.Original) && ec.Unmap();
    }
  }
}
