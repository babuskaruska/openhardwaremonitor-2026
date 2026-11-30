/*
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

  Tests of the dashboard's pure helpers (Resources/Web/view.js).
  Run: node --test tests/web/view.test.js  (MultiPcTests runs it too when
  Node is installed.)
*/

'use strict';

const test = require('node:test');
const assert = require('node:assert');
const path = require('node:path');
const View = require(path.join(__dirname, '..', '..', 'Resources', 'Web', 'view.js'));

const NOW = Date.parse('2026-11-30T12:00:00Z');
const base = () => ({ apiVersion: 1, kind: 'ohm-bench-summary' });

test('pairing codes: grouped, spaced, upper case, or a hand-made token', () => {
  const token = '0123456789abcdef0123456789abcdef';
  assert.strictEqual(View.codeToToken(token), token);
  assert.strictEqual(View.codeToToken('0123-4567-89ab-cdef-0123-4567-89ab-cdef'), token);
  assert.strictEqual(View.codeToToken(' 0123 4567 89AB CDEF 0123 4567 89AB CDEF '), token);
  assert.strictEqual(View.codeToToken('my_own-token-12345'), 'my_own-token-12345');
  for (const bad of ['', null, undefined, 'short', '0123456789abcdef0123456789abcdef<script>', 'a'.repeat(129), '"; alert(1)'])
    assert.strictEqual(View.codeToToken(bad), null, String(bad));
  assert.ok(View.isToken(token));
  assert.ok(!View.isToken(null));
  assert.ok(!View.isToken(42));
});

test('not a summary: null', () => {
  for (const data of [null, undefined, 42, 'x', [], {}, { kind: 'ohm-bench-summary' },
    { apiVersion: 2, kind: 'ohm-bench-summary' }, { apiVersion: '1', kind: 'ohm-bench-summary' },
    { apiVersion: 1, kind: 'other' }])
    assert.strictEqual(View.summaryView(data, NOW), null, JSON.stringify(data));
});

test('a full summary', () => {
  const view = View.summaryView({
    ...base(), machine: 'OFFICE',
    power: { watts: 182.4, source: 'Estimated' },
    energyToday: { kWh: 1.234, cost: 0.41, currency: 'EUR', symbol: '€' },
    healthVerdict: 'Watch',
    health: [{ name: 'Processor', verdict: 'Watch', summary: 'Runs warmer.' }, { name: 'Graphics card', verdict: 'Good' }],
    alerts: [{ time: '2026-11-30T11:48:00Z', severity: 'Warning', title: 'Hot drive', message: 'Reached 71 °C.' }]
  }, NOW);
  assert.strictEqual(view.machine, 'OFFICE');
  assert.strictEqual(view.power, (182).toLocaleString(undefined, { maximumFractionDigits: 0 }));
  assert.strictEqual(view.powerSource, 'Estimated from the parts');
  assert.strictEqual(view.energy, (1.23).toLocaleString(undefined, { minimumFractionDigits: 2 }));
  assert.ok(view.cost.endsWith(' so far'));
  assert.ok(view.cost.includes('0') && view.cost.includes('41'));
  assert.strictEqual(view.verdict, 'Watch');
  assert.strictEqual(view.verdictClass, 'warm');
  assert.deepStrictEqual(view.health.map((h) => [h.name, h.state, h.cls]),
    [['Processor', 'Watch', 'warm'], ['Graphics card', 'Good', 'good']]);
  assert.strictEqual(view.alerts[0].cls, 'warm');
  assert.strictEqual(view.alerts[0].when, '12 min ago');
});

test('hostile values become dashes, Unknown or short text', () => {
  const view = View.summaryView({
    ...base(),
    machine: 'Evil‮PC\u0000\n<img src=x onerror=alert(1)>' + 'x'.repeat(500),
    power: { watts: 'lots', source: '__proto__' },
    energyToday: { kWh: -1, cost: 5 },
    healthVerdict: '__proto__',
    health: [null, 5, 'x', { name: { toString: 'evil' }, verdict: 'constructor', summary: 7 }],
    alerts: [{ severity: 'Apocalyptic', title: 'a'.repeat(1000), message: ['x'], time: 'yesterday' }]
      .concat(Array(100).fill({ title: 't' }))
  }, NOW);
  assert.ok(!view.machine.includes('‮'));
  assert.ok(!view.machine.includes('\n'));
  assert.ok(Array.from(view.machine).length <= 48);
  assert.strictEqual(view.power, '—');
  assert.strictEqual(view.energy, '—');
  assert.strictEqual(view.cost, '');
  assert.strictEqual(view.verdict, 'Unknown');
  assert.strictEqual(view.verdictClass, '');
  assert.strictEqual(view.health.length, 1);
  assert.deepStrictEqual(view.health[0], { name: '', state: 'Unknown', cls: '', summary: '' });
  assert.strictEqual(view.alerts.length, 5);
  assert.strictEqual(view.alerts[0].cls, '');
  assert.strictEqual(Array.from(view.alerts[0].title).length, 96);
  assert.strictEqual(view.alerts[0].message, '');
  assert.strictEqual(view.alerts[0].when, '');
});

test('energy without a price, cooling health off, no alerts', () => {
  const view = View.summaryView({ ...base(), energyToday: { kWh: 12.5 }, healthVerdict: null, alerts: [] }, NOW);
  assert.strictEqual(view.cost, 'No price set');
  assert.strictEqual(view.energy, (12.5).toLocaleString(undefined, { minimumFractionDigits: 1 }));
  assert.strictEqual(view.verdict, 'Off');
  assert.strictEqual(view.power, '—');
  assert.strictEqual(view.powerSource, 'Turn on energy tracking on the PC');
  assert.deepStrictEqual(view.alerts, []);
});

test('an unknown currency code falls back to the symbol', () => {
  assert.ok(View.formatCost(1.5, 'eur', '€').startsWith('€'));
  assert.ok(View.formatCost(1.5, null, '<b>').startsWith('<b>'));   // text only; the page uses textContent
  assert.strictEqual(View.formatCost(1.5, null, 'abcdefgh').slice(0, 4), 'abc…');
});

test('times', () => {
  assert.strictEqual(View.ago('2026-11-30T12:00:20Z', NOW), 'just now');
  assert.strictEqual(View.ago('2026-11-30T09:00:00Z', NOW), '3 h ago');
  assert.strictEqual(View.ago('2026-11-30T13:00:00Z', NOW), 'just now');   // a clock ahead
  assert.strictEqual(View.ago(12345, NOW), '');
});

test('text keeps whole code points', () => {
  assert.strictEqual(View.text('\u{1F600}'.repeat(10), 5), '\u{1F600}'.repeat(4) + '…');
  assert.strictEqual(View.text('a​b⁦c', 10), 'a b c');
});

// ---- the language (i18n.json) ------------------------------------------------------------

const POLISH = {
  language: 'pl', culture: 'pl-PL', plural: 'pl',
  strings: {
    'Good': 'Dobrze',
    'Estimated from the parts': 'Oszacowane z części',
    '{0} min ago': '{0} min temu',
    '{0} so far': 'jak dotąd {0}',
    '{0} · hottest: {1}': '{0} · najgorętszy: {1}',
    '{0} sensors': { one: '{0} czujnik', few: '{0} czujniki', many: '{0} czujników', other: '{0} czujnika' },
    '{0} drives': { one: 'jeden dysk', other: '{0} dysku' }
  }
};

test('without a language, or with a broken one: English', () => {
  for (const doc of [undefined, null, 42, 'pl', [], { strings: 'x' }, { strings: { a: 5, b: [] } }]) {
    View.setStrings(doc);
    assert.strictEqual(View.t('Good'), 'Good');
    assert.strictEqual(View.tf('{0} so far', 'x'), 'x so far');
    assert.strictEqual(View.tn(1, '{0} sensor', '{0} sensors'), '1 sensor');
    assert.strictEqual(View.tn(5, '{0} sensor', '{0} sensors'), '5 sensors');
    assert.strictEqual(View.culture(), undefined);
    assert.strictEqual(View.language(), 'en');
  }
  // English from the server: no strings, no culture (the browser's own).
  View.setStrings({ language: 'en', culture: '', plural: 'en', strings: {} });
  assert.strictEqual(View.t('Good'), 'Good');
  assert.strictEqual(View.culture(), undefined);
});

test('t and tf: the translation, else the English text; placeholders filled', () => {
  View.setStrings(POLISH);
  assert.strictEqual(View.language(), 'pl');
  assert.strictEqual(View.culture(), 'pl-PL');
  assert.strictEqual(View.t('Good'), 'Dobrze');
  assert.strictEqual(View.t('Watch'), 'Watch');   // missing: English
  assert.strictEqual(View.t('__proto__'), '__proto__');
  assert.strictEqual(View.t('constructor'), 'constructor');
  assert.strictEqual(View.tf('{0} · hottest: {1}', 'A', 'B'), 'A · najgorętszy: B');
  assert.strictEqual(View.tf('Disconnected: {0}', 'x'), 'Disconnected: x');
  assert.strictEqual(View.tf('{0} and {1}', 'a'), 'a and {1}');   // a missing argument stays visible
  assert.strictEqual(View.tf('{{0}} {0}', '$&'), '{0} $&');     // braces escape; no replacement patterns
  View.setStrings(null);
});

test('tn: Polish one, few and many, with the culture\'s number format', () => {
  View.setStrings(POLISH);
  const sensors = (n) => View.tn(n, '{0} sensor', '{0} sensors');
  assert.strictEqual(sensors(1), '1 czujnik');
  for (const n of [2, 3, 4, 22, 24, 102]) assert.strictEqual(sensors(n), n + ' czujniki', String(n));
  for (const n of [0, 5, 11, 12, 13, 14, 21, 25, 112]) assert.strictEqual(sensors(n), n + ' czujników', String(n));
  assert.strictEqual(sensors(1234), (1234).toLocaleString('pl-PL') + ' czujniki');   // 34: few
  assert.strictEqual(sensors(12345), (12345).toLocaleString('pl-PL') + ' czujników');
  // Forms that are missing fall back to "other"; a form may leave out the number.
  assert.strictEqual(View.tn(1, '{0} drive', '{0} drives'), 'jeden dysk');
  assert.strictEqual(View.tn(3, '{0} drive', '{0} drives'), '3 dysku');
  // An untranslated counted text: the English forms.
  assert.strictEqual(View.tn(1, '{0} fan', '{0} fans'), '1 fan');
  assert.strictEqual(View.tn(2, '{0} fan', '{0} fans'), '2 fans');
  View.setStrings(null);
});

test('plural rules match Hardware/Localization/PluralRules.cs', () => {
  const pick = (rule, list) => list.map((n) => View.pluralCategory(rule, n));
  assert.deepStrictEqual(pick('en', [0, 1, 2, -1]), ['other', 'one', 'other', 'one']);
  assert.deepStrictEqual(pick('fr', [0, 1, 2]), ['one', 'one', 'other']);
  assert.deepStrictEqual(pick('ru', [1, 21, 11, 2, 22, 12, 5]), ['one', 'one', 'many', 'few', 'few', 'many', 'many']);
  assert.deepStrictEqual(pick('cs', [1, 2, 4, 5, 22]), ['one', 'few', 'few', 'other', 'other']);
  assert.deepStrictEqual(pick('ja', [1, 2]), ['other', 'other']);
  assert.deepStrictEqual(pick('xx', [1, 2]), ['one', 'other']);
  // An unknown rule in the document means English.
  View.setStrings({ ...POLISH, plural: 'klingon' });
  assert.strictEqual(View.tn(2, '{0} sensor', '{0} sensors'), '2 czujnika');   // "other" under the English rule
  View.setStrings(null);
});

test('the summary in another language', () => {
  View.setStrings(POLISH);
  const view = View.summaryView({
    ...base(), power: { watts: 1500, source: 'Estimated' },
    energyToday: { kWh: 1.5, cost: 0.4, currency: 'PLN' }, healthVerdict: 'Good',
    alerts: [{ time: '2026-11-30T11:48:00Z', severity: 'Warning', title: 'T', message: 'M' }]
  }, NOW);
  assert.strictEqual(view.powerSource, 'Oszacowane z części');
  assert.strictEqual(view.power, (1500).toLocaleString('pl-PL', { maximumFractionDigits: 0 }));
  assert.strictEqual(view.energy, (1.5).toLocaleString('pl-PL', { minimumFractionDigits: 2 }));
  assert.ok(view.cost.startsWith('jak dotąd '));
  assert.strictEqual(view.verdict, 'Dobrze');
  assert.strictEqual(view.verdictClass, 'good');
  assert.strictEqual(view.alerts[0].when, '12 min temu');
  View.setStrings(null);
});

test('a hostile culture is ignored', () => {
  for (const culture of ['not a culture!', 'x'.repeat(100), 5, {}]) {
    View.setStrings({ language: 'pl', culture, plural: 'pl', strings: {} });
    assert.strictEqual(View.culture(), undefined, String(culture));
  }
  View.setStrings({ language: '<script>', strings: {} });
  assert.strictEqual(View.language(), 'en');
  View.setStrings(null);
});
