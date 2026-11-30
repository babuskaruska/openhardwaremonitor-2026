/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.IO;
using System.Linq;
using OpenHardwareMonitor.Hardware.Maintenance;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>The long history in backups: left out unless asked for, and restored as a whole.</summary>
  public sealed class HistoryBackupTests : IDisposable {

    private readonly string root;
    private readonly string data;

    public HistoryBackupTests() {
      root = Path.Combine(Path.GetTempPath(), "ohm-history-backup-" + Guid.NewGuid().ToString("N"));
      data = Path.Combine(root, "data");
      Directory.CreateDirectory(Path.Combine(data, "history"));
    }

    public void Dispose() {
      try {
        Directory.Delete(root, true);
      } catch (IOException) {
      }
    }

    private void Write(string name, string text) {
      string path = Path.Combine(data, name);
      Directory.CreateDirectory(Path.GetDirectoryName(path)!);
      File.WriteAllText(path, text);
    }

    [Theory]
    [InlineData("history/series.json", true)]
    [InlineData("history/raw-20261130.ohh", true)]
    [InlineData("history/min-20261130.ohh", true)]
    [InlineData("history/q15-202611.ohh", true)]
    [InlineData("history/series.json.bak", false)]
    [InlineData("history/q15-20261130.ohh", false)]
    [InlineData("history/min-20261130.ohh.unknown-1", false)]
    [InlineData("history/../OpenHardwareMonitor.config", false)]
    [InlineData("history/sub/raw-20261130.ohh", false)]
    [InlineData("timeline.json", true)]
    public void HistoryNamesAreIncludedOnlyWhenSafe(string name, bool included) {
      Assert.Equal(included, DataBackup.IsIncluded(name));
    }

    [Fact]
    public void TheHistoryIsLeftOutUnlessAskedFor() {
      Write("OpenHardwareMonitor.config", "<configuration/>");
      Write("timeline.json", "{}");
      Write("history/series.json", "{}");
      Write("history/min-20261130.ohh", "data");
      Assert.Equal(new[] { "OpenHardwareMonitor.config", "timeline.json" }, DataBackup.CollectFiles(data));
      Assert.Equal(new[] { "history/min-20261130.ohh", "history/series.json", "OpenHardwareMonitor.config", "timeline.json" },
        DataBackup.CollectFiles(data, true));
      Assert.Equal(6, DataBackup.HistorySize(data));
    }

    [Fact]
    public void ARestoredHistoryReplacesTheWholeFolder() {
      Write("OpenHardwareMonitor.config", "<configuration/>");
      Write("history/series.json", "{\"from\":\"backup\"}");
      Write("history/min-20261101.ohh", "old day");
      string zip = Path.Combine(root, "backup.zip");
      DataBackupManifest manifest = DataBackup.Create(data, zip, "1.0.1", DateTimeOffset.Now, true);
      Assert.Contains(manifest.Files, f => f.Name == "history/min-20261101.ohh");

      // Since the backup: a new list and a newer day that belongs to it.
      Write("history/series.json", "{\"from\":\"now\"}");
      Write("history/min-20261130.ohh", "new day");
      DataBackup.Stage(zip, data);
      DataRestoreResult? result = DataBackup.ApplyPending(data, new DateTime(2026, 11, 30, 12, 0, 0));
      Assert.NotNull(result);
      Assert.Equal("{\"from\":\"backup\"}", File.ReadAllText(Path.Combine(data, "history", "series.json")));
      Assert.True(File.Exists(Path.Combine(data, "history", "min-20261101.ohh")));
      // The newer day was read against the other list: it is kept aside, not mixed in.
      Assert.False(File.Exists(Path.Combine(data, "history", "min-20261130.ohh")));
      Assert.True(File.Exists(Path.Combine(result!.SafetyFolder!, "history", "min-20261130.ohh")));
    }
  }
}
