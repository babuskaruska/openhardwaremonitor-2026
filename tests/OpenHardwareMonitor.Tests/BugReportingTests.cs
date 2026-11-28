/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using OpenHardwareMonitor.Hardware.Maintenance;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>Crash and problem reports: the issue link, scrubbing and the state section.</summary>
  public class BugReportingTests {

    private static EnvironmentFacts Facts() {
      return new EnvironmentFacts {
        ApplicationVersion = "0.12.0+04e4d7882ac78daf70ab2c2811f686efbe7bf85a",
        Windows = "Windows 11 Home 26H2 (build 26300.9974)",
        IsElevated = true,
        AccessTier = "Deep (PawnIO)"
      };
    }

    private static readonly PrivacyFilter Jane =
      new PrivacyFilter(@"C:\Users\Jane Doe", "Jane", "DESKTOP-JANE");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FailDeep(string message) {
      throw new InvalidOperationException(message);
    }

    private static Exception Thrown(string message) {
      try {
        FailDeep(message);
      } catch (Exception ex) {
        return ex;
      }
      throw new InvalidOperationException("unreachable");
    }

    [Fact]
    public void CrashIssueNamesTheErrorAndWhereItHappened() {
      Exception error = Thrown(@"Could not open C:\Users\Jane Doe\AppData\Local\x.config");
      string url = IssueLink.CrashReport(Facts(), error, Jane);
      string decoded = Uri.UnescapeDataString(url);

      Assert.StartsWith(IssueLink.NewIssueUrl + "?template=bug_report.yml", url);
      Assert.Contains("title=Crash: InvalidOperationException in BugReportingTests.FailDeep", decoded);
      Assert.Contains("&version=0.12.0+04e4d78&", decoded);
      Assert.Contains("&what-happened=Open Hardware Monitor stopped working.", decoded);
      Assert.Contains("System.InvalidOperationException: Could not open %USERPROFILE%\\AppData", decoded);
      Assert.Contains("at OpenHardwareMonitor.Tests.BugReportingTests.FailDeep", decoded);
      Assert.DoesNotContain("Jane", decoded);
      Assert.DoesNotContain(":line ", decoded);
    }

    [Fact]
    public void CrashIssueStaysWithinTheAddressLimit() {
      Exception error = Thrown(new string('x', 20000) + " \u00e9\u00e8\u00ea " + new string('%', 3000));
      string url = IssueLink.CrashReport(Facts(), error, PrivacyFilter.None);
      Assert.True(url.Length <= IssueLink.MaxUrlLength, url.Length.ToString());
      string decoded = Uri.UnescapeDataString(url);
      Assert.Contains("&what-happened=", decoded);
      Assert.Contains("\u2026", decoded);
      Assert.Contains("&access=", decoded);
    }

    [Fact]
    public void ProblemIssuePrefillsTheHardware() {
      string url = IssueLink.ProblemReport(Facts(), "Intel Core i7-14700KF, NVIDIA GeForce RTX 3070");
      string decoded = Uri.UnescapeDataString(url);
      Assert.Contains("&hardware=Intel Core i7-14700KF, NVIDIA GeForce RTX 3070", decoded);
      Assert.DoesNotContain("what-happened", decoded);
      Assert.DoesNotContain("title=", decoded);
    }

    [Fact]
    public void ScrubsEmailAddressesAndAccountSids() {
      string text = PrivacyFilter.None.Scrub("x");
      Assert.Equal("x", text);
      string scrubbed = Jane.Scrub("Signed in as jane.doe@outlook.com, profile key " +
        "HKEY_USERS\\S-1-5-21-1004336348-1177238915-682003330-1001\\Software; service S-1-5-18.");
      Assert.Contains("Signed in as %EMAIL%,", scrubbed);
      Assert.Contains("HKEY_USERS\\%SID%\\Software", scrubbed);
      Assert.Contains("service S-1-5-18.", scrubbed);
    }

    [Fact]
    public void CrashReportsCarryTheApplicationState() {
      Func<string?>? previous = CrashContext.StateProvider;
      try {
        CrashContext.StateProvider = () => "Page:           Fans\nRecording:      running, 120 samples";
        string report = CrashReport.Format(Thrown("boom"), Facts(), Array.Empty<string>(),
          DateTimeOffset.Now, null, PrivacyFilter.None);
        Assert.Contains("State\n-----", report.Replace("\r\n", "\n"));
        Assert.Contains("Recording:      running, 120 samples", report);

        CrashContext.StateProvider = () => throw new NullReferenceException();
        report = CrashReport.Format(Thrown("boom"), Facts(), Array.Empty<string>(),
          DateTimeOffset.Now, null, PrivacyFilter.None);
        Assert.Contains("(The state could not be read: NullReferenceException.)", report);

        CrashContext.StateProvider = () => new string('s', 10000);
        Assert.True(CrashContext.Describe()!.Length < CrashContext.MaxLength + 20);
      } finally {
        CrashContext.StateProvider = previous;
      }
    }

    [Fact]
    public void NonFatalErrorsAreCountedAndNeverThrow() {
      int before = NonFatalErrors.Count;
      for (int i = 0; i < 5; i++)
        NonFatalErrors.Report("Test part", new InvalidOperationException("same failure"));
      Assert.Equal(before + 5, NonFatalErrors.Count);
      Assert.Contains("Test part", NonFatalErrors.Summary());
      NonFatalErrors.Report("Test part", null!);  // must not throw either
    }

    [Fact]
    public void FirstOwnFrameSkipsFrameworkCode() {
      Exception error;
      try {
        int.Parse("not a number", System.Globalization.CultureInfo.InvariantCulture);
        error = new Exception();
      } catch (FormatException ex) {
        error = ex;
      }
      Assert.Equal("BugReportingTests.FirstOwnFrameSkipsFrameworkCode", IssueLink.FirstOwnFrame(error));
      Assert.Null(IssueLink.FirstOwnFrame(new Exception("never thrown")));
    }
  }
}
