// Serves a built site on this computer the way GitHub Pages does: under /nava-player/, with gzip and the 404 page.
//   node .github/scripts/serve-site.mjs _site [port]      then open http://localhost:8417/nava-player/
import { createServer } from 'node:http';
import { createReadStream, existsSync, readFileSync, statSync } from 'node:fs';
import { extname, join, resolve, sep } from 'node:path';
import { gzipSync } from 'node:zlib';

const root = resolve(process.argv[2] ?? '_site'), port = Number(process.argv[3] ?? 8417), base = '/nava-player/';
const TYPES = { '.html': 'text/html; charset=utf-8', '.css': 'text/css; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.json': 'application/json', '.webmanifest': 'application/manifest+json', '.xml': 'application/xml', '.txt': 'text/plain; charset=utf-8', '.svg': 'image/svg+xml', '.avif': 'image/avif', '.webp': 'image/webp', '.jpg': 'image/jpeg', '.png': 'image/png', '.ico': 'image/x-icon', '.woff2': 'font/woff2', '.mp4': 'video/mp4', '.webm': 'video/webm', '.vtt': 'text/vtt; charset=utf-8' };
const TEXT = /^(text|application\/(json|manifest|xml)|image\/svg)/;
const packed = new Map();   // path + time of change → gzip

createServer((req, res) => {
  const url = new URL(req.url, 'http://localhost');
  if (url.pathname === '/' || url.pathname === '/nava-player') return res.writeHead(301, { Location: base }).end();
  let file = url.pathname.startsWith(base) ? resolve(root, decodeURIComponent(url.pathname.slice(base.length))) : join(root, '404.html'), status = 200;
  if (file !== root && !file.startsWith(root + sep)) return res.writeHead(403).end();
  if (existsSync(file) && statSync(file).isDirectory()) {
    if (!url.pathname.endsWith('/')) return res.writeHead(301, { Location: url.pathname + '/' }).end();
    file = join(file, 'index.html');
  }
  if (!existsSync(file) || !url.pathname.startsWith(base)) { file = join(root, '404.html'); status = 404; }
  const type = TYPES[extname(file).toLowerCase()] ?? 'application/octet-stream', { size, mtimeMs } = statSync(file);
  const head = { 'Content-Type': type, 'Cache-Control': 'max-age=600', 'Accept-Ranges': 'bytes', Vary: 'Accept-Encoding' };
  if (TEXT.test(type) && /\bgzip\b/.test(req.headers['accept-encoding'] ?? '')) {
    const key = file + mtimeMs;
    if (!packed.has(key)) packed.set(key, gzipSync(readFileSync(file)));
    const body = packed.get(key);
    return res.writeHead(status, { ...head, 'Content-Encoding': 'gzip', 'Content-Length': body.length }).end(req.method === 'HEAD' ? undefined : body);
  }
  const range = /^bytes=(\d*)-(\d*)$/.exec(req.headers.range ?? '');
  let start = 0, end = size - 1;
  if (range && status === 200 && (range[1] || range[2])) {
    if (range[1]) { start = Number(range[1]); if (range[2]) end = Math.min(end, Number(range[2])); } else start = Math.max(0, size - Number(range[2]));
    if (start > end) return res.writeHead(416, { 'Content-Range': `bytes */${size}` }).end();
    status = 206; head['Content-Range'] = `bytes ${start}-${end}/${size}`;
  }
  res.writeHead(status, { ...head, 'Content-Length': end - start + 1 });
  if (req.method === 'HEAD') return res.end();
  createReadStream(file, { start, end }).on('error', () => res.destroy()).pipe(res);
}).listen(port, '127.0.0.1', () => console.log(`http://localhost:${port}${base}`));
