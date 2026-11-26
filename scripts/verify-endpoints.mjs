import http from 'http';

const BASE = 'http://127.0.0.1:8080';

const endpoints = [
  ['GET', '/',                           200, 'Kiosk Home'],
  ['GET', '/desktop',                    200, 'Desktop Cockpit'],
  ['GET', '/admin',                      200, 'Admin Dashboard'],
  ['GET', '/api/bridge/health',          200, 'Health Check'],
  ['GET', '/api/bridge/printers',        200, 'Printers List'],
  ['GET', '/api/bridge/spooler-queue',   200, 'Spooler Queue'],
  ['GET', '/api/bridge/orders',          200, 'Orders List'],
  ['GET', '/api/bridge/notifications',   200, 'Notifications'],
  ['GET', '/api/bridge/subscription',    200, 'Subscription'],
  ['GET', '/api/bridge/staff',           200, 'Staff List'],
  ['GET', '/api/bridge/company-profile', 200, 'Company Profile'],
  ['GET', '/api/bridge/pricing',         200, 'Pricing Config'],
  ['GET', '/downloads/version.json',     200, 'Version JSON'],
  ['GET', '/assets/printaway-logo-dark.webp', 200, 'Logo Asset'],
];

let passed = 0, failed = 0;

async function fetchStatus(method, path) {
  return new Promise((resolve, reject) => {
    const req = http.request(`${BASE}${path}`, { method }, (res) => {
      let body = '';
      res.on('data', (d) => body += d);
      res.on('end', () => resolve({ status: res.statusCode, body }));
    });
    req.on('error', reject);
    req.setTimeout(5000, () => { req.destroy(); reject(new Error('timeout')); });
    req.end();
  });
}

for (const [method, path, expected, label] of endpoints) {
  try {
    const { status, body } = await fetchStatus(method, path);
    const ok = status === expected;
    console.log(`  [${ok ? 'PASS' : 'FAIL'}] ${label} (${method} ${path}) -> ${status}`);
    if (!ok) { failed++; console.log(`    Expected ${expected}`); } else { passed++; }

    // Special checks
    if (path === '/' && ok) {
      const hasCF = body.includes('cloudflareinsights');
      const hasSvLoad = body.includes('__svThirdPartyLoaded');
      const hasPaLoad = body.includes('__paThirdPartyLoaded');
      if (hasCF) { console.log('    [WARN] Cloudflare beacon still present!'); failed++; passed--; }
      if (hasSvLoad) { console.log('    [WARN] __svThirdPartyLoaded still present!'); failed++; passed--; }
      if (hasPaLoad) { console.log('    [OK] __paThirdPartyLoaded present'); }
    }
    if (path === '/downloads/version.json' && ok) {
      const v = JSON.parse(body);
      console.log(`    Version: ${v.version}, Date: ${v.releaseDate}`);
      if (v.version !== '2.7.0') { console.log('    [WARN] Version not 2.7.0!'); }
    }
  } catch (err) {
    console.log(`  [FAIL] ${label} (${method} ${path}) -> ${err.message}`);
    failed++;
  }
}

console.log(`\n  Summary: ${passed} Passed, ${failed} Failed`);
process.exit(failed > 0 ? 1 : 0);
