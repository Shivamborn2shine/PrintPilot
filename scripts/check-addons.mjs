import fs from 'fs';

const content = fs.readFileSync('D:/Business 2027/PrintAway/PrintAway/web/assets/index-BBz-7vk5.js', 'utf8');
const matches = content.match(/[a-zA-Z0-9_\-\.\/]+(?:addons|product_images)[a-zA-Z0-9_\-\.\/]+/gi);
console.log('Matches:', Array.from(new Set(matches || [])));
