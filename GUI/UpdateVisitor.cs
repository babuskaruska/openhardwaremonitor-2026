/*
 
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.
 
  Copyright (C) 2009-2010 Michael Möller <mmoeller@openhardwaremonitor.org>
	
*/

#nullable enable

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI {
  /// <summary>
  /// Updates every hardware item. One item that throws does not stop the
  /// others: the walk goes on and the first exception is rethrown at the
  /// end, so it is still reported.
  /// </summary>
  public class UpdateVisitor : IVisitor {
    private Exception? firstError;

    public void VisitComputer(IComputer computer) {
      firstError = null;
      computer.Traverse(this);
      Exception? error = firstError;
      firstError = null;
      if (error != null)
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    public void VisitHardware(IHardware hardware) {
      try {
        hardware.Update();
      } catch (Exception e) {
        firstError ??= e;
      }
      foreach (IHardware subHardware in hardware.SubHardware)
        subHardware.Accept(this);
    }

    public void VisitSensor(ISensor sensor) { }

    public void VisitParameter(IParameter parameter) { }
  }
}
