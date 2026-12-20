// Crea compartir/index.html: una copia de ranking.html solo para ver (celular, amigos),
// con los .txt de hoy metidos dentro. Uso:  node app/compartir.js
const fs = require('fs'), path = require('path');
const root = path.join(__dirname, '..');
const out = path.join(root, 'compartir', 'index.html');

const files = fs.readdirSync(root).filter(n => /GOTY.*?\d{4}.*\.txt$/i.test(n)).sort()
  .map(name => {
    const buf = fs.readFileSync(path.join(root, name));
    let text;
    try { text = new TextDecoder('utf-8', { fatal: true }).decode(buf); }
    catch { text = new TextDecoder('windows-1252').decode(buf); }
    return { name, text };
  });

const fecha = new Date().toLocaleDateString('es', { day: 'numeric', month: 'short', year: 'numeric' }).replace('.', '');
const json = JSON.stringify(files).replace(/</g, '\\u003c');
const set = (src, tag, val) => {
  const re = new RegExp('/\\*' + tag + '\\*/[\\s\\S]*?/\\*END\\*/');
  if (!re.test(src)) throw new Error('No encontré /*' + tag + '*/ en ranking.html');
  return src.replace(re, () => '/*' + tag + '*/' + val + '/*END*/');
};

let html = fs.readFileSync(path.join(root, 'ranking.html'), 'utf8');
html = set(html, 'SNAPSHOT', json);
html = set(html, 'SNAPDATE', JSON.stringify(fecha));
html = set(html, 'SOLO', 'true');
fs.mkdirSync(path.dirname(out), { recursive: true });
fs.writeFileSync(out, html);
console.log(`Listo: ${files.length} años, fecha ${fecha} → ${path.relative(root, out)}`);
