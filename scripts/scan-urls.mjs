import fs from 'fs';
import path from 'path';

function walk(dir) {
  let files = [];
  for (const item of fs.readdirSync(dir)) {
    const full = path.join(dir, item);
    if (fs.statSync(full).isDirectory()) {
      if (item !== 'node_modules') files = files.concat(walk(full));
    } else if (/\.(html|js|json|css)$/.test(item) && !item.endsWith('.map')) {
      files.push(full);
    }
  }
  return files;
}

const allFiles = walk('D:/Business 2027/PrintAway/PrintAway/web');
const urls = new Set();
for (const file of allFiles) {
  const content = fs.readFileSync(file, 'utf8');
  const matches = content.match(/https?:\/\/[a-zA-Z0-9.-]*svindo\.com[^\s'"`,;)]*/gi);
  if (matches) {
    matches.forEach(u => urls.add(u));
  }
}
console.log('Found URLs:');
for (const u of urls) {
  console.log(' - ' + u);
}
