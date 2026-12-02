// マスコット素材(.qdl)を、ブラウザ(WebAssembly)でも読める形式に変換する。
// ブラウザ版の .NET には Brotli が入っていない(IOCompressionBrotli_PlatformNotSupported)ため、
// 圧縮を Brotli("QBM1") から Deflate("QBM2")に変えた。中身(差分の画素データ)は同じ。
//   node sim-src/tools/convert_qdl_for_web.js <qdlのあるフォルダ>
// 変換済みのファイルは再変換しない。Windows版の素材(QBM1)は、そのまま ClipCodec が読める。
const fs = require('fs'), path = require('path'), zlib = require('zlib');
const dir = process.argv[2];
if (!dir) { console.error('使い方: node convert_qdl_for_web.js <フォルダ>'); process.exit(1); }
for (const f of fs.readdirSync(dir).filter((n) => n.endsWith('.qdl'))) {
  const p = path.join(dir, f);
  const d = fs.readFileSync(p);
  const magic = d.toString('latin1', 0, 4);
  if (magic === 'QBM2') { console.log(f, '変換済み'); continue; }
  if (magic !== 'QBM1') throw new Error(f + ': 形式が不明です');
  const w = d.readInt32LE(4), h = d.readInt32LE(8), n = d.readInt32LE(12);
  const planar = zlib.brotliDecompressSync(d.subarray(16));
  if (planar.length !== w * h * n * 4) throw new Error(f + ': 展開サイズが合いません');
  const comp = zlib.deflateRawSync(planar, { level: 9 });
  if (!zlib.inflateRawSync(comp).equals(planar)) throw new Error(f + ': 検算が合いません');
  const head = Buffer.from(d.subarray(0, 16)); head.write('QBM2', 0, 'latin1');
  fs.writeFileSync(p, Buffer.concat([head, comp]));
  console.log(f, (d.length / 1e6).toFixed(2) + 'MB ->', ((16 + comp.length) / 1e6).toFixed(2) + 'MB');
}
