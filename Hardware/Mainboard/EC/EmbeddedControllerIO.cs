/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  Adapted from LibreHardwareMonitor (MPL-2.0),
  LibreHardwareMonitorLib/Hardware/Motherboard/Lpc/EC/IEmbeddedControllerIO.cs,
  EmbeddedControllerSource.cs and WindowsEmbeddedControllerIO.cs.

*/

using System;
using System.Threading;
using OpenHardwareMonitor.Hardware.LowLevel;

namespace OpenHardwareMonitor.Hardware.Mainboard.EC {

  /// <summary>Reads embedded controller registers.</summary>
  internal interface IEmbeddedControllerIO : IDisposable {
    /// <summary>
    /// Reads <paramref name="registers"/> (bank &lt;&lt; 8 | index, sorted by
    /// bank) into <paramref name="data"/>. False when the controller could
    /// not be locked or did not answer.
    /// </summary>
    bool Read(ushort[] registers, byte[] data);
  }

  /// <summary>One sensor read from embedded controller registers.</summary>
  internal sealed class EmbeddedControllerSource {
    public EmbeddedControllerSource(string name, SensorType type,
      ushort register, byte size = 1, float factor = 1.0f, float offset = 0.0f,
      int blank = int.MaxValue, bool isLittleEndian = false,
      bool? isSigned = null)
    {
      Name = name;
      Type = type;
      Register = register;
      Size = size;
      Factor = factor;
      Offset = offset;
      Blank = blank;
      IsLittleEndian = isLittleEndian;
      // Single byte temperatures and words are signed unless a source says
      // otherwise.
      IsSigned = isSigned ?? (size == 2 || type == SensorType.Temperature);
    }

    public string Name { get; }
    public SensorType Type { get; }
    public ushort Register { get; }
    public byte Size { get; }
    public float Factor { get; }
    public float Offset { get; }

    /// <summary>
    /// The value that means "no sensor", compared with both the raw unsigned
    /// and the decoded reading.
    /// </summary>
    public int Blank { get; }

    public bool IsLittleEndian { get; }
    public bool IsSigned { get; }

    /// <summary>Decodes the raw bytes of this source.</summary>
    public float? Decode(byte[] data, int offset) {
      int raw;
      int value;
      switch (Size) {
        case 1:
          raw = data[offset];
          value = IsSigned ? unchecked((sbyte)raw) : raw;
          break;
        case 2:
          int high = IsLittleEndian ? data[offset + 1] : data[offset];
          int low = IsLittleEndian ? data[offset] : data[offset + 1];
          raw = (high << 8) | low;
          value = IsSigned ? unchecked((short)raw) : raw;
          break;
        default:
          return null;
      }
      if (raw == Blank || value == Blank)
        return null;
      return value * Factor + Offset;
    }
  }

  /// <summary>
  /// The ACPI embedded controller (ports 0x62/0x66) through the PawnIO
  /// LpcACPIEC module, using the read command of the ACPI specification
  /// (chapter 12).
  ///
  /// Registers above 0xFF are banked; register 0xFF selects the bank. The
  /// bank is changed only when a register in another bank is needed, and
  /// put back afterwards. Nothing else is ever written.
  /// </summary>
  internal sealed class AcpiEmbeddedControllerIO : IEmbeddedControllerIO {

    public const string ReadPortFunction = "ioctl_pio_read";
    public const string WritePortFunction = "ioctl_pio_write";

    private const byte CommandPort = 0x66;
    private const byte DataPort = 0x62;
    private const byte ReadCommand = 0x80;   // RD_EC
    private const byte WriteCommand = 0x81;  // WR_EC
    private const byte OutputBufferFull = 0x01;
    private const byte InputBufferFull = 0x02;
    private const byte BankRegister = 0xFF;

    private const int FailuresBeforeSkip = 20;
    private const int MaxRetries = 5;
    private const int WaitSpins = 50;

    private IPawnIoModule module;
    private int waitReadFailures;

    /// <summary>Takes ownership of an open LpcACPIEC module instance.</summary>
    public AcpiEmbeddedControllerIO(IPawnIoModule module) {
      this.module = module ?? throw new ArgumentNullException(nameof(module));
    }

    /// <summary>Lock used around every access; replaceable for tests.</summary>
    internal Func<int, bool> WaitMutex = Ring0.WaitEcMutex;
    internal Action ReleaseMutex = Ring0.ReleaseEcMutex;

    public bool Read(ushort[] registers, byte[] data) {
      if (registers.Length > data.Length)
        throw new ArgumentException("The data buffer is too small.",
          nameof(data));
      if (module == null || !WaitMutex(10))
        return false;

      try {
        if (registers.Length == 0)
          return true;

        byte? originalBank = null;
        byte bank = 0;
        bool ok = true;
        try {
          for (int i = 0; i < registers.Length; i++) {
            byte regBank = (byte)(registers[i] >> 8);
            byte regIndex = (byte)registers[i];

            if (originalBank == null || regBank != bank) {
              if (originalBank == null) {
                if (!TryReadByte(BankRegister, out byte current))
                  return false;
                originalBank = current;
                bank = current;
              }
              if (regBank != bank) {
                if (!WriteByte(BankRegister, regBank)) {
                  // The bank is unknown now; the restore below puts the
                  // firmware's bank back whatever happened.
                  bank = unchecked((byte)~originalBank.Value);
                  return false;
                }
                bank = regBank;
              }
            }

            if (!TryReadByte(regIndex, out data[i]))
              ok = false;
          }
          return ok;
        } finally {
          // Always hand the firmware back the bank it had selected, also
          // when a read or a bank switch failed part-way.
          if (originalBank.HasValue && bank != originalBank.Value)
            WriteByte(BankRegister, originalBank.Value);
        }
      } finally {
        ReleaseMutex();
      }
    }

    private bool TryReadByte(byte register, out byte value) {
      for (int i = 0; i < MaxRetries; i++) {
        if (ReadByteOp(register, out value))
          return true;
      }
      value = 0;
      return false;
    }

    private bool WriteByte(byte register, byte value) {
      for (int i = 0; i < MaxRetries; i++) {
        if (WriteByteOp(register, value))
          return true;
      }
      return false;
    }

    private bool ReadByteOp(byte register, out byte value) {
      value = 0;
      if (WaitWrite() && WritePort(CommandPort, ReadCommand) &&
        WaitWrite() && WritePort(DataPort, register) &&
        WaitWrite() && WaitRead())
        return ReadPort(DataPort, out value);
      return false;
    }

    private bool WriteByteOp(byte register, byte value) {
      return WaitWrite() && WritePort(CommandPort, WriteCommand) &&
        WaitWrite() && WritePort(DataPort, register) &&
        WaitWrite() && WritePort(DataPort, value);
    }

    private bool WaitWrite() {
      for (int i = 0; i < WaitSpins; i++) {
        if (!ReadPort(CommandPort, out byte status))
          return false;
        if ((status & InputBufferFull) == 0)
          return true;
        Thread.Sleep(1);
      }
      return false;
    }

    private bool WaitRead() {
      if (waitReadFailures > FailuresBeforeSkip)
        return true;

      for (int i = 0; i < MaxRetries; i++) {
        if (!ReadPort(CommandPort, out byte status))
          return false;
        if ((status & OutputBufferFull) != 0) {
          waitReadFailures = 0;
          return true;
        }
        Thread.Sleep(1);
      }

      // Some ASUS firmware never raises OBF; the input buffer clearing
      // (within a few milliseconds) means the data is ready.
      for (int i = 0; i < WaitSpins; i++) {
        if (!ReadPort(CommandPort, out byte status))
          return false;
        if ((status & InputBufferFull) == 0) {
          waitReadFailures = 0;
          return true;
        }
        Thread.Sleep(1);
      }

      waitReadFailures++;
      return false;
    }

    // Reused by every port access: all of them run under the EC mutex,
    // which also serializes the threads of this process. Several hundred
    // port accesses per update allocated two arrays each.
    private readonly ulong[] readInput = new ulong[1];
    private readonly ulong[] readOutput = new ulong[1];
    private readonly ulong[] writeInput = new ulong[2];

    private bool ReadPort(byte port, out byte value) {
      IPawnIoModule current = module;
      readInput[0] = port;
      readOutput[0] = 0;
      bool ok = current != null && current.Execute(ReadPortFunction,
        readInput, readOutput, out _);
      value = (byte)readOutput[0];
      return ok;
    }

    private bool WritePort(byte port, byte value) {
      IPawnIoModule current = module;
      writeInput[0] = port;
      writeInput[1] = value;
      return current != null && current.Execute(WritePortFunction,
        writeInput, Array.Empty<ulong>(), out _);
    }

    public void Dispose() {
      IPawnIoModule current = module;
      module = null;
      current?.Dispose();
    }
  }
}
