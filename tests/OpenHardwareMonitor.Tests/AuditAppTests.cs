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
  }
}
