// 最小 Revit MCP 用戶端：node rc.mjs <command> [params.json|inline-json] [out.json]
import fs from 'node:fs';
const [cmd, p, out] = process.argv.slice(2);
let params = {};
if (p) { params = p.trim().startsWith('{') ? JSON.parse(p) : JSON.parse(fs.readFileSync(p, 'utf8').replace(/^﻿/, '')); }
const port = process.env.REVIT_MCP_PORT || '9333';
const id = 'rc-' + Date.now();
const ws = new WebSocket(`ws://localhost:${port}`);
const t = setTimeout(() => { console.error('TIMEOUT'); process.exit(2); }, 280000);
ws.onopen = () => ws.send(JSON.stringify({ CommandName: cmd, Parameters: params, RequestId: id }));
ws.onmessage = (ev) => {
  const r = JSON.parse(ev.data);
  if (r.RequestId && r.RequestId !== id) return;
  clearTimeout(t);
  const s = JSON.stringify(r, null, 2);
  if (out) fs.writeFileSync(out, s);
  console.log(s.length > 6000 ? s.slice(0, 6000) + '\n...(truncated, ' + s.length + ' chars)' : s);
  ws.close(); process.exit(r.Success === false ? 1 : 0);
};
ws.onerror = (e) => { console.error('WS error', e.message || e); process.exit(3); };
