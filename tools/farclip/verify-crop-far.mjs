import fs from 'node:fs'; // 用法：先用 rc.mjs 的 export_named_views 匯出到 out/，再 node verify-crop-far.mjs（需 Revit 已開、REVIT_MCP_PORT 外掛埠 9333）
const nv=JSON.parse(fs.readFileSync('out/named_views.json','utf8'));
const port='9333';
function call(cmd,params){return new Promise((res,rej)=>{const id='m'+Math.random();const ws=new WebSocket('ws://localhost:'+port);
ws.onopen=()=>ws.send(JSON.stringify({CommandName:cmd,Parameters:params,RequestId:id}));
ws.onmessage=e=>{const r=JSON.parse(e.data);if(r.RequestId!==id)return;ws.close();res(r)};ws.onerror=rej;});}
const rows=[];
for(const v of nv.views.filter(v=>v.isPerspective)){
  await call('set_active_view',{viewId:v.viewId}); const r=await call('viewsync_debug_fov',{});
  const b=r.Data?.before;
  const farFt=b?-b.cropMin[2]:null;
  rows.push({name:v.name,farClipMeters:v.farClipMeters??null,cropFarFt:farFt,cropFarM:farFt?+(farFt*0.3048).toFixed(3):null,cropActive:b?.cropBoxActive});
}
console.table(rows);
fs.writeFileSync('m3_rows.json',JSON.stringify(rows,null,1));
