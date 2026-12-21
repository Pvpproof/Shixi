// All time arithmetic uses minutes within a local calendar date. Do not use UTC
// date strings or count 24h offsets when crossing calendar boundaries.
(() => {
'use strict';

const kit = window.shixi;
const $ = id => document.getElementById(id);
const end = t => t.start + t.mins;
const clamp = (min, max, x) => Math.max(min, Math.min(max, x));
const pad = n => String(n).padStart(2, '0');
const fmt = n => pad(Math.floor(n / 60)) + ':' + pad(n % 60);
const range = (s, e) => fmt(s) + ' – ' + fmt(e);
const spanOf = t => range(t.start, end(t));
const lengthOf = n => n >= 120 ? Math.floor(n / 60) + ' 小时' + (n % 60 ? ' ' + n % 60 + ' 分钟' : '') : n + ' 分钟';
const dayKey = d => String(d.getFullYear()).padStart(4,'0') + '-' + pad(d.getMonth()+1) + '-' + pad(d.getDate());
const parseDay = k => new Date(k + 'T12:00:00');
const minutes = d => d.getHours()*60 + d.getMinutes();
const esc = s => String(s).replace(/[&<>"']/g, v => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[v]));
const miniView = () => matchMedia('(max-width:640px)').matches;
const firstDate = '1000-01-01', lastDate = '9999-12-31';
const DAY = 1440;

const glyph={
 mini:'M3 6a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2zM14 4v16M6 12h5m-3-3 3 3-3 3',
 expand:'M3 6a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2zM14 4v16M6 12h5m-2-3-3 3 3 3',
 settings:'M4 6h5m4 0h7M4 12h10m4 0h2M4 18h2m4 0h10M13 6a2 2 0 1 1-4 0 2 2 0 1 1 4 0m5 6a2 2 0 1 1-4 0 2 2 0 1 1 4 0m-8 6a2 2 0 1 1-4 0 2 2 0 1 1 4 0',
 down:'M6 9l6 6 6-6', check:'M4 12l5 5L20 6',
 circle:'M21.5 12a9.5 9.5 0 11-19 0 9.5 9.5 0 1119 0',
 trash:'M3 6h18M9 3h6M6 6l1 15h10l1-15M10 10v7m4-7v7',
 prev:'M15 5l-7 7 7 7',next:'M9 5l7 7-7 7',plus:'M5 12h14M12 5v14',minus:'M5 12h14',close:'M6 6l12 12M18 6L6 18',
 undo:'M8 4L3 9l5 5M3 9h11a6 6 0 010 12H9',redo:'M16 4l5 5-5 5M21 9H10a6 6 0 000 12h5',
 clock:'M21 12a9 9 0 11-18 0 9 9 0 1118 0M12 7v5l3 2',timer:'M20 14a8 8 0 11-16 0 8 8 0 1116 0M10 2h4M12 6V2M18 8l2-2M12 14l3-3',
 phone:'M4 3h4l2 5-2.5 2.5a14 14 0 006 6L16 14l5 2v4a1 1 0 01-1 1C10 21 3 14 3 4a1 1 0 011-1z',
 mail:'M4 5h16a2 2 0 012 2v10a2 2 0 01-2 2H4a2 2 0 01-2-2V7a2 2 0 012-2zM2.5 7L12 14l9.5-7',
 meet:'M5 5h9a2 2 0 012 2v10a2 2 0 01-2 2H5a2 2 0 01-2-2V7a2 2 0 012-2zM16 10l5-3v10l-5-3',
 slides:'M3 4h18M5 4v12h14V4M12 16v3M9 21l3-2 3 2M8 12l3-3 2 2 3-3',
 book:'M12 6c-3-2-6-2-10-1v14c4-1 7-1 10 1 3-2 6-2 10-1V5c-4-1-7-1-10 1v14',
 package:'M3 7l9-5 9 5v10l-9 5-9-5V7zM3 7l9 5 9-5M12 12v10M7.5 4.5l9 5v4',
 folder:'M2 8V6a2 2 0 012-2h5l3 3h8a2 2 0 012 2v9a2 2 0 01-2 2H4a2 2 0 01-2-2zM2 10h20',
 pen:'M15 5l4 4M4 20l4-1L21 6l-3-3L5 16l-1 4zM11 20h10',
 done:'M21.5 12a9.5 9.5 0 11-19 0 9.5 9.5 0 1119 0M7.5 12l3 3 6-6',
 pointer:'M4 3l16 9-7 1-3 7L4 3zM14 15l5 6',
 back:'M4 8v11h16V8M12 13V3m-4 6l4 4 4-4',
 weight:'M2 10v4M5 7v10M8 5v14M8 12h8M16 5v14M19 7v10M22 10v4',
 cup:'M3 8h14v4a7 7 0 01-14 0zM17 9h2a3 3 0 010 6h-2M6 5V3m4 2V3m4 2V3M3 21h15',
 list:'M9 6h12M9 12h12M9 18h12M3 6h1M3 12h1M3 18h1',arrow:'M4 12h16M14 6l6 6-6 6'
};
function icon(name,n=18,w=1.7){return `<svg width="${n}" height="${n}" fill="none" viewBox="0 0 24 24" stroke="currentColor" stroke-width="${w}" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="${glyph[name]||glyph.list}"/></svg>`}
const logo=`<svg width="37" height="37" viewBox="0 0 38 38" class="logo" aria-hidden="true"><g fill="currentColor"><path d="M2 27L12 4h7L9 27z"/><path d="M9 34L22 4h7L16 34z"/><path d="M19 34l10-23h7L26 34z"/></g></svg>`;
const grip=`<svg class="grip" width="12" height="20" viewBox="0 0 12 20" fill="currentColor" aria-hidden="true">${[4,10,16].map(y=>`<circle cx="3" cy="${y}" r="1.3"/><circle cx="9" cy="${y}" r="1.3"/>`).join('')}</svg>`;
function btn(act,label,symbol,extra='',n=18,cl=''){return `<button type="button" class="ico ${cl}" data-action="${act}" aria-label="${label}" title="${label}" ${extra}>${icon(symbol,n)}</button>`}


const categories = {list:'事项',pen:'创作',book:'学习',meet:'会议',phone:'通话',mail:'邮件',
  slides:'演示',folder:'工作',cup:'休息',weight:'运动',package:'生活'};
const twoHands = (() => {
  const point = (i,r) => [84 + Math.sin(i*Math.PI/30)*r, 84 - Math.cos(i*Math.PI/30)*r].map(n => n.toFixed(2));
  let marks = '';
  for (let i=0; i<60; i++){
    const [x,y]=point(i,i%5 ? 71 : 65),[u,v]=point(i,75);
    marks+=`<path d="M${x} ${y}L${u} ${v}" stroke="white" stroke-width="${i%5 ? .9 : 1.8}" opacity="${i%5 ? .54 : .97}" stroke-linecap="round"/>`;
    if(i%5===0){
      const [xx,yy]=point(i,53);
      marks+=`<text x="${xx}" y="${Number(yy)+3.8}" text-anchor="middle" font-size="11.3" font-weight="500" fill="white">${i/5||12}</text>`;
    }
  }
  return `<svg class="dial" viewBox="0 0 168 168" aria-hidden="true">
    <circle cx="84" cy="84" r="81" stroke="#fff" stroke-opacity=".19" stroke-width=".8" fill="#fff" fill-opacity=".03"/>
    ${marks}<g stroke-linecap="round" stroke="#fff">
      <path class="hour-hand" d="M84 90V47" stroke-width="4"/>
      <path class="minute-hand" d="M84 92V24" stroke-width="2.4"/>
      <path class="second-hand" d="M84 97V16" stroke="#ff755a" stroke-width="1.3"/>
      <circle cx="84" cy="84" r="3.4" fill="#ff725b" stroke-width="1.6"/>
    </g></svg>`;
})();

let clockDate = new Date(), today = dayKey(clockDate), now = minutes(clockDate);
let date = today, tab = 'agenda', zoom = 1, ppm = 2, top = 0;
let selected = null, filter = null, drag = null, resize = null, grab = null;
let skipClick = false, toastTimer, ready = false, mode = miniView();
let pointer = null, autoScroll = 0, cursorTime = null;
const pages = new Map();

function model(){
  if(!pages.has(date)){
    if(pages.size>=24) pages.delete(pages.keys().next().value);
    pages.set(date,{list:kit.read(date),undo:[],redo:[]});
  }
  return pages.get(date);
}
const list = () => model().list;
const item = id => list().find(t=>t.id===id);
const scheduled = () => list().filter(t=>t.start!=null).sort((a,b)=>a.start-b.start);
const queue = () => list().filter(t=>t.start==null).sort((a,b)=>Number(a.done)-Number(b.done));
const next = () => scheduled().find(t=>date===today && end(t)>now && !t.done);
const availableFrom = () => date===today ? now : 0;
const fits = (t,[a,b]) => b-a>=t.mins;
function gaps(except=null, from=availableFrom()){
  const out=[];
  let a=from;
  for(const t of scheduled()){
    if(t.id===except) continue;
    if(t.start>a) out.push([a,t.start]);
    a=Math.max(a,end(t));
  }
  if(a<DAY) out.push([a,DAY]);
  return out;
}
function createId(){
  let id;
  do { id=crypto.getRandomValues(new Uint32Array(1))[0] & 0x7fffffff; }
  while(id===0 || item(id));
  return id;
}
function update(t){
  if(t.start!=null && !t.original) t={...t,original:{start:t.start,mins:t.mins}};
  return item(t.id) ? list().map(old=>old.id===t.id?t:old) : [t,...list()];
}
function toast(message, undo=false){
  clearTimeout(toastTimer);
  $('snack').innerHTML=`<span class="cut">${esc(message)}</span>`+(undo?'<button data-action="undo">撤销</button>':'');
  $('snack').classList.add('show');
  toastTimer=setTimeout(clearToast,3200);
}
function clearToast(){ $('snack').classList.remove('show');$('snack').textContent=''; }
function clear(){selected=null;filter=null;cursorTime=null;}
function commit(items,message,opts={}){
  const m=model();
  try{
    if(kit.save(date,items)===false) throw new Error('Unable to save');
  }catch{
    clear();paint();
    if($('modal').open && $('error')) $('error').textContent='保存失败，请检查本地存储。';
    else toast('保存失败，请检查本地存储');
    return;
  }
  // An edit replaces objects, leaving every undo snapshot immutable.
  if(opts.history){
    m[opts.history].pop();
    m[opts.history==='undo'?'redo':'undo'].push(m.list);
  }else{
    m.undo.push(m.list);
    if(m.undo.length>50) m.undo.shift();
    m.redo=[];
  }
  m.list=items;
  if($('modal').open) $('modal').close();
  clear();
  if(opts.tab) tab=opts.tab;
  if(opts.at!=null) bringIntoView(opts.at,opts.mins||0);
  paint(opts.at!=null||opts.tab!=null);
  if(opts.tab==='tasks') $('tasks').scrollTop=0;
  toast(message,!opts.history);
}
function history(move){
  const stack=model()[move];
  if(stack.length) commit(stack[stack.length-1],move==='undo'?'已撤销':'已重做',{history:move});
}
function assign(t,s){
  if(!t||!gaps(t.id,0).some(([a,b])=>s>=a&&s+t.mins<=b)) return toast('这段空档放不下该事项');
  if(t.start===s){clear();paint();return;}
  commit(update({...t,start:s}),`已安排在 ${range(s,s+t.mins)}`,{tab:'agenda',at:s,mins:t.mins});
}
function unschedule(t){
  if(!t||t.start==null) return;
  commit([{...t,start:null},...list().filter(v=>v.id!==t.id)],'已放回待安排',{tab:'tasks'});
}
function toggleDone(t){
  if(!t) return;
  const next={...t,done:!t.done};
  if(!next.done) delete next.actual;
  commit(update(next),next.done?'已完成':'已恢复为未完成');
}
function todayAnchor(){
  if(date===today) return Math.max(0,now-60);
  const first=scheduled()[0];
  return first ? Math.max(0,first.start-25) : 8*60;
}
function goDay(key){
  if(!/^\d{4}-\d{2}-\d{2}$/.test(key)||key<firstDate||key>lastDate||dayKey(parseDay(key))!==key) return;
  if($('modal').open) $('modal').close();
  clear();clearToast();date=key;tab='agenda';top=todayAnchor();paint(true);$('tasks').scrollTop=0;
}
function shiftDay(delta){
  const d=parseDay(date); d.setDate(d.getDate()+delta); goDay(dayKey(d));
}

function dateTitle(short=false){
  const dt=parseDay(date);
  const weekday='星期'+'日一二三四五六'[dt.getDay()];
  const otherYear=dt.getFullYear()!==clockDate.getFullYear();
  const year=otherYear?`<span class="year">${dt.getFullYear()} 年</span>`:'';
  return `<div class="date ${otherYear?'other-year':''}">${logo}
    <button class="date-open" title="选择日期　${date}" aria-label="选择日期，当前 ${date} ${weekday}" data-action="calendar">
    <span class="date-number">${year}${dt.getMonth()+1}<em>月</em>${dt.getDate()}<em>日</em></span>${icon('down',14)}</button>
    ${short?'':`<span class="weekday">${weekday}</span>`}</div>`;
}
function nav(){
  return `<div class="row nav-days">${btn('prev','前一天','prev',date===firstDate?'disabled':'',16)}
  <button data-action="today" class="today" title="回到今天的当前时段 · T">今天</button>
  ${btn('next','后一天','next',date===lastDate?'disabled':'',16)}</div>`;
}
function viewButtons(compact=false){
  return `${btn('mode',compact?'展开窗口':'迷你窗口',compact?'expand':'mini', '',18)}
          ${btn('settings','设置','settings','',18)}`;
}
function undoTools(){
  const m=model();
  return btn('undo','撤销 · Ctrl + Z','undo',m.undo.length?'':'disabled',16)
       + btn('redo','重做 · Ctrl + Y','redo',m.redo.length?'':'disabled',16);
}
function header(){
  $('toolbar').innerHTML=`${dateTitle()}${nav()}<div class="row toolbar-tools">
    ${undoTools()}<i class="vline"></i>
    ${btn('zoom-','缩小时间轴','minus',zoom<=.7?'disabled':'',16)}
    <button class="zoom-label mono" title="还原时间轴比例" data-action="zoom">${Math.round(zoom*100)}%</button>
    ${btn('zoom+','放大时间轴','plus',zoom>=2.5?'disabled':'',16)}
    <i class="vline"></i>${viewButtons()}</div>`;
  $('timeline').setAttribute('aria-label',date+' 的日程');
}
function clock(){
  const t=next(),n=scheduled().length,dt=parseDay(date);
  let caption='当前空闲',note='今天还没有安排';
  if(date!==today){
    caption=date<today?'过去的安排':'未来的安排';
    note=n?'共 '+n+' 项，已完成 '+scheduled().filter(t=>t.done).length+' 项':'还没有安排';
  }else if(t){
    if(t.start<=now){caption='当前安排';note=t.title}
    else note='还有 '+lengthOf(t.start-now);
  }else if(n) note='今天没有后续安排';
  return `<button class="watch" data-action="today" title="回到现在 · ${esc(note)}">
    <span class="watch-text"><span class="row watch-caption"><i class="light"></i>${caption}</span>
    <span class="watch-time">${date===today?fmt(now):pad(dt.getMonth()+1)+'.'+pad(dt.getDate())}</span>
    <span class="watch-note cut">${esc(note)}</span></span>${twoHands}</button>`;
}
function rotateClock(d){
  const dial=document.querySelector(mode?'#mini .dial':'#watch .dial');
  if(!dial) return;
  const s=d.getSeconds(),m=d.getMinutes()+s/60,h=d.getHours()+m/60;
  for(const [selector,deg] of [['hour',30*h],['minute',6*m],['second',6*s]]){
    dial.querySelector('.'+selector+'-hand').setAttribute('transform',`rotate(${deg} 84 84)`);
  }
}
function tick(){
  const d=new Date();
  rotateClock(d);
  if(!ready||drag||resize||grab!=null||document.querySelector('dialog[open]')) return;
  const key=dayKey(d),newNow=minutes(d);
  if(today===key&&newNow===now) return;
  const rolled=today!==key,follow=today===date;
  today=key;now=newNow;clockDate=d;
  if(rolled&&follow){goDay(today);return;}
  if(date===today||rolled){
    if(filter&&date===today&&filter[0]<now) filter=null;
    paint();
  }
}


function blank(){
  if(filter){
    return `<div class="blank filter-blank">
      <p>没有合适的待安排事项</p>
      <button class="new-box" data-action="new">${icon('plus',16)}在 ${fmt(filter[0])} 新建</button>
      <button class="subtle" data-action="cancel">保留空档</button></div>`;
  }
  return `<div class="blank">
    <svg class="stack" viewBox="0 0 164 124" fill="none" aria-hidden="true">
      <g stroke="#a3b9e8" stroke-linejoin="round">
        <path d="M21 43l71-20 18 67-71 20z" fill="#e2ebff"/>
        <path d="M35 28l75-8 7 73-75 8z" fill="#f4f7ff"/>
        <rect x="49" y="26" width="78" height="72" rx="5" fill="white" transform="rotate(8 88 62)"/>
      </g>
      <g transform="rotate(8 88 62)">
        <path stroke="#264ee9" stroke-width="3" d="M61 39h34"/>
        <path stroke="#cbd7f4" stroke-width="2" d="M62 58h50M62 68h36m-36 9h45"/>
        <path stroke="#3355c6" stroke-width="2" stroke-linecap="round" d="M114 33v-8a5 5 0 0 0-10 0v13a3 3 0 0 0 6 0V28"/>
      </g>
      <circle cx="122" cy="86" r="15" fill="#254de9"/>
      <path d="M122 79v14m-7-7h14" stroke="white" stroke-width="2" stroke-linecap="round"/>
    </svg>
    <p>${list().length?'暂时没有待安排事项':'这一天，从一件事开始'}</p>
    <button class="new-box" data-action="new">添加事项<kbd>N</kbd></button>
  </div>`;
}
function taskRow(t,compact=false){
  const target=compact ? (filter||gaps().find(g=>fits(t,g))) : null;
  const priority=!t.done&&!!t.original;
  const subtitle=t.done?'已完成':compact ? (target?range(target[0],target[0]+t.mins):'暂无合适空档')
    :priority?'原定 '+fmt(t.original.start)+' · 待重排':'';
  const action=compact?`data-action="quick" data-id="${t.id}"`:`data-item="${t.id}"`;
  return `<div class="task ${priority?'prio':''} ${selected===t.id?'selected':''} ${t.done?'checked':''}" ${action}
    role="button" tabindex="0" title="${esc(t.title)} · ${compact?'点击安排':'点击找空档，或拖入时间轴'}">
    ${compact?'':grip}<span class="task-glyph ${t.kind}">${icon(t.done?'done':t.kind)}</span>
    <div class="grow"><div class="task-title cut">${esc(t.title)}</div>
    ${subtitle?`<div class="task-caption cut">${subtitle}</div>`:''}</div>
    <span class="row duration"><b>${t.mins}</b>分钟</span>
    ${btn('edit','编辑事项','pen','data-id="'+t.id+'"',16,'edit')}</div>`;
}
function displayedQueue(){
  return queue().filter(t=>!filter||(!t.done&&fits(t,filter)));
}
function drawer(){
  const p=item(selected),q=displayedQueue(),head=filter?range(...filter):'待安排';
  let hint=q.length?'点击或拖动事项，查看可用空档':'点击时间轴空档，直接安排事项';
  if(filter) hint='点击事项，放入这段空档';
  else if(p) hint=gaps(selected).some(g=>fits(p,g))?'点击高亮空档放入事项':'没有足够长的空档，可调整时长';
  $('watch').innerHTML=clock();
  $('taskHead').innerHTML=`<h2>${head}</h2><span class="count">${q.length}</span>
    ${btn('new','新建事项 · N','plus','',19,'new action')}
    ${filter?btn('cancel','显示全部待安排事项','close'):''}`;
  $('tasks').innerHTML=q.length?q.map(t=>taskRow(t)).join(''):blank();
  $('hint').className='row foot-hint'+(p||filter?' picked':'');
  $('hint').innerHTML=icon('pointer',16)+`<span>${hint}</span>`+
    (p||filter?'<button data-action="cancel" title="取消选择">Esc</button>':'');
}

function ruler(){
  const pct=n=>100*n/DAY;
  let html='<div class="r-track"></div>';
  for(let n=0;n<=DAY;n+=15){
    const pos=`left:${pct(n)}%`;
    html+=`<i class="r-tick ${n%60?'short':''}" style="${pos}"></i>`;
    if(n%60===0) html+=`<span class="line-time ${n%120?'ruler-odd':''} ${n%240?'ruler-minor':''}" style="${pos}">${pad(n/60)}</span>`;
  }
  const focus=next()?.id;
  for(const t of scheduled()){
    const cl=t.done||date<today||end(t)<=availableFrom()?'old':t.id===focus?'next':'';
    html+=`<i class="r-item ${cl}" style="left:${pct(t.start)}%;width:${pct(t.mins)}%" title="${esc(t.title)}　${spanOf(t)}"></i>`;
  }
  $('ruler').innerHTML=html+'<div class="r-window" id="rWindow"></div>'+
    (date===today?`<i class="needle" style="left:${pct(now)}%"></i>`:'');
}
function span(){ return ($('timeline').clientHeight-40)/ppm; }
function onScroll(){
  if(miniView()||!ready) return;
  const el=$('rWindow');
  if(!el) return;
  top=$('timeline').scrollTop/ppm;
  const len=span();
  el.style.left=100*top/DAY+'%';
  el.style.width=100*len/DAY+'%';
  $('ruler').setAttribute('aria-valuenow',Math.round(top));
  $('ruler').setAttribute('aria-valuemin',0);
  $('ruler').setAttribute('aria-valuemax',Math.ceil(DAY-len));
  $('ruler').setAttribute('aria-valuetext',range(Math.round(top),Math.round(top+len)));
  placeHints();
}
function bringIntoView(start,mins){
  if(mode||start<top||start+mins>top+span()) top=Math.max(0,start-30);
}
const y=s=>20+s*ppm;
const height=m=>Math.max(1,m*ppm-2*space(m));
const space=m=>m*ppm>20 ? 2 : m*ppm>9 ? 1 : 0;
const pos=(s,m)=>`top:${y(s)+space(m)}px;height:${height(m)}px`;
function entry(t,focus){
  const passed=end(t)<=availableFrom()||date<today;
  const h=height(t.mins);
  const classes=['event','tint'+t.tint,t.done?'complete':'',passed||t.done?'past':t.id===focus?'is-next':'',h<24?'micro':'',h<16?'sliver':''];
  const extra=t.actual?`实际 ${spanOf(t.actual)}`:t.done?'已完成':passed?'未完成':'';
  const meta=h>=58&&extra?`<div class="event-meta mono cut">${extra}</div>`:'';
  const name=esc(t.title),attr=`data-id="${t.id}"`;
  return `<div class="${classes.join(' ')}" data-item="${t.id}" tabindex="0" role="button"
    aria-label="${name}　${spanOf(t)}　${extra}" title="${name}　${spanOf(t)}　${extra}" style="${pos(t.start,t.mins)}">
    <span class="symbol">${icon(t.done?'done':t.kind,19)}</span>
    <div class="past-stack grow"><div class="event-title cut">${name}</div>${meta}</div>
    <div class="row ops">
      ${btn('done',t.done?'标为未完成':'标为完成',t.done?'circle':'done',attr,17)}
      ${btn('back','放回待安排','back',attr,16)}${btn('edit','编辑事项','pen',attr,16)}
    </div>
    <div class="event-time mono">${spanOf(t)}</div>
    ${h>=22?'<div class="resize-handle" title="拖动调整时长 · 按 Alt 精确到分钟"></div>':''}
  </div>`;
}
function ghost(t,s,e){
  const remaining=e-s-t.mins;
  return `<span class="candidate ${height(t.mins)<24?'short':''}" style="top:0;height:${height(t.mins)}px">
    ${icon(t.kind)}<span class="grow cut">${esc(t.title)}</span><span class="mono placement">${range(s,s+t.mins)}</span>
    ${remaining>0?`<span class="remaining">余 ${lengthOf(remaining)}</span>`:''}</span>`;
}
function gapBlock([a,b],picked){
  const len=b-a, ok=!picked||fits(picked,[a,b]);
  const state=picked?(ok?'can':'cant'):filter&&filter[0]>=a&&filter[0]<b?'active':'';
  const past=date===today&&b<=now;
  let body='';
  if(picked&&ok) body=ghost(picked,a,b);
  else if(height(len)>=21) body=`<span class="slot-label">
      ${picked?icon('clock',16):`<i class="plus">${icon('plus',14)}</i>`}
      <b>${past?'补记事项':`空闲 ${lengthOf(len)}`}</b>
      ${picked?`<span>还差 ${lengthOf(picked.mins-len)}</span>`:`<span class="range mono">${range(a,b)}</span>`}
    </span>`;
  return `<button class="clear ${state} ${past?'elapsed':''}" data-gap="${a}" data-end="${b}"
    aria-label="${range(a,b)} 空闲 ${lengthOf(len)}" style="${pos(a,len)}">${body}</button>`;
}
function track(){
  if(miniView()) return;
  const tl=$('timeline'),saved=top;
  ppm=Math.max(1.85,(tl.clientHeight-40)/240)*zoom;
  let html='<div class="axis"></div>';
  for(let t=0;t<=DAY;t+=5){
    const cl=t%60===0?'hour':t%30===0?'half':t%15===0?'quarter':'';
    const label=t%30===0&&(date!==today||Math.abs(t-now)*ppm>=22)?`<span class="hr-text">${fmt(t)}</span>`:'';
    html+=`<div class="tick ${cl}" style="top:${y(t)}px">${label}</div>`;
  }
  const focus=next()?.id,p=item(selected);
  for(const t of scheduled()) if(t!==p) html+=entry(t,focus);
  for(const [a,b] of gaps(selected,0)){
    if(date===today&&a<now){
      if(!p) html+=gapBlock([a,Math.min(b,now)],null);
      if(b>now) html+=gapBlock([now,b],p);
    }else html+=gapBlock([a,b],p);
  }
  if(date===today) html+=`<div class="nowline" style="top:${y(now)}px"><span class="now-tag mono">${fmt(now)}</span></div>`;
  $('track').style.height=DAY*ppm+40+'px';
  $('track').innerHTML=html;
  tl.scrollTop=saved*ppm;
  onScroll();
}

// Keep the add control inside the visible portion of long blocks. The
// underlying interval always covers the full free range, even when scrolled.
function placeHints(){
  const p=item(selected);
  for(const el of $('track').querySelectorAll('.event')){
    const h=parseFloat(el.style.height);
    if(h<120) continue;
    const a=parseFloat(el.style.top);
    const first=Math.max(a,top*ppm),last=Math.min(a+h,(top+span())*ppm+40);
    if(first>=last) continue;
    const delta=clamp(26,h-26,(first+last)/2-a)-h/2;
    el.style.setProperty('--offset-y',delta+'px');
  }
  for(const el of $('track').querySelectorAll('.clear')){
    if(el===drag?.zone) continue;
    const a=+el.dataset.gap,b=+el.dataset.end;
    const first=Math.max(a,top),last=Math.min(b,top+span());
    if(first>=last) continue;
    const candidate=el.querySelector('.candidate');
    const label=el.querySelector('.slot-label');
    if(candidate&&p){
      const s=clamp(a,b-p.mins,Math.ceil(first/5)*5);
      positionGhost(el,s);
    }else if(label){
      const offset=Math.min((last-first)*ppm/2,41);
      label.style.top=clamp(10,Math.max(10,height(b-a)-10),(first-a)*ppm+offset-space(b-a))+'px';
    }
  }
}
function positionGhost(zone,s){
  const candidate=zone.querySelector('.candidate'),t=item(selected);
  if(!candidate||!t) return;
  candidate.style.top=(s-Number(zone.dataset.gap))*ppm+'px';
  candidate.querySelector('.placement').textContent=range(s,s+t.mins);
  zone.dataset.preview=s;
}


function small(reset=false){
  const q=displayedQueue(),from=availableFrom(),focus=next()?.id;
  const distance=$('mini').querySelector('.mini-list')?.scrollTop||0;
  let rows='';
  function slot(a,b,t){
    const current=date===today&&a<=now&&b>now;
    const title=t?esc(t.title):'空闲';
    const label=t?`data-action="edit" data-id="${t.id}"`:`data-action="mini-filter" data-id="${a}" data-end="${b}"`;
    const form=!t?'open':t.done?'complete':t.id===focus?'next':'';
    const glyph=t?t.done?'done':t.kind:'plus';
    return `<div class="mini-row ${current?'is-now':''}"><div class="mini-start">${fmt(a)}</div>
      <button class="mini-slot ${form}" ${label} title="${title}　${range(a,b)}">${icon(glyph,16)}
      <b class="cut">${title}</b><small>${lengthOf(b-a)}</small></button></div>`;
  }
  if(tab==='agenda'){
    let time=from;
    for(const t of scheduled()){
      if(end(t)<=from) continue;
      if(t.start>time) rows+=slot(time,t.start,null);
      rows+=slot(t.start,end(t),t);
      time=end(t);
    }
    if(time<DAY) rows+=slot(time,DAY,null);
    if(!scheduled().length) rows+=blank();
  }else{
    rows=q.length?q.map(t=>taskRow(t,true)).join(''):blank();
    if(filter) rows=`<button class="mini-filter" data-action="mini-tasks" title="显示所有待安排事项">${range(...filter)}${icon('close',15)}</button>`+rows;
  }
  $('mini').innerHTML=`<header class="small-head row">${dateTitle(true)}${nav()}<div class="row">${viewButtons(true)}</div></header>
    ${clock()}
    <div class="mini-tabs">
    <button data-action="mini-agenda" class="${tab==='agenda'?'chosen':''}">${date===today?'接下来':'日程'}</button>
    <button data-action="mini-tasks" class="${tab==='tasks'?'chosen':''}">待安排 <span class="count">${q.length}</span></button>
    <div class="tools">${undoTools()}${btn('new','新建事项','plus')}</div></div>
    <div class="mini-list">${rows}</div>`;
  if(!reset) $('mini').querySelector('.mini-list').scrollTop=distance;
}
function paint(reset=false){
  document.documentElement.dataset.dateKey=date;
  if(mode) small(reset);
  else {header();drawer();ruler();track();}
  rotateClock(new Date());
}
function pick(t){
  if(!t) return;
  if(t.done) return edit(t);
  if(filter&&t.start==null) return assign(t,filter[0]);
  filter=null;
  selected=selected===t.id?null:t.id;
  if(selected){
    const fitsHere=gaps(t.id).filter(g=>fits(t,g));
    if(!fitsHere.length){selected=null;return toast('没有足够长的空档，可编辑事项调整时长')}
    if(!fitsHere.some(([s,e])=>e>top&&s<top+span())) top=Math.max(0,fitsHere[0][0]-30);
  }
  paint();
}
function chooseGap(a,b){
  if(filter&&filter[0]===a&&filter[1]===b){clear();paint();return;}
  const choices=queue().filter(t=>!t.done&&fits(t,[a,b]));
  if(!choices.length) return edit(null,a,b);
  filter=[a,b];tab='tasks';paint(true);$('tasks').scrollTop=0;
}
function openDialog(markup){
  clearToast();
  $('modal').innerHTML=markup;
  if(!$('modal').open) $('modal').showModal();
}
function calendar(month=date){
  const dt=parseDay(month), pickedDay=dt.getDate();
  dt.setDate(1);
  const y=dt.getFullYear(),m=dt.getMonth()+1,first=(dt.getDay()+6)%7;
  const last=new Date(y,m,0).getDate();
  const prev=new Date(y,m-2,1),nextMonth=new Date(y,m,1);
  let days='',blanks='';
  for(let i=0;i<first;i++) blanks+='<span></span>';
  for(let n=1;n<=last;n++){
    const key=y+'-'+pad(m)+'-'+pad(n);
    const classes=[date===key?'on':'',key===today?'today-date':''];
    days+=`<button class="${classes.join(' ')}" data-action="date" data-key="${key}" aria-label="${key}" aria-pressed="${date===key}">${n}</button>`;
  }
  openDialog(`<div class="modal cal-modal">
    <div class="row spread"><h2 id="formTitle">${y} 年 ${m} 月</h2><div class="row">
      ${btn('month','上个月','prev',y===1000&&m===1?'disabled':'data-key="'+dayKey(prev)+'"')}
      ${btn('month','下个月','next',y===9999&&m===12?'disabled':'data-key="'+dayKey(nextMonth)+'"')}
      ${btn('close','关闭','close')}</div></div>
    <div class="month-grid">${Array.from('一二三四五六日').map(n=>'<span>'+n+'</span>').join('')}${blanks}${days}</div>
    <form class="row spread jump"><input aria-label="输入日期" min="${firstDate}" max="${lastDate}" type="date"
      value="${y}-${pad(m)}-${pad(Math.min(pickedDay,last))}" required><button class="action">前往</button></form>
    </div>`);
  $('modal').querySelector('form').onsubmit=e=>{e.preventDefault();goDay(e.target.elements[0].value)};
}
function readTime(v){
  if(!v) return null;
  const [h,m]=v.split(':').map(Number);
  return 60*h+m;
}
// Local defaults only. Explicit icon and colour choices always win.
const suggestions=[
  [/电话|通话|联系|回拨/,'phone',1], [/邮件|邮箱|email|e-mail/i,'mail',1],
  [/演示|幻灯|答辩|ppt/i,'slides',1], [/会议|开会|例会|面试|面谈/,'meet',1],
  [/读|学习|文献|课程|背词|复习/,'book',3], [/写作|撰写|小结|笔记|绘画/,'pen',3],
  [/午餐|早餐|晚餐|吃饭|咖啡|休息|午休|喝茶/,'cup',2],
  [/运动|散步|锻炼|健身|跑步|游泳|骑车|瑜伽/,'weight',2],
  [/快递|取件|采购|买菜/,'package',2], [/文件|资料|归档/,'folder',1]
];
function edit(t=null,s=null,b=DAY){
  const fields=t || {title:'',mins:Math.min(30,b-(s??0)),start:s,done:false,kind:'list',tint:1};
  const option=Object.entries(categories).map(([key,label])=>
    `<option value="${key}" ${fields.kind===key?'selected':''}>${label}</option>`).join('');
  const swatches=['群青','青绿','藤紫'].map((name,k)=>
    `<label class="swatch tint${k+1}" title="${name}"><input name="tint" aria-label="${name}" type="radio" value="${k+1}" ${fields.tint===k+1?'checked':''}><i></i></label>`).join('');
  const time=fields.start==null?'':fmt(fields.start);
  const previous=fields.original && (time===''||spanOf(fields.original)!==spanOf(fields));
  clear();paint();
  openDialog(`<form class="modal" id="editor" data-id="${t?.id||''}">
    <div class="row spread"><h2 id="formTitle">${t?'编辑事项':'新建事项'}</h2>
      <span class="date-note">${date}</span>${btn('close','关闭','close')}</div>
    <label class="title-label">事项名称<input name="title" type="text" placeholder="要安排什么？" value="${esc(fields.title)}" maxlength="120" autocomplete="off" required autofocus></label>
    <div class="row timing">
      <label>开始时间<input name="start" type="time" value="${time}" step="60"></label>
      <label>时长（分钟）<input name="mins" type="number" required min="1" max="1440" step="1" value="${fields.mins}"></label>
    </div>
    <div class="row timing-note"><span class="readout" id="readout"></span>
      <button type="button" data-action="unplan" class="subtle">暂不安排</button></div>
    <div class="row details"><span id="cat-icon">${icon(fields.kind)}</span>
      <select name="kind" aria-label="类别">${option}</select><div class="row palette">${swatches}</div>
    </div>
    ${previous?`<div class="original">最初计划　${spanOf(fields.original)}</div>`:''}
    <div class="row checks">
      <label><input type="checkbox" name="done" ${fields.done?'checked':''}>已完成</label>
      <label id="hasActual"><input type="checkbox" name="record" ${fields.actual?'checked':''}>记录实际时段</label>
    </div>
    <div class="row timing" id="actual">
      <label>实际开始<input type="time" name="actualStart" value="${fields.actual?fmt(fields.actual.start):time}"></label>
      <label>实际时长（分钟）<input type="number" name="actualMins" min="1" max="1440" step="1" value="${fields.actual?.mins||fields.mins}"></label>
    </div>
    <div class="form-error" role="alert" id="error"></div>
    <div class="row ops-row">
      ${t?btn('remove','删除事项','trash',`data-id="${t.id}"`,17):''}
      ${t?.start!=null?`<button type="button" class="subtle" data-id="${t.id}" data-action="back">放回待安排</button>`:''}
      <button class="action save" type="submit">保存</button>
    </div></form>`);
  const f=$('editor'),el=f.elements;
  function validate(){
    const start=readTime(el.start.value),mins=el.mins.valueAsNumber;
    const record=el.done.checked&&el.record.checked;
    $('hasActual').hidden=!el.done.checked;
    $('actual').hidden=!record;
    el.actualStart.disabled=el.actualMins.disabled=!record;
    el.actualStart.required=el.actualMins.required=record;
    $('cat-icon').innerHTML=icon(el.kind.value);
    const unscheduled=start==null;
    const clash=!unscheduled&&scheduled().find(v=>v.id!==t?.id && v.start<start+mins&&end(v)>start);
    const valid=Number.isInteger(mins)&&mins>=1&&mins<=DAY;
    let error='';
    if(!valid) error='请填写 1 至 1440 的整数分钟数。';
    else if(!unscheduled&&start+mins>DAY) error='安排跨过了午夜，请缩短时长。';
    else if(clash) error='与「'+clash.title+'」的 '+spanOf(clash)+' 冲突，请调整时间。';
    else if(record&&el.actualStart.value&&readTime(el.actualStart.value)+el.actualMins.valueAsNumber>DAY)
      error='实际时段跨过了午夜，请调整时间。';
    $('readout').textContent=unscheduled?'暂放待安排':valid&&start+mins<=DAY?'结束于 '+fmt(start+mins):'';
    f.querySelector('[data-action="unplan"]').hidden=unscheduled;
    $('error').textContent=error;
    f.querySelector('.save').textContent=t?'保存':unscheduled?'加入待安排':'添加安排';
    return !error;
  }
  let fixedKind=!!t, fixedTint=!!t;
  f.oninput=e=>{
    if(e?.target===el.kind) fixedKind=true;
    if(e?.target?.name==='tint') fixedTint=true;
    if(!t&&e?.target===el.title){
      const match=suggestions.find(([pattern])=>pattern.test(el.title.value));
      if(!fixedKind) el.kind.value=match?.[1]||'list';
      if(!fixedTint) el.tint.value=String(match?.[2]||1);
    }
    validate();
  };
  f.onchange=validate;
  f.onsubmit=e=>{
    e.preventDefault();
    if(!validate()) return;
    const title=el.title.value.trim();
    if(!title||title.length>120){$('error').textContent='请填写 1 至 120 个字符的事项名称。';el.title.focus();return;}
    const result={
      id:t?.id||createId(),title,mins:el.mins.valueAsNumber,start:readTime(el.start.value),
      kind:el.kind.value,tint:+el.tint.value,done:el.done.checked
    };
    if(t?.original) result.original=t.original;
    if(result.done&&el.record.checked) result.actual={start:readTime(el.actualStart.value),mins:el.actualMins.valueAsNumber};
    const planned=result.start!=null;
    commit(update(result),t?'已更新事项':planned?'已安排在 '+spanOf(result):'已加入待安排',
      {tab:planned?'agenda':'tasks',at:result.start,mins:result.mins});
  };
  validate();
  if(!t) el.title.focus();
}
function handleAction(button){
  const {action:a,id,key}=button.dataset;
  const t=id?item(+id):null;
  switch(a){
    case 'prev':shiftDay(-1);break;
    case 'next':shiftDay(1);break;
    case 'today':goDay(today);break;
    case 'calendar':calendar();break;
    case 'month':calendar(key);break;
    case 'date':goDay(key);break;
    case 'settings':kit.settings(date);break;
    case 'mode':kit.toggleMini();break;
    case 'undo':case 'redo':history(a);break;
    case 'zoom':case 'zoom+':case 'zoom-':{
      const z=zoom,center=top+span()/2;
      zoom=a==='zoom'?1:clamp(.7,2.5,Math.round(z*10+(a==='zoom+'?1:-1))/10);
      top=center-(center-top)*z/zoom;paint();break;
    }
    case 'cancel':clear();paint();break;
    case 'new':edit(null,filter?.[0]??null,filter?.[1]??DAY);break;
    case 'edit':if(t) edit(t);break;
    case 'close':$('modal').close();break;
    case 'back':unschedule(t);break;
    case 'done':toggleDone(t);break;
    case 'remove':
      if(t) commit(list().filter(v=>v.id!==t.id),'已删除事项');
      break;
    case 'unplan':$('editor').elements.start.value='';$('editor').oninput();break;
    case 'mini-agenda':clear();tab='agenda';paint(true);break;
    case 'mini-tasks':clear();tab='tasks';paint(true);break;
    case 'mini-filter':chooseGap(+id,+button.dataset.end);break;
    case 'quick':{
      if(!t) return;
      const g=filter||gaps().find(g=>fits(t,g));
      if(g&&!t.done) assign(t,g[0]);
      else edit(t);
      break;
    }
  }
}


// Pointer coordinates are measured against the scrollable day, not the
// viewport. Scrolling or zooming therefore cannot change the chosen date.
function timeAt(yPos,step=5){
  const rel=(yPos-$('track').getBoundingClientRect().top-20)/ppm;
  return Math.round(rel/step)*step;
}
function guessTime(zone,e,mins=0){
  const a=+zone.dataset.gap,b=+zone.dataset.end;
  if(!e.detail&&e.type==='click') return clamp(a,b-Math.max(1,mins),Number(zone.dataset.preview??Math.ceil(Math.max(top,a)/5)*5));
  if(!mins&&b-a<=90&&!e.altKey) return a;
  const unit=e.altKey?1:5;
  const target=mins?(e.clientY-ppm*mins/2):e.clientY;
  return clamp(a,b-Math.max(1,mins),timeAt(target,unit));
}
function resetHover(){
  if(pointer){
    pointer.classList.remove('over-gap');
    pointer.querySelector('.hover-label')?.remove();
    pointer=null;cursorTime=null;
  }
}
function highlight(zone,e){
  if(pointer!==zone) resetHover();
  if(!zone) return;
  pointer=zone;
  const t=item(selected);
  if(t){
    if(zone.classList.contains('can')) positionGhost(zone,guessTime(zone,e,t.mins));
    return;
  }
  const a=+zone.dataset.gap,b=+zone.dataset.end;
  if(b-a<=90&&!e.altKey) return;
  const s=guessTime(zone,e);
  if(s===cursorTime) return;
  cursorTime=s;
  let label=zone.querySelector('.hover-label');
  if(!label){
    label=document.createElement('span');
    label.className='hover-label';zone.append(label);
    zone.classList.add('over-gap');
  }
  label.style.top=clamp(0,Math.max(0,height(b-a)-26),(s-a)*ppm-13)+'px';
  const count=queue().filter(q=>!q.done&&q.mins<=b-s).length;
  label.innerHTML=icon('plus',15)+`<b>${fmt(s)}</b>${count?'安排事项':'新建事项'}`;
}
document.addEventListener('click',e=>{
  if(!ready||skipClick||kit.open) return;
  if(e.target===$('modal')){
    const r=$('modal').getBoundingClientRect();
    if(e.clientX<r.left||e.clientX>r.right||e.clientY<r.top||e.clientY>r.bottom) $('modal').close();
    return;
  }
  const button=e.target.closest('[data-action]');
  if(button) return handleAction(button);
  const row=e.target.closest('[data-item]');
  if(row){
    const t=item(+row.dataset.item);
    if(t?.start!=null) return edit(t);
    return pick(t);
  }
  const zone=e.target.closest('[data-gap]');
  if(zone){
    const p=item(selected);
    const s=guessTime(zone,e,p?.mins||0),b=+zone.dataset.end;
    if(p) return assign(p,s);
    chooseGap(s,b);
  }
});
function moveRuler(x){
  const box=$('ruler').getBoundingClientRect();
  $('timeline').scrollTop=((x-box.left)/box.width*DAY-grab)*ppm;
}
$('ruler').onpointerdown=e=>{
  if(!ready||e.button!==0||drag||resize) return;
  const rect=$('rWindow').getBoundingClientRect();
  grab=e.clientX>=rect.left&&e.clientX<=rect.right?(e.clientX-rect.left)/$('ruler').clientWidth*DAY:span()/2;
  $('ruler').setPointerCapture(e.pointerId);moveRuler(e.clientX);
};
$('ruler').onpointermove=e=>{if(grab!==null) moveRuler(e.clientX)};
$('ruler').onlostpointercapture=()=>{grab=null};
$('ruler').onkeydown=e=>{
  if(['ArrowLeft','ArrowRight'].includes(e.key)){
    e.preventDefault();$('timeline').scrollTop+=(e.key==='ArrowLeft'?-30:30)*ppm;
  }
};
$('timeline').onscroll=()=>{resetHover();onScroll()};
$('timeline').onmouseleave=resetHover;
document.addEventListener('pointerdown',e=>{
  if(!ready||drag||resize||kit.open||mode||e.button!==0||e.target.closest('button')||$('modal').open) return;
  const el=e.target.closest('[data-item]');if(!el) return;
  const t=item(+el.dataset.item);
  if(!t) return;
  if(e.target.closest('.resize-handle')){
    const until=scheduled().find(v=>v.start>t.start)?.start??DAY;
    resize={t,el,until,mins:t.mins,pointer:e.pointerId};
    document.body.setPointerCapture(e.pointerId);
    document.body.classList.add('sizing');
    return;
  }
  drag={x:e.clientX,y:e.clientY,t,active:false,previous:selected,filter,pointer:e.pointerId};
});
function moveDrag(e){
  const d=drag,t=d.t;
  if(!d.active&&Math.hypot(e.clientX-d.x,e.clientY-d.y)<5) return;
  if(!d.active){
    d.active=true;selected=t.id;filter=null;document.body.classList.add('dragging');
    document.body.setPointerCapture(e.pointerId);
    paint();
    $('float').innerHTML=icon(t.kind)+`<b class="cut">${esc(t.title)}</b>${t.mins} 分钟`;
  }
  const el=document.elementFromPoint(e.clientX,e.clientY),zone=el?.closest('.clear.can');
  d.back=!!el?.closest('.drawer')&&t.start!=null;
  $('drawer').classList.toggle('dropzone',d.back);
  if(d.zone!==zone&&d.zone){
    d.zone.classList.remove('hovered');
    positionGhost(d.zone,+d.zone.dataset.gap);
  }
  d.zone=zone;
  d.slot=null;
  if(zone){
    d.slot=guessTime(zone,e,t.mins);
    zone.classList.add('hovered');
    positionGhost(zone,d.slot);
  }
  const ghost=$('float');
  ghost.style.display=zone?'none':'flex';
  ghost.style.left=clamp(5,window.innerWidth-ghost.offsetWidth-5,e.clientX+11)+'px';
  ghost.style.top=clamp(5,window.innerHeight-50,e.clientY+12)+'px';
}
function moveResize(e){
  const r=resize,tl=$('timeline');
  const max=r.until-r.t.start;
  r.mins=clamp(1,max,timeAt(e.clientY,e.altKey?1:5)-r.t.start);
  r.el.style.height=height(r.mins)+'px';
  r.el.classList.add('sizing');
  const ghost=$('float');
  ghost.textContent=range(r.t.start,r.t.start+r.mins)+'　'+lengthOf(r.mins);
  ghost.style.display='block';
  ghost.style.left=clamp(10,tl.clientWidth-ghost.offsetWidth,e.clientX+17)+'px';
  ghost.style.top=clamp(10,window.innerHeight-55,e.clientY+12)+'px';
}
function scrollWhileDragging(e){
  cancelAnimationFrame(autoScroll);
  const tl=$('timeline'),box=tl.getBoundingClientRect();
  if(e.clientX<box.left||e.clientX>=box.right||e.clientY<box.top||e.clientY>=box.bottom) return;
  const step=e.clientY<box.top+34?-8:e.clientY>box.bottom-34?8:0;
  if(!step) return;
  function stepOnce(){
    if(!drag?.active&&!resize) return;
    const before=tl.scrollTop;
    tl.scrollTop+=step;
    if(before===tl.scrollTop) return;
    if(resize) moveResize(e);
    else moveDrag(e);
    autoScroll=requestAnimationFrame(stepOnce);
  }
  autoScroll=requestAnimationFrame(stepOnce);
}
function stopPointer(cancel=false){
  const d=drag,r=resize;
  drag=null;resize=null;
  if(!d?.active&&!r) return;
  cancelAnimationFrame(autoScroll);
  document.body.classList.remove('dragging','sizing');
  $('drawer').classList.remove('dropzone');
  $('float').style.display='none';
  const pointer=(d||r).pointer;
  if(document.body.hasPointerCapture(pointer)) document.body.releasePointerCapture(pointer);
  skipClick=true;setTimeout(()=>skipClick=false,0);
  if(r){
    if(!cancel&&r.mins!==r.t.mins){
      commit(update({...r.t,mins:r.mins}),'已调整为 '+lengthOf(r.mins));
    }else paint();
    return;
  }
  if(!cancel&&d.slot!==null) assign(d.t,d.slot);
  else if(!cancel&&d.back) unschedule(d.t);
  else {selected=d.previous;filter=d.filter;paint();}
}
window.addEventListener('pointermove',e=>{
  if(!ready||mode||kit.open||$('modal').open) return;
  if(resize?.pointer===e.pointerId) moveResize(e);
  else if(drag?.pointer===e.pointerId) moveDrag(e);
  else if(!drag&&!resize) highlight(e.target.closest('.clear'),e);
  if(resize||drag?.active) scrollWhileDragging(e);
});
window.addEventListener('pointerup',e=>{
  if((drag||resize)?.pointer===e.pointerId) stopPointer();
});
window.addEventListener('pointercancel',()=>stopPointer(true));
window.addEventListener('blur',()=>stopPointer(true));
window.addEventListener('keydown',e=>{
  if(!ready||kit.open||$('modal').open||e.isComposing||e.defaultPrevented||e.altKey||e.metaKey) return;
  if(e.target.closest('input,textarea,select,[contenteditable=true]')) return;
  if(e.key==='Escape'){
    stopPointer(true);clear();paint();return;
  }
  if(drag||resize) return;
  const key=e.key.toLowerCase();
  if(e.ctrlKey&&['z','y'].includes(key)){
    e.preventDefault();history(key==='z'&&!e.shiftKey?'undo':'redo');return;
  }
  if(e.ctrlKey) return;
  if(['Enter',' '].includes(e.key)&&e.target.matches('[role="button"]')){
    e.preventDefault();e.target.click();return;
  }
  if(key==='n'){e.preventDefault();edit(null,filter?.[0]??null,filter?.[1]??DAY);}
  if(key==='t'){e.preventDefault();goDay(today);}
  if(key==='arrowleft') shiftDay(-1);
  if(key==='arrowright') shiftDay(1);
});
window.addEventListener('resize',()=>{
  if(!ready) return;
  stopPointer(true);
  const compact=miniView();
  if(mode!==compact){
    mode=compact;clear();paint(true);
  }else if(!mode) track();
});
function reload(){
  if(!ready) return;
  stopPointer(true);clear();clearToast();
  if($('modal').open) $('modal').close();
  pages.clear();top=todayAnchor();paint(true);
}
window.addEventListener('shixi:reload',reload);
document.addEventListener('visibilitychange',()=>{if(!document.hidden) tick()});
window.addEventListener('focus',tick);
async function start(){
  try{
    await kit.ready;
    mode=miniView();top=todayAnchor();
    ready=true;paint(true);
    document.documentElement.dataset.ready='true';
    setInterval(tick,1000);
  }catch(err){
    ready=false;
    console.error('Unable to load the local schedule',err?.name);
    document.documentElement.dataset.ready='false';
    if($('snack')) toast('未能载入本地日程，请关闭后重试');
  }
}
start();
})();

