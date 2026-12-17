// Análise por segundos de um ensaio -Chaos: node chaos-timeline.mjs <pasta u10000> (lê points.csv e chaos-events.csv do k6; só dados sintéticos).
import fs from 'fs'; import readline from 'readline';
const dir=process.argv[2];
const rl=readline.createInterface({input:fs.createReadStream(`${dir}/points.csv`)});
const sec={}; let hdr=null;
for await (const line of rl){ if(!hdr){hdr=line.split(',');continue;}
 const c=line.split(','); const m=c[0]; const t=+c[1]; if(m!=='http_reqs'&&m!=='http_req_duration')continue;
 const s=sec[t]??={ok:0,e429:0,e503:0,e5xx:0,fail:0,d:[]};
 if(m==='http_reqs'){ const st=+c[13]; if(!st) s.fail++; else if(st===429)s.e429++; else if(st===503)s.e503++; else if(st>=500)s.e5xx++; else s.ok++; }
 else s.d.push(+c[2]); }
const ts=Object.keys(sec).map(Number).sort((a,b)=>a-b); const t0=ts[0];
const ev=fs.readFileSync(`${dir}/chaos-events.csv`,'utf8').trim().split('\n').slice(1).map(l=>{const [u,t,e]=l.split(',');return [Math.round(Date.parse(u)/1000)-t0,e]});
console.log('eventos (s desde o início):',JSON.stringify(ev));
for(let i=0;i<ts.length;i+=5){ const agg={ok:0,e429:0,e503:0,e5xx:0,fail:0,d:[]}; for(let j=i;j<Math.min(i+5,ts.length);j++){const s=sec[ts[j]];for(const k of ['ok','e429','e503','e5xx','fail'])agg[k]+=s[k];agg.d.push(...s.d)}
 agg.d.sort((a,b)=>a-b); const p95=agg.d.length?agg.d[Math.floor(agg.d.length*.95)].toFixed(0):'-';
 console.log(`t=${String(ts[i]-t0).padStart(3)}s ok=${agg.ok} 429=${agg.e429} 503=${agg.e503} 5xx=${agg.e5xx} semresposta=${agg.fail} p95=${p95}ms`)}
