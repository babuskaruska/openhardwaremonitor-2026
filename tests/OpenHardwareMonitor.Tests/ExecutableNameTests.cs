/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using OpenHardwareMonitor.Hardware.Doctor;
using OpenHardwareMonitor.Hardware.GameLab;
using OpenHardwareMonitor.Hardware.Maintenance;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// From 1.1.3 the program file is OHMBench.exe. A copy still called
  /// OpenHardwareMonitor.exe (installed by 1.1.2 or earlier, or renamed by
  /// hand) is the same program: it updates, and it is never taken for a game
  /// or another program's crash.
  /// </summary>
  public class ExecutableNameTests {

    [Fact]
    public void TheReleaseAssetIsOHMBenchExe() {
      Assert.Equal("OHMBench.exe", UpdateInstaller.ExecutableName);
      Assert.Equal("OpenHardwareMonitor.exe", UpdateInstaller.LegacyExecutableName);
    }

    [Theory]
    [InlineData(@"C:\Program Files\OHM Bench\OHMBench.exe", true)]
    [InlineData(@"C:\Tools\ohmbench.EXE", true)]
    [InlineData(@"C:\Users\me\Downloads\OpenHardwareMonitor.exe", true)]
    [InlineData(@"C:\dev\bin\dotnet.exe", false)]
    [InlineData(@"C:\Tools\OHMBench (1).exe", false)]
    [InlineData(null, false)]
    public void BothNamesAreThePublishedProgram(string? path, bool expected) {
      Assert.Equal(expected, UpdateInstaller.IsPublishedExecutable(path));
    }

    [Fact]
    public void GameLabNeverTakesItselfForAGame() {
      Assert.Contains("OHMBench.exe", GameDetector.BuiltInExcluded);
      Assert.Contains("OpenHardwareMonitor.exe", GameDetector.BuiltInExcluded);
    }

    [Fact]
    public void CrashesOfEitherNameAreOurs() {
      Assert.True(WindowsCrashEventSource.MentionsUs("<Data>OHMBench.exe</Data>"));
      Assert.True(WindowsCrashEventSource.MentionsUs("<Data>OpenHardwareMonitor.exe</Data>"));
      Assert.False(WindowsCrashEventSource.MentionsUs("<Data>game.exe</Data>"));
      Assert.False(WindowsCrashEventSource.MentionsUs(null));
    }
  }
}
