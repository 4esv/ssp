// An old page of four days, kept with no script in it. Does the plain address keep it, and does one reload replace it?
import http from 'node:http';
import { chromium, firefox, webkit } from 'playwright';
let release = 1;
http.createServer((q, r) => {
  if (q.url !== '/') { r.writeHead(404); return r.end(); }
  const tag = `"r${release}"`;
  const h = { ETag: tag, 'Last-Modified': new Date(Date.now() - (release === 1 ? 4 * 864e5 : 0)).toUTCString(), 'Content-Type': 'text/html' };
  if (q.headers['if-none-match'] === tag) { r.writeHead(304, h); return r.end(); }
  r.writeHead(200, h); r.end(`<title>release ${release}</title>`);
}).listen(5097);
for (const [name, type] of Object.entries({ chromium, firefox, webkit })) {
  release = 1;
  const b = await type.launch(), c = await b.newContext();
  const a = await c.newPage(); await a.goto('http://127.0.0.1:5097/');
  release = 2;
  const p = await c.newPage(); await p.goto('http://127.0.0.1:5097/');
  const plain = await p.title(); await p.reload();
  const after = await p.title();
  const n = await c.newPage(); await n.goto('http://127.0.0.1:5097/');
  console.log('RESULT', name, '| plain:', plain, '| after reload:', after, '| next visit:', await n.title());
  await b.close();
}
process.exit(0);
