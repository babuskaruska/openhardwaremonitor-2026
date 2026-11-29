/*
 
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.
 
  Copyright (C) 2009-2012 Michael Möller <mmoeller@openhardwaremonitor.org>
	
*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using OpenHardwareMonitor.Hardware.LPC;

namespace OpenHardwareMonitor.Hardware.Mainboard {
  internal class Mainboard : IHardware, IHardwareSpecs {
    private readonly SMBIOS smbios;
    private readonly string name;
    private string customName;
    private readonly ISettings settings;
    private readonly LPCIO lpcio;
    private readonly LMSensors lmSensors;
    private readonly Hardware[] superIOHardware;

    public IReadOnlyList<HardwareSpec> GetSpecs() {
      SpecList specs = new SpecList().Group("Board")
        .Add("Manufacturer", smbios.Board?.ManufacturerName)
        .Add("Model", smbios.Board?.ProductName)
        .Add("Revision", smbios.Board?.Version)
        .Group("Firmware")
        .Add("BIOS vendor", smbios.BIOS?.Vendor)
        .Add("BIOS version", smbios.BIOS?.Version)
        .Group("System")
        .Add("Manufacturer", smbios.System?.ManufacturerName)
        .Add("Product", smbios.System?.ProductName)
        .Add("Family", smbios.System?.Family);
      if (superIOHardware != null && superIOHardware.Length > 0) {
        specs.Group("Sensor chips");
        for (int i = 0; i < superIOHardware.Length; i++)
          specs.Add("Chip " + (i + 1).ToString(CultureInfo.InvariantCulture), superIOHardware[i].Name);
      }
      return specs.ToList();
    }

    public Mainboard(SMBIOS smbios, ISettings settings) {
      this.settings = settings;
      this.smbios = smbios;

      Manufacturer manufacturer = smbios.Board == null ? Manufacturer.Unknown :
        Identification.GetManufacturer(smbios.Board.ManufacturerName);

      Model model = smbios.Board == null ? Model.Unknown : 
        Identification.GetModel(smbios.Board.ProductName);

      if (smbios.Board != null) {
        if (!string.IsNullOrEmpty(smbios.Board.ProductName)) {
          if (manufacturer == Manufacturer.Unknown)
            this.name = smbios.Board.ProductName;
          else
            this.name = manufacturer + " " +
              smbios.Board.ProductName;
        } else {
          this.name = manufacturer.ToString();
        }
      } else {
        this.name = Manufacturer.Unknown.ToString();
      }

      this.customName = settings.GetValue(
        new Identifier(Identifier, "name").ToString(), name);

      ISuperIO[] superIO;
      if (OperatingSystem.IsUnix) {
        this.lmSensors = new LMSensors();
        superIO = lmSensors.SuperIO;
      } else {
        this.lpcio = new LPCIO(new LPCBoardInfo(manufacturer, model,
          smbios.Board?.ProductName, IsAmdProcessor()));
        superIO = lpcio.SuperIO;
      }

      // A board can carry two chips of the same type; the second one gets
      // an index in its identifier.
      List<Hardware> subHardware = new List<Hardware>();
      Dictionary<Chip, int> chipCounts = new Dictionary<Chip, int>();
      for (int i = 0; i < superIO.Length; i++) {
        chipCounts.TryGetValue(superIO[i].Chip, out int index);
        chipCounts[superIO[i].Chip] = index + 1;
        subHardware.Add(new SuperIOHardware(this, superIO[i],
          manufacturer, model, settings, index));
      }

      if (!OperatingSystem.IsUnix) {
        Hardware embeddedController =
          EC.EmbeddedController.Create(this, model, settings);
        if (embeddedController != null)
          subHardware.Add(embeddedController);
      }

      superIOHardware = subHardware.ToArray();
    }

    private static bool IsAmdProcessor() {
      try {
        return LowLevel.PawnIoBackend.IsAmdProcessor();
      } catch (Exception) {
        return false;
      }
    }

    public string Name {
      get {
        return customName;
      }
      set {
        if (!string.IsNullOrEmpty(value))
          customName = value;
        else
          customName = name;
        settings.SetValue(new Identifier(Identifier, "name").ToString(),
          customName);
      }
    }

    private static readonly Identifier MainboardIdentifier = new Identifier("mainboard");

    public Identifier Identifier {
      get { return MainboardIdentifier; }
    }

    public HardwareType HardwareType {
      get { return HardwareType.Mainboard; }
    }

    public virtual IHardware Parent {
      get { return null; }
    }

    public string GetReport() {
      StringBuilder r = new StringBuilder(); 

      r.AppendLine("Mainboard");
      r.AppendLine();           
      r.Append(smbios.GetReport());

      if (lpcio != null)
        r.Append(lpcio.GetReport());

      byte[] table = 
        FirmwareTable.GetTable(FirmwareTable.Provider.ACPI, "TAMG");
      if (table != null) {
        GigabyteTAMG tamg = new GigabyteTAMG(table);
        r.Append(tamg.GetReport());
      }

      return r.ToString();
    }

    public void Update() { }

    public void Close() {
      if (lmSensors != null)
        lmSensors.Close();
      foreach (Hardware hardware in superIOHardware)
        hardware.Close();
      if (lpcio != null)
        lpcio.Close();
    }

    public IHardware[] SubHardware {
      get { return superIOHardware; }
    }

    public ISensor[] Sensors {
      get { return Array.Empty<ISensor>(); }
    }

    #pragma warning disable 67
    public event SensorEventHandler SensorAdded;
    public event SensorEventHandler SensorRemoved;
    #pragma warning restore 67

    public void Accept(IVisitor visitor) {
      if (visitor == null)
        throw new ArgumentNullException("visitor");
      visitor.VisitHardware(this);
    }

    public void Traverse(IVisitor visitor) {
      foreach (IHardware hardware in superIOHardware)
        hardware.Accept(visitor);     
    }
  }
}
