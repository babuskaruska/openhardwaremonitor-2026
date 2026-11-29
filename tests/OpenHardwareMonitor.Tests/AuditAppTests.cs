/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.Hardware;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>Regression tests for problems found by the 1.0 application audit.</summary>
  public class AuditAppTests {

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NoArguments();

    [Fact]
    public void DelegatesCanBeCreatedFromManyThreadsAtOnce() {
      // Parallel hardware detection runs several static constructors that
      // create P/Invoke delegates at the same time.
      ConcurrentBag<Exception> errors = new ConcurrentBag<Exception>();
      using (Barrier start = new Barrier(8)) {
        Task[] tasks = new Task[8];
        for (int t = 0; t < tasks.Length; t++) {
          int thread = t;
          tasks[t] = Task.Factory.StartNew(() => {
            start.SignalAndWait();
            for (int i = 0; i < 25; i++) {
              try {
                DllImportAttribute attribute = new DllImportAttribute("ohm-audit-missing.dll") {
                  CallingConvention = CallingConvention.Cdecl,
                  EntryPoint = "Entry" + thread + "_" + i
                };
                PInvokeDelegateFactory.CreateDelegate(attribute, out NoArguments created);
                Assert.NotNull(created);
              } catch (Exception ex) {
                errors.Add(ex);
              }
            }
          }, TaskCreationOptions.LongRunning);
        }
        Task.WaitAll(tasks);
      }
      Assert.Empty(errors);
    }

    // ---- settings file ------------------------------------------------------

    private static string TempFolder() {
      string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
        "ohm-audit-" + Guid.NewGuid().ToString("N"));
      System.IO.Directory.CreateDirectory(folder);
      return folder;
    }

    [Theory]
    [InlineData("a\u0001b")]
    [InlineData("nul\0inside")]
    [InlineData("lone \uD800 surrogate")]
    [InlineData("tab\tand\r\nnew line")]
    public void ASettingWithCharactersXmlCannotHoldDoesNotBreakTheFile(string value) {
      // A renamed sensor or a device name read from hardware can hold any
      // character. Two saves with such a value used to leave both the file and
      // its .bak unreadable, and the next start lost every setting.
      string folder = TempFolder();
      try {
        string file = System.IO.Path.Combine(folder, "OpenHardwareMonitor.config");
        PersistentSettings settings = new PersistentSettings();
        settings.SetValue("fan/curve", "30:20;80:100");
        settings.SetValue("odd", value);
        settings.Save(file);
        settings.Save(file);

        PersistentSettings again = new PersistentSettings();
        again.Load(file);
        Assert.Null(again.LoadProblem);
        Assert.Equal("30:20;80:100", again.GetValue("fan/curve", ""));
        string read = again.GetValue("odd", "missing");
        Assert.NotEqual("missing", read);
        if (value.IndexOf('\t') >= 0)
          Assert.Equal(value, read);
      } finally {
        try { System.IO.Directory.Delete(folder, true); } catch (System.IO.IOException) { }
      }
    }
  }
}
