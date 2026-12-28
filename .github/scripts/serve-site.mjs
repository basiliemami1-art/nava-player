// Serves a built site on this computer the way GitHub Pages does: under /nava-player/, with gzip and the 404 page.
//   node .github/scripts/serve-site.mjs _site [port]      then open http://localhost:8417/nava-player/
import { createServer } from 'node:http';
import { closeSync, createReadStream, fstatSync, openSync, readFileSync } from 'node:fs';
import { extname, join, resolve, sep } from 'node:path';
import { gzipSync } from 'node:zlib';

const root = resolve(process.argv[2] ?? '_site'), port = Number(process.argv[3] ?? 8417), base = '/nava-player/';
const TYPES = { '.html': 'text/html; charset=utf-8', '.css': 'text/css; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.json': 'application/json', '.webmanifest': 'application/manifest+json', '.xml': 'application/xml', '.txt': 'text/plain; charset=utf-8', '.svg': 'image/svg+xml', '.avif': 'image/avif', '.webp': 'image/webp', '.jpg': 'image/jpeg', '.png': 'image/png', '.ico': 'image/x-icon', '.woff2': 'font/woff2', '.mp4': 'video/mp4', '.webm': 'video/webm', '.vtt': 'text/vtt; charset=utf-8' };
const TEXT = /^(text|application\/(json|manifest|xml)|image\/svg)/;
const packed = new Map();   // path + time of change → gzip

/** An open file with its size and time, or null. Everything after this uses the open file, so a build that replaces it meanwhile cannot mix two versions. */
function open(path) {
  let fd;
  try { fd = openSync(path, 'r'); } catch { return null; } // missing, or a folder on Windows
  const s = fstatSync(fd);
  if (s.isFile()) return { fd, path, size: s.size, mtimeMs: s.mtimeMs };
  closeSync(fd);
  return null;
}

createServer((req, res) => {
  const url = new URL(req.url, 'http://localhost');
  if (url.pathname === '/' || url.pathname === '/nava-player') return res.writeHead(301, { Location: base }).end();
  let path;
  try { path = url.pathname.startsWith(base) ? resolve(root, decodeURIComponent(url.pathname.slice(base.length))) : join(root, '404.html'); } catch { return res.writeHead(400).end(); }
  if (path !== root && !path.startsWith(root + sep)) return res.writeHead(403).end();
  let status = 200, file = url.pathname.endsWith('/') ? open(join(path, 'index.html')) : open(path);
  if (!file && !url.pathname.endsWith('/')) {
    const index = open(join(path, 'index.html'));
    if (index) { closeSync(index.fd); return res.writeHead(301, { Location: url.pathname + '/' }).end(); }
  }
  if (!url.pathname.startsWith(base)) status = 404;
  if (!file) { file = open(join(root, '404.html')); status = 404; }
  if (!file) return res.writeHead(404).end();
  const { fd, size, mtimeMs } = file, done = () => closeSync(fd);
  const type = TYPES[extname(file.path).toLowerCase()] ?? 'application/octet-stream';
  const head = { 'Content-Type': type, 'Cache-Control': 'max-age=600', 'Accept-Ranges': 'bytes', Vary: 'Accept-Encoding' };
  if (TEXT.test(type) && /\bgzip\b/.test(req.headers['accept-encoding'] ?? '')) {
    const key = file.path + mtimeMs;
    if (!packed.has(key)) packed.set(key, gzipSync(readFileSync(fd)));
    done();
    const body = packed.get(key);
    return res.writeHead(status, { ...head, 'Content-Encoding': 'gzip', 'Content-Length': body.length }).end(req.method === 'HEAD' ? undefined : body);
  }
  const range = /^bytes=(\d*)-(\d*)$/.exec(req.headers.range ?? '');
  let start = 0, end = size - 1;
  if (range && status === 200 && (range[1] || range[2])) {
    if (range[1]) { start = Number(range[1]); if (range[2]) end = Math.min(end, Number(range[2])); } else start = Math.max(0, size - Number(range[2]));
    if (start > end) { done(); return res.writeHead(416, { 'Content-Range': `bytes */${size}` }).end(); }
    status = 206; head['Content-Range'] = `bytes ${start}-${end}/${size}`;
  }
  res.writeHead(status, { ...head, 'Content-Length': end - start + 1 });
  if (req.method === 'HEAD' || size === 0) { done(); return res.end(); }
  const part = createReadStream(null, { fd, start, end }); // closes the file at its end, or when the visitor leaves
  part.on('error', () => res.destroy()).pipe(res);
  res.on('close', () => part.destroy());
}).listen(port, '127.0.0.1', () => console.log(`http://localhost:${port}${base}`));
