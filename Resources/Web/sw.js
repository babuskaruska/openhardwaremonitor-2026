/*
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

  The dashboard's service worker. It keeps the page shell (HTML, script,
  styles, icons) so an installed app opens without a connection and then
  says that the PC cannot be reached. It never stores readings: requests
  outside the shell, the JSON API among them, are not touched at all and
  go to the network as usual.

  The shell is fetched from the network first, so an update of OHM Bench
  shows at once; the copy is used only when the network fails. Cache keys
  are paths without the query, so the access token that may be in the
  address is never part of what is stored. The page's texts (i18n.json,
  which change with the app's language) are part of the shell the same
  way: always asked from the network, the copy only offline.

  Browsers run service workers only in a secure context; on the LAN over
  plain http this file is never used (see app.js).
*/

'use strict';

const CACHE = 'ohm-bench-shell-v2';
const SHELL = ['./', 'index.html', 'view.js', 'app.js', 'app.css', 'manifest.webmanifest', 'i18n.json',
  'images/mark.png', 'images/icon-192.png', 'images/icon-512.png'];
const SHELL_PATHS = new Set(SHELL.map((path) => new URL(path, self.registration.scope).pathname));

self.addEventListener('install', (event) => {
  event.waitUntil(caches.open(CACHE)
    .then((cache) => cache.addAll(SHELL.map((path) => new Request(path, { cache: 'no-cache', credentials: 'omit' }))))
    .then(() => self.skipWaiting()));
});

self.addEventListener('activate', (event) => {
  event.waitUntil(caches.keys()
    .then((keys) => Promise.all(keys.filter((key) => key !== CACHE).map((key) => caches.delete(key))))
    .then(() => self.clients.claim()));
});

self.addEventListener('fetch', (event) => {
  const request = event.request;
  if (request.method !== 'GET') return;
  const url = new URL(request.url);
  if (url.origin !== self.location.origin || !SHELL_PATHS.has(url.pathname)) return;

  const key = url.origin + url.pathname;
  event.respondWith(fetch(request, { cache: 'no-cache' })
    .then((response) => {
      if (response.ok && response.type === 'basic') {
        const copy = response.clone();
        event.waitUntil(caches.open(CACHE).then((cache) => cache.put(key, copy)));
      }
      return response;
    })
    .catch(() => caches.match(key).then((hit) => hit || Response.error())));
});
