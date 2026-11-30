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
