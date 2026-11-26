import fs from 'fs';
import path from 'path';

const outDir = 'D:/Business 2027/PrintAway/PrintAway/web/assets/product_images';
fs.mkdirSync(outDir, { recursive: true });

const images = [
  'xerox_project_thesis_report.webp',
  'xerox_a4_color_print.webp',
  'xerox_a4_bw_print.webp',
  'xerox_pvc_smart_id_card.webp',
  'xerox_laminated_id_card.webp',
  'xerox_laminated_document_certificate.webp',
  'xerox_passport_photos.webp',
  'xerox_legal_stamp_paper.webp',
  'xerox_a3_large_sheet.webp',
  'a4_photo_collage.png'
];

async function downloadAll() {
  for (const img of images) {
    const dest = path.join(outDir, img);
    if (fs.existsSync(dest) && fs.statSync(dest).size > 100) {
      console.log(`[Exists] ${img}`);
      continue;
    }
    const url = `https://assets.svindo.com/product_images/${img}`;
    try {
      const res = await fetch(url);
      if (res.ok) {
        const buf = Buffer.from(await res.arrayBuffer());
        fs.writeFileSync(dest, buf);
        console.log(`[Downloaded] ${img} (${buf.length} bytes)`);
      } else {
        console.log(`[HTTP ${res.status}] ${url}`);
      }
    } catch (e) {
      console.error(`[Error] ${img}: ${e.message}`);
    }
  }
}

downloadAll();
