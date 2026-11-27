(function () {
  'use strict';

  if (typeof window === 'undefined' || typeof XMLHttpRequest === 'undefined') return;
  if (window.__PA_CHUNKED_UPLOAD_INSTALLED__) return;
  window.__PA_CHUNKED_UPLOAD_INSTALLED__ = true;

  var CHUNK_SIZE = 2 * 1024 * 1024; // 2 MiB chunks (optimal for Cloudflare Tunnel & mobile connections)
  var CHUNK_TIMEOUT_MS = 45000;
  var COMPLETE_TIMEOUT_MS = 90000;
  var STATUS_TIMEOUT_MS = 5000;
  var RETRY_DELAYS_MS = [1500, 3000, 5000, 7000, 8000];
  var KIOSK_ORDER_PATH_RE = /\/(?:api\/)?customer\/kiosk-order\/?$/i;

  var origOpen = XMLHttpRequest.prototype.open;
  var origSend = XMLHttpRequest.prototype.send;
  var origSetRequestHeader = XMLHttpRequest.prototype.setRequestHeader;
  var origAbort = XMLHttpRequest.prototype.abort;

  function sleep(ms) {
    return new Promise(function (resolve) { setTimeout(resolve, ms); });
  }

  function waitUntilOnline(maxWaitMs) {
    if (typeof navigator === 'undefined' || navigator.onLine !== false) {
      return Promise.resolve();
    }
    return new Promise(function (resolve) {
      var done = function () {
        clearTimeout(timer);
        window.removeEventListener('online', done);
        resolve();
      };
      var timer = setTimeout(done, maxWaitMs || 15000);
      window.addEventListener('online', done);
    });
  }

  function sanitizeUploadId(raw) {
    var s = String(raw || '').replace(/[^a-zA-Z0-9_-]/g, '_');
    if (!s) {
      s = 'pa_' + Date.now() + '_' + Math.random().toString(36).slice(2, 10);
    } else if (!s.startsWith('pa_')) {
      s = 'pa_' + s;
    }
    return s.slice(0, 60);
  }

  function isRetryableStatus(status) {
    return status === 0 || status === 408 || status === 429 || status === 502 || status === 503 || status === 504;
  }

  function emitUploadProgress(xhr, loaded, total) {
    try {
      if (!xhr || !xhr.upload) return;
      var evt = new ProgressEvent('progress', {
        lengthComputable: total > 0,
        loaded: Math.max(0, Math.min(total, loaded)),
        total: Math.max(1, total)
      });
      xhr.upload.dispatchEvent(evt);
    } catch (_) { /* ignore */ }
  }

  function deliverSyntheticError(xhr, status, statusText, bodyObj) {
    var text = typeof bodyObj === 'string' ? bodyObj : JSON.stringify(bodyObj || { error: statusText || 'Request failed' });
    var parsedResp = xhr.responseType === 'json' && typeof bodyObj === 'object' ? bodyObj : text;
    try {
      Object.defineProperties(xhr, {
        readyState: { value: 4, configurable: true },
        status: { value: status, configurable: true },
        statusText: { value: statusText || 'Error', configurable: true },
        responseText: { value: text, configurable: true },
        response: { value: parsedResp, configurable: true },
        getResponseHeader: {
          value: function (name) {
            return String(name || '').toLowerCase() === 'content-type' ? 'application/json; charset=utf-8' : null;
          },
          configurable: true
        },
        getAllResponseHeaders: {
          value: function () { return 'content-type: application/json; charset=utf-8\r\n'; },
          configurable: true
        }
      });
    } catch (_) { /* ignore */ }

    try { xhr.dispatchEvent(new Event('readystatechange')); } catch (_) { }
    if (status === 0) {
      try { xhr.dispatchEvent(new ProgressEvent('error', { loaded: 0, total: 0 })); } catch (_) { }
    } else {
      try { xhr.dispatchEvent(new ProgressEvent('load', { loaded: text.length, total: text.length })); } catch (_) { }
    }
    try { xhr.dispatchEvent(new ProgressEvent('loadend', { loaded: text.length, total: text.length })); } catch (_) { }
  }

  function parseJsonSafe(raw) {
    try { return raw ? JSON.parse(raw) : null; } catch (_) { return null; }
  }

  function nativeXhrRequest(opts, parentXhr) {
    return new Promise(function (resolve) {
      if (parentXhr && parentXhr._paAborted) {
        resolve({ aborted: true, status: 0, json: null, text: '' });
        return;
      }

      var sub = new XMLHttpRequest();
      if (parentXhr) parentXhr._paActiveChunkXhr = sub;

      origOpen.call(sub, opts.method, opts.url, true);
      sub.timeout = opts.timeoutMs || CHUNK_TIMEOUT_MS;

      if (opts.headers) {
        Object.keys(opts.headers).forEach(function (k) {
          if (opts.headers[k] != null) {
            try { origSetRequestHeader.call(sub, k, String(opts.headers[k])); } catch (_) { }
          }
        });
      }

      if (typeof opts.onProgress === 'function' && sub.upload) {
        sub.upload.addEventListener('progress', function (e) {
          opts.onProgress(e.loaded || 0, e.total || 0);
        });
      }

      var finished = false;
      function finish(result) {
        if (finished) return;
        finished = true;
        if (parentXhr && parentXhr._paActiveChunkXhr === sub) {
          parentXhr._paActiveChunkXhr = null;
        }
        resolve(result);
      }

      sub.addEventListener('load', function () {
        finish({
          aborted: false,
          status: sub.status || 0,
          statusText: sub.statusText || '',
          text: sub.responseText || '',
          json: parseJsonSafe(sub.responseText)
        });
      });
      sub.addEventListener('error', function () {
        finish({ aborted: false, status: 0, statusText: 'Network Error', text: '', json: null });
      });
      sub.addEventListener('timeout', function () {
        finish({ aborted: false, status: 0, statusText: 'Timeout', text: '', json: null });
      });
      sub.addEventListener('abort', function () {
        finish({ aborted: true, status: 0, statusText: 'Aborted', text: '', json: null });
      });

      try {
        origSend.call(sub, opts.body || null);
      } catch (err) {
        finish({ aborted: false, status: 0, statusText: err && err.message ? err.message : 'Send Error', text: '', json: null });
      }
    });
  }

  async function uploadChunkWithRetry(opts, parentXhr) {
    var lastResp = { status: 0, json: null, text: '' };
    for (var attempt = 0; attempt <= RETRY_DELAYS_MS.length; attempt++) {
      if (parentXhr._paAborted) return { aborted: true, status: 0 };

      var resp = await nativeXhrRequest({
        method: 'POST',
        url: opts.origin + '/api/uploads/chunk?uploadId=' + encodeURIComponent(opts.uploadId) +
             '&index=' + opts.index + '&total=' + opts.total,
        body: opts.blob,
        timeoutMs: CHUNK_TIMEOUT_MS,
        headers: {
          'Content-Type': 'application/octet-stream',
          'X-Upload-Id': opts.uploadId,
          'X-Chunk-Index': String(opts.index),
          'X-Total-Chunks': String(opts.total),
          'X-File-Name': encodeURIComponent(opts.fileName || 'document.pdf'),
          'X-Idempotency-Key': opts.clientRequestId || ''
        },
        onProgress: function (loaded) {
          if (typeof opts.onChunkBytes === 'function') {
            opts.onChunkBytes(loaded);
          }
        }
      }, parentXhr);

      if (resp.aborted) return resp;
      lastResp = resp;

      if (resp.status >= 200 && resp.status < 300 && resp.json && resp.json.ok) {
        return resp;
      }

      if (!isRetryableStatus(resp.status) || attempt >= RETRY_DELAYS_MS.length) {
        return resp;
      }

      await waitUntilOnline(15000);
      await sleep(RETRY_DELAYS_MS[attempt]);
    }
    return lastResp;
  }

  async function runChunkedOrderSubmit(xhr, originalFormData, fileEntry, clientRequestId) {
    var targetUrl = new URL(xhr._paUrl, window.location.href);
    var origin = targetUrl.origin;
    var file = fileEntry.value;
    var fileName = (file && file.name) ? file.name : 'document.pdf';
    var totalSize = Math.max(1, file.size || 0);
    var totalChunks = Math.max(1, Math.ceil(totalSize / CHUNK_SIZE));
    var uploadId = sanitizeUploadId(clientRequestId);

    emitUploadProgress(xhr, Math.max(1, Math.round(totalSize * 0.02)), totalSize);

    // Phase 1: Resume check (ScanDrop-style)
    var receivedSet = new Set();
    var alreadyCompletedResult = null;
    try {
      var stResp = await nativeXhrRequest({
        method: 'GET',
        url: origin + '/api/uploads/status?uploadId=' + encodeURIComponent(uploadId),
        timeoutMs: STATUS_TIMEOUT_MS
      }, xhr);
      if (xhr._paAborted) return;
      if (stResp.status >= 200 && stResp.status < 300 && stResp.json && stResp.json.ok) {
        if (stResp.json.completed && stResp.json.result && stResp.json.result.fileToken) {
          alreadyCompletedResult = stResp.json.result;
        } else if (Array.isArray(stResp.json.receivedChunks)) {
          stResp.json.receivedChunks.forEach(function (idx) { receivedSet.add(Number(idx)); });
        }
      }
    } catch (_) { /* ignore resume probe errors */ }

    var completedResult = alreadyCompletedResult;

    // Phase 2: Sequential 2 MiB binary chunks with per-chunk retry + progress
    if (!completedResult) {
      var completedBytes = 0;
      for (var i = 0; i < totalChunks; i++) {
        if (xhr._paAborted) return;
        var start = i * CHUNK_SIZE;
        var end = Math.min(totalSize, start + CHUNK_SIZE);
        var chunkSize = Math.max(1, end - start);

        if (receivedSet.has(i)) {
          completedBytes += chunkSize;
          emitUploadProgress(xhr, Math.round(completedBytes * 0.88), totalSize);
          continue;
        }

        var cResp = await uploadChunkWithRetry({
          origin: origin,
          uploadId: uploadId,
          index: i,
          total: totalChunks,
          blob: file.slice(start, end),
          fileName: fileName,
          clientRequestId: clientRequestId,
          onChunkBytes: function (loadedInChunk) {
            var approx = Math.min(totalSize, completedBytes + Math.min(chunkSize, loadedInChunk));
            emitUploadProgress(xhr, Math.round(approx * 0.88), totalSize);
          }
        }, xhr);

        if (xhr._paAborted || cResp.aborted) return;

        // Backward-compatibility fallback if an older station lacks /api/uploads/chunk
        if (i === 0 && cResp.status === 404) {
          origSend.call(xhr, originalFormData);
          return;
        }

        if (!(cResp.status >= 200 && cResp.status < 300)) {
          deliverSyntheticError(xhr, cResp.status || 0, cResp.statusText, cResp.json || { error: 'Upload chunk failed.' });
          return;
        }

        completedBytes += chunkSize;
        emitUploadProgress(xhr, Math.round(completedBytes * 0.88), totalSize);
      }

      // Phase 3: Finalize chunks on station (idempotent by uploadId)
      emitUploadProgress(xhr, Math.round(totalSize * 0.92), totalSize);
      var retriedMissingChunk = false;
      for (var attempt = 0; attempt <= 3; attempt++) {
        if (xhr._paAborted) return;
        var finResp = await nativeXhrRequest({
          method: 'POST',
          url: origin + '/api/uploads/complete',
          timeoutMs: COMPLETE_TIMEOUT_MS,
          headers: {
            'Content-Type': 'application/json',
            'X-Upload-Id': uploadId,
            'X-Idempotency-Key': clientRequestId || ''
          },
          body: JSON.stringify({
            uploadId: uploadId,
            fileName: fileName,
            totalChunks: totalChunks,
            idempotencyKey: clientRequestId || ''
          })
        }, xhr);

        if (xhr._paAborted || finResp.aborted) return;

        if (finResp.status >= 200 && finResp.status < 300 && finResp.json && finResp.json.fileToken) {
          completedResult = finResp.json;
          break;
        }

        // Self-heal once if station reported a missing chunk
        if (!retriedMissingChunk && finResp.status === 400 && finResp.json && finResp.json.errorCode === 'MISSING_CHUNK') {
          retriedMissingChunk = true;
          var recheck = await nativeXhrRequest({
            method: 'GET',
            url: origin + '/api/uploads/status?uploadId=' + encodeURIComponent(uploadId),
            timeoutMs: STATUS_TIMEOUT_MS
          }, xhr);
          var have = new Set(Array.isArray(recheck.json && recheck.json.receivedChunks) ? recheck.json.receivedChunks : []);
          for (var m = 0; m < totalChunks; m++) {
            if (!have.has(m)) {
              var ms = m * CHUNK_SIZE;
              var me = Math.min(totalSize, ms + CHUNK_SIZE);
              await uploadChunkWithRetry({
                origin: origin,
                uploadId: uploadId,
                index: m,
                total: totalChunks,
                blob: file.slice(ms, me),
                fileName: fileName,
                clientRequestId: clientRequestId
              }, xhr);
            }
          }
          continue;
        }

        if (!isRetryableStatus(finResp.status) || attempt >= 3) {
          deliverSyntheticError(xhr, finResp.status || 0, finResp.statusText, finResp.json || { error: 'Failed to finalize uploaded file.' });
          return;
        }

        await waitUntilOnline(15000);
        await sleep(RETRY_DELAYS_MS[Math.min(attempt, RETRY_DELAYS_MS.length - 1)]);
      }
    }

    if (!completedResult || !completedResult.fileToken) {
      deliverSyntheticError(xhr, 502, 'Upload Incomplete', { error: 'Station did not confirm uploaded document.' });
      return;
    }

    // Phase 4: Commit lightweight order (~1 KB FormData referencing uploaded_file_token)
    var lightForm = new FormData();
    originalFormData.forEach(function (val, key) {
      if (key === fileEntry.key) return;
      if (typeof Blob !== 'undefined' && val instanceof Blob) return;
      lightForm.append(key, val);
    });
    lightForm.append('uploaded_file_token', completedResult.fileToken);
    lightForm.append('uploaded_file_name', completedResult.displayName || fileName);

    emitUploadProgress(xhr, Math.round(totalSize * 0.96), totalSize);
    origSend.call(xhr, lightForm);
  }

  XMLHttpRequest.prototype.open = function (method, url, asyncFlag) {
    this._paMethod = String(method || 'GET').toUpperCase();
    this._paUrl = String(url || '');
    this._paAsync = asyncFlag !== false;
    this._paHeaders = [];
    this._paAborted = false;
    this._paActiveChunkXhr = null;
    return origOpen.apply(this, arguments);
  };

  XMLHttpRequest.prototype.setRequestHeader = function (name, value) {
    if (Array.isArray(this._paHeaders)) {
      this._paHeaders.push([name, value]);
    }
    return origSetRequestHeader.apply(this, arguments);
  };

  XMLHttpRequest.prototype.abort = function () {
    this._paAborted = true;
    if (this._paActiveChunkXhr) {
      try { origAbort.call(this._paActiveChunkXhr); } catch (_) { }
      this._paActiveChunkXhr = null;
    }
    return origAbort.apply(this, arguments);
  };

  XMLHttpRequest.prototype.send = function (body) {
    try {
      if (
        this._paMethod === 'POST' &&
        this._paAsync !== false &&
        typeof FormData !== 'undefined' &&
        body instanceof FormData &&
        KIOSK_ORDER_PATH_RE.test(new URL(this._paUrl, window.location.href).pathname)
      ) {
        var storeId = String(body.get('store_identifier') || '').trim().toLowerCase();
        var isDemo = storeId === 'demo' || storeId === 'universal' || storeId === 'simulator' || storeId === 'demo-station';
        var fileEntries = [];
        body.forEach(function (val, key) {
          if (typeof Blob !== 'undefined' && val instanceof Blob && val.size > 0) {
            fileEntries.push({ key: key, value: val });
          }
        });

        if (!isDemo && fileEntries.length === 1) {
          var clientReqId = String(body.get('client_request_id') || '').trim();
          var self = this;
          runChunkedOrderSubmit(self, body, fileEntries[0], clientReqId).catch(function (err) {
            if (!self._paAborted) {
              deliverSyntheticError(self, 0, err && err.message ? err.message : 'Chunked Upload Failed', {
                error: (err && err.message) ? err.message : 'Connection dropped during upload.'
              });
            }
          });
          return;
        }
      }
    } catch (_) {
      // Fall back to standard XHR send on any inspection issue
    }

    return origSend.apply(this, arguments);
  };
})();
