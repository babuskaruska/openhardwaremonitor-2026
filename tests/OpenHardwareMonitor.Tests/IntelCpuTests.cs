/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using OpenHardwareMonitor.Hardware.CPU;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>Intel model numbers, after Linux's intel-family.h.</summary>
  public class IntelCpuTests {

    [Theory]
    [InlineData(0x06u, 0xB7u, "RaptorLake")]      // i7-14700KF
    [InlineData(0x06u, 0xBFu, "RaptorLake")]
    [InlineData(0x06u, 0xD7u, "RaptorLake")]      // Bartlett Lake-S
    [InlineData(0x06u, 0x97u, "AlderLake")]
    [InlineData(0x06u, 0xAAu, "MeteorLake")]
    [InlineData(0x06u, 0xC6u, "ArrowLake")]       // Core Ultra 200S
    [InlineData(0x06u, 0xC5u, "ArrowLake")]
    [InlineData(0x06u, 0xB5u, "ArrowLake")]       // Arrow Lake-U
    [InlineData(0x06u, 0xBDu, "LunarLake")]
    [InlineData(0x06u, 0xCCu, "PantherLake")]
    [InlineData(0x06u, 0xD5u, "PantherLake")]     // Wildcat Lake
    [InlineData(0x06u, 0x8Fu, "SapphireRapids")]
    [InlineData(0x06u, 0xADu, "GraniteRapids")]
    [InlineData(0x06u, 0x9Cu, "Tremont")]         // Jasper Lake
    [InlineData(0x06u, 0x96u, "Tremont")]         // Elkhart Lake
    [InlineData(0x12u, 0x01u, "NovaLake")]
    [InlineData(0x13u, 0x01u, "DiamondRapids")]
    [InlineData(0x0Fu, 0x04u, "NetBurst")]
    [InlineData(0x06u, 0xFEu, "Unknown")]
    public void ModelsMapToTheirMicroarchitecture(uint family, uint model, string name) {
      Assert.Equal(name, IntelCPU.GetMicroarchitecture(family, model).ToString());
    }
  }
}
