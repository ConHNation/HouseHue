// RGB selects hue and saturation. Master controls brightness.
export function state([master,r,g,b,white,time,black]) {
  const duration=black>=128 ? 0 : time*100;
  if(!master || black>=128) return {on:{on:false},dynamics:{duration}};
  const result={on:{on:true},dimming:{brightness:Math.max(1,Math.round(master*1000/255)/10)},dynamics:{duration}};
  if(!(r||g||b)) result.color_temperature={mirek:Math.round(153+347*white/255)};
  else {
    const [R,G,B]=[r,g,b].map(x=>x/255).map(x=>x<=.04045?x/12.92:((x+.055)/1.055)**2.4);
    const X=.664511*R+.154324*G+.162028*B;
    const Y=.283881*R+.668433*G+.047685*B;
    const Z=.000088*R+.07231*G+.986039*B;
    result.color={xy:{x:X/(X+Y+Z),y:Y/(X+Y+Z)}};
  }
  return result;
}

// Coalesce changing frames, serialize requests and retry only the current target.
export function controller(send, interval=1000) {
  let target, last, busy=false, timer, next=0, seen=0;
  async function pump(){
    clearTimeout(timer);
    if(busy || target===last || Date.now()-seen>5000) return;
    const urgent=JSON.parse(target).on.on===false && JSON.parse(target).dynamics.duration===0;
    if(!urgent && next>Date.now()) {
      timer=setTimeout(pump,next-Date.now());
      return;
    }
    const current=target;
    busy=true;
    next=Date.now()+interval;
    try { await send(JSON.parse(current)); last=current; }
    catch(e) {
      console.error('Command failed:',e.message);
      last=undefined;
      next=Date.now()+2000;
      busy=false;
      timer=setTimeout(pump,2000);
      return;
    }
    busy=false;
    pump();
  }
  return frame=>{
    seen=Date.now();
    const value=JSON.stringify(state(frame));
    if(value===target) return;
    target=value;
    pump();
  };
}
