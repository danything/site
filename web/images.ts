/**
 * 記事の画像を WebP にし、幅違い (<名前>-400w.webp・-800w・-1600w。元より狭いものだけ) を作る。
 * Blog/Images.cs は幅違いがあれば srcset に載せる。新しい画像を足したら動かしてコミットする
 *
 *   bun images.ts <wwwroot/static/images/blog のパス>
 *
 * PNG・JPEG は WebP に替えて元を消す (ロスレスが非可逆の品質 82 の 1.3 倍以内ならロスレス。スクリーンショットは劣化なし、写真は軽く)。
 * 記事の参照は自分で .webp に直す
 */
import { readdirSync, unlinkSync, writeFileSync } from "node:fs";
import { join } from "node:path";

import sharp, { type Sharp } from "sharp";

const WIDTHS = [400, 800, 1600];
const VARIANT = /-\d+w\.webp$/;

const dir = process.argv[2];
if (!dir) throw new Error("使い方: bun images.ts <画像のフォルダ>");

async function webp(image: Sharp): Promise<Buffer> {
  const [lossless, lossy] = await Promise.all([
    image.clone().webp({ lossless: true, effort: 6 }).toBuffer(),
    image.clone().webp({ quality: 82, effort: 6 }).toBuffer(),
  ]);
  return lossless.length <= lossy.length * 1.3 ? lossless : lossy;
}

for (const file of readdirSync(dir)) {
  if (VARIANT.test(file) || !/\.(?:png|jpe?g|webp)$/i.test(file)) continue;
  const path = join(dir, file);
  const stem = file.replace(/\.[^.]+$/, "");
  const source = sharp(path);
  const { width = 0 } = await source.metadata();
  if (!file.endsWith(".webp")) {
    writeFileSync(join(dir, `${stem}.webp`), await webp(source));
    unlinkSync(path);
    console.log(`${file} → ${stem}.webp`);
  }
  for (const w of WIDTHS.filter((w) => w < width)) {
    writeFileSync(
      join(dir, `${stem}-${w}w.webp`),
      await webp(sharp(join(dir, `${stem}.webp`)).resize({ width: w })),
    );
    console.log(`${stem}-${w}w.webp`);
  }
}
