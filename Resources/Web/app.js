/*
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

  Remote dashboard for Open Hardware Monitor: summary gauges with a short
  trend, the limits that currently hold the hardware back, and every sensor.

  Everything is written with textContent (sensor names are user-editable),
  the page runs under a strict Content-Security-Policy, and there are no
  third-party dependencies. Reads /api/v1/sensors (canonical units) and
  /api/v1/summary (power, energy today, cooling verdicts, recent alerts).

  On a phone it is an installable web app (manifest.webmanifest, sw.js):
  the access token from the pairing link is kept in this browser's
  storage and sent in a header, so the home-screen icon, which opens the
  page without the link's token, still works. The service worker caches
  only the page shell, never readings, and only exists in a secure
  context (localhost); over plain http on the LAN the page simply works
  online.

  The texts are English keys translated through View.t/tf/tn with the
  language chosen in the app (i18n.json, loaded first; English when it
  cannot be read). Static texts in index.html carry their English text in data-i18n
  (and data-i18n-title, -aria-label, -placeholder for attributes).
*/

'use strict';

(async () => {
  const byId = (id) => document.getElementById(id);
  const SVG = 'http://www.w3.org/2000/svg';
  const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;

  const storage = {
    get(key, fallback) {
      try {
        const value = window.localStorage.getItem(key);
        return value === null ? fallback : value;
      } catch { return fallback; }
    },
    set(key, value) {
      try { window.localStorage.setItem(key, value); } catch { /* private mode */ }
    },
    remove(key) {
      try { window.localStorage.removeItem(key); } catch { /* private mode */ }
    }
  };

  // ---- language -----------------------------------------------------------------

  const View = window.OhmView;
  const { t, tf, tn } = View;

  /** The texts in the app's language; never blocks the page for long, English on any failure. */
  async function loadLanguage() {
    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), 2500);
    try {
      const response = await fetch('i18n.json', { cache: 'no-cache', signal: controller.signal, credentials: 'omit' });
      View.setStrings(response.ok ? await response.json() : null);
    } catch {
      View.setStrings(null);
    } finally {
      clearTimeout(timeout);
    }
  }

  /** The static texts of index.html (data-i18n, data-i18n-title, -aria-label, -placeholder). */
  function applyStaticTexts() {
    document.documentElement.lang = View.language();
    for (const node of document.querySelectorAll('[data-i18n]'))
      node.textContent = t(node.dataset.i18n);
    const attributes = [['title', 'i18nTitle'], ['aria-label', 'i18nAriaLabel'], ['placeholder', 'i18nPlaceholder']];
    for (const [attribute, key] of attributes)
      for (const node of document.querySelectorAll('[data-i18n-' + attribute + ']'))
        node.setAttribute(attribute, t(node.dataset[key]));
  }

  await loadLanguage();
  applyStaticTexts();

  // ---- access token -----------------------------------------------------------
  const params = new URLSearchParams(window.location.search);
  let token = params.get('token');
  if (View.isToken(token)) {
    storage.set('ohm.token', token);
    // Out of the address bar, the history and screenshots; it is kept above.
    params.delete('token');
    const rest = params.toString();
    window.history.replaceState(null, '', window.location.pathname + (rest ? '?' + rest : '') + window.location.hash);
  } else {
    token = storage.get('ohm.token', null);
    if (!View.isToken(token)) token = null;
  }
  const withToken = (path) => token ? `${path}?token=${encodeURIComponent(token)}` : path;
  const authHeaders = () => token ? { Authorization: 'Bearer ' + token } : {};

  const TYPE_ORDER = ['Limit', 'Temperature', 'Load', 'Clock', 'Power', 'Voltage', 'Current',
    'Fan', 'Control', 'Level', 'Flow', 'Energy', 'SmallData', 'Data', 'Throughput', 'TimeSpan',
    'Frequency', 'Timing', 'Noise', 'Conductivity', 'Humidity', 'Factor'];
  const TYPE_LABEL = {
    Limit: t('Limits'), Temperature: t('Temperatures'), Load: t('Load'), Clock: t('Clocks'),
    Power: t('Power'), Voltage: t('Voltages'), Fan: t('Fans'), Control: t('Fan outputs'),
    Level: t('Levels'), Flow: t('Flow'), SmallData: t('Memory'), Data: t('Data'),
    Throughput: t('Throughput'), Factor: t('Counters'), Current: t('Currents'), Energy: t('Energy'),
    TimeSpan: t('Times'), Frequency: t('Frequencies'), Timing: t('Timings'), Noise: t('Noise'),
    Conductivity: t('Conductivity'), Humidity: t('Humidity')
  };
  const DECIMALS = {
    Temperature: 1, Load: 1, Clock: 0, Power: 1, Voltage: 3, Fan: 0, Control: 1,
    Level: 1, Flow: 0, SmallData: 0, Data: 1, Throughput: 1, Factor: 0, Current: 2,
    Energy: 0, Frequency: 0, Timing: 1, Noise: 1, Conductivity: 1, Humidity: 1
  };
  // Short badges of the hardware kinds (shown, so translatable; the gauges
  // sort by the untranslated kind).
  const KIND = {
    CPU: t('CPU'), GpuNvidia: t('GPU'), GpuAti: t('GPU'), RAM: t('RAM'), HDD: t('SSD'),
    Mainboard: t('MB'), SuperIO: t('I/O'), Heatmaster: t('FAN'), TBalancer: t('FAN'), GpuIntel: t('GPU'),
    Network: t('NET'), Battery: t('BAT'), Psu: t('PSU'), Cooler: t('AIO'), PowerMonitor: t('PWR'),
    EmbeddedController: t('EC')
  };
  const GAUGE_KIND = { CPU: KIND.CPU, GPU: KIND.GpuNvidia, RAM: KIND.RAM, SSD: KIND.HDD, MB: KIND.Mainboard, BAT: KIND.Battery };
  const isGpu = (type) => type === 'GpuNvidia' || type === 'GpuAti' || type === 'GpuIntel';

  /** Seconds as "45 s", "12 min" or "2h 05m". */
  function formatDuration(seconds) {
    if (seconds < 60) return formatNumber(seconds, 0) + ' s';
    const minutes = Math.floor(seconds / 60);
    if (minutes < 60) return minutes + ' min';
    const hours = Math.floor(minutes / 60);
    if (hours >= 100) return formatNumber(hours, 0) + ' h';
    return hours + 'h ' + String(minutes % 60).padStart(2, '0') + 'm';
  }
  const HISTORY_SECONDS = 300;

  const ui = {
    machine: byId('machine'), status: byId('status'), live: byId('live'),
    tier: byId('tier'), limits: byId('limits'), gauges: byId('gauges'),
    hardware: byId('hardware'), filter: byId('filter'), interval: byId('interval'),
    unit: byId('unit'), version: byId('version')
  };
  function refreshLinks() {
    byId('api-link').href = withToken('api/v1/sensors');
    byId('legacy-link').href = withToken('data.json');
    byId('diag-link').href = withToken('api/v1/diagnostics.md');
    byId('forget').hidden = !token;
    document.querySelector('.forget-sep').hidden = !token;
  }
  refreshLinks();

  let fahrenheit = storage.get('ohm.unit', 'C') === 'F';
  let intervalMs = Number(storage.get('ohm.interval', '1000')) || 1000;
  let filterText = '';
  let timer = 0;
  let lastData = null;

  const history = new Map();   // sensor id -> [{t, v}]
  const cards = new Map();     // hardware id -> card state
  const gauges = new Map();    // gauge key -> gauge state

  // ---- formatting -----------------------------------------------------------

  const toDisplay = (sensor, value) =>
    sensor.type === 'Temperature' && fahrenheit ? value * 1.8 + 32 : value;

  const unitOf = (sensor) =>
    sensor.type === 'Temperature' ? (fahrenheit ? '°F' : '°C') : sensor.unit;

  function formatNumber(value, decimals) {
    return value.toLocaleString(View.culture(), {
      minimumFractionDigits: decimals, maximumFractionDigits: decimals
    });
  }

  function format(sensor, value) {
    if (value === null || value === undefined) return '—';
    if (sensor.type === 'Limit') return value >= 0.5 ? t('Active') : t('No');
    if (sensor.type === 'Throughput' && value < 1)
      return formatNumber(value * 1024, 1) + ' KB/s';
    if (sensor.type === 'TimeSpan') return formatDuration(value);
    const unit = unitOf(sensor);
    const text = formatNumber(toDisplay(sensor, value), DECIMALS[sensor.type] ?? 2);
    return unit ? `${text} ${unit}` : text;
  }

  /** 0 normal, 1 warm, 2 hot — temperatures only; limits are their own colour. */
  function severity(sensor, value, hardwareType) {
    if (value === null || sensor.type !== 'Temperature') return 0;
    const [warm, hot] =
      hardwareType === 'HDD' ? [60, 70] :
      isGpu(hardwareType) ? [80, 87] :
      hardwareType === 'Cooler' ? [40, 45] :
      hardwareType === 'CPU' ? [85, 95] : [70, 85];
    return value >= hot ? 2 : value >= warm ? 1 : 0;
  }
  const severityClass = (level) => level === 2 ? 'hot' : level === 1 ? 'warm' : '';

  function el(tag, className, text) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined) node.textContent = text;
    return node;
  }

  // ---- number tweening -------------------------------------------------------

  const tweens = new Map();
  let tweenFrame = 0;

  function tweenText(node, target, decimals) {
    const from = Number(node.dataset.value);
    node.dataset.value = String(target);
    if (reducedMotion || !Number.isFinite(from) || Math.abs(from - target) < 1e-9) {
      node.textContent = formatNumber(target, decimals);
      tweens.delete(node);
      return;
    }
    tweens.set(node, { from, to: target, decimals, start: performance.now() });
    if (!tweenFrame) tweenFrame = requestAnimationFrame(stepTweens);
  }

  function stepTweens(now) {
    tweenFrame = 0;
    for (const [node, t] of tweens) {
      const p = Math.min(1, (now - t.start) / 650);
      const eased = 1 - Math.pow(1 - p, 3);
      node.textContent = formatNumber(t.from + (t.to - t.from) * eased, t.decimals);
      if (p >= 1) tweens.delete(node);
    }
    if (tweens.size) tweenFrame = requestAnimationFrame(stepTweens);
  }

  // ---- history ---------------------------------------------------------------

  function record(sensor, now) {
    if (sensor.value === null) return;
    let list = history.get(sensor.id);
    if (!list) history.set(sensor.id, list = []);
    list.push({ t: now, v: sensor.value });
    while (list.length && now - list[0].t > HISTORY_SECONDS * 1000) list.shift();
  }

  function drawSpark(canvas, sensor, level) {
    const list = sensor ? history.get(sensor.id) : null;
    const ratio = window.devicePixelRatio || 1;
    const width = canvas.clientWidth, height = canvas.clientHeight;
    if (!width || !height) return;
    if (canvas.width !== Math.round(width * ratio)) {
      canvas.width = Math.round(width * ratio);
      canvas.height = Math.round(height * ratio);
    }
    const g = canvas.getContext('2d');
    g.setTransform(ratio, 0, 0, ratio, 0, 0);
    g.clearRect(0, 0, width, height);
    if (!list || list.length < 2) return;

    const style = getComputedStyle(document.documentElement);
    const color = style.getPropertyValue(level === 2 ? '--hot' : level === 1 ? '--warm' : '--accent').trim();
    const now = list[list.length - 1].t;
    // Until five minutes are collected, the trend spans what there is (at least a minute).
    const span = Math.min(HISTORY_SECONDS * 1000, Math.max(60000, now - list[0].t));
    let min = Infinity, max = -Infinity;
    for (const p of list) { min = Math.min(min, p.v); max = Math.max(max, p.v); }
    if (max - min < 1) { const mid = (max + min) / 2; min = mid - 0.5; max = mid + 0.5; }
    const x = (t) => width - (now - t) / span * width;
    const y = (v) => height - 3 - (v - min) / (max - min) * (height - 6);

    g.beginPath();
    list.forEach((p, i) => i ? g.lineTo(x(p.t), y(p.v)) : g.moveTo(x(p.t), y(p.v)));
    const fill = g.createLinearGradient(0, 0, 0, height);
    fill.addColorStop(0, color + '40');
    fill.addColorStop(1, color + '00');
    g.lineTo(x(now), height); g.lineTo(x(list[0].t), height); g.closePath();
    g.fillStyle = fill; g.fill();

    g.beginPath();
    list.forEach((p, i) => i ? g.lineTo(x(p.t), y(p.v)) : g.moveTo(x(p.t), y(p.v)));
    g.strokeStyle = color; g.lineWidth = 1.6; g.lineJoin = 'round'; g.stroke();
    const last = list[list.length - 1];
    g.beginPath(); g.arc(x(last.t), y(last.v), 2.6, 0, Math.PI * 2); g.fillStyle = color; g.fill();
  }

  // ---- summary gauges ---------------------------------------------------------

  const find = (hw, type, name) => hw.sensors.find((s) => s.type === type && (!name || s.name === name));
  const finite = (s) => s && s.value !== null;

  function hottest(hw) {
    let best = null;
    for (const s of hw.sensors)
      if (s.type === 'Temperature' && s.value !== null && (!best || s.value > best.value)) best = s;
    return best;
  }

  /** What each summary gauge shows, built from whatever hardware is present. */
  function gaugeModels(data) {
    const models = [];
    for (const hw of data.hardware) {
      if (hw.type === 'CPU') {
        const load = find(hw, 'Load', 'CPU Total') || find(hw, 'Load');
        const temp = find(hw, 'Temperature', 'CPU Package') || hottest(hw);
        const clocks = hw.sensors.filter((s) => s.type === 'Clock' && /Core/.test(s.name) && s.value !== null);
        const fastest = clocks.reduce((a, b) => (!a || b.value > a.value ? b : a), null);
        const power = find(hw, 'Power', 'CPU Package');
        const vid = find(hw, 'Voltage', 'CPU Core VID (highest)');
        models.push({
          key: hw.id, kind: 'CPU', name: hw.name, hw,
          main: finite(temp) ? temp : load,
          ring: load, ringMax: 100, ringCaption: t('load'),
          facts: [
            [t('Load'), load], [t('Power'), power], [vid ? 'VID' : t('Fastest core'), vid || fastest]
          ],
          spark: finite(temp) ? temp : load,
          label: finite(temp) ? t('Package temperature') : t('Total load')
        });
      } else if (isGpu(hw.type)) {
        const temp = find(hw, 'Temperature', 'GPU Core') || hottest(hw);
        const load = find(hw, 'Load', 'GPU Core');
        const power = find(hw, 'Power', 'GPU Power');
        const limit = find(hw, 'Power', 'GPU Power Limit');
        models.push({
          key: hw.id, kind: 'GPU', name: hw.name, hw,
          main: temp, ring: power && limit ? power : load,
          ringMax: power && limit && limit.value ? limit.value : 100,
          ringCaption: power && limit ? t('of power limit') : t('load'),
          facts: [[t('Load'), load], [t('Power'), power], [t('Core clock'), find(hw, 'Clock', 'GPU Core')]],
          spark: finite(temp) ? temp : load,
          label: finite(temp) ? t('Core temperature') : t('Core load')
        });
        if (!finite(temp)) models[models.length - 1].main = load;
      } else if (hw.type === 'Battery') {
        const level = find(hw, 'Level', 'Charge Level');
        models.push({
          key: hw.id, kind: 'BAT', name: hw.name, hw, main: level, ring: level, ringMax: 100,
          ringCaption: t('charged'),
          facts: [[t('Discharge'), find(hw, 'Power', 'Discharge Rate')],
            [t('Time left'), find(hw, 'TimeSpan', 'Remaining Time')],
            [t('Wear'), find(hw, 'Level', 'Wear Level')]],
          spark: level, label: t('Charge')
        });
      } else if (hw.type === 'RAM') {
        const load = find(hw, 'Load', 'Memory') || find(hw, 'Load');
        models.push({
          key: hw.id, kind: 'RAM', name: hw.name, hw, main: load, ring: load, ringMax: 100,
          ringCaption: t('used'),
          facts: [[t('Used'), find(hw, 'Data', 'Used Memory')], [t('Available'), find(hw, 'Data', 'Available Memory')],
            [t('Virtual'), find(hw, 'Load', 'Virtual Memory')]],
          spark: load, label: t('In use')
        });
      }
    }
    const drives = data.hardware.filter((h) => h.type === 'HDD');
    if (drives.length) {
      let hot = null, hotHw = null;
      for (const d of drives) {
        const temp = hottest(d);
        if (temp && (!hot || temp.value > hot.value)) { hot = temp; hotHw = d; }
      }
      if (hot) {
        const used = find(hotHw, 'Load', 'Used Space');
        models.push({
          key: 'drives', kind: 'SSD',
          name: tf('{0} · hottest: {1}', tn(drives.length, '{0} drive', '{0} drives'), hotHw.name), hw: hotHw,
          main: hot, ring: used, ringMax: 100, ringCaption: t('full'),
          facts: drives.slice(0, 3).map((d) => [d.name.length > 18 ? d.name.slice(0, 17) + '…' : d.name, hottest(d)]),
          spark: hot, label: t('Hottest drive')
        });
      }
    }
    const io = data.hardware.find((h) => h.type === 'SuperIO');
    if (io) {
      const fans = io.sensors.filter((s) => s.type === 'Fan' && s.value);
      const vrm = io.sensors.find((s) => s.type === 'Temperature' && /VRM/i.test(s.name));
      models.push({
        key: io.id, kind: 'MB', name: (data.hardware.find((h) => h.type === 'Mainboard') || io).name, hw: io,
        main: vrm || hottest(io), ring: null, ringMax: 100,
        facts: fans.slice(0, 3).map((f) => [f.name, f]),
        spark: vrm || hottest(io), label: vrm ? t('VRM temperature') : t('Board temperature')
      });
    }
    const order = { CPU: 0, GPU: 1, RAM: 2, SSD: 3, MB: 4 };
    return models.filter((m) => m.main).sort((a, b) => order[a.kind] - order[b.kind]);
  }

  function ring() {
    const svg = document.createElementNS(SVG, 'svg');
    svg.setAttribute('viewBox', '0 0 80 80');
    svg.setAttribute('class', 'ring');
    svg.setAttribute('aria-hidden', 'true');
    for (const cls of ['track', 'value']) {
      const c = document.createElementNS(SVG, 'circle');
      c.setAttribute('cx', '40'); c.setAttribute('cy', '40'); c.setAttribute('r', '33');
      c.setAttribute('class', cls);
      svg.appendChild(c);
    }
    const circumference = 2 * Math.PI * 33;
    const value = svg.lastChild;
    const percent = document.createElementNS(SVG, 'text');
    percent.setAttribute('x', '40'); percent.setAttribute('y', '41'); percent.setAttribute('class', 'ring-value');
    const caption = document.createElementNS(SVG, 'text');
    caption.setAttribute('x', '40'); caption.setAttribute('y', '54'); caption.setAttribute('class', 'ring-caption');
    svg.append(percent, caption);
    value.setAttribute('stroke-dasharray', String(circumference));
    value.setAttribute('stroke-dashoffset', String(circumference));
    return { svg, value, circumference, percent, caption };
  }

  function createGauge(model, index) {
    const root = el('article', 'gauge');
    root.style.animationDelay = (index * 60) + 'ms';
    const head = el('div', 'head');
    const kind = el('span', 'kind', GAUGE_KIND[model.kind] || model.kind);
    const name = el('span', 'name', model.name);
    head.append(kind, name);
    const reading = el('div', 'reading');
    const big = el('span', 'big', '—');
    const unit = el('span', 'unit', '');
    reading.append(big, unit);
    const label = el('div', 'label', model.label);
    const r = ring();
    const facts = el('div', 'facts');
    const spark = el('canvas', 'spark');
    root.append(head, reading, r.svg, label, facts, spark);
    ui.gauges.appendChild(root);
    return { root, name, big, unit, label, ring: r, facts, spark, factNodes: [] };
  }

  function updateGauges(data) {
    const models = gaugeModels(data);
    const seen = new Set();
    models.forEach((model, index) => {
      seen.add(model.key);
      let g = gauges.get(model.key);
      if (!g) gauges.set(model.key, g = createGauge(model, index));
      const main = model.main;
      const level = severity(main, main.value, model.hw.type);
      g.root.classList.toggle('warm', level === 1);
      g.root.classList.toggle('hot', level === 2);
      g.name.textContent = model.name;
      g.label.textContent = model.label;
      if (main.value === null) {
        g.big.textContent = '—';
        g.big.dataset.value = '';
      } else {
        tweenText(g.big, toDisplay(main, main.value), main.type === 'Temperature' || main.type === 'Load' ? 0 : 1);
      }
      g.unit.textContent = unitOf(main);

      const share = model.ring && model.ring.value !== null
        ? Math.max(0, Math.min(1, model.ring.value / (model.ringMax || 100))) : 0;
      g.ring.svg.style.visibility = model.ring ? 'visible' : 'hidden';
      g.ring.value.setAttribute('stroke-dashoffset', String(g.ring.circumference * (1 - share)));
      g.ring.percent.textContent = model.ring && model.ring.value !== null
        ? share.toLocaleString(View.culture(), { style: 'percent', maximumFractionDigits: 0 }) : '';
      g.ring.caption.textContent = model.ringCaption || '';

      while (g.factNodes.length < model.facts.length) {
        const fact = el('div', 'fact');
        const value = el('b', '', '—');
        const caption = el('span', '', '');
        fact.append(value, caption);
        g.facts.appendChild(fact);
        g.factNodes.push({ value, caption });
      }
      model.facts.forEach(([caption, sensor], i) => {
        g.factNodes[i].caption.textContent = caption;
        g.factNodes[i].value.textContent = sensor ? format(sensor, sensor.value) : '—';
      });
      drawSpark(g.spark, model.spark, level);
    });
    for (const [key, g] of gauges) {
      if (!seen.has(key)) { g.root.remove(); gauges.delete(key); }
    }
  }

  // ---- limits ------------------------------------------------------------------

  function updateLimits(data) {
    const active = [];
    for (const hw of data.hardware)
      for (const s of hw.sensors)
        if (s.type === 'Limit' && s.value !== null && s.value >= 0.5) active.push([s, hw]);
    ui.limits.hidden = active.length === 0;
    const key = active.map(([s]) => s.id).join('|');
    if (ui.limits.dataset.key === key) return;
    ui.limits.dataset.key = key;
    ui.limits.replaceChildren(...active.map(([s, hw]) => {
      const chip = el('span', 'limit', s.name);
      chip.appendChild(el('span', 'who', KIND[hw.type] || hw.name));
      chip.title = tf('{0}: {1} is holding performance back right now.', hw.name, s.name);
      return chip;
    }));
  }

  // ---- all sensors --------------------------------------------------------------

  function createCard(hw, index) {
    const details = el('details', 'card' + (hw.parentId ? ' child' : ''));
    details.style.animationDelay = Math.min(index * 40, 400) + 'ms';
    details.open = storage.get('ohm.open.' + hw.id, hw.parentId ? '0' : '1') === '1';
    details.addEventListener('toggle', () => storage.set('ohm.open.' + hw.id, details.open ? '1' : '0'));
    const summary = el('summary');
    summary.append(el('span', 'card-kind', KIND[hw.type] || '•'), el('span', 'card-title', hw.name));
    const count = el('span', 'card-sub', '');
    summary.appendChild(count);
    details.appendChild(summary);
    ui.hardware.appendChild(details);
    return { details, count, groups: new Map(), rows: new Map() };
  }

  function group(card, type) {
    let g = card.groups.get(type);
    if (g) return g;
    const section = el('div', 'group');
    section.appendChild(el('h3', '', TYPE_LABEL[type] || type));
    const body = el('tbody');
    const table = el('table');
    table.appendChild(body);
    section.appendChild(table);
    // Keep groups in TYPE_ORDER.
    const order = (t) => { const i = TYPE_ORDER.indexOf(t); return i < 0 ? 99 : i; };
    const after = [...card.groups.entries()].filter(([t]) => order(t) > order(type))
      .sort((a, b) => order(a[0]) - order(b[0]))[0];
    card.details.insertBefore(section, after ? after[1].section : null);
    g = { section, body };
    card.groups.set(type, g);
    return g;
  }

  function createRow(sensor) {
    const row = el('tr');
    const name = el('td', 'n', sensor.name);
    const value = el('td', 'v', '—');
    const barCell = el('td', 'bar-cell');
    const meter = el('div', 'meter');
    const fill = el('i');
    meter.appendChild(fill);
    barCell.appendChild(meter);
    const minmax = el('td', 'mm', '');
    row.append(name, value, barCell, minmax);
    return { row, name, value, fill, minmax, text: '' };
  }

  /** A fill share for sensors that have a natural 0–100 scale. */
  function share(sensor) {
    if (sensor.value === null) return null;
    if (['Load', 'Control', 'Level'].includes(sensor.type)) return sensor.value / 100;
    if (sensor.type === 'Temperature') return sensor.value / 100;
    return null;
  }

  function updateCards(data) {
    const seen = new Set();
    data.hardware.forEach((hw, index) => {
      seen.add(hw.id);
      let card = cards.get(hw.id);
      if (!card) cards.set(hw.id, card = createCard(hw, index));
      card.count.textContent = tn(hw.sensors.length, '{0} sensor', '{0} sensors');
      const present = new Set();
      for (const sensor of hw.sensors) {
        present.add(sensor.id);
        let r = card.rows.get(sensor.id);
        if (!r) {
          r = createRow(sensor);
          r.type = sensor.type;
          group(card, sensor.type).body.appendChild(r.row);
          card.rows.set(sensor.id, r);
        }
        r.name.textContent = sensor.name;
        const text = format(sensor, sensor.value);
        if (text !== r.text) {
          if (r.text && !reducedMotion) {
            r.row.classList.remove('flash');
            void r.row.offsetWidth;   // restart the animation
            r.row.classList.add('flash');
          }
          r.value.textContent = r.text = text;
        }
        const level = severity(sensor, sensor.value, hw.type);
        r.value.className = 'v ' + (sensor.type === 'Limit' && sensor.value >= 0.5 ? 'active' : severityClass(level));
        const s = share(sensor);
        r.fill.parentElement.hidden = s === null;
        if (s !== null) {
          r.fill.style.width = (Math.max(0, Math.min(1, s)) * 100).toFixed(1) + '%';
          r.fill.className = severityClass(level);
        }
        r.minmax.textContent = sensor.type === 'Limit' || (sensor.min === null && sensor.max === null) ? ''
          : format(sensor, sensor.min) + ' – ' + format(sensor, sensor.max);
        r.search = (hw.name + ' ' + sensor.name + ' ' + (TYPE_LABEL[sensor.type] || '')).toLowerCase();
      }
      for (const [id, r] of card.rows) {
        if (!present.has(id)) { r.row.remove(); card.rows.delete(id); }
      }
    });
    for (const [id, card] of cards) {
      if (!seen.has(id)) { card.details.remove(); cards.delete(id); }
    }
    applyFilter();
  }

  function applyFilter() {
    const text = filterText.trim().toLowerCase();
    for (const card of cards.values()) {
      let any = false;
      for (const g of card.groups.values()) {
        let groupAny = false;
        for (const r of card.rows.values()) {
          if (!g.body.contains(r.row)) continue;
          const match = !text || r.search.includes(text);
          r.row.hidden = !match;
          groupAny ||= match;
        }
        g.section.hidden = !groupAny;
        any ||= groupAny;
      }
      card.details.hidden = !any;
      if (text && any) card.details.open = true;
    }
  }

  // ---- polling -----------------------------------------------------------------

  function setStatus(text, state) {
    ui.status.textContent = text;
    ui.live.className = 'live' + (state ? ' ' + state : '');
  }

  function render(data) {
    lastData = data;
    const now = Date.now();
    for (const hw of data.hardware) for (const s of hw.sensors) record(s, now);
    ui.machine.textContent = data.machine || 'OHM Bench';
    document.title = (data.machine ? data.machine + ' · ' : '') + 'OHM Bench';
    ui.version.textContent = 'OHM Bench ' + (data.version || '').split('+')[0];
    const deep = data.accessTier === 'Deep';
    ui.tier.hidden = deep || !data.accessNote;
    if (!ui.tier.hidden) ui.tier.textContent = data.accessNote;
    updateLimits(data);
    updateGauges(data);
    updateCards(data);
    setStatus(tf('Live · updated {0}', new Date().toLocaleTimeString(View.culture())), 'on');
  }

  async function poll() {
    clearTimeout(timer);
    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), Math.max(4000, intervalMs));
    try {
      const response = await fetch('api/v1/sensors', {
        cache: 'no-store', signal: controller.signal, headers: authHeaders(), credentials: 'omit'
      });
      if (response.status === 401) {
        showPairing(token ? t('The pairing code was not accepted. Type the code shown on the PC now.') : null);
        throw new Error(t('This PC needs its pairing code.'));
      }
      if (!response.ok)
        throw new Error(response.status === 403
          ? t('This PC does not allow connections from other devices.') : 'HTTP ' + response.status);
      showPairing(false);
      render(await response.json());
      pollSummary();
    } catch (error) {
      setStatus(error.name === 'AbortError' ? t('No answer from the computer') :
        !navigator.onLine ? t('Offline: readings need a connection to the PC') :
        tf('Disconnected: {0}', error.message), 'error');
    } finally {
      clearTimeout(timeout);
      // Hidden tabs poll slowly; the browser throttles them anyway.
      timer = setTimeout(poll, document.hidden ? Math.max(intervalMs, 10000) : intervalMs);
    }
  }

  // ---- pairing ------------------------------------------------------------------

  const pair = {
    root: byId('pair'), code: byId('pair-code'), save: byId('pair-save'),
    text: byId('pair').querySelector('p')
  };
  const pairDefault = pair.text.textContent;

  /** Shows the pairing box with a message (null for the usual one), or hides it (false). */
  function showPairing(message) {
    if (message === false) { pair.root.hidden = true; return; }
    pair.text.textContent = message || pairDefault;
    if (pair.root.hidden) {
      pair.root.hidden = false;
      pair.code.focus({ preventScroll: true });
    }
  }

  function savePairing() {
    const value = View.codeToToken(pair.code.value);
    if (!value) {
      pair.text.textContent = t('That is not a pairing code. It has 32 letters and digits, shown in groups of four.');
      return;
    }
    token = value;
    storage.set('ohm.token', token);
    pair.code.value = '';
    refreshLinks();
    poll();
  }
  pair.save.addEventListener('click', savePairing);
  pair.code.addEventListener('keydown', (e) => { if (e.key === 'Enter') savePairing(); });
  byId('forget').addEventListener('click', () => {
    storage.remove('ohm.token');
    token = null;
    refreshLinks();
    poll();
  });

  // ---- power, energy, health and alerts (api/v1/summary) -------------------------

  const pulse = {
    root: byId('pulse'), power: byId('power'), powerSource: byId('power-source'),
    energy: byId('energy'), cost: byId('cost'), verdict: byId('verdict'),
    health: byId('health'), alerts: byId('alerts')
  };
  let lastSummary = 0;

  async function pollSummary() {
    // Every five seconds at most, whatever the sensor interval.
    const now = Date.now();
    if (now - lastSummary < 4500) return;
    lastSummary = now;
    try {
      const response = await fetch('api/v1/summary', {
        cache: 'no-store', headers: authHeaders(), credentials: 'omit'
      });
      if (!response.ok) { pulse.root.hidden = true; return; }
      const view = View.summaryView(await response.json(), Date.now());
      if (!view) { pulse.root.hidden = true; return; }
      renderSummary(view);
    } catch {
      // The sensor poll reports connection problems.
    }
  }

  function renderSummary(view) {
    pulse.root.hidden = false;
    pulse.power.textContent = view.power;
    pulse.powerSource.textContent = view.powerSource;
    pulse.energy.textContent = view.energy;
    pulse.cost.textContent = view.cost;
    pulse.verdict.textContent = view.verdict;
    pulse.verdict.className = 'verdict ' + view.verdictClass;
    pulse.health.replaceChildren(...view.health.map((h) => {
      const item = el('li');
      item.append(el('span', 'dot ' + h.cls), el('span', 'name', h.name), el('span', 'state', h.state));
      item.title = h.summary;
      return item;
    }));
    if (!view.alerts.length) {
      pulse.alerts.replaceChildren(el('li', 'none', t('None. Alerts raised on the PC show here.')));
    } else {
      pulse.alerts.replaceChildren(...view.alerts.map((a) => {
        const item = el('li', a.cls);
        const head = el('div', 'head');
        head.append(el('span', 'dot'), el('b', '', a.title), el('span', 'when', a.when));
        item.append(head, el('p', '', a.message));
        return item;
      }));
    }
  }

  // ---- theme ------------------------------------------------------------------------

  const THEMES = ['auto', 'dark', 'light'];
  let themeChoice = THEMES.includes(storage.get('ohm.theme', 'auto')) ? storage.get('ohm.theme', 'auto') : 'auto';
  const themeButton = byId('theme');
  const themeColor = document.querySelector('meta[name="theme-color"]');

  function applyTheme() {
    if (themeChoice === 'auto') document.documentElement.removeAttribute('data-theme');
    else document.documentElement.setAttribute('data-theme', themeChoice);
    themeButton.textContent = themeChoice === 'auto' ? t('Auto') : themeChoice === 'dark' ? t('Dark') : t('Light');
    themeColor.setAttribute('content',
      getComputedStyle(document.documentElement).getPropertyValue('--ground').trim() || '#0e0f11');
    if (lastData) updateGauges(lastData);   // the trend colours
  }
  themeButton.addEventListener('click', () => {
    themeChoice = THEMES[(THEMES.indexOf(themeChoice) + 1) % THEMES.length];
    storage.set('ohm.theme', themeChoice);
    applyTheme();
  });
  window.matchMedia('(prefers-color-scheme: light)').addEventListener('change', applyTheme);
  applyTheme();

  // ---- installing -------------------------------------------------------------------

  // Browsers allow a service worker only in a secure context, which on the
  // LAN means localhost; elsewhere the page works online only.
  if ('serviceWorker' in navigator && window.isSecureContext) {
    navigator.serviceWorker.register('sw.js', { scope: './' }).catch(() => { /* optional */ });
  }
  let installPrompt = null;
  const installButton = byId('install');
  window.addEventListener('beforeinstallprompt', (e) => {
    e.preventDefault();
    installPrompt = e;
    installButton.hidden = false;
  });
  installButton.addEventListener('click', async () => {
    if (!installPrompt) return;
    installPrompt.prompt();
    try { await installPrompt.userChoice; } catch { /* dismissed */ }
    installPrompt = null;
    installButton.hidden = true;
  });
  window.addEventListener('appinstalled', () => { installButton.hidden = true; });

  // ---- controls ----------------------------------------------------------------

  function refreshControls() {
    ui.unit.textContent = fahrenheit ? '°F' : '°C';
    for (const button of ui.interval.querySelectorAll('button'))
      button.setAttribute('aria-pressed', String(Number(button.dataset.ms) === intervalMs));
  }

  ui.unit.addEventListener('click', () => {
    fahrenheit = !fahrenheit;
    storage.set('ohm.unit', fahrenheit ? 'F' : 'C');
    refreshControls();
    for (const g of gauges.values()) delete g.big.dataset.value;
    if (lastData) render(lastData);
  });
  ui.interval.addEventListener('click', (e) => {
    const ms = Number(e.target?.dataset?.ms);
    if (!ms) return;
    intervalMs = ms;
    storage.set('ohm.interval', String(ms));
    refreshControls();
    poll();
  });
  ui.filter.addEventListener('input', () => { filterText = ui.filter.value; applyFilter(); });
  document.addEventListener('visibilitychange', () => { if (!document.hidden) poll(); });
  window.addEventListener('resize', () => { if (lastData) updateGauges(lastData); });

  refreshControls();
  poll();
})();
