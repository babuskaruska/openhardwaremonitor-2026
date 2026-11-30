/*
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

  Pure helpers of the dashboard, without the page: reading the pairing
  code and turning /api/v1/summary into the texts the page shows. The
  answer is checked as if it came from anywhere: wrong types become
  dashes, strings are shortened, enumerations outside the known values are
  "Unknown". The page puts every text in with textContent.

  Loaded before app.js as window.OhmView; tests/web/view.test.mjs runs the
  same file under Node.
*/

'use strict';

(function (root) {
  const TOKEN_PATTERN = /^[A-Za-z0-9_-]{16,128}$/;

  const VERDICTS = {
    Good: ['Good', 'good'], Watch: ['Watch', 'warm'], Worse: ['Worse', 'hot'], Learning: ['Learning', '']
  };
  const SOURCES = {
    Estimated: 'Estimated from the parts', Calibrated: 'Calibrated to a wall meter',
    MeasuredPsu: 'Measured by the power supply'
  };

  const isNumber = (v) => typeof v === 'number' && Number.isFinite(v);
  const isObject = (v) => v !== null && typeof v === 'object' && !Array.isArray(v);

  /** A string shortened to max characters (whole code points), else "". */
  function text(value, max) {
    if (typeof value !== 'string') return '';
    // Control and format characters (bidirectional overrides among them) out.
    const clean = value.replace(/[\u0000-\u001f\u007f-\u009f​-‏‪-‮⁦-⁩﻿]/g, ' ')
      .replace(/\s+/g, ' ').trim();
    const chars = Array.from(clean);
    return chars.length > max ? chars.slice(0, max - 1).join('').trimEnd() + '…' : clean;
  }

  function formatNumber(value, decimals) {
    return value.toLocaleString(undefined, { minimumFractionDigits: decimals, maximumFractionDigits: decimals });
  }

  /** The pairing code as typed: grouped "0123-4567-…" or the bare token; null if neither. */
  function codeToToken(input) {
    const trimmed = String(input == null ? '' : input).trim();
    const bare = trimmed.replace(/[\s-]/g, '');
    if (/^[0-9a-fA-F]{32}$/.test(bare)) return bare.toLowerCase();
    const plain = trimmed.replace(/\s/g, '');
    return TOKEN_PATTERN.test(plain) ? plain : null;
  }

  function isToken(value) {
    return typeof value === 'string' && TOKEN_PATTERN.test(value);
  }

  function formatCost(value, code, symbol) {
    if (typeof code === 'string' && /^[A-Z]{3}$/.test(code)) {
      try {
        return value.toLocaleString(undefined, { style: 'currency', currency: code });
      } catch { /* an unknown currency falls through */ }
    }
    return text(symbol, 4) + formatNumber(value, 2);
  }

  /** "just now", "12 min ago", "3 h ago", or "" for a time that cannot be read. */
  function ago(iso, now) {
    if (typeof iso !== 'string') return '';
    const t = Date.parse(iso);
    if (!Number.isFinite(t)) return '';
    const minutes = Math.max(0, Math.round((now - t) / 60000));
    if (minutes < 1) return 'just now';
    if (minutes < 60) return minutes + ' min ago';
    return Math.round(minutes / 60) + ' h ago';
  }

  /**
   * What the page shows for a summary, or null when the answer is not one.
   * Every field is a plain string (or a list of plain strings).
   */
  function summaryView(data, now) {
    if (!isObject(data) || data.kind !== 'ohm-bench-summary' || data.apiVersion !== 1) return null;

    const power = isObject(data.power) && isNumber(data.power.watts) && data.power.watts >= 0 &&
      data.power.watts <= 10000 ? data.power : null;
    const energy = isObject(data.energyToday) && isNumber(data.energyToday.kWh) && data.energyToday.kWh >= 0 &&
      data.energyToday.kWh <= 1000 ? data.energyToday : null;
    const hasCost = energy && isNumber(energy.cost) && energy.cost >= 0 && energy.cost <= 1e6;
    const verdict = typeof data.healthVerdict === 'string' && Object.prototype.hasOwnProperty.call(VERDICTS, data.healthVerdict)
      ? VERDICTS[data.healthVerdict] : null;

    const health = (Array.isArray(data.health) ? data.health : []).filter(isObject).slice(0, 4).map((h) => {
      const v = typeof h.verdict === 'string' && Object.prototype.hasOwnProperty.call(VERDICTS, h.verdict)
        ? VERDICTS[h.verdict] : null;
      return { name: text(h.name, 64), state: v ? v[0] : 'Unknown', cls: v ? v[1] : '', summary: text(h.summary, 160) };
    });

    const alerts = (Array.isArray(data.alerts) ? data.alerts : []).filter(isObject).slice(0, 5).map((a) => ({
      cls: a.severity === 'Critical' ? 'hot' : a.severity === 'Warning' ? 'warm' : '',
      title: text(a.title, 96),
      message: text(a.message, 200),
      when: ago(a.time, now)
    }));

    return {
      machine: text(data.machine, 48),
      power: power ? formatNumber(power.watts, 0) : '—',
      powerSource: power ? (Object.prototype.hasOwnProperty.call(SOURCES, power.source) ? SOURCES[power.source] : '')
        : 'Turn on energy tracking on the PC',
      energy: energy ? formatNumber(energy.kWh, energy.kWh < 10 ? 2 : 1) : '—',
      cost: hasCost ? formatCost(energy.cost, energy.currency, energy.symbol) + ' so far'
        : (energy ? 'No price set' : ''),
      verdict: verdict ? verdict[0] : (data.healthVerdict == null ? 'Off' : 'Unknown'),
      verdictClass: verdict ? verdict[1] : '',
      health,
      alerts
    };
  }

  const api = { codeToToken, isToken, summaryView, formatCost, ago, text };
  if (typeof module === 'object' && module.exports) module.exports = api;
  else root.OhmView = api;
})(typeof window !== 'undefined' ? window : globalThis);
