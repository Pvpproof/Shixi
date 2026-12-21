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
const lengthOf = n => n >= 60 ? Math.floor(n / 60) + ' 小时' + (n % 60 ? ' ' + n % 60 + ' 分钟' : '') : n + ' 分钟';
const dayKey = d => String(d.getFullYear()).padStart(4,'0') + '-' + pad(d.getMonth()+1) + '-' + pad(d.getDate());
const parseDay = k => new Date(k + 'T12:00:00');
const minutes = d => d.getHours()*60 + d.getMinutes();
const esc = s => String(s).replace(/[&<>"']/g, v => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[v]));
const miniView = () => matchMedia('(max-width:640px)').matches;
const firstDate = '1000-01-01', lastDate = '9999-12-31';
const DAY = 1440;

const glyph={
 recall:'M3.5 5v5h5M4 9a8.7 8.7 0 1 1 .6 7M12 7v5l3 2',
 addList:'M4 5h16M4 11h10M4 17h6M17 14v7M13.5 17.5h7',
 search:'M17 10.5a6.7 6.7 0 11-13.4 0 6.7 6.7 0 1113.4 0zM15.4 15.4 21 21',
 mic:'M8.6 5.5a3.4 3.4 0 116.8 0v5.2a3.4 3.4 0 11-6.8 0zM5 10a7 7 0 0014 0M12 17v4M9 21h6',
 stop:'M6 5h12q1 0 1 1v12q0 1-1 1H6q-1 0-1-1V6q0-1 1-1Z',
 more:'M5 12h.1M12 12h.1M19 12h.1',
 calendar:'M7 3v4m10-4v4M3.5 10h17M6 5h12q3 0 3 3v10q0 3-3 3H6q-3 0-3-3V8q0-3 3-3zM8 14h.1m4 0h.1m4 0h.1M8 17h.1m4 0h.1',
 replace:'M4 7h15l-4-4M20 17H5l4 4M19 7l-4 4M5 17l4-4',
 copy:'M11 9h8q2 0 2 2v8q0 2-2 2h-8q-2 0-2-2v-8q0-2 2-2zM15 6V5q0-2-2-2H5Q3 3 3 5v8q0 2 2 2h1',
 now:'M4 13 20 4l-8 16-1-6-7-1z',
 inbox:'M2 14l3-9h14l3 9v4q0 2-2 2H4q-2 0-2-2zM2 14h6l2 2h4l2-2h6',
 sunrise:'M3 17h18M7 17a5 5 0 0110 0M5 10l1 1M19 10l-1 1M12 5v3M6 20h12',
 moon:'M20 15.5A9 9 0 018.5 4a8.6 8.6 0 1011.5 11.5z',
 sort:'M3 6h11M3 11h8M3 16h6M18 4v16m-3-3 3 3 3-3',
 star:'M12 2l3.1 6.3L22 9.2l-5 4.9 1.2 6.9-6.2-3.3L5.8 21 7 14.1 2 9.2l6.9-.9z',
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
function btn(act,label,symbol,extra='',n=18,cl=''){return `<button type="button" class="ico ${cl}" data-action="${act}" aria-label="${label}" title="${label}" ${extra}>${icon(symbol,n,symbol==='more'?3.6:1.8)}</button>`}


const categories = {list:'事项',pen:'创作',book:'学习',meet:'会议',phone:'通话',mail:'邮件',
  slides:'演示',folder:'工作',cup:'休息',weight:'运动',package:'生活'};

const addDays=(key,n)=>{const d=parseDay(key);d.setDate(d.getDate()+n);return dayKey(d);};
const validKey=k=>/^\d{4}-\d{2}-\d{2}$/.test(k)&&k>=firstDate&&k<=lastDate&&dayKey(parseDay(k))===k;
const monday=k=>addDays(k,-((parseDay(k).getDay()+6)%7));
const shortDay=k=>k===today?'今天':k===addDays(today,1)?'明天':k===addDays(today,-1)?'昨天':(parseDay(k).getMonth()+1)+'月'+parseDay(k).getDate()+'日';
const labelDay=k=>shortDay(k)+'  周'+'日一二三四五六'[parseDay(k).getDay()];
const shortLen=n=>n<60?n+' 分钟':Math.floor(n/60)+' 小时'+(n%60?' '+n%60+' 分':'');
const brief=n=>n<60?n+'分':Math.floor(n/60)+'时'+(n%60?n%60+'分':'');
const S=window.Slots, journal=S.journal(kit.read,kit.write);
let clockDate=new Date(), today=dayKey(clockDate), now=minutes(clockDate);
let date=today, tab='agenda', zoom=1, ppm=2, top=0;
let selected=null, filter=null, drag=null, resize=null, grab=null, marquee=null;
let skipClick=false, toastTimer, ready=false, mode=miniView(), saving=false;
let pointer=null, autoScroll=0, cursorTime=null, expandedDone=false, highlighted=null;
let voiceSession=0, liveVoice=null, sortByTime=false, overview=false;
let activeSlot=null;
let sideDay=true, sideSplit=42, lastSplit=42, splitDrag=null;
let sideDate=null, sidePosition=0, locateTimer;
const list=()=>kit.read(date);
const item=id=>list().find(t=>t.id===id);
const scheduled=()=>S.ordered(list());
const queue=()=>list().filter(t=>t.start==null&&!t.done).sort((a,b)=>sortByTime?a.mins-b.mins:0);
const next=()=>scheduled().find(t=>date===today&&end(t)>now&&!t.done);
const availableFrom=()=>date===today?now:0;
const suggestFrom=k=>k===today?now:8*60;
const fits=(t,[a,b])=>b-a>=t.mins;
const gaps=(except=null,from=availableFrom())=>S.gaps(list(),except,from);
const update=t=>S.insert(list(),t);
function suggestionsFor(t){
  const from=suggestFrom(date);
  let choices=S.slots(list(),t.mins,from,t.id).filter(s=>t.start!==s.start);
  if(!choices.length && from>0 && date!==today)choices=S.slots(list(),t.mins,0,t.id).filter(s=>s.start!==t.start);
  return choices;
}
function createId(day=date) {
  let id;
  do{id=crypto.getRandomValues(new Uint32Array(1))[0]&0x7fffffff;}
  while(!id||kit.read(day).some(t=>t.id===id));
  return id;
}
function toast(message,undo=false){
  clearTimeout(toastTimer);
  $('snack').innerHTML=`<span class="cut">${esc(message)}</span>`+(undo?'<button data-action="undo">撤销</button>':'');
  $('snack').classList.add('show');
  toastTimer=setTimeout(clearToast,3600);
}
function clearToast(){$('snack').classList.remove('show');$('snack').textContent='';}
function clear(){activeSlot=null;selected=null;filter=null;cursorTime=null;hideMenu();}
async function commit(items,message,opts={}){
  if(saving)return;
  const from=date;
  let to=opts.date||date;
  if(!validKey(to))return;
  if(items?.length>1024)return reportError('当天已满，请选择其他日期。');
  saving=true;
  try {
    if(opts.history){
      to=await journal.travel(date,opts.history,checkDrafts);
      if(!to)return;
    }else{
      const changes={};
      if(opts.leave)changes[from]=opts.leave;
      changes[to]=items;
      if(!opts.checklist)checkDrafts(changes,opts.editor);
      await journal.save(changes);
    }
  }catch(err){
    if(!opts.checklist&&!$('modal').open){clear();paint();}
    reportError(err.message||'没有保存。请检查本地存储。');
    return;
  }finally{saving=false;}
  if(opts.checklist){paint();toast(message,true);return true;}
  if(opts.editor){
    const state=openLists.get(opts.editor);
    if(state)Object.assign(state,{text:'',id:null});
  }
  if($('modal').open)closeModal();
  clear();
  date=to;
  if(opts.tab)tab=opts.tab;
  if(from!==date)top=todayAnchor();
  if(opts.at!=null)bringIntoView(opts.at,opts.mins||0);
  highlighted=opts.id??null;
  paint(opts.at!=null||opts.tab!=null||from!==date);
  if(opts.tab==='tasks')$('tasks').scrollTop=0;
  toast(message,!opts.history);
  highlighted=null;
}
function reportError(text){
  if($('modal').open&&$('error'))$('error').textContent=text;
  else toast(text);
}
function history(move){
  if(journal.has(date,move))commit(null,move==='undo'?'已撤销':'已重做',{history:move});
}
function assign(t,s){
  if(!t||!gaps(t.id,0).some(([a,b])=>s>=a&&s+t.mins<=b))return toast('这段空档放不下该事项');
  if(t.start===s){clear();paint();return;}
  commit(update({...t,start:s}),`已安排在 ${range(s,s+t.mins)}`,{id:t.id,tab:'agenda',at:s,mins:t.mins});
}
function unschedule(t){
  if(!t||t.start==null)return;
  commit([{...t,start:null},...list().filter(v=>v.id!==t.id)],'已放回待安排',{id:t.id,tab:'tasks'});
}
function toggleDone(t){
  if(!t)return;
  const changed={...t,done:!t.done};
  if(!changed.done)delete changed.actual;
  commit(update(changed),changed.done?'已完成「'+t.title+'」':'已恢复为未完成',{id:t.id});
}
function todayAnchor(){
  if(date===today)return Math.max(0,now-65);
  const first=scheduled()[0];
  return first?Math.max(0,first.start-25):8*60;
}
function goDay(key,anchor=null){
  if(!validKey(key)||saving)return;
  if($('modal').open)closeModal();
  clear();clearToast();
  date=key;tab='agenda';expandedDone=false;top=anchor??todayAnchor();paint(true);$('tasks').scrollTop=0;
}
const shiftDay=n=>goDay(addDays(date,n));

function dateTitle(){
  const dt=parseDay(date),week='星期'+'日一二三四五六'[dt.getDay()];
  const year=dt.getFullYear()===clockDate.getFullYear()?'':`<small>${dt.getFullYear()}年</small>`;
  return `<div class="date row">
    <button class="date-open" title="选择日期　${date}" aria-label="选择日期，当前 ${date} ${week}" data-action="calendar">
      <span class="date-number">${year}${dt.getMonth()+1}<em>月</em>${dt.getDate()}<em>日</em></span>${icon('down',15,2.1)}
    </button>
  </div>`;
}
function nav(){
  return `<div class="row nav-days">${btn('prev','前一天 · ←','prev',date===firstDate?'disabled':'',15)}
    <button data-action="today" class="today" title="回到今天 · T">今天</button>
    ${btn('next','后一天 · →','next',date===lastDate?'disabled':'',15)}</div>`;
}
function viewButtons(compact=false){
  return `${kit.updateBadge?.()||''}${btn('mode',compact?'展开窗口':'迷你窗口',compact?'expand':'mini','',19)}
    ${btn('settings','设置','settings','',18)}`;
}
function undoTools(){
  return btn('undo','撤销 · Ctrl + Z','undo',journal.has(date,'undo')?'':'disabled',16)
    +btn('redo','重做 · Ctrl + Y','redo',journal.has(date,'redo')?'':'disabled',16);
}
function header(){
  $('toolbar').innerHTML=`${dateTitle()}${nav()}
    <div class="row toolbar-tools">
      <div class="row segmented" aria-label="视图">
      <button data-action="scale" aria-pressed="${!overview}" title="按时间比例安排 · A">时间轴</button>
      <button data-action="outline" aria-pressed="${overview}" title="查看全天概览 · A">全天</button></div>
      ${btn('recall','回顾 · Ctrl + H','recall','',19)}
      ${btn('search','搜索日程 · Ctrl + K','search','',19)}
      <i class="separator"></i>${viewButtons()}
    </div>`;
  $('timeline').setAttribute('aria-label',date+' 的日程');
  $('history').innerHTML=undoTools();
  $('zoom').hidden=overview;
  $('ruler').hidden=overview;
  $('zoom').innerHTML=btn('zoom-','缩小时间轴','minus',zoom<=.6?'disabled':'',15)+
    `<button class="zoom-label" title="还原时间轴比例" data-action="zoom">${Math.round(zoom*100)}%</button>`+
    btn('zoom+','放大时间轴','plus',zoom>=2.5?'disabled':'',15);
  let days='';
  const start=monday(date);
  for(let i=0;i<7;i++){
    const key=addDays(start,i),n=parseDay(key).getDate();
    const events=kit.read(key),selected=key===date;
    days+=`<button data-action="date" data-key="${key}" aria-label="${key}，${events.length} 项"
        aria-pressed="${selected}" title="${key}　${events.length} 项" ${!validKey(key)?'disabled':''}
        class="week-day ${selected?'chosen':''} ${key===today?'current':''} ${i>4?'weekend':''}">
      <span>${'周'+'一二三四五六日'[i]}</span><b>${n}</b>
      <i class="day-dots">${events.slice(0,3).map(t=>`<i class="tint${t.tint}"></i>`).join('')}</i>
    </button>`;
  }
  $('week').innerHTML=btn('prev-week','上一周','prev',validKey(addDays(date,-7))?'':'disabled',16)+days+
    btn('next-week','下一周','next',validKey(addDays(date,7))?'':'disabled',16);
}
function clock(){
  const t=next(),day=date===today,scheduledItems=scheduled();
  let status,firstLine,action='today';
  if(!day){
    const total=scheduledItems.reduce((sum,it)=>sum+it.mins,0);
    firstLine=date<today?'当日回顾':'当天计划';
    status=total?'共 '+scheduledItems.length+' 项 · '+shortLen(total):'还没有安排';
  }else if(t&&t.start<=now){
    firstLine='剩 '+shortLen(end(t)-now);
    status=t.title;
    action='locate';
  }else if(t){
    firstLine=shortLen(t.start-now)+'后';
    status=t.title;
    action='locate';
  }else{
    firstLine='';
    status=scheduledItems.length?'接下来没有安排':'今天还没有安排';
  }
  return `<button class="watch" data-action="${action}" title="${action==='locate'?'定位到「'+esc(status)+'」':'回到现在'}">
    ${window.scenery(now)}
    <span class="watch-text">
      <span class="clock-face"><span class="watch-time mono">${day?fmt(now):shortDay(date)}</span>${day?window.lakeSeconds():''}</span>
      <span class="watch-note cut ${firstLine?'':'solo'}">${esc(firstLine)}<span>${esc(status)}</span></span>
    </span></button>`;
}
function composer(){
  return `<div class="composer row"><button data-action="capture" title="用一句话添加，比如「明天下午三点半开会」">
      ${icon('plus',18,2)}<span>快速记录</span> <kbd>N</kbd></button>
      ${btn('voice','语音记事 · V','mic','',19,'voice-btn')}</div>`;
}
function refreshPassage(instant=new Date()){
  if(!ready||document.documentElement.hasAttribute('data-paused'))return;
  window.syncLakeClock(instant);
  window.updatePassage({date,today,now,instant,ppm,items:list()});
}
function tick(){
  if(document.hidden||document.documentElement.hasAttribute('data-paused'))return;
  const d=new Date();
  refreshPassage(d);
  if(document.activeElement?.matches('.sub-input'))return;
  if(!ready||drag||resize||marquee||splitDrag||saving||grab!==null||kit.open||$('modal').open||!$('menu').hidden)return;
  const key=dayKey(d),min=minutes(d);
  if(key===today&&now===min)return;
  const rolled=today!==key,follow=date===today;
  clockDate=d;now=min;today=key;
  if(rolled&&follow){goDay(today);return;}
  if(date===today&&filter&&filter[0]<now)filter=null;
  if(selected&&item(selected))activeSlot=suggestionsFor(item(selected))[0]?.start??null;
  paint();
}

function blank(){
  if(filter)return `<div class="blank"><p>这段时间放不下其他事项</p>
    <button class="quiet" data-action="new">${icon('plus',16)}在 ${fmt(filter[0])} 新建</button></div>`;
  return `<div class="blank">
    <svg aria-hidden="true" width="106" height="84" viewBox="0 0 106 84" fill="none">
      <defs>
       <linearGradient id="tray" x2="0" y2="1"><stop stop-color="#fdfdff"/><stop offset="1" stop-color="#dfe7fc"/></linearGradient>
       <linearGradient id="sheet" x2=".2" y2="1"><stop stop-color="#fff"/><stop offset="1" stop-color="#edf2ff"/></linearGradient>
      </defs>
      <ellipse cx="52" cy="76" rx="37" ry="3.5" fill="#636c9a" opacity=".09"/>
      <path d="M13 51l12-26a5 5 0 0 1 5-3h46q4 0 5 3l12 26v16q0 6-6 6H19q-6 0-6-6z" fill="#cbd9fb" stroke="#b6c6eb"/>
      <rect x="22" y="14" width="50" height="47" rx="5" transform="rotate(-10 22 14)" fill="#ebf0ff" stroke="#bbc9f1"/>
      <g transform="rotate(8 57 37)"><rect x="34" y="7" width="45" height="55" rx="5" fill="url(#sheet)" stroke="#bccaf3"/>
        <path d="M43 18h15" stroke="#7293ed" stroke-width="3" stroke-linecap="round"/>
        <path d="M43 29h26M43 36h20M43 43h13" stroke="#c6d5f6" stroke-width="2.5" stroke-linecap="round"/>
      </g><path d="M13 50h22q3 0 5 5 1 3 4 3h18q3 0 5-4l1-2q1-2 4-2h21v17q0 7-7 7H20q-7 0-7-7Z" fill="url(#tray)" stroke="#bac8ee"/>
    </svg>
    <p>${list().length?'没有待安排的事项':'先记下想做的事'}</p>
    <small>${list().length?'可以把日程拖回这里':'按 V 说一句，或按 N 打字'}</small></div>`;
}
// Open rows and unsaved text belong to this view. Persist only complete,
// immutable child rows so history never shares a mutable checklist draft.
const openLists=new Map();
const listKey=id=>date+'/'+id;
// Drafts belong to one parent on one day. A write on another day must not
// erase a draft. Opening the full editor takes a copy until Save succeeds.
const dirtyDraft=state=>state?.id!=null&&!!state.text.trim()&&state.text.trim()!==state.original;
window.shixiHasSubDraft=()=>Array.from(openLists.values()).some(dirtyDraft);
function checkDrafts(changes,editor){
  for(const [key,state] of openLists){
    if(key===editor||!dirtyDraft(state))continue;
    const [day,id]=key.split('/');
    if(!changes[day])continue;
    const next=changes[day].find(t=>t.id===+id);
    if(next&&(!state.id||next.subtasks?.find(v=>v.id===state.id)?.title===state.original))continue;
    const title=kit.read(day).find(t=>t.id===+id)?.title;
    throw Error('请先确认或取消 '+shortDay(day)+'「'+(title||'事项')+'」里的小待办草稿');
  }
}
const activeLists=()=>mode?$('mini'):$('drawer');
const subTotal=rows=>rows.filter(s=>s.done).length+'/'+rows.length;
const hasOpenChildren=t=>t.done&&t.subtasks?.some(s=>!s.done);
const keepInQueue=t=>hasOpenChildren(t)||t.done&&dirtyDraft(openLists.get(listKey(t.id)));
function subButton(t){
  const rows=t.subtasks||[],state=openLists.get(listKey(t.id)),open=state&&!state.closed;
  const count=rows.length?subTotal(rows):'';
  const pending=!open&&dirtyDraft(state);
  const label=pending?'继续编辑小待办草稿':(open?'收起':count?'展开':'添加')+'小待办'+(count?' '+count+' · 与主项分别勾选':'');
  return `<button type="button" data-action="subtasks" data-id="${t.id}" class="sub-toggle${count?' with-progress':''}"
    aria-expanded="${!!open}" aria-label="${label}" title="${label}">${pending?'草稿':count}${count||open||pending?icon('next',13,2):icon('addList',16,1.8)}</button>`;
}
function subRows(rows,state){
  const entry=(id,action,title,content,extra='')=>`<button type="button" class="sub-${action}" data-sub="${action}"
    data-child="${id}" aria-label="${esc(title)}" title="${esc(title)}" ${extra}>${content}</button>`;
  function input(){
    return `<div class="sub-line sub-writing">${icon(state.id?'pen':'plus',15)}
      <input class="sub-input grow" type="text" value="${esc(state.text)}" maxlength="120"
        aria-label="${state.id?'修改小待办':'添加小待办'}" placeholder="${state.id?'小待办名称':'添加小待办'}" autocomplete="off">
      ${entry(0,'apply','确认小待办 · Enter',icon('check',15,2.2))}
      ${entry(0,'discard','取消修改 · Esc',icon('close',14))}</div>`;
  }
  return rows.map(r=>state.id===r.id?input():
    `<div class="sub-line ${r.done?'sub-finished':''}" data-child-row="${r.id}">
      ${entry(r.id,'check',r.title,r.done?icon('check',12,2.5):'',`role="checkbox" aria-checked="${r.done}"`)}
      ${entry(r.id,'rename','修改「'+r.title+'」',esc(r.title))}
      ${entry(r.id,'remove','删除「'+r.title+'」',icon('close',14))}
    </div>`).join('')+(rows.length>=64?'<small class="sub-limit">已满 64 项</small>':
      state.id===0?input():entry(0,'add','添加小待办',icon('plus',14,2)+'添加小待办'));
}
function inlineList(t){
  const state=openLists.get(listKey(t.id));
  return state&&!state.closed?`<div class="sub-list" data-checklist="${t.id}" role="group" aria-label="${esc(t.title)}的小待办">
      ${subRows(t.subtasks||[],state)}</div>`:'';
}
function toggleList(t){
  const k=listKey(t.id),state=openLists.get(k);
  if(state?.closed)state.closed=false;
  else if(state){
    if(dirtyDraft(state))state.closed=true;
    else openLists.delete(k);
  }else openLists.set(k,{id:t.subtasks?.length?null:0,text:''});
  paint();
  const box=activeLists().querySelector(`[data-checklist="${t.id}"]`);
  if(box){
    const row=box.previousElementSibling;
    const panel=box.parentElement.closest('#tasks,#sideDay,.mini-list');
    if(panel&&box.offsetHeight+row.offsetHeight>panel.clientHeight)row.scrollIntoView({block:'start'});
    else box.scrollIntoView({block:'nearest'});
    box.querySelector('input')?.focus();
  }else activeLists().querySelector(`[data-action="subtasks"][data-id="${t.id}"]`)?.focus({preventScroll:true});
}
function withDraft(rows,state){
  if(state.id==null)return rows;
  const title=state.text.trim();
  if(!title)return rows;
  if(state.id)return rows.map(s=>s.id===state.id?{...s,title}:s);
  if(rows.length>=64)return rows;
  let id=1;
  while(rows.some(r=>r.id===id))id++;
  return [...rows,{id,title,done:false}];
}
function bindSubEditor(t){
  const box=$('editSubs');
  const inline=t?.id&&openLists.get(listKey(t.id)),rows=t?.subtasks||[];
  box.edit={rows:dirtyDraft(inline)?withDraft(rows,inline):rows,id:null,text:''};
  box.innerHTML=subRows(box.edit.rows,box.edit);
}
function childState(box){
  return box.edit||openLists.get(listKey(+box.dataset.checklist));
}
async function subAction(box,action,child=0,more=false){
  if(saving||!box?.isConnected)return;
  const state=childState(box),t=item(+box.dataset.checklist);
  if(!state)return;
  const rows=box.edit?state.rows:t.subtasks||[];
  let changed=rows,focus='',id=null,text='',message='';
  const target=rows.find(s=>s.id===child);
  if(action==='add'||action==='rename'){
    if(state.id!=null&&state.text.trim()){
      changed=withDraft(rows,state);message='已保存小待办';
    }
    id=child;text=target?.title||'';
  }else if(action==='apply'){
    if(!state.text.trim()){
      if(state.id)return box.querySelector('input').focus();
    }else{
      changed=withDraft(rows,state);
      message=state.id?'已修改小待办':'已添加小待办';
      if(more&&!state.id&&changed.length<64)id=0;
    }
  }else if(action==='check'){
    changed=rows.map(r=>r===target?{...r,done:!r.done}:r);
    message=target.done?'已取消勾选':'已完成小待办';
    focus=`.sub-check[data-child="${child}"]`;
  }else if(action==='remove'){
    changed=rows.filter(r=>r.id!==child);message='已删除小待办';
  }
  if(action==='check'||action==='remove'){
    id=state.id;text=state.text;
  }
  if(box.edit){
    state.rows=changed;
  }else if(changed!==rows){
    const parent={...t,subtasks:changed};
    if(!changed.length)delete parent.subtasks;
    const input=box.querySelector('input');
    if(input)input.readOnly=true;
    const ok=await commit(update(parent),message,{checklist:true});
    if(!ok){
      if(input){input.readOnly=false;input.focus();}
      return;
    }
    box=activeLists().querySelector(`[data-checklist="${t.id}"]`);
    if(!box)return;
  }
  if(action==='rename'||action==='add')state.original=text;
  Object.assign(state,{id,text});
  box.innerHTML=subRows(changed,state);
  const next=focus&&box.querySelector(focus)||box.querySelector('input,.sub-add');
  if(next){
    next.focus({preventScroll:true});
    if(action==='rename')next.select();
    next.scrollIntoView({block:'nearest'});
  }
}
document.addEventListener('input',e=>{
  if(e.target.matches('.sub-input'))childState(e.target.closest('[data-checklist]')).text=e.target.value;
});
document.addEventListener('keydown',e=>{
  if(!e.target.matches('.sub-input')||e.isComposing||e.keyCode===229)return;
  if(!['Enter','Escape'].includes(e.key))return;
  e.preventDefault();
  if(!e.repeat)subAction(e.target.closest('[data-checklist]'),e.key==='Enter'?'apply':'discard',0,true);
});

function taskRow(t,compact=false){
  const target=compact?(filter?.[0]??suggestionsFor(t)[0]?.start):null;
  const priority=!t.done&&!!t.original;
  const subtitle=hasOpenChildren(t)?'主项已完成':t.done?t.start!=null?spanOf(t):'已完成':compact?
    (target!=null?'可排 '+range(target,target+t.mins):'暂无合适空档'):priority?'原定 '+fmt(t.original.start):'';
  const attr=`data-id="${t.id}"`;
  return `<div class="task tint${t.tint} ${selected===t.id?'selected':''} ${t.done?'checked':''} ${highlighted===t.id?'arrived':''}"
      data-item="${t.id}" role="button" tabindex="0" title="${esc(t.title)} · ${t.done?'查看详情':compact?'点击安排':'点击找空档，或拖入时间轴'}">
    <button class="task-glyph" data-action="done" ${attr} title="${t.done?'标为未完成':'标为完成'}" aria-label="${t.done?'标为未完成':'标为完成'}">
      ${icon(t.done?'done':t.kind,18,1.8)}<i>${icon(t.done?'circle':'done',20,1.9)}</i></button>
    <div class="grow"><div class="task-title cut">${esc(t.title)}</div>
    ${subtitle?`<div class="task-caption cut">${subtitle}</div>`:''}</div>
    <span class="duration">${shortLen(t.mins)}</span>
    ${btn('menu','更多操作','more',attr,18,'more')}${subButton(t)}</div>${inlineList(t)}`;
}
function displayedQueue(){
  if(filter)return queue().filter(t=>fits(t,filter));
  // An unscheduled, completed parent may still contain open work. Keep it
  // reachable without offering the parent as an available task in a gap.
  return queue().concat(list().filter(t=>t.start==null&&keepInQueue(t)));
}
function suggestionsPanel(t){
  const slots=suggestionsFor(t),a=suggestFrom(date);
  const nearest=gaps(t.id,a)[0];
  const few=nearest&&nearest[1]-nearest[0]<t.mins?nearest:null;
  return `<section class="choices tint${t.tint}">
    <div class="row choice-title"><i>${icon(t.kind)}</i><b class="cut grow">${esc(t.title)}</b><small>${brief(t.mins)}</small>${btn('edit','编辑事项','pen',`data-id="${t.id}"`,16)}</div>
    <p>${few?`${fmt(few[0])} 只有 ${shortLen(few[1]-few[0])}，还差 ${brief(t.mins-(few[1]-few[0]))}`:`需要 ${lengthOf(t.mins)}`}</p>
    <div class="candidates">
      ${slots.slice(0,3).map((s,i)=>`<button class="${i===0?'target':''}" data-action="place" data-start="${s.start}" data-id="${t.id}">
        <b>${range(s.start,s.end)}</b><small>${s.left?'余 '+brief(s.left):'正好'}</small>${icon('arrow',16)}</button>`).join('')}
      ${slots.length?'':'<p>没有更晚的完整空档</p>'}
    </div>${t.start!=null?`<button class="quiet" data-action="back" data-id="${t.id}">${icon('inbox',16)}放回待安排</button>`:''}
    <button class="quiet" data-action="tomorrow" data-id="${t.id}">${icon('next',15)}移到次日再安排</button>
  </section>`;
}
function sideTitle(label,count,action,controls,open){
  return `<h2><button class="fold-title" data-action="${action}" aria-expanded="${open}" aria-controls="${controls}">
    ${label}<span class="count">${count}</span>${icon('down',14,2)}</button></h2>`;
}
function dayRow(t,focus){
  const label=hasOpenChildren(t)?'主项已完成':t.done?'已完成':focus===t.id?(t.start<=now?'进行中':'下一项'):'';
  const state=t.done?'finished':focus===t.id?(t.start<=now?'current':'upcoming'):'';
  const info=`${esc(t.title)}　${spanOf(t)}　${label||shortLen(t.mins)}`;
  return `<div class="day-row row tint${t.tint} ${state}" data-side-id="${t.id}" role="listitem">
    <button class="day-link" data-action="side-locate" data-id="${t.id}" title="${info}" aria-label="定位到${info}">
      <time class="mono">${fmt(t.start)}</time>
      <i aria-hidden="true">${t.done?icon('check',12,2.7):''}</i>
      <span class="cut grow">${esc(t.title)}</span>
      <small>${label||brief(t.mins)}</small>
    </button>
    ${btn('edit','编辑事项','pen',`data-id="${t.id}"`,15,'day-edit')}
    ${subButton(t)}
  </div>${inlineList(t)}`;
}
function layoutSide(){
  const frame=$('sideLists'),bar=$('dayDivider');
  const open=frame.classList.contains('split');
  $('tasks').hidden=open&&!sideSplit;
  bar.hidden=$('dayHead').hidden=$('sideDay').hidden=!open;
  if(!open)return;
  frame.style.setProperty('--task-share',sideSplit+'fr');
  frame.style.setProperty('--day-share',(100-sideSplit)+'fr');
  frame.classList.toggle('folded',!sideSplit);
  $('taskHead').querySelector('.fold-title').setAttribute('aria-expanded',!!sideSplit);
  bar.setAttribute('aria-valuenow',sideSplit);
  bar.setAttribute('aria-valuetext',sideSplit?'待安排占 '+sideSplit+'%':'待安排已折叠');
}
function renderSide(rows){
  const panel=$('sideDay');
  if(!panel.hidden&&panel.clientHeight)sidePosition=panel.scrollTop;
  $('sideLists').classList.toggle('split',!!rows.length);
  if(!rows.length){
    panel.replaceChildren();$('dayHead').replaceChildren();layoutSide();
    return;
  }
  const focus=next()?.id,total=rows.reduce((sum,t)=>sum+t.mins,0);
  $('dayHead').innerHTML=sideTitle('全天',rows.length,'toggle-day','sideDay',true)+
    `<span class="side-length">${shortLen(total)}</span>`;
  panel.innerHTML=rows.map(t=>dayRow(t,focus)).join('');
  layoutSide();
  const fresh=sideDate!==date;
  sideDate=date;
  panel.scrollTop=fresh?0:sidePosition;
  const target=highlighted??(fresh?focus:null);
  if(target!=null)panel.querySelector(`[data-side-id="${target}"]`)?.scrollIntoView({block:fresh?'center':'nearest'});
}
function locateSide(t){
  if(t?.start==null||overview||mode)return;
  const target=$('track').querySelector(`[data-item="${t.id}"]`);
  if(!target)return;
  const tl=$('timeline'),space=Math.max(18,(tl.clientHeight-target.offsetHeight)*.4);
  tl.scrollTo({top:target.offsetTop-space,behavior:matchMedia('(prefers-reduced-motion: reduce)').matches?'instant':'smooth'});
  $('track').querySelector('.located')?.classList.remove('located');
  target.classList.add('located');
  clearTimeout(locateTimer);
  locateTimer=setTimeout(()=>target.classList.remove('located'),1600);
}
function drawer(){
  const p=item(selected),q=displayedQueue(),done=list().filter(t=>t.done).sort((a,b)=>(a.start??DAY)-(b.start??DAY));
  const suggest=p&&!drag?.active;
  if(!done.length)expandedDone=false;
  const available=!overview&&!suggest&&!filter&&!expandedDone;
  const rows=available&&sideDay?scheduled():[];
  $('watch').innerHTML=clock();
  $('quick').innerHTML=composer();
  const heading=rows.length?sideTitle('待安排',q.length,'toggle-tasks','tasks',!!sideSplit):
    `<h2>${suggest?'选择空档':filter?range(...filter):'待安排'}</h2>${suggest?'':`<span class="count">${q.length}</span>`}`;
  $('taskHead').innerHTML=`${heading}
    <span class="grow"></span>
    ${filter||suggest?btn('cancel','取消选择 · Esc','close','',17):q.length>1?btn('sort',sortByTime?'恢复添加顺序':'优先显示用时短的事项','sort','aria-pressed="'+sortByTime+'"',17):''}
    ${!suggest?btn('new','新建事项 · Ctrl + N','plus','',19,'new'):''}`;
  const pending=q.length?q.filter(t=>!expandedDone||!t.done).map(t=>taskRow(t)).join(''):blank();
  $('tasks').innerHTML=suggest?suggestionsPanel(p):pending+
    (!filter&&expandedDone&&done.length?`<div class="done-group"><h3>已完成</h3>${done.map(t=>taskRow(t)).join('')}</div>`:'');
  $('hint').innerHTML=p||filter?`<span class="cut grow">${p?'点选空档，或拖到指定时间':'选择一件事放入空档'}</span>
      <button class="quiet" data-action="cancel">取消</button>`:list().length?
    `<button data-action="completed" class="done-toggle row" aria-expanded="${expandedDone}" ${!done.length?'disabled':''}>
      <svg width="18" height="18" viewBox="0 0 20 20" fill="none" stroke-width="2.4">
        <circle cx="10" cy="10" r="7.5" stroke="#dce0eb"/>
        <circle cx="10" cy="10" r="7.5" stroke="currentColor" pathLength="100" stroke-dasharray="${100*done.length/list().length} 100" transform="rotate(-90 10 10)" stroke-linecap="round"/>
      </svg> 已完成 ${done.length} / ${list().length} ${done.length?icon('down',14):''}</button>`:
      `<button data-action="help" class="tip">${icon('pointer',15)} 查看操作提示</button>`;
  if(available&&!rows.length)$('hint').insertAdjacentHTML('beforeend',
    `<button class="restore-day" data-action="toggle-day" aria-pressed="${sideDay}" aria-controls="sideDay"
        title="${sideDay?'有日程时自动显示全天清单，点击关闭':'显示全天清单'}">${icon('list',15)}全天</button>`);
  renderSide(rows);
}
function ruler(){
  const pct=n=>100*n/DAY;
  let html='<div class="r-track"></div>';
  for(let n=0;n<=DAY;n+=30){
    const pos=`left:${pct(n)}%`;
    html+=`<i class="r-tick ${n%60?'short':''}" style="${pos}"></i>`;
    if(n%180===0) html+=`<span class="line-time ${n%120?'ruler-odd':''} ${n%240?'ruler-minor':''}" style="${pos}">${pad(n/60)}</span>`;
  }
  const focus=next()?.id;
  for(const t of scheduled()){
    const cl=t.done||date<today||end(t)<=availableFrom()?'old':t.id===focus?'next':'';
    html+=`<i class="r-item tint${t.tint} ${cl}" style="left:${pct(t.start)}%;width:${pct(t.mins)}%" title="${esc(t.title)}　${spanOf(t)}"></i>`;
  }
  $('ruler').innerHTML=html+'<div class="r-window" id="rWindow"></div>'+
    (date===today?`<i class="needle" style="left:${pct(now)}%"></i>`:'');
}
function span(){ return ($('timeline').clientHeight-40)/ppm; }
function onScroll(){
  if(miniView()||overview||!ready) return;
  const el=$('rWindow');
  if(!el) return;
  top=$('timeline').scrollTop/ppm;
  const len=span();
  el.style.left=100*top/DAY+'%';
  el.style.width=100*len/DAY+'%';
  $('ruler').setAttribute('aria-valuenow',Math.round(top));
  $('ruler').setAttribute('aria-valuemin',0);
  $('ruler').setAttribute('aria-valuemax',Math.max(0,Math.ceil(DAY-len)));
  $('ruler').setAttribute('aria-valuetext',range(Math.round(top),Math.round(top+len)));
  placeHints();
}
function bringIntoView(start,mins){
  if(mode||overview||start<top||start+mins>top+span()) top=Math.max(0,start-30);
}
const y=s=>20+s*ppm;
const height=m=>Math.max(1,m*ppm-2*space(m));
const space=m=>m*ppm>20 ? 2 : m*ppm>9 ? 1 : 0;
const pos=(s,m)=>`top:${y(s)+space(m)}px;height:${height(m)}px`;

function entry(t,focus){
  const passed=end(t)<=availableFrom()||date<today;
  const h=height(t.mins);
  const current=date===today&&!passed&&t.start<=now&&!t.done;
  const cl=['event','tint'+t.tint,t.done?'complete':'',passed||t.done?'past':current?'live':t.id===focus?'is-next':'',
    h<49?'condensed':'',h<29?'micro':'',h<16?'sliver':'',highlighted===t.id?'arrived':''];
  const extra=t.actual?'实际 '+spanOf(t.actual):t.done?'已完成':passed?'未完成':current?'进行中':'';
  const name=esc(t.title),attr=`data-id="${t.id}"`;
  const meta=`<div class="event-meta cut"><span class="event-note">${extra||shortLen(t.mins)}</span><time>${spanOf(t)}</time></div>`;
  return `<div class="${cl.join(' ')}" data-item="${t.id}" tabindex="0" role="button"
    aria-label="${name}　${spanOf(t)}　${extra}" title="${name}　${spanOf(t)}　${extra}" style="${pos(t.start,t.mins)}">
    <div class="event-body row">
      ${btn('done',t.done?'标为未完成':'标为完成',t.done?'check':'circle',attr,21,'complete-btn')}
      <div class="event-copy grow"><div class="event-title cut">${name}</div>${meta}</div>
      <div class="row ops">
      ${btn('pick','找空档重排','replace',attr,17)}
      ${btn('menu','更多操作','more',attr,18)}
      </div>
      <span class="symbol">${icon(t.kind,18,1.75)}</span>
    </div>
    ${h>=20?'<div class="resize-handle" title="拖动调整时长 · 按 Alt 精确到分钟"></div>':''}
  </div>`;
}
function ghost(t,s,e){
  return `<span class="candidate tint${t.tint} ${height(t.mins)<24?'short':''}" style="top:0;height:${height(t.mins)}px">
    ${icon(t.kind,18)}<span class="grow cut">${esc(t.title)}</span><span class="mono placement">${range(s,s+t.mins)}</span>
    <span class="remaining">${e-s===t.mins?'正好':'余 '+brief(e-s-t.mins)}</span></span>`;
}
function gapBlock([a,b],picked){
  const len=b-a,ok=!picked||fits(picked,[a,b]);
  const state=picked?(ok?'can':'cant'):filter&&filter[0]>=a&&filter[0]<b?'active':'';
  const past=date===today&&b<=now||date<today;
  let body='';
  if(picked&&ok)body=ghost(picked,a,b)+`<span class="alt-slot">${icon('plus',16)}可排入 · ${shortLen(len)} 空档</span>`;
  else if(height(len)>=17)body=`<span class="slot-label">
    ${picked?icon('clock',15):icon('plus',15,2)}
    <b>${past?'补记事项':`空闲 ${shortLen(len)}`}</b>
    ${picked?`<span>还差 ${shortLen(picked.mins-len)}</span>`:`<span class="range mono">${range(a,b)}</span>`}
    </span>`;
  return `<button class="clear ${state} ${past?'elapsed':''} ${len>120?'long':''}" data-gap="${a}" data-end="${b}"
      aria-label="${range(a,b)} 空闲 ${lengthOf(len)}" style="${pos(a,len)}">${body}</button>`;
}
function track(){
  if(miniView()) return;
  const tl=$('timeline'),saved=top;
  ppm=clamp(1.8,2.6,(tl.clientHeight-40)/300)*zoom;
  let html='<div class="axis"></div>';
  for(let t=0;t<=DAY;t+=15){
    const cl=t%60===0?'hour':t%30===0?'half':t%15===0?'quarter':'';
    const label=(t%60===0||ppm>=1.55&&t%30===0)&&(date!==today||Math.abs(t-now)*ppm>=22)?`<span class="hr-text">${fmt(t)}</span>`:'';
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
  if(date===today) html+=`<div class="nowline ${scheduled().some(t=>t.start<now&&end(t)>now&&t!==p)?'over-event':''}" style="top:${y(now)}px"><span class="now-tag mono">${fmt(now)}</span></div>`;
  $('track').style.height=DAY*ppm+40+'px';
  $('track').innerHTML=html;
  tl.scrollTop=saved*ppm;
  onScroll();
  refreshPassage();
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
      const s=clamp(a,b-p.mins,activeSlot!=null&&activeSlot>=first&&activeSlot+p.mins<=b?activeSlot:Math.ceil(first/5)*5);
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
  candidate.querySelector('.remaining').textContent=(+zone.dataset.end)-s-t.mins>0?'余 '+brief((+zone.dataset.end)-s-t.mins):'正好';
  zone.dataset.preview=s;
  const key=activeSlot;
  zone.classList.toggle('primary-option',key!=null&&key>=+zone.dataset.gap&&key+t.mins<=+zone.dataset.end);
  const alt=zone.querySelector('.alt-slot');
  if(alt)alt.style.top=clamp(0,Math.max(0,zone.offsetHeight-26),(s-Number(zone.dataset.gap))*ppm+Math.min(23,height(t.mins)*.5)-12)+'px';
}




// The full-day view uses real interval endpoints, but gives even a
// one-minute appointment a complete row. Never infer a time from row height.
function outline(reset=false){
  const el=$('outline'),old=el.scrollTop,events=scheduled(),p=item(selected);
  const rows=[];
  const attr=t=>`data-id="${t.id}"`;
  const bar=`<i class="rail"></i>`;
  function opening(a,b,past=false){
    if(b<=a)return;
    const fitsHere=p&&!past&&b-a>=p.mins;
    const daylight=!past&&date!==today&&a===0&&b>=480+(p?.mins??30)?480:a;
    const choice=p&&fitsHere&&activeSlot!=null&&activeSlot>=a&&activeSlot+p.mins<=b?activeSlot:daylight;
    const label=p?past?'已过去':fitsHere?`可排 ${range(choice,choice+p.mins)}`:`还差 ${shortLen(p.mins-(b-a))}`:`空闲 ${shortLen(b-a)}`;
    const current=date===today&&a===now;
    if(past&&a===0&&b!==DAY&&!current)return;
    rows.push(`<button class="opening ${past?'old':''} ${current?'is-now':''} ${p?(fitsHere?'can':'cant'):''}"
        data-gap="${a}" data-end="${b}" data-outline="${choice}" title="${range(a,b)}">
        <time>${fmt(a)}</time>${bar}<span class="station">${icon('plus',15)}</span>
        <span class="cut">${label}</span>${p&&fitsHere?`<span class="op-left">${b-a===p.mins?'正好':'可用 '+shortLen(b-a)}</span>`:''}
      </button>`);
  }
  function free(a,b){
    if(date===today&&a<now){
      opening(a,Math.min(b,now),true);
      if(b>now)opening(now,b);
    }else opening(a,b);
  }
  let cursor=0;
  for(const t of events){
    if(p&&p.id===t.id)continue;
    free(cursor,t.start);
    const ended=date<today||date===today&&end(t)<=now;
    const current=date===today&&t.start<=now&&end(t)>now&&!t.done;
    const title=esc(t.title),past=t.done||ended,extra=t.actual?'实际 '+spanOf(t.actual):current?'还剩 '+shortLen(end(t)-now):past?(t.done?'已完成':'未完成'):shortLen(t.mins);
    rows.push(`<div tabindex="0" role="button" data-item="${t.id}" title="${title}　${spanOf(t)}" class="agenda-entry tint${t.tint} ${past?'past':''} ${current?'is-now':''} ${t.done?'complete':''} ${t.id===highlighted?'arrived':''}">
        <time>${fmt(t.start)}<span>${fmt(end(t))}</span></time>${bar}
        <span class="station">${icon(t.kind,21)}</span>
        <div class="grow">
          <div class="event-title cut">${title}</div>
          <small>${extra}${t.subtasks?.length?'　小待办 '+subTotal(t.subtasks):''}${t.original&&spanOf(t.original)!==spanOf(t)?'　原定 '+spanOf(t.original):''}</small>
        </div>
        <div class="row ops">${btn('pick','找空档重排','replace',attr(t),18)}${btn('menu','更多操作','more',attr(t),19)}</div>
        ${btn('done',t.done?'标为未完成':'标为完成',t.done?'check':'circle',attr(t),22,'complete-btn')}
      </div>`);
    cursor=end(t);
  }
  free(cursor,DAY);
  el.innerHTML=rows.join('');
  if(!events.length&&!p){
    el.innerHTML=`<div class="day-start"><i>${icon('calendar',32,1.45)}</i>
      <h2>${shortDay(date)}还没有安排</h2>
      <p>${queue().length?'从待安排里挑一件事，或新建日程。':'先记下一件想做的事。'}</p>
      <div class="row">${btn('voice','语音记事 · V','mic','',19,'voice-btn')}<button class="action" data-action="new">${icon('plus',17)} 新建日程</button></div></div>`;
  }
  el.scrollTop=reset?0:old;
  if(reset)el.querySelector('.arrived,.opening.can,.is-now')?.scrollIntoView({block:'nearest'});
}
// Resize only the two scrolling regions. Keep the header controls available
// at every height, and write just one preference change on pointer release.
function setSideSplit(value){
  if(value===sideSplit)return;
  sideSplit=value;
  if(value&&!splitDrag)lastSplit=value;
  layoutSide();
  if(!splitDrag)rememberView();
}
function finishSplit(cancel){
  const d=splitDrag;
  if(!d)return;
  splitDrag=null;
  const bar=$('dayDivider');
  if(bar.hasPointerCapture(d.pointer))bar.releasePointerCapture(d.pointer);
  document.body.classList.remove('dividing');
  if(cancel){
    sideSplit=d.initial;
    layoutSide();
  }else if(sideSplit!==d.initial){
    if(sideSplit)lastSplit=sideSplit;
    rememberView();
  }
}
$('dayDivider').onpointerdown=e=>{
  if(!ready||saving||drag||resize||marquee||splitDrag||e.button!==0)return;
  const h=$('tasks').clientHeight;
  splitDrag={pointer:e.pointerId,y:e.clientY,h,total:h+$('sideDay').clientHeight,initial:sideSplit};
  e.currentTarget.setPointerCapture(e.pointerId);
  document.body.classList.add('dividing');
};
$('dayDivider').onpointermove=e=>{
  if(splitDrag?.pointer!==e.pointerId)return;
  const d=splitDrag,dy=e.clientY-d.y;
  if(!dy&&sideSplit===d.initial)return;
  const share=Math.round((d.h+dy)*100/d.total);
  setSideSplit(share<10?0:clamp(20,80,share));
};
$('dayDivider').onpointerup=e=>{if(splitDrag?.pointer===e.pointerId)finishSplit(false)};
$('dayDivider').onlostpointercapture=()=>finishSplit(true);
$('dayDivider').ondblclick=()=>setSideSplit(42);
$('dayDivider').onkeydown=e=>{
  if(splitDrag||e.ctrlKey||e.altKey||e.metaKey)return;
  const levels={ArrowUp:sideSplit<=20?0:Math.max(20,sideSplit-5),
    ArrowDown:sideSplit?Math.min(80,sideSplit+5):20,Home:0,End:80,Enter:sideSplit?0:lastSplit};
  if(!Object.hasOwn(levels,e.key))return;
  e.preventDefault();setSideSplit(levels[e.key]);
};
function rememberView(){
  kit.setView(Math.round(zoom*100),overview,sideDay,sideSplit).catch(()=>toast('未能记住视图偏好'));
}
function switchView(value){
  if(mode||value===overview)return;
  overview=value;resetHover();paint(true);rememberView();
}

let earlierDay='';
function small(reset=false){
  const q=displayedQueue(),from=availableFrom(),focus=next()?.id;
  const distance=$('mini').querySelector('.mini-list')?.scrollTop||0;
  let rows='';
  function slot(a,b,t){
    const current=date===today&&a<=now&&b>now;
    const title=t?esc(t.title):'空闲';
    const label=t?`data-action="edit" data-id="${t.id}"`:`data-action="mini-filter" data-id="${a}" data-end="${b}"`;
    const form=!t?'open':t.done?'complete':t.id===focus?'next':'';
    return `<div class="mini-row ${current?'is-now':''} tint${t?.tint??1}">
      <div class="mini-start">${fmt(a)}</div>
      <div class="mini-slot row ${form}">
        <button class="row mini-title" ${label} title="${title}　${range(a,b)}">${icon(t?t.kind:'plus',16)}
        <b class="cut grow">${title}</b><small>${brief(b-a)}</small></button>
        ${t?btn('done',t.done?'标为未完成':'标为完成',t.done?'done':'circle',`data-id="${t.id}"`,17):''}
        ${t?subButton(t):''}
      </div></div>${t?inlineList(t):''}`;
  }
  if(tab==='agenda'){
    let time=from;
    const events=scheduled();
    const earlier=events.filter(t=>end(t)<=from&&
      (t.subtasks?.some(s=>!s.done)||dirtyDraft(openLists.get(listKey(t.id)))));
    if(earlier.length){
      const show=earlierDay===date||earlier.length===1;
      if(earlier.length>1)rows+=`<button class="mini-earlier" data-action="earlier" aria-expanded="${show}">
        ${icon(show?'down':'next',14)}较早的安排里还有小待办 · ${earlier.length} 项</button>`;
      if(show)for(const t of earlier)rows+=slot(t.start,end(t),t);
    }
    for(const t of events){
      if(end(t)<=from)continue;
      if(t.start>time)rows+=slot(time,t.start,null);
      rows+=slot(t.start,end(t),t);
      time=end(t);
    }
    if(time<DAY)rows+=slot(time,DAY,null);
    if(!events.length)rows+=`<button class="mini-new" data-action="new">${icon('plus',17)} 新建事项</button>`;
  }else{
    rows=q.length?q.map(t=>taskRow(t,true)).join(''):blank();
    if(filter)rows=`<button class="mini-filter" data-action="mini-tasks" title="显示所有待安排事项">${range(...filter)}${icon('close',15)}</button>`+rows;
    if(!filter)rows+=list().filter(t=>t.done&&t.start==null&&!keepInQueue(t)).map(t=>taskRow(t,true)).join('');
  }
  $('mini').innerHTML=`<header class="small-head row">${dateTitle()}${nav()}<div class="row">${viewButtons(true)}</div></header>
    ${clock()}
    <div class="mini-tabs row">
    <button data-action="mini-agenda" class="${tab==='agenda'?'chosen':''}">${date===today?'接下来':'日程'}</button>
    <button data-action="mini-tasks" class="${tab==='tasks'?'chosen':''}">待安排 <span class="count">${q.length}</span></button>
    <div class="row tools">${undoTools()}${btn('recall','回顾 · Ctrl + H','recall','',17)}${btn('search','搜索','search','',17)}</div></div>
    <div class="mini-list">${rows}</div>
    ${composer()}`;
  if(!reset)$('mini').querySelector('.mini-list').scrollTop=distance;
}
function paint(reset=false){
  document.documentElement.dataset.dateKey=date;
  resetHover();
  const focused=document.activeElement;
  const old=focused?.closest('[data-item]')?.dataset.item;
  const oldSide=focused?.closest('[data-side-id]')?.dataset.sideId;
  const inDrawer=focused?.closest('#drawer');
  const a=focused?.dataset.action;
  const qpos=$('tasks').scrollTop;
  if(mode){
    $('watch').replaceChildren();
    small(reset);
  }else{
    $('mini').replaceChildren();
    $('timeline').hidden=overview;$('outline').hidden=!overview;
    document.body.classList.toggle('in-outline',overview);
    header();drawer();
    if(overview)outline(reset);else {ruler();track();}
    $('tasks').scrollTop=reset?0:qpos;
  }
  if(mode||overview)refreshPassage();
  if(!focused?.isConnected&&!reset&&!$('modal').open&&document.body.matches(':not(.dragging)')){
    const rec=old?document.querySelector(`[data-item="${old}"]`):
      oldSide?$('sideDay').querySelector(`[data-side-id="${oldSide}"]`):
      mode?$('mini'):inDrawer?$('drawer'):$('toolbar');
    const identity=focused?.dataset.id;
    if(a&&rec)rec.querySelector(`[data-action="${a}"]`+(identity?`[data-id="${identity}"]`:''))?.focus({preventScroll:true});
    else if(old)rec?.focus({preventScroll:true});
  }
}
function pick(t){
  if(!t)return;
  if(t.done)return edit(t);
  if(filter&&t.start==null)return assign(t,filter[0]);
  if(mode)return handleQuick(t);
  filter=null;
  selected=selected===t.id?null:t.id;
  if(selected){
    const slots=suggestionsFor(t),s=slots[0]?.start;activeSlot=s??null;
    if(!overview&&s!=null&&(s<top||s+t.mins>top+span()))top=Math.max(0,s-45);
  }
  paint(true);
}
function handleQuick(t){
  const s=filter?.[0]??suggestionsFor(t)[0]?.start;
  if(!t.done&&s!=null)return assign(t,s);
  edit(t);
}
function chooseGap(a,b){
  if(filter&&filter[0]===a&&filter[1]===b){clear();paint();return;}
  if(!queue().some(t=>fits(t,[a,b])))return edit(null,a,b);
  filter=[a,b];tab='tasks';paint(true);$('tasks').scrollTop=0;
}
let returnToRecall=null;
function openDialog(markup,cl=''){
  hideMenu();clearToast();
  returnToRecall=null;
  $('modal').onkeydown=null;
  $('modal').className=cl;
  $('modal').innerHTML=markup;
  if(!$('modal').open)$('modal').showModal();
  $('modal').scrollTop=0;
}
function closeModal(back=false){
  const restore=returnToRecall;
  returnToRecall=null;
  cancelVoice();
  if($('modal').open)$('modal').close();
  $('modal').replaceChildren();
  if(back&&restore)restore();
}
$('modal').addEventListener('cancel',e=>{
  e.preventDefault();if(saving)return;
  if(liveVoice!=null&&$('editor')){cancelVoice();voiceState('idle');return;}
  closeModal(true);
});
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
    const classes=[kit.read(key).length?'has-items':'',date===key?'on':'',key===today?'today-date':''];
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
    </div>`,'date-dialog');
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

function guessKind(title){
  const hint=suggestions.find(([pattern])=>pattern.test(title));
  return {kind:hint?.[1]||'list',tint:hint?.[2]||1};
}
function showRecall(initialQuery=''){
  clear();paint();
  const origin=date,anchor=top;
  function inspect(task,restore){
    edit(task);
    returnToRecall=()=>{goDay(origin,anchor);restore();};
    $('editor').querySelector('.edit-top').insertAdjacentHTML('afterbegin',btn('from-recall','返回回顾 · Esc','prev','',17));
  }
  window.shixiRecall({today,date,openDialog,closeModal,goDay,inspect,search,icon,initialQuery});
}
function search(initialQuery=''){
  openDialog(`<div class="modal search-panel">
    <div class="row spread"><h2 id="formTitle" class="grow">搜索日程</h2><button type="button" data-action="recall" class="quiet">${icon('recall',16)}回顾</button>${btn('close','关闭','close')}</div>
    <label class="search-field row">${icon('search',19)}<input id="query" placeholder="输入事项、小待办或日期" autocomplete="off" autofocus maxlength="120"></label>
    <div id="results"></div></div>`,'search-dialog');
  const input=$('query'),keys=kit.keys().sort((a,b)=>Math.abs(parseDay(a)-parseDay(date))-Math.abs(parseDay(b)-parseDay(date)));
  function show(){
    const term=input.value.trim().toLowerCase();
    const entries=[];
    for(const key of keys){
      for(const v of kit.read(key)){
        const child=term&&v.subtasks?.find(s=>s.title.toLowerCase().includes(term));
        if(term&&!child&&!v.title.toLowerCase().includes(term)&&!key.includes(term)&&!labelDay(key).includes(term))continue;
        entries.push(`<button data-action="result" data-id="${v.id}" data-key="${key}" class="result row tint${v.tint}">
          ${icon(v.done?'done':v.kind,17)}
          <span class="grow cut">${esc(v.title)}${child?' · '+esc(child.title):''}</span>
          <small>${parseDay(key).getFullYear()!==clockDate.getFullYear()?key:shortDay(key)}　${v.start==null?'待安排':fmt(v.start)}</small></button>`);
        if(entries.length>=50)break;
      }
      if(entries.length>=50)break;
    }
    $('results').innerHTML=entries.join('')||`<p>${term?'找不到相符的事项':'还没有日程'}</p>`;
  }
  input.value=initialQuery;
  input.oninput=show;show();input.focus();
  $('modal').onkeydown=e=>{
    if(!$('query')||e.isComposing)return;
    if(e.key==='Enter'&&document.activeElement===input){e.preventDefault();$('results').querySelector('button')?.click();}
    if(e.key==='ArrowDown'||e.key==='ArrowUp'){
      e.preventDefault();
      const items=[input,...document.querySelectorAll('#results button')];
      items[clamp(0,items.length-1,items.indexOf(document.activeElement)+(e.key==='ArrowUp'?-1:1))].focus();
    }
  };
}

function cancelVoice(){
  if(liveVoice==null)return;
  const id=liveVoice;
  liveVoice=null;
  kit.voice('cancel',id).catch(()=>{});
}
// Use the capture worker's clock. It accounts for resumed speech and never
// extends the hard limit, even if a volume message is delayed in transit.
function listeningHint(quietMs=0,elapsedMs=0){
  const form=$('editor')||$('capture');
  if(form?.dataset.phase!=='listening')return;
  const editor=form.id==='editor', node=$(editor?'dictateStatus':'voiceHint');
  const pause=kit.pauseSeconds||6;
  const remaining=Math.max(1,Math.ceil((45000-elapsedMs)/1000));
  const silence=Math.max(1,Math.ceil(pause-quietMs/1000));
  let hint=editor?'正在听事项名称':'停顿 '+pause+' 秒后自动结束 · Enter 立即结束';
  if(remaining<=5&&remaining<=silence)hint='还可录 '+remaining+' 秒';
  else if(quietMs>=1000&&silence<=3)hint='还在听 · '+silence+' 秒后结束';
  if(node.textContent!==hint)node.textContent=hint;
}
function voiceState(phase,message=''){
  const f=$('capture'),editor=$('editor');
  const recording=['opening','listening','decoding','stopping'].includes(phase);
  if(editor){
    const form=editor.elements;
    editor.dataset.phase=phase;
    $('dictating').hidden=!recording;
    $('dictateStatus').textContent=({listening:'正在听事项名称',opening:'正在打开麦克风…',decoding:'本机识别中…',stopping:'正在结束…'})[phase]||'';
    if(phase==='listening')listeningHint();
    $('dictateStop').disabled=phase!=='listening';
    $('editBody').inert=recording;
    editor.querySelector('.ops-row').inert=recording;
    editor.querySelector('[data-action=voice]').disabled=recording;
    if(!recording){
      editor.oninput();
      if(message)$('error').textContent=message;
      form.title.focus();
    }
    return;
  }
  if(!f)return;
  f.dataset.phase=phase;
  $('voiceDisplay').hidden=!recording;
  $('textArea').hidden=recording;
  $('preview').hidden=recording;
  $('submitCapture').hidden=recording;
  $('error').textContent=message;
  const labels={opening:'正在打开麦克风…',listening:'正在听',decoding:'正在本机识别…',stopping:'正在结束录音…'};
  $('listening').textContent=labels[phase]||'';
  $('voiceHint').textContent='';
  if(phase==='listening')listeningHint();
  $('stopVoice').disabled=phase!=='listening';
  if(recording)$('stopVoice').focus();
  else{
    f.refresh();
    $('sentence').focus();
    $('sentence').setSelectionRange($('sentence').value.length,$('sentence').value.length);
    if(message)$('error').textContent=message;
  }
}
function listen(){
  if(liveVoice!=null||(!$('capture')&&!$('editor')))return;
  $('capture')?.resetClock();
  if($('editor'))$('editor').style.setProperty('--meter',0);
  const session=liveVoice=++voiceSession;
  for(const bar of $('wave')?.children||[])bar.style.removeProperty('--level');
  voiceState('opening');
  kit.voice('start',session).catch(e=>{
    if(session!==liveVoice)return;
    liveVoice=null;
    voiceState('error',e.message||'无法使用麦克风，请检查权限。');
  });
}
function stopVoice(){
  if(liveVoice==null)return;
  voiceState('stopping');
  const active=liveVoice;
  kit.voice('stop',active).catch(()=>{
    if(active!==liveVoice)return;
    cancelVoice();voiceState('error','请重试录音，或用键盘输入。');
  });
}
window.addEventListener('shixi:voice',({detail:m})=>{
  if(liveVoice!==m.session||(!$('capture')&&!$('editor'))||!$('modal').open)return;
  switch(m.phase){
    case 'volume':{
      listeningHint(m.quietMs,m.elapsedMs);
      if($('editor')){$('editor').style.setProperty('--meter',m.level/100);return;}
      const bars=$('wave').children;
      for(let n=0;n<bars.length-1;n++)bars[n].style.setProperty('--level',bars[n+1].style.getPropertyValue('--level')||0);
      bars[bars.length-1].style.setProperty('--level',Math.min(1,m.level/80));
      break;
    }
    case 'listening':case 'decoding':voiceState(m.phase);break;
    case 'error':liveVoice=null;voiceState('error',m.text);break;
    case 'result':{
      liveVoice=null;
      if($('editor')){
        const input=$('editor').elements.title;
        const words=m.text.trim();
        if(words.length>120)return voiceState('error','名称超过 120 个字，请再说短一些。');
        $('restoreTitle').hidden=!input.value;
        $('restoreTitle').dataset.prior=input.value;
        input.value=words;input.dispatchEvent(new Event('input',{bubbles:true}));
        voiceState('result');return;
      }
      const f=$('capture');
      if($('sentence').value.trim())f.prior=$('sentence').value;
      $('sentence').value=m.text;
      f.resetOverride();
      voiceState('result');
      break;
    }
  }
});
function proposed(day,start,mins,except=null){
  if(start==null)return {problem:'',slot:null};
  const collision=S.clash(kit.read(day),start,mins,except);
  const problem=start+mins>DAY?'结束时间超过了午夜':collision?`与「${collision.title}」的 ${spanOf(collision)} 冲突`:'';
  const slot=problem?S.slots(kit.read(day),mins,Math.max(start,day===today?now:0),except)[0]:null;
  return {problem,slot};
}
function capture(voice=false,raw='',subtasks=[]){
  let day,minute,baseDate,override;
  const initial=filter;
  openDialog(`<form class="modal capture" id="capture" data-phase="idle">
    <div class="row spread"><h2 id="formTitle">快速记录</h2>${btn('close','关闭','close')}</div>
    <div id="voiceDisplay" hidden>
      <strong id="listening" aria-live="polite"></strong>
      <div id="wave" aria-hidden="true">${'<i></i>'.repeat(37)}</div>
      <p id="voiceHint"></p>
      <button type="button" id="stopVoice" data-action="voice-stop" aria-label="结束录音"><i></i></button>
      <small>本机识别 · 不保存录音</small>
    </div>
    <div id="textArea">
      <label class="sentence-wrap">
        <textarea aria-label="一句话记录日程" id="sentence" autocomplete="off" placeholder="明天下午三点半开会，45 分钟" rows="2" maxlength="600" autofocus>${esc(raw)}</textarea>
        ${btn('voice','开始语音记事','mic','',20,'voice-btn')}
      </label>
      <div class="recall row" hidden><button type="button" class="quiet" id="revert">恢复上次输入</button></div>
    </div>
    <div id="preview" aria-live="polite"></div>
    <div id="error" role="alert"></div>
    <div class="row ops-row" id="submitCapture">
      <button type="button" class="quiet" id="details">${icon('settings',16)}调整详情</button>
      <button class="action save" type="submit">添加</button>
    </div></form>`,'quick-dialog');
  const f=$('capture'),sentence=$('sentence');
  let draft=null;
  function refresh(){
    const value=sentence.value.trim();
    f.toggleAttribute('data-dirty',!!value);
    $('revert').parentNode.hidden=!f.prior;
    const save=f.querySelector('.save');
    save.disabled=!value;
    $('error').textContent='';
    if(!value){
      $('preview').innerHTML=`<div class="empty-preview">${initial?'将放入 '+range(...initial):'只写事项名称，就会放入「待安排」'}</div>`;
      draft=null;return;
    }
    draft=window.interpretPlan(value,{today:day,date:baseDate,now:minute});
    if(initial&&!draft.hasDate&&!draft.hasTime&&!draft.warning){
      draft.start=initial[0];
      if(!draft.hasDuration)draft.mins=Math.min(30,initial[1]-initial[0]);
    }
    const prior=draft.start;
    const ambiguous=draft.ambiguousClock&&prior!=null&&prior+720+draft.mins<=DAY;
    const chooseClock=ambiguous&&override===undefined;
    if(override!==undefined)draft.start=override;
    const {title,date:key,start,mins,warning}=draft;
    const {problem,slot}=chooseClock?{}:proposed(key,start,mins);
    const {kind,tint}=guessKind(title);
    const noTitle=!title.trim()||title.length>120;
    const when=chooseClock?'选择开始时间':start==null?'待安排':range(start,start+mins);
    const fullDate=key.slice(0,4)!==day.slice(0,4)?key:labelDay(key);
    $('preview').innerHTML=`<button type="button" id="draft" class="draft row tint${tint}" title="修改事项、日期和时间">
      <i>${icon(kind,20)}</i>
      <div class="grow"><b class="cut">${esc(title||'请补充事项名称')}</b>
      <small>${fullDate}　${when} · ${shortLen(mins)}</small></div>${icon('next',16)}</button>`+
      (chooseClock?`<div class="clock-options" role="group" aria-label="请选择开始时间">
       <button type="button" id="earlier">${fmt(prior)}</button>
       <button type="button" id="later">${fmt(prior+720)}</button>
       <button type="button" id="park">先不排时间</button></div>`:
        ambiguous?'<div class="changed-clock row"><span>已确认开始时间</span><button class="quiet" type="button" id="resetSlot">重新选择</button></div>':
        override!==undefined?`<div class="changed-clock row"><span>原定 ${fmt(prior)}　→　${override==null?'改为待安排':'已改到 '+fmt(override)}</span><button class="quiet" type="button" id="resetSlot">撤销</button></div>`:'')+
      (warning&&!ambiguous?`<p class="warning">${esc(warning)}</p>`:'')+
      (problem?`<div class="conflict"><p>${esc(problem)}</p><div class="row">
       ${slot?`<button type="button" id="swap">改到 ${range(slot.start,slot.end)}</button>`:''}
       <button type="button" id="park">先不排时间</button></div></div>`:'');
    if(chooseClock){
      $('earlier').onclick=()=>{override=prior;refresh()};
      $('later').onclick=()=>{override=prior+720;refresh()};
    }
    if(ambiguous&&override===null)$('resetSlot').previousElementSibling.textContent='暂不安排时间';
    if($('resetSlot'))$('resetSlot').onclick=()=>{override=undefined;refresh();};
    if($('park'))$('park').onclick=()=>{override=null;refresh()};
    if($('swap'))$('swap').onclick=()=>{override=slot.start;refresh()};
    $('draft').onclick=()=>$('details').click();
    if(title.length>120)$('error').textContent='名称超过 120 个字符，请精简后添加。';
    save.disabled=noTitle||!!problem||!!chooseClock;
    save.textContent=start==null?'加入待安排':override!==undefined?'添加到 '+fmt(start):'添加日程';
  }
  f.refresh=refresh;
  f.resetClock=()=>{const d=new Date();day=dayKey(d);minute=minutes(d);baseDate=date===today?day:date;};
  f.resetOverride=()=>{override=undefined;};
  f.resetClock();
  $('revert').onclick=()=>{sentence.value=f.prior;f.prior=null;override=undefined;refresh();};
  sentence.oninput=()=>{f.resetClock();override=undefined;refresh()};
  sentence.onkeydown=e=>{
    if(e.key==='Enter'&&!e.isComposing&&e.keyCode!==229){
      e.preventDefault();
      if(!e.repeat&&!f.querySelector('.save').disabled)f.requestSubmit();
    }
  };
  $('details').onclick=()=>edit(null,null,DAY,{...draft,
    start:draft?.ambiguousClock&&override===undefined?null:draft?.start,raw:sentence.value,subtasks});
  f.onsubmit=e=>{
    e.preventDefault();
    if(!draft||liveVoice!=null||f.querySelector('.save').disabled||saving)return;
    const {title,date:key,start,mins}=draft;
    if(!validKey(key)||!title.trim()||proposed(key,start,mins).problem)return refresh();
    const t={id:createId(key),title:title.trim(),start,mins,...guessKind(title),done:false};
    if(subtasks.length)t.subtasks=subtasks;
    commit(S.insert(kit.read(key),t),labelDay(key)+(start==null?' · 已加入待安排':' · '+spanOf(t)),
      {date:key,tab:start==null?'tasks':'agenda',at:start,mins,id:t.id});
  };
  refresh();
  if(voice)listen();else sentence.focus();
}

function edit(t=null,s=null,b=DAY,draft=null){
  const fields=t||{title:draft?.title||'',mins:draft?.mins??Math.min(30,b-(s??0)),
    start:draft?.start??s,done:false,...guessKind(draft?.title||'')};
  const day=draft?.date||date;
  const option=Object.entries(categories).map(([key,label])=>
    `<option value="${key}" ${fields.kind===key?'selected':''}>${label}</option>`).join('');
  const swatches=['群青','松绿','藤紫'].map((name,k)=>
    `<label class="swatch tint${k+1}" title="${name}"><input name="tint" aria-label="${name}" type="radio" value="${k+1}" ${fields.tint===k+1?'checked':''}><i></i></label>`).join('');
  const time=fields.start==null?'':fmt(fields.start);
  const previous=fields.original&&(time===''||spanOf(fields.original)!==spanOf(fields));
  if(filter||selected){clear();paint();}
  openDialog(`<form class="modal" id="editor" data-id="${t?.id||''}">
    <div class="row spread edit-top">
      ${draft?.raw!==undefined?btn('to-sentence','返回原句','prev','',17):''}
      <h2 id="formTitle">${t?'编辑事项':'新建事项'}</h2><span class="grow"></span>
      ${btn('voice','听写事项名称，保留已选时间','mic','',18)}${btn('close','关闭','close')}</div>
    <div id="dictating" class="row" hidden><span class="mic-level"></span><b id="dictateStatus" class="grow cut"></b>
      <button id="dictateStop" type="button" class="quiet" data-action="voice-stop">结束</button>
      <button type="button" class="quiet" data-action="voice-cancel">取消</button></div>
    <section id="editBody">
    <button class="quiet" id="restoreTitle" type="button" data-action="restore-title" hidden>恢复上一个名称</button>
    <input class="title-input" aria-label="事项名称" name="title" type="text" placeholder="要安排什么？" value="${esc(fields.title)}" maxlength="120" autocomplete="off" required autofocus>
    <div class="sub-list" id="editSubs" data-checklist="editor" role="group" aria-label="小待办"></div>
    <div class="field-group">
      <div class="row setting">${icon('calendar',17)}<label for="editDay">日期</label>
      <input id="editDay" type="date" name="date" min="${firstDate}" max="${lastDate}" value="${day}" required></div>
      <div class="row setting">${icon('clock',17)}<label for="editTime">开始时间</label>
        <button type="button" data-action="unplan" class="quiet" id="parkTime">暂不安排</button>
        <input id="editTime" name="start" aria-label="开始时间" type="time" value="${time}" step="60"></div>
      <div class="row setting">${icon('timer',17)}<label for="editMins">时长</label>
        <span class="readout cut" id="readout"></span><div class="unit row"><input id="editMins" name="mins" aria-label="时长（分钟）" type="number" required min="1" max="1440" step="1" value="${fields.mins}"><span>分钟</span></div></div>
      <div class="duration-presets row">${[15,25,30,45,60,90].map(m=>`<button type="button" data-action="duration" data-mins="${m}">${m}</button>`).join('')}</div>
      <div class="row setting category"><span id="cat-icon">${icon(fields.kind,17)}</span>
        <select name="kind" aria-label="类别">${option}</select>
        <div class="row palette">${swatches}</div>
      </div>
    </div>
    ${previous?`<div class="original">最初计划　${spanOf(fields.original)}</div>`:''}
    <div class="row checks">
      <label><input type="checkbox" name="done" ${fields.done?'checked':''}>主项已完成</label>
      <label id="hasActual"><input type="checkbox" name="record" ${fields.actual?'checked':''}>记录实际时段</label>
      <button type="button" class="quiet" id="finish-now" hidden>刚刚结束</button>
    </div>
    <div class="row timing" id="actual">
      <label>实际开始<input type="time" name="actualStart" value="${fields.actual?fmt(fields.actual.start):time}"></label>
      <label>实际时长（分钟）<input type="number" name="actualMins" min="1" max="1440" step="1" value="${fields.actual?.mins||fields.mins}"></label>
    </div>
    <div id="adjust-next" hidden>
      <p id="delayed"></p>
      <label><input type="checkbox" id="accept-move"><span id="rearrange"></span></label>
    </div>
    <div role="alert" id="error"></div><div id="repair" class="row"></div>
    </section>
    <div class="row ops-row">
      ${t?btn('remove','删除事项','trash',`data-id="${t.id}"`,17,'delete'):''}
      ${t?.start!=null?`<button type="button" class="quiet" data-id="${t.id}" data-action="back">放回待安排</button>`:''}
      <button class="action save" type="submit">保存</button>
    </div></form>`,'edit-dialog');
  const f=$('editor'),el=f.elements;
  bindSubEditor(t||draft);
  if(draft?.raw!==undefined)f.querySelector('[data-action="to-sentence"]').onclick=()=>{
    const sub=$('editSubs').edit;
    capture(false,draft.raw,withDraft(sub.rows,sub));
  };
  let offer=null,signature='';
  const accept=$('accept-move');
  $('finish-now').onclick=()=>{
    const d=new Date(),start=readTime(el.start.value);
    if(dayKey(d)!==el.date.value||start==null||minutes(d)<=start){validate();return;}
    el.done.checked=el.record.checked=true;
    el.actualStart.value=el.start.value;
    el.actualMins.value=minutes(d)-start;
    validate();
    if(offer)accept.focus();else el.actualMins.focus();
    f.querySelector('.ops-row').scrollIntoView({block:'nearest'});
  };
  function validate(){
    const day=el.date.value, start=readTime(el.start.value),mins=el.mins.valueAsNumber;
    const record=el.done.checked&&el.record.checked;
    $('hasActual').hidden=!el.done.checked;
    $('actual').hidden=!record;
    el.actualStart.disabled=el.actualMins.disabled=!record;
    el.actualStart.required=el.actualMins.required=record;
    $('cat-icon').innerHTML=icon(el.kind.value,17);
    const valid=Number.isInteger(mins)&&mins>=1&&mins<=DAY;
    let error='';
    const {problem,slot}=valid&&validKey(day)?proposed(day,start,mins,day===date?t?.id:null):{};
    if(!validKey(day))error='请选择有效日期。';
    else if(!valid)error='请填写 1 到 1440 的整数分钟数。';
    else if(problem)error=problem;
    else if(record&&el.actualStart.value&&readTime(el.actualStart.value)+el.actualMins.valueAsNumber>DAY)
      error='实际时段跨过了午夜，请调整时间。';
    const d=new Date(),localToday=dayKey(d),minute=minutes(d);
    $('finish-now').hidden=!t||t.done||day!==localToday||start==null||start>=minute||record;
    // Changing the plan or recording a different finish invalidates an old
    // decision. Closing the editor or declining the offer leaves the plan intact.
    const actual=record?{start:readTime(el.actualStart.value),mins:el.actualMins.valueAsNumber}:null;
    offer=!error&&record&&day===date&&day===localToday&&t?.start===start&&t?.mins===mins
      ?S.overrun(list(),t,actual,minute):null;
    const identity=offer?[offer.other.id,offer.start,actual.start,actual.mins].join('/'):'';
    if(signature!==identity){accept.checked=false;signature=identity;}
    $('adjust-next').hidden=!offer;
    if(offer){
      const other=offer.other;
      $('delayed').textContent=`「${other.title}」原定 ${fmt(other.start)} 开始`;
      $('rearrange').textContent=offer.start==null?'将它放回待安排':`同时改排到 ${range(offer.start,offer.start+other.mins)}`;
    }
    $('readout').textContent=start==null?'':valid&&start+mins<=DAY?'结束于 '+fmt(start+mins):'';
    $('parkTime').textContent=start==null?'找空档':'暂不安排';
    for(const button of f.querySelectorAll('[data-mins]'))button.setAttribute('aria-pressed',+button.dataset.mins===mins);
    $('error').textContent=error;
    $('repair').innerHTML=slot?`<button type="button" class="quiet" data-action="fix-time" data-start="${slot.start}">${icon('clock',14)}改到 ${range(slot.start,slot.end)}</button>`:'';
    f.querySelector('.save').textContent=offer&&accept.checked?'保存两项':t?(date===day?'保存':'移动到'+shortDay(day)):start==null?'加入待安排':'添加日程';
    f.querySelector('.save').disabled=!!error;
    return !error;
  }
  let fixedKind=!!t,fixedTint=!!t;
  f.oninput=e=>{
    if(e?.target===el.kind)fixedKind=true;
    if(e?.target?.name==='tint')fixedTint=true;
    if(!t&&e?.target===el.title){
      const hint=guessKind(el.title.value);
      if(!fixedKind)el.kind.value=hint.kind;
      if(!fixedTint)el.tint.value=String(hint.tint);
    }
    if(!el.record.checked&&!fields.actual){
      el.actualStart.value=el.start.value;
      el.actualMins.value=el.mins.value;
    }
    validate();
  };
  f.onchange=validate;
  f.onsubmit=e=>{
    e.preventDefault();
    if(liveVoice!=null||!validate())return;
    const title=el.title.value.trim(),key=el.date.value;
    if(!title||title.length>120){$('error').textContent='请填写 1 到 120 个字符的事项名称。';el.title.focus();return;}
    const moving=!!t&&key!==date;
    const result={id:t&&!moving?t.id:createId(key),title,mins:el.mins.valueAsNumber,start:readTime(el.start.value),
      kind:el.kind.value,tint:+el.tint.value,done:el.done.checked};
    const sub=$('editSubs').edit;
    const children=withDraft(sub.rows,sub);
    if(children.length)result.subtasks=children;
    if(t?.original&&!moving)result.original=t.original;
    if(result.done&&el.record.checked)result.actual={start:readTime(el.actualStart.value),mins:el.actualMins.valueAsNumber};
    const planned=result.start!=null;
    let items=S.insert(kit.read(key),result);
    const move=offer&&accept.checked?offer:null;
    if(move)items=S.insert(items,{...move.other,start:move.start});
    const movedText=move?`已记录实际时段，${move.other.title}${move.start==null?'已放回待安排':'改到 '+fmt(move.start)}`:'';
    commit(items,movedText||(moving?'已移到'+shortDay(key):t?'已更新事项':planned?'已安排在 '+spanOf(result):'已加入待安排'),
      {date:key,leave:moving?list().filter(v=>v.id!==t.id):null,id:result.id,editor:t?listKey(t.id):null,tab:planned?'agenda':'tasks',at:result.start,mins:result.mins});
  };
  validate();el.title.focus();
}

function hideMenu(){const m=$('menu');m.hidden=true;m.replaceChildren();}
function menu(t,box){
  if(!t||$('modal').open)return;
  const m=$('menu');
  function line(action,title,glyph,shortcut=''){
    return `<button role="menuitem" data-action="${action}" data-id="${t.id}">${icon(glyph,16)}${title}<kbd>${shortcut}</kbd></button>`;
  }
  m.innerHTML=line('edit','编辑事项','pen','Enter')+line('done',t.done?'标为未完成':'标为完成',t.done?'circle':'done','空格')+
    (!t.done&&date===today&&t.start!=null&&t.start<now?line('finish','刚刚结束','clock'):'')+
    (!t.done&&!mode?line('pick',t.start==null?'查看可用空档':'找空档重排','replace','R'):'')+
    (t.start!=null?line('back','放回待安排','inbox'):'')+
    (!t.done&&date!==lastDate?line('tomorrow','移到次日待安排','next'):'')+line('duplicate','复制到待安排','copy')+
    '<hr>'+line('remove','删除事项','trash','Del');
  m.hidden=false;
  m.style.left=clamp(6,innerWidth-m.offsetWidth-6,box.left)+'px';
  m.style.top=clamp(6,innerHeight-m.offsetHeight-6,box.bottom+3)+'px';
  m.querySelector('button').focus({preventScroll:true});
}
function duplicate(t){
  const {title,mins,kind,tint}=t;
  const record={id:createId(),title,start:null,mins,kind,tint,done:false};
  if(t.subtasks?.length)record.subtasks=t.subtasks.map(s=>({...s,done:false}));
  commit(update(record),'已复制到待安排',{tab:'tasks',id:record.id});
}
function tomorrow(t){
  const key=addDays(date,1);
  if(!t||!validKey(key))return;
  const {title,mins,kind,tint}=t,record={id:createId(key),title,start:null,mins,kind,tint,done:false};
  if(t.subtasks?.length)record.subtasks=t.subtasks;
  commit(S.insert(kit.read(key),record),'已移到'+shortDay(key)+'的待安排',
    {date:key,leave:list().filter(i=>i!==t),id:record.id,tab:'tasks'});
}
function help(){
  const keys=[['用一句话记日程','N'],['语音记事','V'],['新建并选时间','Ctrl + N'],['搜索日程','Ctrl + K'],['回顾以往日程','Ctrl + H'],['回到现在','T'],['切换日期','←  →'],['撤销 / 重做','Ctrl + Z / Y'],['取消重排','Esc']];
  openDialog(`<div class="modal help"><div class="row spread"><h2 id="formTitle">操作提示</h2>${btn('close','关闭','close')}</div>
    <p>在空白处按住并拖动，划出一段时间。拖动事项底边可改时长，按住 Alt 可精确到分钟。右键事项可以重排或移到次日。</p>
    ${keys.map(([name,key])=>`<div class="row spread"><span>${name}</span><kbd>${key}</kbd></div>`).join('')}</div>`);
}
function changeZoom(delta){
  const z=zoom,center=top+span()/2;
  zoom=delta?clamp(.6,2.5,Math.round(z*10+delta)/10):1;
  top=center-(center-top)*z/zoom;paint();if(zoom!==z)rememberView();
}
function handleAction(button){
  const {action:a,id,key,start}=button.dataset;
  const t=id?item(+id):null;
  const f=$('editor')?.elements;
  if(a!=='menu')hideMenu();
  switch(a){
    case 'prev':shiftDay(-1);break;
    case 'next':shiftDay(1);break;
    case 'prev-week':shiftDay(-7);break;
    case 'next-week':shiftDay(7);break;
    case 'today':goDay(today);break;
    case 'locate':{
      const n=next();
      if(!n)return goDay(today);
      highlighted=n.id;goDay(today,Math.max(0,(n.start>now+120?n.start:now)-40));highlighted=null;
      break;
    }
    case 'search':search();break;
    case 'recall':showRecall($('query')?.value);break;
    case 'subtasks':if(t)toggleList(t);break;
    case 'outline':switchView(true);break;
    case 'toggle-day':sideDay=!sideDay;paint();rememberView();break;
    case 'toggle-tasks':setSideSplit(sideSplit?0:lastSplit);break;
    case 'side-locate':locateSide(t);break;
    case 'scale':switchView(false);break;
    case 'help':help();break;
    case 'result':{
      goDay(key);const hit=item(+id);if(hit){
        if(hit.start!=null){top=Math.max(0,hit.start-35);paint(true);}
        edit(hit);
      }
      break;
    }
    case 'calendar':calendar();break;
    case 'month':calendar(key);break;
    case 'date':goDay(key);break;
    case 'settings':clearToast();kit.settings(date);break;
    case 'mode':kit.toggleMini();break;
    case 'undo':case 'redo':history(a);break;
    case 'zoom':changeZoom(0);break;
    case 'zoom+':changeZoom(1);break;
    case 'zoom-':changeZoom(-1);break;
    case 'cancel':clear();paint();break;
    case 'sort':sortByTime=!sortByTime;paint();break;
    case 'capture':capture();break;
    case 'voice':if($('capture')||$('editor'))listen();else capture(true);break;
    case 'voice-cancel':cancelVoice();voiceState('idle');break;
    case 'restore-title':f.title.value=button.dataset.prior;button.hidden=true;f.title.dispatchEvent(new Event('input',{bubbles:true}));break;
    case 'voice-stop':stopVoice();break;
    case 'new':edit(null,filter?.[0]??null,filter?.[1]??DAY);break;
    case 'edit':if(t)edit(t);break;
    case 'finish':if(t){edit(t);$('finish-now').click();}break;
    case 'menu':menu(t,button.getBoundingClientRect());break;
    case 'earlier':earlierDay=earlierDay===date?'':date;paint();break;
    case 'from-recall':closeModal(true);break;
    case 'close':closeModal();break;
    case 'back':
      if(f){f.start.value='';$('editor').oninput();$('editor').requestSubmit();}
      else unschedule(t);
      break;
    case 'done':toggleDone(t);break;
    case 'completed':expandedDone=!expandedDone;paint();
      if(expandedDone)$('tasks').querySelector('.done-group')?.scrollIntoView({block:'nearest'});break;
    case 'pick':pick(t);break;
    case 'place':assign(t,+start);break;
    case 'tomorrow':tomorrow(t);break;
    case 'duplicate':if(t)duplicate(t);break;
    case 'remove':if(t)commit(list().filter(v=>v.id!==t.id),'已删除「'+t.title+'」');break;
    case 'fix-time':f.start.value=fmt(+start);$('editor').oninput();break;
    case 'duration':f.mins.value=button.dataset.mins;$('editor').oninput();break;
    case 'unplan':{
      if(f.start.value)f.start.value='';
      else{
        const key=f.date.value;
        if(!validKey(key))return;
        const first=S.slots(kit.read(key),+f.mins.value,suggestFrom(key),key===date?+f.start.form.dataset.id:null)[0];
        if(!first){$('error').textContent='没有足够长的空档，请调整时长或日期。';return;}
        f.start.value=fmt(first.start);
      }
      $('editor').oninput();break;
    }
    case 'mini-agenda':clear();tab='agenda';paint(true);break;
    case 'mini-tasks':clear();tab='tasks';paint(true);break;
    case 'mini-filter':chooseGap(+id,+button.dataset.end);break;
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
  if(overview)return +zone.dataset.outline;
  if(!e.detail&&e.type==='click') return clamp(a,b-Math.max(1,mins),Number(zone.dataset.preview??Math.ceil(Math.max(top,a)/5)*5));
  if(!mins&&b-a<=60&&!e.altKey) return a;
  const unit=e.altKey?1:5;
  const offset=drag?.offset??(mins/2);
  const target=mins?e.clientY-ppm*offset:e.clientY;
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
  if(b-a<=60&&!e.altKey) return;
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
  if(!ready||skipClick||kit.open||saving||drag?.active||marquee?.active||resize)return;
  if(e.target===$('modal')){
    const r=$('modal').getBoundingClientRect();
    if(e.clientX<r.left||e.clientX>r.right||e.clientY<r.top||e.clientY>r.bottom){
      if(!$('editor')&&!$('capture')?.hasAttribute('data-dirty'))closeModal();
    }
    return;
  }
  const child=e.target.closest('[data-sub]');
  if(child)return subAction(child.closest('[data-checklist]'),child.dataset.sub,+child.dataset.child);
  const button=e.target.closest('[data-action]');
  if(button)return handleAction(button);
  const row=e.target.closest('[data-item]');
  if(row){
    const t=item(+row.dataset.item);
    if(t?.start!=null)return edit(t);
    return pick(t);
  }
  const zone=e.target.closest('[data-gap]');
  if(zone){
    const p=item(selected),s=guessTime(zone,e,p?.mins||0),b=+zone.dataset.end;
    if(p){
      if(b-(+zone.dataset.gap)<p.mins||zone.classList.contains('cant'))return toast('这段时间放不下该事项');
      return assign(p,s);
    }
    if(overview&&b-s>120&&!queue().some(t=>fits(t,[s,b])))return edit(null,s,b);
    chooseGap(s,b);
  }
});
document.addEventListener('contextmenu',e=>{
  const row=e.target.closest('[data-item],[data-side-id]');
  if(!row||$('modal').open||kit.open||saving||drag?.active)return;
  e.preventDefault();
  menu(item(+(row.dataset.item??row.dataset.sideId)),{left:e.clientX,bottom:e.clientY});
});
document.addEventListener('pointerdown',e=>{
  if(!$('menu').hidden&&!e.target.closest('#menu')){
    hideMenu();e.preventDefault();e.stopImmediatePropagation();
    skipClick=true;
    window.addEventListener('pointerup',()=>setTimeout(()=>skipClick=false,0),{once:true});
  }
},true);
function revealCandidate(el){
  const t=item(selected);
  if(!t||!el?.matches('.candidates button')||drag)return;
  activeSlot=+el.dataset.start;
  const root=$(overview?'outline':'track');
  root.querySelectorAll('.can').forEach(g=>{
    const active=activeSlot>=+g.dataset.gap&&activeSlot+t.mins<=+g.dataset.end;
    g.classList.toggle('primary-option',active);
    if(active){
      if(overview){g.dataset.outline=activeSlot;g.scrollIntoView({block:'nearest'});}
      else{
        if(activeSlot<top||activeSlot+t.mins>top+span())$('timeline').scrollTop=(activeSlot-32)*ppm;
        positionGhost(g,activeSlot);
      }
    }
  });
  for(const button of $('tasks').querySelectorAll('.candidates button'))button.classList.toggle('target',el===button);
}
$('tasks').addEventListener('pointerover',e=>revealCandidate(e.target.closest('button')));
$('tasks').addEventListener('focusin',e=>revealCandidate(e.target));
function moveSelection(e){
  const m=marquee;
  if(!m.active&&Math.abs(e.clientY-m.y)<5)return;
  if(!m.active){
    resetHover();m.active=true;
    document.body.setPointerCapture(e.pointerId);
    document.body.classList.add('selecting');
    m.preview=document.createElement('div');
    m.preview.className='selection-preview';
    $('track').append(m.preview);
  }
  const cursor=clamp(m.a,m.b,timeAt(e.clientY,e.altKey?1:5));
  m.start=Math.min(m.anchor,cursor);
  m.end=Math.max(m.anchor,cursor);
  if(m.end===m.start){
    if(m.end===m.b)m.start=Math.max(m.a,m.end-1);else m.end=Math.min(m.b,m.start+1);
  }
  const len=m.end-m.start;
  m.preview.style.cssText=pos(m.start,len);
  m.preview.textContent=height(len)>29?range(m.start,m.end)+'　'+lengthOf(len):'';
  if(height(len)<=29){
    const hint=$('float');
    hint.textContent=range(m.start,m.end)+'　'+shortLen(len);hint.style.display='block';
    hint.style.left=clamp(5,innerWidth-hint.offsetWidth-10,e.clientX+14)+'px';
    hint.style.top=clamp(6,innerHeight-48,e.clientY+12)+'px';
  }else $('float').style.display='none';
}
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
  if(!ready||saving||drag||resize||marquee||splitDrag||kit.open||mode||e.button!==0||$('modal').open)return;
  const gap=e.target.closest('[data-gap]');
  if(gap&&!selected&&!overview){
    const a=+gap.dataset.gap,b=+gap.dataset.end;
    marquee={a,b,y:e.clientY,pointer:e.pointerId,anchor:clamp(a,b,timeAt(e.clientY,e.altKey?1:5)),active:false};
    return;
  }
  if(e.target.closest('button'))return;
  const el=e.target.closest('[data-item]');if(!el) return;
  const t=item(+el.dataset.item);
  if(!t||t.done&&el.closest('#tasks')) return;
  if(e.target.closest('.resize-handle')){
    const until=scheduled().find(v=>v.start>t.start)?.start??DAY;
    resize={t,el,until,mins:t.mins,pointer:e.pointerId};
    document.body.setPointerCapture(e.pointerId);
    document.body.classList.add('sizing');
    return;
  }
  drag={x:e.clientX,y:e.clientY,t,active:false,previous:selected,filter,pointer:e.pointerId,offset:t.start==null||overview?Math.min(10,t.mins/2):clamp(0,t.mins,(e.clientY-el.getBoundingClientRect().top)/ppm)};
});
function moveDrag(e){
  const d=drag,t=d.t;
  if(!d.active&&Math.hypot(e.clientX-d.x,e.clientY-d.y)<5) return;
  if(!d.active){
    d.active=true;clearToast();activeSlot=suggestionsFor(t)[0]?.start??null;selected=t.id;filter=null;document.body.classList.add('dragging');
    document.body.setPointerCapture(e.pointerId);
    paint();
    $('float').innerHTML=icon(t.kind)+`<b class="cut">${esc(t.title)}</b>${t.mins} 分钟`;
  }
  const el=document.elementFromPoint(e.clientX,e.clientY),zone=el?.closest('.clear.can,.opening.can');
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
  const tl=$(overview?'outline':'timeline'),box=tl.getBoundingClientRect();
  if(e.clientX<box.left||e.clientX>=box.right||e.clientY<box.top||e.clientY>=box.bottom) return;
  const step=e.clientY<box.top+34?-8:e.clientY>box.bottom-34?8:0;
  if(!step) return;
  function stepOnce(){
    if(!drag?.active&&!resize&&!marquee?.active) return;
    const before=tl.scrollTop;
    tl.scrollTop+=step;
    if(before===tl.scrollTop) return;
    if(resize) moveResize(e);
    else if(marquee)moveSelection(e);else moveDrag(e);
    autoScroll=requestAnimationFrame(stepOnce);
  }
  autoScroll=requestAnimationFrame(stepOnce);
}
function stopPointer(cancel=false){
  finishSplit(cancel);
  if(marquee){
    const m=marquee;
    marquee=null;
    if(!m.active)return;
    if(document.body.hasPointerCapture(m.pointer))document.body.releasePointerCapture(m.pointer);
    m.preview.remove();
    document.body.classList.remove('selecting');
    $('float').style.display='none';
    cancelAnimationFrame(autoScroll);
    skipClick=true;setTimeout(()=>skipClick=false,0);
    if(!cancel)edit(null,m.start,m.end,{mins:m.end-m.start});
    return;
  }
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
  else if(marquee?.pointer===e.pointerId)moveSelection(e);
  else if(!drag&&!resize&&!marquee&&$('menu').hidden)highlight(e.target.closest('.clear'),e);
  if(resize||drag?.active||marquee?.active) scrollWhileDragging(e);
});
window.addEventListener('pointerup',e=>{
  if((drag||resize||marquee)?.pointer===e.pointerId)stopPointer();
});
window.addEventListener('pointercancel',()=>stopPointer(true));
window.addEventListener('blur',()=>{stopPointer(true);hideMenu();skipClick=false;});

window.addEventListener('keydown',e=>{
  if(!ready||saving||kit.open||e.isComposing||e.defaultPrevented||e.altKey||e.metaKey)return;
  if($('modal').open){
    const fast=$('query'),past=$('rc-query');
    if(e.ctrlKey&&(fast||past)&&['h','k','f'].includes(e.key.toLowerCase())){
      e.preventDefault();
      if(e.key.toLowerCase()==='h'){
        if(past)past.select();else showRecall(fast.value);
      }else if(fast)fast.select();else search(past.value);
      return;
    }
    if(e.key==='Enter'&&(liveVoice!=null||e.repeat)){
      e.preventDefault();if(!e.repeat&&($('capture')||$('editor'))?.dataset.phase==='listening')stopVoice();
    }
    return;
  }
  if(e.target.closest('input,textarea,select,[contenteditable=true]'))return;
  if(!$('menu').hidden){
    if(e.key==='Escape'||e.key==='Tab'){e.preventDefault();hideMenu();return;}
    if(e.key==='ArrowUp'||e.key==='ArrowDown'){
      const buttons=Array.from($('menu').querySelectorAll('button'));
      e.preventDefault();buttons[(buttons.indexOf(e.target)+(e.key==='ArrowUp'?-1:1)+buttons.length)%buttons.length].focus();
    }
    return;
  }
  if(e.key==='Escape'){stopPointer(true);clear();paint();clearToast();return;}
  if(drag||resize||marquee||splitDrag)return;
  const key=e.key.toLowerCase();
  if(e.ctrlKey){
    if(['z','y'].includes(key)){e.preventDefault();history(key==='z'&&!e.shiftKey?'undo':'redo');}
    if(key==='h'){e.preventDefault();showRecall();}
    if(key==='k'||key==='f'){e.preventDefault();search();}
    if(key==='n'){e.preventDefault();edit(null,filter?.[0]??null,filter?.[1]??DAY);}
    if(!mode&&!overview&&['-','=','+','0'].includes(key)){e.preventDefault();changeZoom(key==='0'?0:key==='-'?-1:1);}
    return;
  }
  const focus=item(+e.target.dataset.item);
  if(focus){
    if(key===' '){e.preventDefault();toggleDone(focus);return;}
    if(key==='r'){e.preventDefault();pick(focus);return;}
    if(key==='enter'){e.preventDefault();edit(focus);return;}
    if(key==='delete'){e.preventDefault();commit(list().filter(t=>t.id!==focus.id),'已删除事项');return;}
  }
  if(e.repeat&&['v','n','t'].includes(key))return;
  if(key==='n'){e.preventDefault();capture();}
  if(key==='v'){e.preventDefault();capture(true);}
  if(key==='a')switchView(!overview);
  if(key==='t'){e.preventDefault();goDay(today);}
  if(key==='?'||key==='/'){e.preventDefault();help();}
  if(key==='arrowleft')shiftDay(-1);
  if(key==='arrowright')shiftDay(1);
});
$('timeline').addEventListener('wheel',e=>{
  if(e.ctrlKey&&!mode&&!drag&&!resize&&!marquee&&!$('modal').open&&!kit.open){
    e.preventDefault();changeZoom(e.deltaY>0?-1:1);
  }
},{passive:false});
window.addEventListener('resize',()=>{
  if(!ready) return;
  stopPointer(true);
  const compact=miniView();
  if(mode!==compact){
    mode=compact;clear();paint(true);
  }else if(!mode&&!overview)track();
});
function reload(){
  if(!ready) return;
  stopPointer(true);clear();clearToast();
  if($('modal').open)closeModal();
  openLists.clear();journal.clear();top=todayAnchor();paint(true);
}
window.addEventListener('shixi:reload',reload);
document.addEventListener('visibilitychange',()=>{if(!document.hidden) tick()});
window.addEventListener('focus',tick);
window.addEventListener('shixi:visible',e=>{if(e.detail)tick()});
function showStartupError(error,loaded){
  let title='未能连接到时汐',note='请稍候再试。读取本机日程无需联网。',label='重新连接';
  if(loaded){
    title='日程已读取，暂时无法显示';
    note='请重试，已保存的日程不会被改动。';
    label='重新显示';
  }else if(error?.name==='StoreError'){
    title='暂时无法读取本机日程';
    note='请稍候再试。原有日程未被覆盖，请保留数据文件。';
    if(error.message.includes('日程库损坏')){
      title='日程文件可能已损坏';
      note='请保留原文件和备份，不要删除或替换。重新读取不会改动数据。';
    }else if(error.message.includes('日程库正忙')){
      note='日程文件正忙，请稍候再试。原有日程未被覆盖。';
    }
    label='重新读取';
  }else if(error?.name==='SyntaxError'){
    title='收到的日程数据不完整';
    note='已停止载入。原有日程未被覆盖，请保留数据文件。';
    label='重新读取';
  }
  let dialog=$('sx-recovery');
  if(!dialog){
    dialog=document.createElement('dialog');
    dialog.id='sx-recovery';
    dialog.setAttribute('role','alertdialog');
    dialog.setAttribute('aria-labelledby','sx-recovery-title');
    dialog.setAttribute('aria-describedby','sx-recovery-note');
    dialog.innerHTML=`<div class="sx-recovery-body">
      <i aria-hidden="true">${icon('calendar',25,1.6)}</i>
      <section aria-live="polite"><h2 id="sx-recovery-title"></h2><p id="sx-recovery-note"></p></section>
      <button type="button" class="action" autofocus></button>
      <p class="sx-recovery-tip">仍打不开？请关闭窗口。若时汐留在系统托盘，点任务栏右下角的 ∧，右键时汐图标选「退出」。再从「开始」菜单打开时汐。</p>
    </div>`;
    dialog.oncancel=e=>e.preventDefault();
    document.body.append(dialog);
  }
  $('sx-recovery-title').textContent=title;
  $('sx-recovery-note').textContent=note;
  const button=dialog.querySelector('button');
  button.textContent=label;
  button.disabled=false;
  button.onclick=()=>{
    if(ready||button.disabled||!dialog.open||saving||kit.open||$('modal').open||window.shixiHasSubDraft?.())return;
    button.disabled=true;
    button.textContent='正在重试…';
    start(true);
  };
  if(!dialog.open)dialog.showModal();
  button.focus({preventScroll:true});
}
async function start(retry=false){
  let loaded=false;
  try{
    await (retry?kit.retryInit():kit.ready);
    loaded=true;
    if(retry){
      clockDate=new Date();today=date=dayKey(clockDate);now=minutes(clockDate);
    }
    zoom=clamp(.6,2.5,kit.view.zoom/100);
    overview=kit.view.overview;
    sideDay=kit.view.sideDay;
    sideSplit=kit.view.sideSplit;
    lastSplit=sideSplit||42;
    mode=miniView();top=todayAnchor();
    ready=true;paint(true);
    const dialog=$('sx-recovery');
    if(dialog){dialog.close();dialog.remove();}
    document.documentElement.dataset.ready='true';
    setInterval(tick,1000);
  }catch(err){
    ready=false;
    document.documentElement.dataset.ready='false';
    showStartupError(err,loaded);
  }
}
start();
})();

