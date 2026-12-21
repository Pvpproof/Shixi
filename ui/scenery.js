// One location throughout the day. Cross-fade only during the four light changes.
// The application clock drives this file, so background windows do not need a timer.
(() => {
  'use strict';
  const root=document.documentElement;
  const periods=[
    [300,355,'night','dawn'], [465,540,'dawn','day'],
    [990,1065,'day','dusk'], [1110,1170,'dusk','night']
  ];
  let fixed='auto', foreground=true;
  const minute=d=>d.getHours()*60+d.getMinutes();
  function phase(min){
    if(fixed!=='auto')return [fixed];
    for(const [from,to,early,late] of periods){
      if(min<=from)return [early];
      if(min<to){
        const f=(min-from)/(to-from);
        return [early,late,f*f*(3-2*f)];
      }
    }
    return ['night'];
  }
  function layer(a,b,t){
    return '<span class="lake-plane lake-'+a+'"></span>'+
      (b?'<span class="lake-plane lake-'+b+'" style="opacity:'+t.toFixed(5)+'"></span>':'');
  }
  function dots(points,stars=false){
    return points.map(([x,y,w],i)=>'<i class="'+(stars?'lake-star':'')+'" style="--x:'+x+'%;--y:'+y+'%;--w:'+w+'px;--period:'+(2.9+i%4*.75)+'s;--phase:-'+(i*2.09+.8).toFixed(2)+'s"></i>').join('');
  }
  const ripples=dots([[53,80,10],[62,94,12],[69,86,13],[74,91,18],[81,82,8],[84,87,16],[88,94,22],[92,78,10],[96,89,15],[58,88,7]]);
  const stars=dots([[47,23,1],[53,16,2],[58,29,1],[67,20,1],[76,9,2],[93,17,1],[83,19,1]],true);
  window.scenery=min=>{
    const [a,b,t]=phase(min);
    return '<span class="scenery" aria-hidden="true" data-lake="'+(t>=.5?b:a)+'" data-layers="'+(b?a+' '+b:a)+'">'+
      '<span class="lake-sky">'+layer(a,b,t)+'</span><span class="lake-air"></span>'+
      '<span class="lake-reflections">'+ripples+'</span><span class="lake-constellation">'+stars+'</span></span>';
  };
  window.lakeSeconds=()=>'<span class="watch-seconds mono" aria-hidden="true"><svg viewBox="0 0 32 32" fill="none" stroke="currentColor" stroke-width="1.8"><circle cx="16" cy="16" r="14" opacity=".17"/><circle class="lake-sect" cx="16" cy="16" r="14" pathLength="60"/></svg><span></span></span>';
  let ring=null, last=0;
  window.syncLakeClock=(d=new Date())=>{
    if(document.hidden||!foreground)return;
    const view=document.querySelector('.watch .scenery');
    if(!view)return;
    const second=d.getSeconds()+d.getMilliseconds()/1000;
    const [a,b,t]=phase(minute(d)+second/60), group=b?a+' '+b:a;
    const theme=t>=.5?b:a;
    if(view.dataset.lake!==theme)view.dataset.lake=theme;
    if(view.dataset.layers!==group){
      view.dataset.layers=group;
      view.querySelector('.lake-sky').innerHTML=layer(a,b,t);
    }else if(b)view.querySelector('.lake-plane:last-child').style.opacity=t.toFixed(5);
    const dial=view.parentNode.querySelector('.watch-seconds');
    if(!dial)return;
    const time=d.getTime();
    if(dial!==ring||time<last||time-last>1600||d.getSeconds()===0){
      // Re-align an existing dial after sleep or a clock adjustment. Changing
      // the negative CSS delay alone would leave its old play time in place.
      dial.style.setProperty('--elapsed','-'+second+'s');
      const arc=dial.querySelector('.lake-sect');
      if(dial===ring||last===0)for(const anim of arc.getAnimations())anim.currentTime=0;
      ring=dial;
    }
    last=time;
    const digits=String(d.getSeconds()).padStart(2,'0');
    if(dial.lastElementChild.textContent!==digits)dial.lastElementChild.textContent=digits;
  };
  window.setLakeScene=(scene='auto',motion=true)=>{
    fixed=['dawn','day','dusk','night'].includes(scene)?scene:'auto';
    root.dataset.motion=motion?'on':'off';
    last=0;
    window.syncLakeClock();
  };
  function visibility(){
    root.toggleAttribute('data-paused',document.hidden||!foreground);
    last=0;
    if(foreground&&!document.hidden)window.syncLakeClock();
  }
  document.addEventListener('visibilitychange',visibility);
  window.addEventListener('shixi:visible',e=>{foreground=e.detail!==false;visibility();});
  visibility();
})();
