import { dotnet } from './_framework/dotnet.js';
const {getAssemblyExports,getConfig,runMain}=await dotnet.create();
const config=getConfig();
const exports=await getAssemblyExports(config.mainAssemblyName);
await runMain();
const api=exports.VisualApi;
const canvas=document.querySelector('canvas'),ctx=canvas.getContext('2d');
const startupMs=performance.now();
function paint(data){
 ctx.fillStyle='#10151d';ctx.fillRect(0,0,canvas.width,canvas.height);
 ctx.fillStyle='#61d8cc';
 for(let i=0;i<data.length;i+=2)ctx.fillRect((data[i]+1)*400,(data[i+1]+1)*250,2,2);
}
function stats(values){
 const sorted=[...values].sort((a,b)=>a-b);
 return {count:values.length,p50:sorted[Math.ceil(sorted.length*.5)-1],p95:sorted[Math.ceil(sorted.length*.95)-1],p99:sorted[Math.ceil(sorted.length*.99)-1],max:sorted.at(-1)};
}
function createJsReference(count,seed){
 const points=[],packed=new Array(count*2);
 const next=()=>{seed=(Math.imul(seed,1664525)+1013904223)>>>0;return seed/4294967296;};
 for(let i=0;i<count;i++)points.push({x:next()*2-1,y:next()*2-1,vx:next()*.4-.2,vy:next()*.4-.2});
 return {
 Step(dt){for(const p of points){
  p.x+=p.vx*dt;p.y+=p.vy*dt;
  if(p.x>1){p.x=2-p.x;p.vx=-p.vx;}else if(p.x< -1){p.x=-2-p.x;p.vx=-p.vx;}
  if(p.y>1){p.y=2-p.y;p.vy=-p.vy;}else if(p.y< -1){p.y=-2-p.y;p.vy=-p.vy;}
 }},
 ReadPacked(){for(let i=0;i<count;i++){packed[2*i]=points[i].x;packed[2*i+1]=points[i].y;}return packed;}
 };
}
window.dotnetVisual={
 api,startupMs,paint,createJsReference,
 async measure(count=2000,frames=180,warmup=60,mode="dotnet"){
  if(!Number.isInteger(count)||count<1||count>50000)throw Error('Invalid point count');
  if(!Number.isInteger(warmup)||warmup<1||warmup>3600)throw Error('Invalid warmup count');
  if(!Number.isInteger(frames)||frames<1||frames>3600)throw Error('Invalid frame count');
  if(mode!=="dotnet"&&mode!=="js-reference")throw Error("Invalid mode");
  api.Reset(count,42);
  const simulation=mode==="dotnet"?api:createJsReference(count,42);
  const update=[],transfer=[],paintTime=[],frame=[];
  let prior;
  for(let i=0;i<frames+warmup;i++){
   const stamp=await new Promise(requestAnimationFrame);
   const t0=performance.now();simulation.Step(1/60);
   const t1=performance.now();const data=simulation.ReadPacked();
   const t2=performance.now();paint(data);const t3=performance.now();
   if(i>=warmup){update.push(t1-t0);transfer.push(t2-t1);paintTime.push(t3-t2);frame.push(stamp-prior);}
   prior=stamp;
  }
  const result={mode,count,frames,warmup,dt:1/60,startupMs,percentileDefinition:`nearest-rank ceil(n*p), exploratory ${frames} measured frames`,updateMs:stats(update),packAndTransferMs:stats(transfer),canvasSubmitMs:stats(paintTime),rafIntervalMs:stats(frame),packedElements:count*2,nominalPayloadBytes:count*2*8,raw:{update,transfer,paintTime,frame}};
  document.querySelector('#status').textContent=JSON.stringify({...result,raw:undefined},null,2);
  return result;
 }
};
api.Reset(2000,42);paint(api.ReadPacked());
document.querySelector('#status').textContent='Ready. Use window.dotnetVisual.measure().';
window.dotnetVisualReady=true;
