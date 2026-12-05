import fs from 'node:fs';
function call(cmd,params){return new Promise((res,rej)=>{const id='m'+Math.random();const ws=new WebSocket('ws://localhost:' + (process.env.REVIT_MCP_PORT || '9333'));
ws.onopen=()=>ws.send(JSON.stringify({CommandName:cmd,Parameters:params,RequestId:id}));
ws.onmessage=e=>{const r=JSON.parse(e.data);if(r.RequestId!==id)return;ws.close();res(r)};ws.onerror=rej;});}
const camId=850643, uid='487309ac-3af1-4fab-a7bb-9b30a3910b36-000cfad3';
const out=[];
for(const cm of [5000, 30, 49, 51, 250000, 200000, 199999]){
  const s=await call('set_camera_pose',{cameraId:camId,farClipCm:cm});
  const e=await call('export_named_views',{outputDir:'C:/Temp/imrevitfarclip/out_edge',originOffsetMeters:[0,0,0],uniqueIds:[uid]});
  const v=e.Data?.views?.[0];
  out.push({setFarClipCm:cm,setOk:s.Success,setErr:s.Error,farClipMeters:v?.farClipMeters??'(omit)'});
}
console.table(out);
fs.writeFileSync('edge_rows.json',JSON.stringify(out,null,1));
