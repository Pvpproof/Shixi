const assert=require('node:assert/strict');
const {gaps,slots,clash,overrun,journal,insert}=require('../ui/planner.js');
const plan=[
  {id:1,start:840,mins:60},{id:2,start:900,mins:45},
  {id:3,start:945,mins:30},{id:4,start:975,mins:20},{id:5,start:1050,mins:40}
];
assert.deepEqual(gaps(plan,2,920),[[920,945],[995,1050],[1090,1440]]);
assert.deepEqual(slots(plan,45,920,2)[0],{start:995,end:1040,left:10,until:1050});
const actual={start:840,mins:80};
assert.deepEqual(overrun(plan,plan[0],actual,920),{other:plan[1],start:995});
assert.equal(overrun(plan,plan[0],actual,1020).start,1090);
assert.equal(overrun(plan,plan[0],actual,1430).start,null);
assert.equal(overrun(plan,plan[0],{...actual,mins:60},920),null);
assert.equal(overrun(plan,plan[0],{...actual,mins:106},920),null);
assert.equal(overrun(plan.map(v=>v.id===2?{...v,done:true}:v),plan[0],actual,920),null);
assert.equal(plan[1].start,900);
assert.equal(clash(plan,920,25,2),null);
assert.equal(clash(plan,920,26,2).id,3);
assert.equal(slots([],20,1430).length,0);
assert.equal(slots([],20,1420).length,1);
assert.equal(slots([],0,0).length,0);
assert.equal(slots([],1440,0).length,1);
assert.equal(insert([],{id:4,start:0,mins:27})[0].original.start,0);
for(let n=0;n<1440;n+=7) {
  for(const mins of [1,5,20,45,120,1440]) {
    for(const option of slots(plan,mins,n)){
      assert.ok(option.start>=n && option.end<=1440);
      assert.equal(option.end-option.start,mins);
      assert.equal(clash(plan,option.start,mins),null);
    }
  }
}
(async()=>{
  const data={a:[1],b:[2]}, book=journal(d=>data[d],async v=>{
    if(v.fail)throw Error('failed write');
    Object.assign(data,v);
  },3);
  await book.save({a:[],b:[1,2]});
  await book.save({a:[3]});
  assert.ok(!book.has('b','undo'));
  assert.equal(await book.travel('a','undo'),'a');
  assert.equal(await book.travel('b','undo'),'a');
  assert.deepEqual(data,{a:[1],b:[2]});
  assert.equal(await book.travel('a','redo'),'b');
  assert.deepEqual(data,{a:[],b:[1,2]});
  await book.travel('b','undo');
  await book.save({a:[3]});
  assert.ok(!book.has('b','redo'));
  await assert.rejects(book.save({a:[],fail:true}));
  await book.travel('a','undo');
  assert.deepEqual(data,{a:[1],b:[2]});

  // A new edit after undoing a move must not expose redo snapshots that
  // require the move. Replaying the old "dinner" edit used to erase "call".
  const days={a:['call'],b:[],c:[],d:[]};
  let reject=false;
  const moves=journal(k=>days[k].slice(),async changes=>{
    if(reject)throw Error('disk full');
    Object.assign(days,changes);
  });
  await moves.save({a:[],b:['call']});
  await moves.save({a:['dinner']});
  await moves.travel('a','undo');
  await moves.travel('b','undo');
  reject=true;
  await assert.rejects(moves.save({b:['meeting']}),/disk full/);
  await assert.rejects(moves.travel('a','redo'),/disk full/);
  assert.ok(moves.has('a','redo')&&moves.has('b','redo'));
  reject=false;
  await moves.save({b:['meeting']});
  assert.equal(await moves.travel('a','redo'),null);
  assert.deepEqual(days,{a:['call'],b:['meeting'],c:[],d:[]});

  // A -> B -> C forms one dependency chain. D has its own independent redo.
  await moves.save({d:['read']});
  await moves.travel('d','undo');
  await moves.save({a:[],b:['call','meeting']});
  await moves.save({b:['meeting'],c:['call']});
  await moves.save({c:['call','dinner']});
  await moves.travel('c','undo');
  await moves.travel('c','undo');
  await moves.travel('a','undo');
  await moves.save({a:['call','write']});
  assert.equal(await moves.travel('b','redo'),null);
  assert.equal(await moves.travel('c','redo'),null);
  assert.equal(await moves.travel('d','redo'),'d');
  assert.deepEqual(days,{a:['call','write'],b:['meeting'],c:[],d:['read']});

  // Keep the continuous newer changes on a peer date, but never skip the
  // shared entry evicted when the first date exceeds its limit.
  const state={a:[1],b:[]};
  const short=journal(k=>state[k],async updates=>Object.assign(state,updates),3);
  await short.save({b:[3]});
  await short.save({a:[],b:[1,3]});
  await short.save({b:[1,3,4]});
  for(let n=5;n<8;n++)await short.save({a:[n]});
  assert.equal(await short.travel('b','undo'),'b');
  assert.equal(await short.travel('b','undo'),null);
  assert.deepEqual(state,{a:[7],b:[1,3]});
  assert.equal(await short.travel('b','redo'),'b');
  assert.deepEqual(state.b,[1,3,4]);

  // A revision outside the journal invalidates the whole pair.
  moves.clear();
  await moves.save({c:['read'],d:[]});
  days.d=['other work'];
  assert.equal(await moves.travel('c','undo'),null);
  assert.deepEqual(days.c,['read']);
  assert.deepEqual(days.d,['other work']);

  // Bound the combined undo/redo history across dates. A move counts once.
  const many={a:[1],b:[]};
  const all=journal(k=>many[k]||[],async updates=>Object.assign(many,updates));
  await all.save({a:[],b:[1]});
  await all.save({c:[2]});
  await all.travel('c','undo');
  for(let i=0;i<126;i++)await all.save({['day'+i]:[i]});
  assert.ok(all.has('a','undo')&&all.has('b','undo'));
  await all.save({day126:[126]});
  assert.ok(!all.has('a','undo')&&!all.has('b','undo'));
  assert.equal(await all.travel('c','redo'),'c');
  assert.deepEqual(many.b,[1]);
  all.clear();
  assert.ok(!all.has('c','undo')&&!all.has('day126','undo'));
  console.log('PASS gap placements, preserved appointments, day boundaries, cross-date branches and bounded undo/redo');
})().catch(error=>{console.error(error);process.exitCode=1});
