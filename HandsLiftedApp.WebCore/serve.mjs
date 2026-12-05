// Dev static server for the web core: the published wwwroot, plus /fonts/ -> C:\Windows\Fonts (dev only, see wwwroot/fonts.js).
// Usage: node serve.mjs [port]   (build first: tools\web.ps1 publish)
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const roots = [
  ['/fonts/', 'C:\\Windows\\Fonts'],
  ['/', path.join(here, 'bin', 'Release', 'net10.0', 'publish', 'wwwroot')],
];
const types = { '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css', '.wasm': 'application/wasm',
  '.json': 'application/json', '.png': 'image/png', '.ttf': 'font/ttf', '.dat': 'application/octet-stream' };

http.createServer((req, res) => {
  const url = decodeURIComponent(req.url.split('?')[0]);
  for (const [prefix, dir] of roots) {
    if (!url.startsWith(prefix)) continue;
    const file = path.join(dir, url.slice(prefix.length) || 'index.html');
    if (!file.startsWith(dir) || !fs.existsSync(file) || fs.statSync(file).isDirectory()) continue;
    res.writeHead(200, { 'Content-Type': types[path.extname(file)] ?? 'application/octet-stream', 'Cache-Control': 'no-store' });
    fs.createReadStream(file).pipe(res);
    return;
  }
  res.writeHead(404); res.end('not found');
}).listen(Number(process.argv[2] ?? 8124), '127.0.0.1', () => console.log('web core on http://127.0.0.1:' + (process.argv[2] ?? 8124)));
