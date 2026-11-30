/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware.History;

namespace OpenHardwareMonitor.Hardware.Doctor {

  /// <summary>
  /// The PC doctor's history over the long sensor history (up to a year):
  /// crash correlation and the power supply and BIOS before/after checks
  /// then see readings from long before the last 24 hours.
  ///
  /// <para>Per signal: the 24-hour sensor history (30-second buckets, the
  /// finest there is) for the time it covers; before that, the long
  /// history's minute slices for the last 30 days and its quarter hours
  /// beyond. A signal whose sensor the long history does not record reads
  /// the 24-hour history only. Bindings (which sensor carries a signal) come
  /// from the 24-hour source, which reads the sensor tree.</para>
  ///
  /// <para>The analyses read several signals over the same window one after
  /// the other, so the last few windows are kept for the life of the source
  /// (one analysis): a window of up to two weeks (around a crash or an
  /// update) is read for every recorded signal in one pass over the files;
  /// a longer one (the power supply's months) per signal, so months of
  /// unrelated readings are never held. Thread-safe.</para>
  /// </summary>
  public sealed class LongHistorySensorSource : ISensorHistorySource {

    public static string HistoryName => Tr("the long sensor history");

    private readonly LongHistoryService history;
    private readonly ISensorHistorySource recent;
    private readonly DateTime nowUtc;
    private readonly DateTime minuteCutoff;
    private readonly object sync = new object();
    private readonly Dictionary<DoctorSignal, DateTime?> recentStart = new Dictionary<DoctorSignal, DateTime?>();
    private readonly Dictionary<DoctorSignal, bool> recorded = new Dictionary<DoctorSignal, bool>();
    private readonly List<CachedRange> cache = new List<CachedRange>();

    /// <summary>A window up to this long is read for every recorded signal at once (crashes, two weeks around an update); a longer one per signal.</summary>
    private static readonly TimeSpan SharedWindow = TimeSpan.FromDays(15);
    private const int CachedWindows = 6;

    /// <summary>Samples of one tier over one window, per signal.</summary>
    private sealed class CachedRange {
      public HistoryTier Tier;
      public DateTime From;
      public DateTime Until;
      public Dictionary<DoctorSignal, List<SignalSample>> Samples = new Dictionary<DoctorSignal, List<SignalSample>>();
    }

    private LongHistorySensorSource(LongHistoryService history, ISensorHistorySource recent, DateTime nowUtc) {
      this.history = history;
      this.recent = recent;
      this.nowUtc = nowUtc;
      int days = history.RetentionDays;
      Retention = TimeSpan.FromDays(days) > recent.Retention ? TimeSpan.FromDays(days) : recent.Retention;
      minuteCutoff = LongHistoryStore.TierCutoff(HistoryTier.Minute, nowUtc, days);
    }

    /// <summary>
    /// The long history over <paramref name="recent"/> when it is loaded and
    /// switched on; otherwise <paramref name="recent"/> itself (the 24-hour
    /// history), so a PC without the long history keeps working as before.
    /// </summary>
    public static ISensorHistorySource Wrap(LongHistoryService? history, ISensorHistorySource recent, DateTime? nowUtc = null) {
      if (recent == null)
        throw new ArgumentNullException(nameof(recent));
      if (history == null || !history.IsLoaded || !history.Enabled)
        return recent;
      return new LongHistorySensorSource(history, recent, nowUtc ?? DateTime.UtcNow);
    }

    public string Name => HistoryName;

    public TimeSpan Retention { get; }

    /// <summary>The 24-hour source underneath.</summary>
    public ISensorHistorySource Recent => recent;

    public SignalBinding? Binding(DoctorSignal signal) => recent.Binding(signal);

    /// <summary>Whether the long history records the sensor behind <paramref name="signal"/>.</summary>
    public bool IsRecorded(DoctorSignal signal) {
      lock (sync) {
        if (recorded.TryGetValue(signal, out bool known))
          return known;
        SignalBinding? binding = recent.Binding(signal);
        bool found = binding != null && binding.Identifier.Length > 0 && history.FindSeries(binding.Identifier) != null;
        recorded[signal] = found;
        return found;
      }
    }

    /// <summary>The first sample the 24-hour history holds for a signal, or null when it has none.</summary>
    private DateTime? RecentStart(DoctorSignal signal) {
      lock (sync) {
        if (recentStart.TryGetValue(signal, out DateTime? start))
          return start;
        IReadOnlyList<SignalSample> all = recent.Read(signal, nowUtc - recent.Retention - TimeSpan.FromHours(1),
          nowUtc + TimeSpan.FromHours(1));
        start = all.Count > 0 ? all[0].TimeUtc : (DateTime?)null;
        recentStart[signal] = start;
        return start;
      }
    }

    public TimeSpan SampleSpan(DoctorSignal signal, DateTime timeUtc) {
      DateTime? start = RecentStart(signal);
      if (start.HasValue && timeUtc >= start.Value)
        return recent.SampleSpan(signal, timeUtc);
      return timeUtc >= minuteCutoff ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(15);
    }

    public IReadOnlyList<SignalSample> Read(DoctorSignal signal, DateTime fromUtc, DateTime untilUtc) {
      if (untilUtc <= fromUtc)
        return Array.Empty<SignalSample>();
      DateTime? start = RecentStart(signal);
      DateTime longUntil = start.HasValue && start.Value < untilUtc ? start.Value : untilUtc;
      List<SignalSample> result = new List<SignalSample>();
      if (fromUtc < longUntil && IsRecorded(signal)) {
        DateTime split = minuteCutoff;
        if (fromUtc < split)
          Slice(signal, HistoryTier.Quarter, fromUtc, longUntil < split ? longUntil : split, result);
        if (longUntil > split)
          Slice(signal, HistoryTier.Minute, fromUtc > split ? fromUtc : split, longUntil, result);
      }
      if (start.HasValue && untilUtc > start.Value)
        result.AddRange(recent.Read(signal, fromUtc > start.Value ? fromUtc : start.Value, untilUtc));
      return result;
    }

    /// <summary>Adds the samples of one tier in [from, until) to <paramref name="into"/>, through the cache.</summary>
    private void Slice(DoctorSignal signal, HistoryTier tier, DateTime fromUtc, DateTime untilUtc, List<SignalSample> into) {
      if (untilUtc <= fromUtc)
        return;
      List<SignalSample>? list;
      lock (sync) {
        CachedRange? range = cache.Find(r => r.Tier == tier && r.From == fromUtc && r.Until == untilUtc);
        if (range == null) {
          range = new CachedRange { Tier = tier, From = fromUtc, Until = untilUtc };
          cache.Add(range);
          if (cache.Count > CachedWindows)
            cache.RemoveAt(0);
        }
        if (!range.Samples.TryGetValue(signal, out list)) {
          Load(range, untilUtc - fromUtc <= SharedWindow ? (DoctorSignal?)null : signal);
          range.Samples.TryGetValue(signal, out list);
        }
      }
      if (list != null)
        into.AddRange(list);
    }

    /// <summary>One signal (or, with null, every recorded signal) over a window, in one pass over the files.</summary>
    private void Load(CachedRange range, DoctorSignal? only) {
      HistoryTier tier = range.Tier;
      DateTime fromUtc = range.From, untilUtc = range.Until;
      Dictionary<int, DoctorSignal> wanted = new Dictionary<int, DoctorSignal>();
      foreach (DoctorSignal signal in only.HasValue ? new[] { only.Value } : (DoctorSignal[])Enum.GetValues(typeof(DoctorSignal))) {
        range.Samples[signal] = new List<SignalSample>();
        SignalBinding? binding = recent.Binding(signal);
        if (binding == null || binding.Identifier.Length == 0)
          continue;
        HistorySeriesInfo? info = history.FindSeries(binding.Identifier);
        if (info != null && !wanted.ContainsKey(info.Id))
          wanted[info.Id] = signal;
      }
      if (wanted.Count == 0)
        return;
      DateTime from = fromUtc;
      DateTime oldest = LongHistoryStore.TierCutoff(HistoryTier.Quarter, nowUtc, history.RetentionDays);
      if (from < oldest)
        from = oldest;
      if (from >= untilUtc)
        return;
      Dictionary<int, List<HistoryPoint>> points = new Dictionary<int, List<HistoryPoint>>();
      foreach (int id in wanted.Keys)
        points[id] = new List<HistoryPoint>();
      try {
        history.Store.Scan(tier, from, untilUtc, wanted.ContainsKey, (id, p) => points[id].Add(p));
      } catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException) {
        return;
      }
      foreach (KeyValuePair<int, List<HistoryPoint>> pair in points) {
        LongHistoryFormat.SortAndMerge(pair.Value);
        List<SignalSample> list = new List<SignalSample>(pair.Value.Count);
        foreach (HistoryPoint p in pair.Value) {
          if (!float.IsFinite(p.Average) || p.TimeUtc < fromUtc || p.TimeUtc >= untilUtc)
            continue;
          list.Add(new SignalSample(p.TimeUtc, p.Average, float.IsFinite(p.Maximum) ? p.Maximum : p.Average));
        }
        range.Samples[wanted[pair.Key]] = list;
      }
    }
  }
}
