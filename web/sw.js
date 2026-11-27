const CACHE_NAME = 'printaway-kiosk-shell-v13';
const STATIC_SHELL_ASSETS = [
  '/',
  '/index.html',
  '/assets/pa-chunked-upload.js?v=2',
  '/manifest.json?v=4',
  '/assets/icon-maskable-512.png?v=5',
  '/assets/icon-maskable-192.png?v=5',
  '/assets/icon-512.png?v=5',
  '/assets/icon-192.png?v=5',
  '/assets/favicon.svg?v=5',
  '/assets/logo.png',
  '/apple-touch-icon.png?v=5',
  '/favicon-96x96.png?v=5',
  '/favicon-48x48.png?v=5'
];

// IndexedDB Helper for PWA Web Share Target
const SHARE_DB_NAME = 'svindo_share_target_db';
const SHARE_STORE_NAME = 'shared_files_store';
const SHARE_DB_VERSION = 1;

function saveFilesToIndexedDB(sessionId, files) {
  return new Promise((resolve, reject) => {
    const request = indexedDB.open(SHARE_DB_NAME, SHARE_DB_VERSION);
    request.onupgradeneeded = (event) => {
      const db = event.target.result;
      if (!db.objectStoreNames.contains(SHARE_STORE_NAME)) {
        db.createObjectStore(SHARE_STORE_NAME, { keyPath: 'id' });
      }
    };
    request.onsuccess = () => {
      const db = request.result;
      const tx = db.transaction(SHARE_STORE_NAME, 'readwrite');
      const store = tx.objectStore(SHARE_STORE_NAME);
      const now = Date.now();
      // Shared files pool (see src/utils/shareTargetStorage.ts): each file also waits on this
      // phone as a 'pool_' record, so the customer can share one file at a time and print later.
      // The same file shared again (name + size + date) keeps its existing pool record.
      const all = store.getAll();
      all.onsuccess = () => {
        const existing = (all.result || []).filter((r) => r && typeof r.id === 'string' && r.id.indexOf('pool_') === 0 && r.file);
        const poolIds = [];
        files.forEach((f, i) => {
          if (!f) return;
          const lm = f.lastModified || 0;
          const dup = existing.find((p) => p.name === f.name && p.size === f.size && (!p.lastModified || !lm || p.lastModified === lm));
          if (dup) { poolIds.push(dup.id); return; }
          const item = {
            id: 'pool_' + now + '_' + i + '_' + Math.random().toString(36).substring(2, 7),
            kind: 'pool',
            addedAt: now,
            name: f.name || 'shared-file',
            type: f.type || '',
            size: f.size || 0,
            lastModified: lm,
            file: f
          };
          existing.push(item);
          store.put(item);
          poolIds.push(item.id);
        });
        // Hand-over record: `files` stays for pages loaded before this update
        store.put({ id: sessionId, timestamp: now, files: files, poolIds: poolIds });
      };
      all.onerror = (e) => {
        if (e && e.preventDefault) e.preventDefault(); // keep the transaction alive
        store.put({ id: sessionId, timestamp: now, files: files });
      };
      tx.oncomplete = () => resolve();
      tx.onerror = () => reject(tx.error);
    };
    request.onerror = () => reject(request.error);
  });
}

// Install: Cache core static shell assets safely
self.addEventListener('install', (event) => {
  event.waitUntil(
    caches.open(CACHE_NAME).then(async (cache) => {
      for (const asset of STATIC_SHELL_ASSETS) {
        try {
          await cache.add(asset);
        } catch (err) {
          // Gracefully continue even if an individual shell asset cannot be prefetched
          console.warn('[PWA SW] Pre-cache skipped asset:', asset, err);
        }
      }
    })
  );
  self.skipWaiting();
});

// Activate: Clean up older caches and claim clients
self.addEventListener('activate', (event) => {
  event.waitUntil(
    caches.keys().then((keys) => {
      return Promise.all(
        keys.filter((key) => key !== CACHE_NAME).map((key) => caches.delete(key))
      );
    })
  );
  self.clients.claim();
});

// Fetch: Never cache API requests, SSE telemetry, or dynamic server queries
self.addEventListener('fetch', (event) => {
  const url = new URL(event.request.url);

  // Intercept PWA Web Share Target POST requests
  if (event.request.method === 'POST' && url.pathname.includes('/share-target')) {
    event.respondWith((async () => {
      try {
        const formData = await event.request.formData();
        let files = formData.getAll('shared_files') || [];

        // Check fallback field names if any
        if (!files || files.length === 0) {
          files = [];
          for (const pair of formData.entries()) {
            if (pair[1] && (pair[1] instanceof File || (pair[1] instanceof Blob && pair[1].name))) {
              files.push(pair[1]);
            }
          }
        }

        const sessionId = 'share_' + Date.now() + '_' + Math.random().toString(36).substring(2, 7);
        await saveFilesToIndexedDB(sessionId, files);

        // HTTP 303 See Other redirect to kiosk route with session token
        return Response.redirect('/kiosk?from_share=' + sessionId, 303);
      } catch (err) {
        console.error('[PWA SW] Failed to handle share target:', err);
        return Response.redirect('/kiosk', 303);
      }
    })());
    return;
  }

  // Strictly skip all mutation requests, APIs, classic portal pages, and real-time SSE streams
  if (
    event.request.method !== 'GET' ||
    url.pathname === '/classic' ||
    url.pathname === '/classic-index.html' ||
    url.pathname.startsWith('/api/') ||
    url.pathname.startsWith('/customer/kiosk-') ||
    url.pathname.includes('/stream/') ||
    url.pathname.includes('/sse/') ||
    url.pathname.includes('telemetry')
  ) {
    return;
  }

  // Stale-while-revalidate for static assets (images, icons, styles, JS bundles)
  if (
    url.pathname.startsWith('/assets/') ||
    url.pathname.endsWith('.png') ||
    url.pathname.endsWith('.svg') ||
    url.pathname.endsWith('.ico') ||
    url.pathname.endsWith('.css') ||
    url.pathname.endsWith('.js')
  ) {
    event.respondWith(
      caches.match(event.request).then((cachedResponse) => {
        const fetchPromise = fetch(event.request)
          .then((networkResponse) => {
            if (networkResponse && networkResponse.status === 200) {
              const clone = networkResponse.clone();
              caches.open(CACHE_NAME).then((cache) => cache.put(event.request, clone));
            }
            return networkResponse;
          })
          .catch(() => cachedResponse);

        return cachedResponse || fetchPromise;
      })
    );
    return;
  }

  // Prefer the current HTML shell so changes to station lookup take effect on reload.
  if (event.request.mode === 'navigate') {
    const canCacheRootShell = url.pathname === '/' || url.pathname === '/index.html';
    event.respondWith(
      caches.match('/index.html').then((cachedHtml) => {
        const networkFetch = fetch(event.request)
          .then((networkResponse) => {
            if (canCacheRootShell && networkResponse && networkResponse.status === 200) {
              const clone = networkResponse.clone();
              caches.open(CACHE_NAME).then((cache) => {
                cache.put('/index.html', clone);
              });
            }
            return networkResponse;
          })
          .catch(() => cachedHtml);

        return networkFetch;
      })
    );
    return;
  }
});

// Web Push: Receive and display print order completion notifications
self.addEventListener('push', (event) => {
  let data = {};
  if (event.data) {
    try {
      data = event.data.json();
    } catch (e) {
      data = { title: 'PrintAway Print Alert', body: event.data.text() };
    }
  }

  const title = data.title || 'PrintAway Print Kiosk';
  const options = {
    body: data.body || 'Your print order is being processed.',
    icon: data.icon || '/assets/icon-192.png',
    badge: data.badge || '/favicon-96x96.png',
    data: data.data || { url: '/kiosk' },
    vibrate: [100, 50, 100],
    requireInteraction: false
  };

  event.waitUntil(self.registration.showNotification(title, options));
});

// Notification Click: Focus existing kiosk tab or open deep link
self.addEventListener('notificationclick', (event) => {
  event.notification.close();

  const targetUrl = (event.notification.data && event.notification.data.url) || '/kiosk';

  event.waitUntil(
    clients.matchAll({ type: 'window', includeUncontrolled: true }).then((windowClients) => {
      for (let i = 0; i < windowClients.length; i++) {
        const client = windowClients[i];
        if (client.url.includes(targetUrl) && 'focus' in client) {
          return client.focus();
        }
      }
      if (clients.openWindow) {
        return clients.openWindow(targetUrl);
      }
    })
  );
});

