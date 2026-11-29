/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware.LowLevel;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// A PawnIO module whose functions are delegates. An unknown function fails
  /// the way the driver does (STATUS_NOT_FOUND as an HRESULT), and every call
  /// is recorded.
  /// </summary>
  internal sealed class FakePawnIoModule : IPawnIoModule {

    public delegate bool Handler(ulong[] input, ulong[] output);

    private const int NotFound = unchecked((int)0xD0000225);

    public Dictionary<string, Handler> Functions { get; } =
      new Dictionary<string, Handler>(StringComparer.Ordinal);

    public List<(string Function, ulong[] Input)> Calls { get; } =
      new List<(string, ulong[])>();

    public bool Disposed { get; private set; }

    public FakePawnIoModule On(string function, Handler handler) {
      Functions[function] = handler;
      return this;
    }

    public bool Execute(string function, ulong[] input, ulong[] output, out int hresult) {
      Calls.Add((function, (ulong[])input.Clone()));
      if (Disposed || !Functions.TryGetValue(function, out Handler? handler)) {
        hresult = NotFound;
        return false;
      }
      bool ok = handler(input, output);
      hresult = ok ? 0 : NotFound;
      return ok;
    }

    public void Dispose() {
      Disposed = true;
    }
  }
}
