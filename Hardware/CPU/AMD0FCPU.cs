/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) 2010 Paul Werelds <paul@werelds.net>
  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using OpenHardwareMonitor.Hardware.LowLevel;

namespace OpenHardwareMonitor.Hardware.CPU {

  /// <summary>
  /// AMD family 0Fh (Athlon 64, Opteron, Turion), through the AMDFamily0F
  /// PawnIO module, after LibreHardwareMonitor's Amd0FCpu. The module selects
  /// the core in the THERMTRIP register itself (including the swapped
  /// selection of revisions F and G), which used to be a raw PCI write here.
  /// </summary>
  internal sealed class AMD0FCPU : AMDCPU {

    private readonly AmdFamily0FModule? k8;
    private readonly Sensor[] coreTemperatures;
    private readonly Sensor[] coreClocks;
    private readonly Sensor busClock;

    public AMD0FCPU(int processorIndex, CPUID[][] cpuid, ISettings settings)
      : this(processorIndex, cpuid, settings, Ring0.CpuModule) {
    }

    internal AMD0FCPU(int processorIndex, CPUID[][] cpuid, ISettings settings,
      IPawnIoModule? familyModule)
      : base(processorIndex, cpuid, settings) {
      k8 = familyModule != null ? new AmdFamily0FModule(familyModule) : null;
      float offset = K8Decoding.GetTemperatureOffset(model);

      // The digital thermal sensor exists when CPUID 8000_0007h EDX bit 0 is
      // set. The module covers two cores per processor.
      if (cpuid[0][0].ExtData.GetLength(0) > 7 && (cpuid[0][0].ExtData[7, 3] & 1) != 0) {
        coreTemperatures = new Sensor[System.Math.Min(coreCount, 2)];
        for (int i = 0; i < coreTemperatures.Length; i++) {
          coreTemperatures[i] = new Sensor("Core #" + (i + 1), i, SensorType.Temperature,
            this, new[] { new ParameterDescription("Offset [°C]",
              "Temperature offset of the thermal sensor.\n" +
              "Temperature = Value + Offset.", offset)
          }, settings);
        }
      } else {
        coreTemperatures = new Sensor[0];
      }

      busClock = new Sensor("Bus Speed", 0, SensorType.Clock, this, settings);
      coreClocks = new Sensor[coreCount];
      for (int i = 0; i < coreClocks.Length; i++)
        coreClocks[i] = new Sensor(CoreString(i), i + 1, SensorType.Clock, this, settings);

      Update();
    }

    protected override uint[] GetMSRs() {
      return new[] { K8Decoding.FidVidStatus };
    }

    public override void Update() {
      base.Update();

      if (k8 != null && coreTemperatures.Length > 0 && Ring0.WaitPciBusMutex(10)) {
        try {
          for (int i = 0; i < coreTemperatures.Length; i++) {
            if (k8.TryGetThermtrip(processorIndex, i, out uint value)) {
              coreTemperatures[i].Value = K8Decoding.DecodeThermtrip(value,
                coreTemperatures[i].Parameters[0].Value);
              ActivateSensor(coreTemperatures[i]);
            } else {
              DeactivateSensor(coreTemperatures[i]);
            }
          }
        } finally {
          Ring0.ReleasePciBusMutex();
        }
      }

      if (k8 == null || !HasTimeStampCounter) {
        if (TryUpdateClocksFromOperatingSystem(coreClocks))
          foreach (Sensor sensor in coreClocks)
            if (sensor.Value.HasValue)
              ActivateSensor(sensor);
        return;
      }

      uint[] fidVid = new uint[coreClocks.Length];
      bool[] valid = new bool[coreClocks.Length];
      ForEachCore(i => {
        if (i < fidVid.Length)
          valid[i] = Ring0.Rdmsr(K8Decoding.FidVidStatus, out fidVid[i], out _);
      });

      double newBusClock = 0;
      for (int i = 0; i < coreClocks.Length; i++) {
        if (valid[i]) {
          (double current, double maximum) = K8Decoding.DecodeFidVid(fidVid[i]);
          coreClocks[i].Value = (float)(current * TimeStampCounterFrequency / maximum);
          newBusClock = TimeStampCounterFrequency / maximum;
        } else {
          coreClocks[i].Value = (float)TimeStampCounterFrequency;
        }
        ActivateSensor(coreClocks[i]);
      }

      if (newBusClock > 0) {
        busClock.Value = (float)newBusClock;
        ActivateSensor(busClock);
      }
    }
  }
}
