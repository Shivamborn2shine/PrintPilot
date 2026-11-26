import http from 'node:http';

function request(method, path) {
  return new Promise((resolve, reject) => {
    const req = http.request('http://127.0.0.1:8080' + path, { method }, (res) => {
      const chunks = [];
      res.on('data', (c) => chunks.push(c));
      res.on('end', () => resolve({
        status: res.statusCode,
        headers: res.headers,
        body: Buffer.concat(chunks)
      }));
    });
    req.on('error', reject);
    req.end();
  });
}

const ordersRes = await request('GET', '/api/vendor/orders/');
const orders = JSON.parse(ordersRes.body.toString('utf8'));
const o79 = orders.find(o => o.id === 79) || orders[0];
const fileObj = o79.items?.[0]?.print_job?.files?.[0];
console.log('Order #' + o79.id + ' file field:', fileObj?.file, 'file_name:', fileObj?.file_name);

const cases = [
  ['GET', fileObj.file, 200, 'inline', 'TB-350.pdf', 'Canonical /files/{id}/{name}'],
  ['GET', '/api' + fileObj.file, 200, 'inline', 'TB-350.pdf', 'Cockpit /api + e.file'],
  ['GET', `/api/files/${o79.id}_TB-350.pdf`, 200, 'inline', 'TB-350.pdf', 'Legacy underscore /api/files/{id}_{name}'],
  ['GET', `/api/api/files/${o79.id}_TB-350.pdf`, 200, 'inline', 'TB-350.pdf', 'Duplicate prefix /api/api/files/...'],
  ['GET', `/api/files/${o79.id}/TB-350.pdf?download=1`, 200, 'attachment', 'TB-350.pdf', 'ScanDrop ?download=1 attachment'],
  ['GET', `/api/vendor/orders/view-file/?url=${encodeURIComponent('http://127.0.0.1:8080/api/files/' + o79.id + '/TB-350.pdf')}`, 200, 'inline', 'TB-350.pdf', 'PDF viewer view-file proxy'],
  ['HEAD', `/api/files/${o79.id}/TB-350.pdf`, 200, 'inline', 'TB-350.pdf', 'HEAD precheck'],
  ['GET', '/api/files/999999/missing.pdf', 404, null, null, 'Missing order returns 404']
];

let passed = 0, failed = 0;
for (const [method, path, expStatus, expDisp, expName, label] of cases) {
  const res = await request(method, path);
  const cd = res.headers['content-disposition'] || '';
  const xfn = res.headers['x-file-name'] || '';
  let ok = res.status === expStatus;
  if (expDisp && !cd.startsWith(expDisp)) ok = false;
  if (expName && xfn !== expName) ok = false;
  if (method === 'GET' && expStatus === 200 && res.body.slice(0, 5).toString('utf8') !== '%PDF-') ok = false;
  console.log(`[${ok ? 'PASS' : 'FAIL'}] ${label} -> status=${res.status} len=${res.body.length} cd="${cd}" x-file-name="${xfn}"`);
  if (ok) passed++; else failed++;
}

console.log(`\nDownload Suite: ${passed} Passed, ${failed} Failed`);
process.exit(failed > 0 ? 1 : 0);
