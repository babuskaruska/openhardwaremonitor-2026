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

  The texts the page shows go through t, tf and tn (the language chosen
  in the app, from i18n.json; see setStrings).

  Loaded before app.js as window.OhmView; tests/web/view.test.mjs runs the
  same file under Node.
*/

'use strict';

(function (root) {
  const TOKEN_PATTERN = /^[A-Za-z0-9_-]{16,128}$/;

  const isNumber = (v) => typeof v === 'number' && Number.isFinite(v);
  const isObject = (v) => v !== null && typeof v === 'object' && !Array.isArray(v);

  // ---- language ---------------------------------------------------------------
  //
  // The page's texts in the language chosen in the app, from i18n.json:
  // {"language", "culture", "plural", "strings": {english: translation |
  // {one, few, many, other}}}. English is the key; a missing or broken
  // entry shows the English text. tools/i18n/i18n.py finds the keys in
  // the calls of t, tf and tn with literal texts and in the data-i18n
  // attributes of index.html (tn's key is its last, "other" text).

  const PLURAL_RULES = ['en', 'fr', 'pl', 'ru', 'cs', 'ja'];
  let strings = Object.create(null);
  let language = 'en';
  let culture;          // undefined: the browser's own
  let pluralRule = 'en';

  /** Uses an i18n.json document; anything that is not one means English. */
  function setStrings(doc) {
    strings = Object.create(null);
    language = 'en';
    culture = undefined;
    pluralRule = 'en';
    if (!isObject(doc)) return;
    if (typeof doc.language === 'string' && /^[A-Za-z]{2,3}(-[A-Za-z0-9]{1,8}){0,3}$/.test(doc.language))
      language = doc.language;
    if (typeof doc.culture === 'string' && doc.culture.length > 0 && doc.culture.length <= 35) {
      try {
        culture = Intl.getCanonicalLocales(doc.culture)[0];
      } catch { culture = undefined; }
    }
    if (typeof doc.plural === 'string' && PLURAL_RULES.includes(doc.plural)) pluralRule = doc.plural;
    if (isObject(doc.strings)) {
      for (const key of Object.keys(doc.strings)) {
        const value = doc.strings[key];
        if (typeof value === 'string' && value.length > 0) strings[key] = value;
        else if (isObject(value)) {
          const forms = Object.create(null);
          for (const name of ['zero', 'one', 'two', 'few', 'many', 'other'])
            if (typeof value[name] === 'string' && value[name].length > 0) forms[name] = value[name];
          strings[key] = forms;
        }
      }
    }
  }

  /** The culture for Intl and toLocale* calls (undefined: the browser's). */
  const getCulture = () => culture;
  /** The language code ("en" unless a document named another). */
  const getLanguage = () => language;

  /** The translation of an English text, or the text itself. */
  function t(english) {
    const value = strings[english];
    return typeof value === 'string' ? value : english;
  }

  /** Fills {0}, {1}... with the arguments ({{ and }} are braces). */
  function fill(format, args) {
    return String(format).replace(/\{\{|\}\}|\{(\d+)\}/g, (m, i) =>
      m === '{{' ? '{' : m === '}}' ? '}' : (i < args.length ? String(args[i]) : m));
  }

  /** A translated composite format, filled with the arguments. */
  function tf(format, ...args) {
    return fill(t(format), args);
  }

  /** The CLDR plural category of a whole number (as Hardware/Localization/PluralRules.cs). */
  function pluralCategory(rule, n) {
    const a = Math.abs(Math.trunc(n));
    const mod10 = a % 10, mod100 = a % 100;
    switch (rule) {
      case 'fr': return a <= 1 ? 'one' : 'other';
      case 'pl':
        if (a === 1) return 'one';
        return mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14) ? 'few' : 'many';
      case 'ru':
        if (mod10 === 1 && mod100 !== 11) return 'one';
        return mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14) ? 'few' : 'many';
      case 'cs':
        if (a === 1) return 'one';
        return a >= 2 && a <= 4 ? 'few' : 'other';
      case 'ja': return 'other';
      default: return a === 1 ? 'one' : 'other';
    }
  }

  /**
   * The form of a counted text for n; the key is the English "other" form.
   * {0} is n, formatted in the language's culture.
   */
  function tn(n, one, other) {
    const value = strings[other];
    let form;
    if (isObject(value)) form = value[pluralCategory(pluralRule, n)] || value.other;
    else if (typeof value === 'string') form = value;
    if (!form) form = n === 1 || n === -1 ? one : other;
    return fill(form, [Number(n).toLocaleString(culture)]);
  }

  // ---- the summary ------------------------------------------------------------

  const VERDICTS = { Good: 'good', Watch: 'warm', Worse: 'hot', Learning: '' };
  const verdictLabel = (v) => v === 'Good' ? t('Good') : v === 'Watch' ? t('Watch') :
    v === 'Worse' ? t('Worse') : v === 'Learning' ? t('Learning') : t('Unknown');
  const sourceLabel = (s) => s === 'Estimated' ? t('Estimated from the parts') :
    s === 'Calibrated' ? t('Calibrated to a wall meter') : s === 'MeasuredPsu' ? t('Measured by the power supply') : '';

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
    return value.toLocaleString(culture, { minimumFractionDigits: decimals, maximumFractionDigits: decimals });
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
        return value.toLocaleString(culture, { style: 'currency', currency: code });
      } catch { /* an unknown currency falls through */ }
    }
    return text(symbol, 4) + formatNumber(value, 2);
  }

  /** "just now", "12 min ago", "3 h ago", or "" for a time that cannot be read. */
  function ago(iso, now) {
    if (typeof iso !== 'string') return '';
    const time = Date.parse(iso);
    if (!Number.isFinite(time)) return '';
    const minutes = Math.max(0, Math.round((now - time) / 60000));
    if (minutes < 1) return t('just now');
    if (minutes < 60) return tf('{0} min ago', minutes.toLocaleString(culture));
    return tf('{0} h ago', Math.round(minutes / 60).toLocaleString(culture));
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
      ? data.healthVerdict : null;

    const health = (Array.isArray(data.health) ? data.health : []).filter(isObject).slice(0, 4).map((h) => {
      const v = typeof h.verdict === 'string' && Object.prototype.hasOwnProperty.call(VERDICTS, h.verdict)
        ? h.verdict : null;
      return { name: text(h.name, 64), state: verdictLabel(v), cls: v ? VERDICTS[v] : '', summary: text(h.summary, 160) };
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
      powerSource: power ? sourceLabel(power.source) : t('Turn on energy tracking on the PC'),
      energy: energy ? formatNumber(energy.kWh, energy.kWh < 10 ? 2 : 1) : '—',
      cost: hasCost ? tf('{0} so far', formatCost(energy.cost, energy.currency, energy.symbol))
        : (energy ? t('No price set') : ''),
      verdict: verdict ? verdictLabel(verdict) : (data.healthVerdict == null ? t('Off') : t('Unknown')),
      verdictClass: verdict ? VERDICTS[verdict] : '',
      health,
      alerts
    };
  }

  const api = {
    codeToToken, isToken, summaryView, formatCost, ago, text,
    setStrings, t, tf, tn, culture: getCulture, language: getLanguage, pluralCategory
  };
  if (typeof module === 'object' && module.exports) module.exports = api;
  else root.OhmView = api;
})(typeof window !== 'undefined' ? window : globalThis);
