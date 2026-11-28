/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Text;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>
  /// Addresses of prefilled GitHub issues. The query parameter names are the
  /// field ids in .github/ISSUE_TEMPLATE/bug_report.yml; GitHub fills a form
  /// field whose id matches a parameter. Only short software facts go into
  /// the address. The diagnostics report is attached by the user.
  /// </summary>
  public static class IssueLink {

    public const string NewIssueUrl = "https://github.com/" + UpdateChecker.Repository +
      "/issues/new";
    public const string BugReportTemplate = "bug_report.yml";

    public const string VersionField = "version";
    public const string WindowsField = "windows";
    public const string AccessField = "access";
    public const string HardwareField = "hardware";
    public const string WhatHappenedField = "what-happened";

    /// <summary>
    /// Browsers and GitHub cope with addresses well beyond this, but some
    /// mail and chat clients and older proxies cut longer ones; GitHub answers
    /// "414 URI too long" somewhere above 8 KB. Long fields are shortened
    /// until the whole address fits.
    /// </summary>
    public const int MaxUrlLength = 6000;

    /// <summary>The longest text put into a multi-line field.</summary>
    internal const int MaxTextLength = 3000;

    internal const int MaxValueLength = 80;
    private const int ShortCommitLength = 7;

    public static string BugReport(EnvironmentFacts facts) {
      if (facts == null)
        throw new ArgumentNullException(nameof(facts));
      return BugReport(facts.ApplicationVersion, facts.Windows, facts.DescribeAccess());
    }

    public static string BugReport(string? version, string? windows, string? access) {
      StringBuilder url = new StringBuilder(NewIssueUrl)
        .Append("?template=").Append(BugReportTemplate);
      Append(url, VersionField, ShortenVersion(version));
      Append(url, WindowsField, windows);
      Append(url, AccessField, access);
      return url.ToString();
    }

    /// <summary>"0.10.0-dev+852d066c…" becomes "0.10.0-dev+852d066".</summary>
    internal static string ShortenVersion(string? version) {
      if (string.IsNullOrEmpty(version))
        return "";
      int plus = version.IndexOf('+');
      if (plus < 0 || version.Length - plus - 1 <= ShortCommitLength)
        return version;
      return version.Substring(0, plus + 1 + ShortCommitLength);
    }

    /// <summary>
    /// A bug report about a crash: the facts above, a title naming the error
    /// and where it happened, and the first lines of the stack trace in
    /// "What happened?". Paths and names are scrubbed. The full crash report
    /// is attached by the user.
    /// </summary>
    public static string CrashReport(EnvironmentFacts facts, Exception exception,
      PrivacyFilter? filter = null) {
      if (facts == null)
        throw new ArgumentNullException(nameof(facts));
      if (exception == null)
        throw new ArgumentNullException(nameof(exception));
      filter ??= PrivacyFilter.Current;
      Exception root = exception;
      while (root is AggregateException aggregate && aggregate.InnerExceptions.Count == 1)
        root = aggregate.InnerExceptions[0];
      string? frame = FirstOwnFrame(root);
      string title = "Crash: " + root.GetType().Name + (frame != null ? " in " + frame : "");
      StringBuilder text = new StringBuilder();
      text.Append("Open Hardware Monitor stopped working.\n\n```\n");
      text.Append(root.GetType().FullName).Append(": ").Append(root.Message).Append('\n');
      foreach (string line in StackLines(root, 12))
        text.Append(line).Append('\n');
      text.Append("```\n\n(The crash report file is attached below.)");
      return Build(facts.ApplicationVersion, facts.Windows, facts.DescribeAccess(), null,
        filter.Scrub(title), filter.Scrub(text.ToString()));
    }

    /// <summary>"Report a problem": the facts and the hardware, leaving the description to the user.</summary>
    public static string ProblemReport(EnvironmentFacts facts, string? hardware) {
      if (facts == null)
        throw new ArgumentNullException(nameof(facts));
      return Build(facts.ApplicationVersion, facts.Windows, facts.DescribeAccess(), hardware,
        null, null);
    }

    /// <summary>Puts the fields together and shortens the long ones until the address fits.</summary>
    internal static string Build(string? version, string? windows, string? access,
      string? hardware, string? title, string? whatHappened) {
      string? text = Truncate(whatHappened, MaxTextLength);
      while (true) {
        StringBuilder url = new StringBuilder(NewIssueUrl)
          .Append("?template=").Append(BugReportTemplate);
        AppendLong(url, "title", Truncate(title, 120));
        Append(url, VersionField, ShortenVersion(version));
        Append(url, WindowsField, windows);
        Append(url, AccessField, access);
        AppendLong(url, HardwareField, Truncate(hardware, 300));
        AppendLong(url, WhatHappenedField, text);
        if (url.Length <= MaxUrlLength || string.IsNullOrEmpty(text))
          return url.ToString();
        // Escaping can triple a character; cut by what is over, at least a tenth.
        int over = url.Length - MaxUrlLength;
        int keep = Math.Min(text.Length - Math.Max(over / 3, text.Length / 10), text.Length - 1);
        text = keep > 40 ? Truncate(text, keep) : null;
      }
    }

    private static string? Truncate(string? text, int maxLength) {
      if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
        return text;
      return text.Substring(0, Math.Max(0, maxLength - 1)).TrimEnd() + "\u2026";
    }

    /// <summary>Multi-line text: control characters other than line breaks become spaces.</summary>
    private static void AppendLong(StringBuilder url, string field, string? value) {
      if (string.IsNullOrWhiteSpace(value))
        return;
      StringBuilder clean = new StringBuilder(value.Length);
      foreach (char c in value)
        clean.Append(c == '\n' || !char.IsControl(c) ? c : ' ');
      url.Append('&').Append(field).Append('=')
        .Append(Uri.EscapeDataString(clean.ToString().Trim()));
    }

    /// <summary>The innermost-first frame in this application's code, as "Type.Method".</summary>
    internal static string? FirstOwnFrame(Exception exception) {
      foreach (string line in StackLines(exception, 40)) {
        string trimmed = line.Trim();
        if (!trimmed.StartsWith("at OpenHardwareMonitor.", StringComparison.Ordinal))
          continue;
        string member = trimmed.Substring(3);
        int paren = member.IndexOf('(');
        if (paren > 0)
          member = member.Substring(0, paren);
        string[] parts = member.Split('.');
        return parts.Length >= 2 ? parts[parts.Length - 2] + "." + parts[parts.Length - 1] : member;
      }
      return null;
    }

    private static System.Collections.Generic.IEnumerable<string> StackLines(Exception exception,
      int max) {
      string? trace;
      try {
        trace = exception.StackTrace;
      } catch (Exception) {
        trace = null;
      }
      if (string.IsNullOrEmpty(trace))
        yield break;
      int count = 0;
      foreach (string raw in trace.Split('\n')) {
        string line = raw.TrimEnd('\r');
        // " in C:\path\file.cs:line 12" adds nothing for a release build and leaks paths.
        int at = line.IndexOf(" in ", StringComparison.Ordinal);
        if (at > 0 && line.IndexOf(":line ", at, StringComparison.Ordinal) > 0)
          line = line.Substring(0, at);
        if (line.Trim().Length == 0)
          continue;
        yield return line;
        if (++count >= max)
          yield break;
      }
    }

    private static void Append(StringBuilder url, string field, string? value) {
      if (string.IsNullOrWhiteSpace(value) ||
        string.Equals(value, EnvironmentFacts.Unknown, StringComparison.Ordinal))
        return;
      StringBuilder clean = new StringBuilder();
      foreach (char c in value.Trim()) {
        if (clean.Length >= MaxValueLength)
          break;
        clean.Append(char.IsControl(c) ? ' ' : c);
      }
      url.Append('&').Append(field).Append('=')
        .Append(Uri.EscapeDataString(clean.ToString().Trim()));
    }
  }
}
