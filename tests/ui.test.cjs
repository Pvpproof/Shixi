// Standalone development test. Only synthetic, isolated data; no OS microphone
// or production database. Set SHIXI_SHOTS to save visual regression captures.
const {chromium}=require('playwright');
const path=require('node:path'),assert=require('node:assert/strict');
const {pathToFileURL}=require('node:url');
const root=pathToFileURL(path.resolve(__dirname,'../ui/index.html')).href;
const shotDir=process.env.SHIXI_SHOTS;
const today='2026-12-21';
const example=[
  [1,'每周项目例会',840,80,'meet',1,true],
  [2,'和老师通话',945,30,'phone',1],
  [3,'回复邮件',975,20,'mail',3],
  [4,'晚餐',1050,45,'cup',2],
  [5,'修改毕设 PPT',null,45,'slides',1],
  [6,'读两篇参考文献',null,30,'book',3],
  [7,'去楼下取快递',null,15,'package',2]
].map(([id,title,start,mins,kind,tint,done=false])=>({id,title,start,mins,kind,tint,done,...(start!=null?{original:{start,mins}}:{})}));
const days={[today]:example,'2026-12-22':[example[1]],'2026-12-24':[example[3],example[2]],'2026-12-26':[example[5]]};
function host(){
  let receive;
  window.synth={days:{},commands:[],send(data){receive({data})}};
  const prefs={feed:'',version:'0.2.0',canUpdate:true,tray:false,pin:false};
  window.chrome=window.chrome||{};
  window.chrome.webview={
    addEventListener:(type,cb)=>{if(type==='message')receive=cb;},
    postMessage:msg=>{
      const m=structuredClone(msg);
      const stub=window.synth;
      let result;
      stub.commands.push(m);
      if(m.op==='init')result={days:JSON.stringify(stub.days),prefs};
      else if(m.op==='save'||m.op==='pair'){
        if(stub.refuse){stub.send({id:m.id,ok:false,error:'本机写入失败'});return;}
        stub.days[m.date]=JSON.parse(m.items);
        if(m.op==='pair')stub.days[m.other]=JSON.parse(m.more);
      }else if(m.op==='history')result='[]';
      else if(m.op==='prefs')result={...prefs,...m};
      else if(m.op==='voice-start')stub.voice=m.session;
      queueMicrotask(()=>stub.send({id:m.id,ok:true,result}));
      if(m.op==='voice-start')queueMicrotask(()=>stub.send({op:'voice',session:m.session,phase:'listening'}));
    }
  };
}
async function run(){
  const b=await chromium.launch({channel:process.env.SHIXI_BROWSER||'msedge',headless:true});
  let p;
  try {
    const ctx=await b.newContext({locale:'zh-CN',timezoneId:'Asia/Shanghai',viewport:{width:1340,height:805},reducedMotion:'reduce'});
    await ctx.setOffline(true);
    p=await ctx.newPage();
    p.setDefaultTimeout(3500);
    const errors=[];
    p.on('pageerror',e=>{console.error(e.stack);errors.push(e)});
    p.on('console',m=>{if(m.type()==='error')console.error(m.text())});
    await p.addInitScript(host);
    await p.clock.setFixedTime(new Date('2026-12-21T15:20:15+08:00'));
    await p.goto(root);
    const wait=()=>p.waitForSelector('html[data-ready=true]');
    await wait();
    const l=s=>p.locator(s);
    const size=(width,height)=>p.setViewportSize({width,height});
    const show=async name=>{
      if(!shotDir)return;
      await p.mouse.move(3,2);
      await p.screenshot({path:path.join(shotDir,name+'.png'),animations:'disabled'});
    };
    const load=async state=>{
      await p.reload();
      await wait();
      await p.evaluate(async data=>{
        for(const key of Object.keys(data))await window.shixi.write({[key]:data[key]});
        dispatchEvent(new Event('shixi:reload'));
      },state);
    };
    const action=(a,scope='.workspace')=>l(scope+' [data-action="'+a+'"]:visible').first().click();
    const key=k=>p.keyboard.press(k);
    const read=(day=today)=>p.evaluate(k=>window.synth.days[k]||[],day);
    const event=id=>l('#track .event[data-item="'+id+'"]');
    const q=id=>l('#tasks [data-item="'+id+'"]');
    await show('empty');await load(days);await show('day');
    await q(5).click();await show('plan');await key('Escape');

    const dialog=()=>l('#modal[open]');
    const trigger=async (phase,text,session)=>{
      await p.evaluate(v=>window.synth.send({op:'voice',session:v.session??window.synth.voice,phase:v.phase,text:v.text}),{phase,text,session});
    };
    await action('new');await show('editor');await key('Escape');
    await action('voice');
    assert.equal(await l('#listening').innerText(),'正在听');
    await p.evaluate(()=>{for(let i=0;i<37;i++)window.synth.send({op:'voice',session:window.synth.voice,phase:'volume',level:Math.abs(61*Math.sin(i*.4)*Math.sin(i*1.3))})});
    await show('voice');
    await key('Escape');
    assert.equal(await p.evaluate(()=>synth.commands.at(-1).op),'voice-cancel');
    await key('v');await trigger('result','上一条没有完成',1);
    assert.equal(await l('#listening').innerText(),'正在听');
    await l('#stopVoice').click();await trigger('decoding');await trigger('result','明天下午三点半和老师通话四十五分钟');
    await show('voiceResult');
    assert.match(await l('#preview').innerText(),/明天/);
    assert.match(await l('#preview').innerText(),/冲突/);
    assert.equal((await read('2026-12-22')).length,1);
    await l('#swap').click();await show('repaired');
    await l('#capture .save').click();
    assert.equal(await l('html').getAttribute('data-date-key'),'2026-12-22');
    const spoken=(await read('2026-12-22'))[0];
    assert.deepEqual([spoken.title,spoken.start,spoken.mins],['和老师通话',975,45]);
    await key('Control+z');await key('t');
    await key('n');await l('#sentence').fill('今晚八点去跑步半小时');await show('input');await key('Enter');
    assert.equal((await read())[0].start,1200);
    await key('Control+z');await key('t');
    await key('Control+k');await l('#query').fill('老师');await show('search');await key('Escape');
    await action('calendar');await show('calendar');await key('Escape');
    await action('settings');await show('settings');await key('Escape');
    await p.mouse.move(2,2);
    await event(2).click();await show('editFilled');await key('Escape');
    await key('a');await show('outline');await key('a');
    await q(5).click({button:'right'});await show('context');await key('Escape');
    for(const [w,h] of [[1700,920],[1240,660],[1090,610],[966,650],[825,535],[650,460],[382,662],[340,457]]) {
      await size(w,h);await show('view'+w);
      const overflow=await p.evaluate(()=>[...document.querySelectorAll('.toolbar,.nav-days,.small-head,.mini-tabs,#week,.workspace,#mini,.drawer')].filter(t=>t.clientWidth&&t.scrollWidth>t.clientWidth+2).map(t=>[t.className,t.scrollWidth,t.clientWidth]));
      if(overflow.length)console.log(w,overflow);
    }
    await action('mini-tasks','#mini');await show('miniTasks');
    await key('n');await l('#sentence').fill('下午四点半阅读半小时');await show('miniCapture');await key('Escape');
    await key('Control+n');await show('miniEdit');await key('Escape');
    await size(1340,805);await key('t');
    if(process.env.SHIXI_PHASE==='views')return;
    await load(days);
    const at=id=>read().then(a=>a.find(e=>e.id===id));
    const center=async target=>{
      const b=await target.boundingBox();assert(b,'expected visible control '+target);
      return [b.x+b.width/2,b.y+b.height/2];
    };
    const point=async time=>{
      const b=await l('#track').boundingBox();
      return [b.x+.45*b.width,b.y+20+(b.height-40)*time/1440];
    };
    const gesture=async (a,b,opts={})=>{
      await p.mouse.move(...a);if(opts.exact)await p.keyboard.down('Alt');
      await p.mouse.down();await p.mouse.move(...b,{steps:10});
      if(opts.cancel)await key('Escape');
      await p.mouse.up();
      if(opts.exact)await p.keyboard.up('Alt');
    };
    // 15:20 to 15:45 is short. Drag the 45-minute task to the next gap.
    await gesture(await center(q(5)),await point(932));
    assert.deepEqual(await read(),example);
    await gesture(await center(q(5)),await point(1005),{cancel:true});
    assert.deepEqual(await read(),example);
    await gesture(await center(q(5)),await point(1005));
    assert.equal((await at(5)).start,995);
    assert.deepEqual((await at(5)).original,{start:995,mins:45});
    await gesture(await center(event(5).locator('.resize-handle')),await point(1075));
    assert.equal((await at(5)).mins,55);
    assert.equal((await at(4)).start,1050);
    await gesture(await center(event(5).locator('.resize-handle')),await point(1037),{exact:true});
    assert.equal((await at(5)).mins,42);
    await key('Control+z');assert.equal((await at(5)).mins,55);
    await key('Control+y');assert.equal((await at(5)).mins,42);
    await gesture(await center(event(5)),await center(l('#drawer')));
    assert.equal((await at(5)).start,null);
    assert.equal((await at(5)).mins,42);
    await gesture(await point(1003),await point(1039),{exact:true});
    assert.equal(await l('#editTime').inputValue(),'16:43');
    assert.equal(await l('#editMins').inputValue(),'36');
    const title=l('#editor [name=title]');
    await title.fill('独立选区');await action('voice','#editor');
    await trigger('result','练习独奏');
    assert.equal(await title.inputValue(),'练习独奏');
    assert.equal(await l('#editTime').inputValue(),'16:43');
    assert.equal(await l('#editMins').inputValue(),'36');
    await l('#restoreTitle').click();
    assert.equal(await title.inputValue(),'独立选区');
    await action('voice','#editor');await action('voice-cancel','#editor');
    await trigger('result','不应采纳');
    assert.equal(await title.inputValue(),'独立选区');
    await p.evaluate(()=>synth.refuse=true);
    await l('#editor .save').click();
    assert.equal(await l('#error').innerText(),'本机写入失败');
    assert.equal((await read()).length,7);
    await p.evaluate(()=>synth.refuse=false);await l('#editor .save').click();
    assert.equal((await read())[0].start,1003);
    await key('Control+z');assert.equal((await read()).length,7);
    await l('#track [data-gap="920"]').click();
    assert.deepEqual(await l('#tasks [data-item]').evaluateAll(rows=>rows.map(a=>a.dataset.item)),['7']);
    await q(7).click();assert.equal((await at(7)).start,920);
    await key('Control+z');assert.equal((await at(7)).start,null);
    await q(6).click({button:'right'});await action('tomorrow','#menu');
    const nextDay='2026-12-22';
    assert.equal(await at(6),undefined);
    assert.equal((await read(nextDay))[0].title,example[5].title);
    await key('Control+z');assert.deepEqual((await at(6)),example[5]);assert.equal((await read(nextDay)).length,1);
    await key('Control+y');assert.equal(await at(6),undefined);
    await key('Control+k');await l('#query').fill('文献');
    await action('result','#modal');assert.equal(await title.inputValue(),example[5].title);
    await key('Escape');await key('t');
    await key('a');await q(5).click();
    await l('#outline [data-gap="995"]').click();assert.equal((await at(5)).start,995);
    await key('Control+z');await key('a');
    await key('n');await l('#sentence').fill('备选文字');
    await action('voice','#capture');await trigger('error','未发现麦克风');
    assert.equal(await l('#sentence').inputValue(),'备选文字');
    assert.equal(await l('#error').innerText(),'未发现麦克风');
    await action('voice','#capture');await key('Enter');await trigger('result','明天上午九点回电');
    await l('#sentence').dispatchEvent('keydown',{key:'Enter',repeat:true});
    assert.equal((await read(nextDay)).length,2);
    await l('#revert').click();assert.equal(await l('#sentence').inputValue(),'备选文字');
    await key('Escape');
    await load(days);await p.evaluate(()=>synth.refuse=true);
    await gesture(await center(q(5)),await point(1005));
    assert.deepEqual(await read(),example);assert.equal(await q(5).count(),1);
    assert.equal(await event(5).count(),0);
    assert.match(await l('#snack').innerText(),/本机写入失败/);
    console.log('PASS drag, resize, selection, undo, keyboard, paired moves, voice review and save failures');
    // Realistic interruption: retain the initial schedule and record actuals
    // separately. The second plan changes only after explicit confirmation.
    const interrupted=example.map(t=>t.id===1?{...t,mins:60,done:false,original:{start:840,mins:60}}:
      t.id===5?{...t,start:900,original:{start:900,mins:45}}:t);
    await load({[today]:interrupted});
    await event(1).click();await l('#finish-now').click();
    assert.equal(await l('[name=actualMins]').inputValue(),'80');
    assert.match(await l('#rearrange').textContent(),/16:35.*17:20/);
    assert.equal(await l('#accept-move').isChecked(),false);
    await l('#editor .save').click();
    assert.deepEqual((await at(1)).actual,{start:840,mins:80});
    assert.deepEqual(await at(5),interrupted[4]);
    await key('Control+z');
    await event(1).click({button:'right'});await action('finish','#menu');
    await l('#accept-move').check();await show('actual');
    assert.equal(await l('#editor .save').innerText(),'保存两项');
    await l('[name=actualMins]').fill('82');
    assert.equal(await l('#accept-move').isChecked(),false);
    await l('[name=actualMins]').fill('80');
    await l('#accept-move').check();await l('#editor .save').click();
    assert.equal((await at(5)).start,995);assert.equal((await at(5)).original.start,900);
    assert.deepEqual((await at(1)).actual,{start:840,mins:80});
    for(const id of [2,3,4])assert.deepEqual(await at(id),example[id-1]);
    await show('adjusted');
    await key('Control+z');assert.deepEqual(await read(),interrupted);
    console.log('PASS optional one-step overrun proposal and atomic undo');
    await action('zoom+');
    await key('a');
    assert.deepEqual(await p.evaluate(()=>synth.commands.filter(m=>m.op==='view').map(m=>[m.zoom,m.overview])),[[110,false],[110,true]]);
    await key('a');await action('zoom');
    await load({});
    await key('v');await trigger('result','把会议纪要发到群里今天四点半');
    assert.equal(await l('#earlier').innerText(),'04:30');assert.equal(await l('#later').innerText(),'16:30');
    assert(await l('#capture .save').isDisabled());
    await show('chooseClock');await key('Enter');
    assert.equal((await read()).length,0);
    await l('#later').click();await l('#resetSlot').click();await l('#earlier').click();
    assert.match(await l('#draft').innerText(),/04:30/);
    await l('#resetSlot').click();await l('#later').click();await l('#capture .save').click();
    assert.equal((await read())[0].start,990);
    await key('v');await trigger('result','跟老刘视频聊一下明晚九点聊个四十分钟吧');
    await show('everyday');await l('#capture .save').click();
    assert.equal((await read(nextDay))[0].start,1260);
    assert.equal((await read(nextDay))[0].mins,40);
    await key('t');await key('v');await trigger('result','明天下午三点不对四点开会');
    assert.match(await l('#preview').innerText(),/核对|多个|改口|只添加/);
    assert.equal((await read(nextDay)).length,1);
    await key('Escape');
    await key('v');await trigger('result','给阳台那盆柠檬树换土');await l('#capture .save').click();
    assert.equal((await read())[0].title,'给阳台那盆柠檬树换土');
    assert.equal((await read())[0].start,null);
    console.log('PASS remembering the view, unrestricted voice titles, disambiguation and correction');
    assert.deepEqual(errors,[]);
    console.log('PASS offline desktop UI');

  } catch(e) {
    if(shotDir&&p)await p.screenshot({path:path.join(shotDir,'error.png')});
    throw e;
  } finally {await b.close()}
}
run().catch(e=>{console.error(e);process.exitCode=1});
