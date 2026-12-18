import {listen} from './artnet.mjs';
import {controller} from './control.mjs';
import {isIPv4} from 'node:net';
import https from 'node:https';
import fs from 'node:fs';
import os from 'node:os';
import {createInterface} from 'node:readline/promises';

const file=os.homedir()+'/.househue.json';
const [mode,ip,source=ip,u='0',a='1']=process.argv.slice(2);
if(!isIPv4(ip||'')) throw Error('Use node house.mjs pair BRIDGE_IP or preview/live MAC_IP [MA_IP] [universe] [address]');
let config={ip};
function request(path,body,method='GET'){
  return new Promise((resolve,reject)=>{
    // Trust on first pairing. Check the saved certificate before sending the key.
    const req=https.request({hostname:config.ip,path,method,agent:false,rejectUnauthorized:false,
      headers:{'Content-Type':'application/json',...(config.key?{'hue-application-key':config.key}:{})}},res=>{
      let raw='';
      res.on('data',b=>raw+=b);
      res.on('end',()=>{
        try {
          const data=JSON.parse(raw);
          const error=data.errors?.[0] || data[0]?.error;
          if(error || res.statusCode>=300) throw Error(error?.description||'HTTP '+res.statusCode);
          resolve(data.data??data);
        } catch(e){reject(e)}
      });
      res.on('error',reject);
    });
    req.on('error',reject);
    req.setTimeout(3500,()=>req.destroy(Error('Bridge timeout')));
    req.on('socket',s=>s.once('secureConnect',()=>{
      const pin=s.getPeerCertificate().fingerprint256;
      if(!pin || (config.pin && pin!==config.pin)) return req.destroy(Error('Bridge certificate changed. Verify bridge and pair again.'));
      config.pin=pin;
      req.end(body?JSON.stringify(body):undefined);
    }));
  });
}
const base='/clip/v2/resource/';
if(mode==='pair'){
  const rl=createInterface({input:process.stdin,output:process.stdout});
  await rl.question('Press the Hue Bridge button, then press Return here. ');
  const response=await request('/api',{devicetype:'househue#ma3'},'POST');
  config.key=response[0].success.username;
  const rooms=[...await request(base+'zone'),...await request(base+'room')].filter(x=>x.services.some(s=>s.rtype==='grouped_light'));
  rooms.forEach((r,i)=>console.log(i+1,r.type,r.metadata.name));
  const room=rooms[Number(await rl.question('Choose the number of the ONE target zone or room: '))-1];
  rl.close();
  if(!room) throw Error('No valid group chosen');
  config.group=room.services.find(s=>s.rtype==='grouped_light').rid;
  config.name=room.metadata.name;
  fs.writeFileSync(file,JSON.stringify(config),{mode:0o600});
  console.log('Saved',config.name);
} else {
  if(!['preview','live'].includes(mode)||!isIPv4(source)|| !Number.isInteger(+u)||+u<0||+u>32767||!Number.isInteger(+a)||+a<1||+a>506) throw Error('Check mode, source IP, universe and start address');
  const live=mode==='live';
  if(live){
    config=JSON.parse(fs.readFileSync(file));
    await request(base+'grouped_light/'+config.group);
    console.log('LIVE group:',config.name);
  }
  const update=controller(async body=>{
    console.log(mode,JSON.stringify(body));
    if(live) await request(base+'grouped_light/'+config.group,body,'PUT');
  });
  let last=0;
  const socket=listen(ip,source,+u,+a,frame=>{
    if(!last) console.log('ArtDMX received',frame);
    last=Date.now();
    update(frame);
  });
  socket.on('listening',()=>console.log(mode,ip,'UDP 6454 from',source,'universe',u,'start',a));
  socket.on('error',e=>{console.error(e.message);process.exit(1)});
  setInterval(()=>{
    if(!last || Date.now()-last>5000) {
      console.warn('No recent matching ArtDMX. Holding last look.');
      last=0;
    }
  },6000);
}
