// Day-local wall-clock minutes. Gaps are half-open intervals, so adjacent
// items are valid. Past time can be edited, but never silently suggested.
(() => {
  'use strict';
  const DAY=1440;
  const end=t=>t.start+t.mins;
  function ordered(items,except=null) {
    return items.filter(t=>t.start!=null&&t.id!==except).sort((a,b)=>a.start-b.start);
  }
  function gaps(items,except=null,from=0) {
    const out=[];
    let cursor=from;
    for (const t of ordered(items,except)) {
      if(t.start>cursor) out.push([cursor,t.start]);
      cursor=Math.max(cursor,end(t));
    }
    if(cursor<DAY) out.push([cursor,DAY]);
    return out;
  }
  function clash(items,start,mins,except=null) {
    if(start==null) return null;
    return ordered(items,except).find(t=>t.start<start+mins&&end(t)>start)||null;
  }
  // At most one suggestion per opening. Preserve minute-level boundaries.
  function slots(items,mins,from,except=null) {
    const slots=[];
    if(!Number.isInteger(mins)||mins<1||mins>DAY)return slots;
    for (const [s,e] of gaps(items,except,from)) {
      if(e-s>=mins)slots.push({start:s,end:s+mins,left:e-s-mins,until:e});
    }
    return slots;
  }
  // A recorded overrun can make one unstarted plan impossible. Never move a
  // chain or a completed appointment. Return a proposal, not a mutation.
  function overrun(items,meeting,actual,now) {
    if(!meeting||meeting.start==null||!actual||actual.start==null||
       !Number.isInteger(actual.mins)||actual.mins<1||
       end(actual)<=end(meeting)||end(actual)>DAY)return null;
    const touched=ordered(items,meeting.id).filter(t=>t.start>=end(meeting)&&
      t.start<end(actual)&&end(t)>actual.start);
    if(touched.length!==1||touched[0].done)return null;
    const other=touched[0];
    const first=slots(items,other.mins,Math.max(end(actual),now),other.id)[0];
    return {other,start:first?.start??null};
  }
  function insert(items,t) {
    if(t.start!=null&&!t.original)t={...t,original:{start:t.start,mins:t.mins}};
    return items.some(v=>v.id===t.id)?items.map(v=>v.id===t.id?t:v):[t,...items];
  }
  // Each date has a logical undo and redo stack. A move occupies one position
  // on both dates. Keep these in a single bounded list, ordered by the last
  // save/undo/redo that pushed each entry, newest last. Snapshots share the
  // immutable arrays held by the bridge; only the changed days are retained.
  function journal(read,write,limit=50) {
    const entries=[], totalLimit=128;
    function latest(key,direction) {
      for(let i=entries.length-1;i>=0;i--){
        const e=entries[i];
        if(e.direction===direction&&e.keys.includes(key))return e;
      }
      return null;
    }
    function pending(key,direction) {
      const entry=latest(key,direction);
      if(!entry)return null;
      const expected=direction==='undo'?entry.after:entry.before;
      for(const k of entry.keys){
        if(k!==key&&latest(k,direction)!==entry)return null;
        const current=read(k);
        // Empty days (or a reader that clones arrays) can have a new identity.
        if(current!==expected[k]&&JSON.stringify(current)!==JSON.stringify(expected[k]))return null;
      }
      return entry;
    }
    // Losing a move creates a gap on BOTH stacks. Older entries on that same
    // side were based on the lost snapshot. Remove the entire dependent prefix
    // transitively, while retaining newer operations and unrelated dates.
    function discard(keys,direction,from) {
      const affected=new Set(keys);
      for(let i=from;i>=0;i--){
        const e=entries[i];
        if(e.direction!==direction||!e.keys.some(k=>affected.has(k)))continue;
        for(const k of e.keys)affected.add(k);
        entries.splice(i,1);
      }
    }
    async function save(changes) {
      const keys=Object.keys(changes);
      if(keys.length<1||keys.length>2)throw Error('只能同时修改一到两天。');
      const before=Object.fromEntries(keys.map(k=>[k,read(k)]));
      await write(changes);
      discard(keys,'redo',entries.length-1);
      entries.push({keys,before,after:changes,direction:'undo'});
      for(const k of keys){
        let count=0;
        for(let i=entries.length-1;i>=0;i--){
          const e=entries[i];
          if(e.direction!=='undo'||!e.keys.includes(k))continue;
          if(++count>limit){
            discard([k],'undo',i);
            break;
          }
        }
      }
      // The oldest entry is already at the bottom on every date it touches.
      if(entries.length>totalLimit)entries.shift();
    }
    async function travel(key,direction,beforeWrite){
      const entry=pending(key,direction);
      if(!entry)return null;
      const reverting=direction==='undo';
      const changes=reverting?entry.before:entry.after;
      if(beforeWrite)beforeWrite(changes);
      await write(changes);
      const i=entries.indexOf(entry);
      if(i<0)return null;
      entries.splice(i,1);
      entry.direction=reverting?'redo':'undo';
      entries.push(entry);
      return reverting?entry.keys[0]:entry.keys[entry.keys.length-1];
    }
    return {save,travel,has:(key,direction)=>!!pending(key,direction),clear:()=>{entries.length=0;}};
  }
  const api={ordered,gaps,clash,slots,overrun,insert,journal};
  if(typeof module!=='undefined'&&module.exports)module.exports=api;
  else window.Slots=api;
})();
