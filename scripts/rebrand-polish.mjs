import fs from 'fs';
import path from 'path';

function walk(dir) {
  let files = [];
  for (const item of fs.readdirSync(dir)) {
    const full = path.join(dir, item);
    if (fs.statSync(full).isDirectory()) {
      if (item !== 'node_modules' && item !== 'downloads') files = files.concat(walk(full));
    } else if (/\.(html|js|json|css)$/.test(item) && !item.endsWith('.map')) {
      files.push(full);
    }
  }
  return files;
}

const targetDir = 'D:/Business 2027/PrintAway/PrintAway/web';
const files = walk(targetDir);
console.log(`Auditing and polishing ${files.length} web files in PrintAway...`);

const replacements = [
  // 1. External Asset CDN -> Local PrintAway Assets
  { from: /https:\/\/assets\.svindo\.com\/product_images\//g, to: '/assets/product_images/' },
  { from: /https:\/\/assets\.svindo\.com/g, to: '/assets' },
  { from: /CDN="https:\/\/assets\.svindo\.com"/g, to: 'CDN="/assets"' },
  
  // 2. Svindo Backend & Domain URLs -> PrintAway Native URLs
  { from: /https:\/\/vendor\.svindo\.com/g, to: '/api' },
  { from: /https:\/\/print\.svindo\.com\/lifetime-terms/g, to: '/pricing' },
  { from: /https:\/\/print\.svindo\.com\/assets\/icon-512\.png\?v=3/g, to: '/assets/logo.png' },
  { from: /https:\/\/print\.svindo\.com/g, to: 'https://printaway-ten.vercel.app' },
  { from: /https:\/\/business\.svindo\.com\/updates\/PrintAwayBusinessSetup\.exe\?v=1\.0\.32/g, to: '/downloads/PrintAway-Station-Setup.zip' },
  { from: /https:\/\/business\.svindo\.com\/updates\/[^\s'"`)]+/g, to: '/downloads/PrintAway-Station-Setup.zip' },
  { from: /https:\/\/business\.svindo\.com\/login/g, to: '/admin' },
  { from: /https:\/\/business\.svindo\.com\/settings\?tab=subscription/g, to: '/admin' },
  { from: /https:\/\/business\.svindo\.com/g, to: '/admin' },
  { from: /https:\/\/www\.svindo\.com/g, to: 'https://printaway-ten.vercel.app' },
  { from: /https:\/\/svindo\.com\/download\//g, to: '/downloads/PrintAway-Station-Setup.zip' },
  { from: /https:\/\/svindo\.com/g, to: 'https://printaway-ten.vercel.app' },
  
  // 3. Package names & Identifiers
  { from: /in\.webgrid\.svindobusiness/g, to: 'com.printaway.business' },
  { from: /in\.webgrid\.svindo/g, to: 'com.printaway.station' },
  { from: /svindoLogo/g, to: 'printawayLogo' },
  { from: /svindo-atm/g, to: 'printaway-atm' },
  { from: /svindoatm/g, to: 'printawayatm' },
  { from: /--svindo-blue/g, to: '--printaway-blue' },
  { from: /--svindo-yellow/g, to: '--printaway-yellow' },
  { from: /svindoInstallPrompt/g, to: 'printawayInstallPrompt' },
  { from: /svindo-install-prompt-ready/g, to: 'printaway-install-prompt-ready' },
  { from: /svindo-dot/g, to: 'printaway-dot' },
  { from: /svindo-shop-wrapper/g, to: 'printaway-shop-wrapper' },
  { from: /svindo-dots-container/g, to: 'printaway-dots-container' },
  { from: /Svindo Business/g, to: 'PrintAway Cockpit' },
  { from: /Svindo/g, to: 'PrintAway' }
];

let modifiedCount = 0;
for (const f of files) {
  let content = fs.readFileSync(f, 'utf8');
  let original = content;
  
  for (const r of replacements) {
    content = content.replace(r.from, r.to);
  }
  
  if (content !== original) {
    fs.writeFileSync(f, content, 'utf8');
    modifiedCount++;
    console.log(`[Polished] ${path.relative(targetDir, f)}`);
  }
}

console.log(`Done! Polished ${modifiedCount} files in PrintAway.`);
