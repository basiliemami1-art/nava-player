// The collector as a Cloudflare Worker with a D1 database: nothing to keep running at home.
// Not deployed by any workflow. README.md lists the steps. Two addresses:
//   POST /collect   one count from the website
//   GET  /export    all totals, for insights.mjs pull. Needs the private key (secret EXPORT_KEY).
// The request's address, user agent and time of day are neither read nor stored.
import { accept, INCREMENT, MAX_BODY, ORIGIN, refuse, today } from './core.mjs';

const answer = (status, body = null, headers = {}) => new Response(body, { status, headers: { 'Cache-Control': 'no-store', ...headers } });

async function same(a, b) {
  const hash = (s) => crypto.subtle.digest('SHA-256', new TextEncoder().encode(s));
  const [x, y] = (await Promise.all([hash(a), hash(b)])).map((h) => new Uint8Array(h));
  return x.reduce((d, v, i) => d | (v ^ y[i]), 0) === 0; // takes as long for a near miss as for a far one
}

export default {
  async fetch(request, env) {
    const { pathname } = new URL(request.url), h = (name) => request.headers.get(name);
    if (pathname === '/collect') {
      const no = refuse({ method: request.method, origin: h('origin'), dnt: h('dnt'), gpc: h('sec-gpc'), length: Number(h('content-length')), type: h('content-type') });
      if (no) return answer(no);
      const text = await request.text();
      const row = text.length <= MAX_BODY && accept(text);
      if (!row) return answer(400);
      await env.DB.prepare(INCREMENT).bind(today(), row.page, row.lang, row.source, row.event).run();
      return answer(204, null, { 'Access-Control-Allow-Origin': ORIGIN, Vary: 'Origin' });
    }
    if (pathname === '/export' && request.method === 'GET') {
      const key = /^Bearer (.+)$/.exec(h('authorization') || '')?.[1];
      if (!env.EXPORT_KEY || !key || !(await same(key, env.EXPORT_KEY))) return answer(401);
      const { results } = await env.DB.prepare('SELECT day,page,lang,source,event,n FROM counts ORDER BY day').all();
      return answer(200, JSON.stringify(results), { 'Content-Type': 'application/json' });
    }
    return answer(404);
  },
};
