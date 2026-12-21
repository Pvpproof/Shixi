// Called by the existing clock and paint paths. Never change the schedule,
// measure layout, move the viewport or start a timer of our own.
(() => {
  'use strict';
  let line=null, active=null, previous=0;

  function mark(node,property,value,smooth){
    node.style.setProperty(property,value);
    node.toggleAttribute('data-passage-smooth',smooth);
  }
  function clear(node,property){
    if(!node?.isConnected)return;
    node.style.removeProperty(property);
    node.removeAttribute('data-passage-smooth');
  }

  window.updatePassage=({date,today,now,instant,ppm,items})=>{
    if(document.hidden)return;
    const ms=instant.getTime();
    const fraction=(instant.getSeconds()*1000+instant.getMilliseconds())/60000;
    // A new layout or a clock jump should take effect immediately.
    const smooth=ms>previous&&ms-previous<1600;
    previous=ms;

    let needle=null, current=null;
    if(date===today&&Number.isFinite(ms)){
      // The full view stays mounted under the mini window. Only touch the
      // active projection, including when the mini task tab has no agenda.
      if(document.querySelector('#mini .mini-list')){
        current=document.querySelector('#mini .mini-row.is-now .mini-slot:not(.open,.complete)');
      }else if(!document.getElementById('timeline')?.hidden){
        needle=document.querySelector('#track .nowline');
        current=document.querySelector('#track .event.live:not(.complete)');
      }else{
        current=document.querySelector('#outline .agenda-entry.is-now:not(.complete)');
      }
    }

    if(line!==needle)clear(line,'--passage-y');
    if(needle)mark(needle,'--passage-y',(fraction*ppm).toFixed(5)+'px',smooth&&needle===line);
    line=needle;

    let task;
    if(current){
      const id=Number(current.dataset.item??current.querySelector('.mini-title')?.dataset.id);
      task=items.find(t=>t.id===id&&!t.done&&t.start!=null&&t.start<=now&&now<t.start+t.mins);
    }
    if(!task)current=null;
    if(active!==current)clear(active,'--passage-ratio');
    if(current){
      const ratio=(now-task.start+fraction)/task.mins;
      mark(current,'--passage-ratio',ratio.toFixed(8),smooth&&current===active);
    }
    active=current;
  };
})();
