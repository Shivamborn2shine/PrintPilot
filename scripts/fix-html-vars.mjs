import { readFileSync, writeFileSync } from 'fs';
import { join } from 'path';

const webDir = join(process.argv[2] || 'D:\\Business 2027\\PrintAway\\PrintAway', 'web');
const files = ['kiosk.html', 'index.html'];

for (const file of files) {
  const path = join(webDir, file);
  let content = readFileSync(path, 'utf8');
  const original = content;

  // Replace __svThirdPartyLoaded with __paThirdPartyLoaded
  content = content.replace(/__svThirdPartyLoaded/g, '__paThirdPartyLoaded');

  if (content !== original) {
    writeFileSync(path, content, 'utf8');
    console.log(`Fixed __svThirdPartyLoaded -> __paThirdPartyLoaded in ${file}`);
  } else {
    console.log(`No changes needed in ${file}`);
  }
}
console.log('Done.');
