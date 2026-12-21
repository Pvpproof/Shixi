// Run with Node + Playwright + Edge. Isolated synthetic projections, no native host.
const assert=require('node:assert/strict');
const path=require('node:path');
const {chromium}=require('playwright');
const ui=file=>path.join(__dirname,'../ui',file);
const close=(actual,expected)=>assert.ok(Math.abs(actual-expected)<.0001,actual+' != '+expected);

async function run(){
  const browser=await chromium.launch({channel:process.env.SHIXI_BROWSER||'msedge',headless:true});
  try{
    const context=await browser.newContext({offline:true,reducedMotion:'no-preference',viewport:{width:1100,height:670}});
    const page=await context.newPage(),errors=[],requests=[];
    page.on('pageerror',e=>errors.push(e.message));
    page.on('request',r=>requests.push(r.url()));
    await page.setContent(`<div id="timeline" class="timeline" style="height:400px">
      <div id="track" style="height:3500px">
        <div class="event tint1 live" data-item="7" style="top:2182px;height:92px">
          <div class="event-body"><button class="complete-btn">完成</button>准备开会内容</div>
          <div class="resize-handle"></div>
        </div>
        <div class="nowline over-event" style="top:2228px"><span class="now-tag">15:20</span></div>
      </div></div>
      <div id="outline" hidden>
        <div class="agenda-entry tint1 is-now" data-item="7"><time>15:00</time>
          <span class="station"></span><div class="grow">准备开会内容<small>还剩 20 分钟</small></div>
        </div>
      </div><div id="mini" class="mini"></div>`);
    for(const name of ['style.css','passage.css'])await page.addStyleTag({path:ui(name)});
    await page.addScriptTag({path:ui('passage.js')});
    await page.evaluate(()=>{
      const timeline=document.querySelector('#timeline');
      timeline.scrollTop=2040;
      window.original=document.querySelector('.event');
      window.update=(sec,options={})=>updatePassage({
        date:'2026-12-21',today:'2026-12-21',now:920,ppm:2.4,
        instant:new Date(2026,11,21,15,20,0,sec*1000),
        items:[{id:8,start:null,mins:40,done:false},{id:7,start:900,mins:40,done:false}],...options
      });
      window.sample=(selector,pseudo='::after')=>{
        const el=document.querySelector(selector),s=getComputedStyle(el,pseudo);
        const matrix=s.transform==='none'?null:new DOMMatrix(s.transform);
        return {x:matrix?.a,y:matrix?.f,duration:s.transitionDuration,animation:s.animationName,
          play:s.animationPlayState,pointer:s.pointerEvents,content:s.content};
      };
      update(30.5);
    });
    const poll=(selector,pseudo)=>page.evaluate(([s,p])=>sample(s,p),[selector,pseudo]);
    const ratio=s=>page.evaluate(selector=>document.querySelector(selector).style.getPropertyValue('--passage-ratio'),s);
    const first=(20+30.5/60)/40;
    close((await poll('.nowline',null)).y,1.22);
    close((await poll('.event')).x,first);
    assert.equal((await poll('.nowline')).animation,'passage-breathe');
    assert.equal((await poll('.event')).pointer,'none');
    await page.evaluate(()=>update(31.5));
    assert.equal((await poll('.event')).duration,'1s');
    assert.equal((await poll('.nowline',null)).duration,'1s');
    await page.evaluate(()=>document.documentElement.setAttribute('data-paused',''));
    assert.equal((await poll('.nowline')).play,'paused');
    await page.evaluate(()=>{
      document.documentElement.removeAttribute('data-paused');
      document.documentElement.dataset.motion='off';
      update(32.5);
    });
    assert.equal((await poll('.nowline')).animation,'none');
    assert.equal((await poll('.event')).duration,'0s');
    close((await poll('.nowline',null)).y,1.3);
    close((await poll('.event')).x,(20+32.5/60)/40);
    assert.deepEqual(await page.evaluate(()=>{
      const hit=sel=>{
        const el=document.querySelector(sel),r=el.getBoundingClientRect();
        return document.elementFromPoint(r.left+r.width*.4,r.bottom-1)?.closest(sel)===el;
      };
      return [document.querySelector('#timeline').scrollTop,original===document.querySelector('.event'),
        document.querySelector('.now-tag').textContent,hit('.resize-handle'),hit('.complete-btn')];
    }),[2040,true,'15:20',true,true]);

    await page.evaluate(()=>{
      Object.defineProperty(document,'hidden',{configurable:true,value:true});
      update(44);delete document.hidden;
    });
    close((await poll('.nowline',null)).y,1.3);
    await page.evaluate(()=>update(45,{date:'2026-12-22'}));
    assert.equal(await ratio('.event'),'');
    await page.evaluate(()=>{
      delete document.documentElement.dataset.motion;
      update(46);original.classList.add('sizing');
    });
    assert.equal((await poll('.event')).content,'none');
    await page.evaluate(()=>{
      original.classList.remove('sizing');
      update(47,{items:[{id:7,start:900,mins:40,done:true}]});
    });
    assert.equal(await ratio('.event'),'');
    await page.emulateMedia({reducedMotion:'reduce'});
    await page.evaluate(()=>{update(48);update(49)});
    close((await poll('.nowline',null)).y,1.96);
    assert.equal((await poll('.nowline')).animation,'none');
    assert.equal((await poll('.event')).duration,'0s');

    await page.evaluate(()=>{
      document.querySelector('#timeline').hidden=true;
      document.querySelector('#outline').hidden=false;
      update(15);
    });
    assert.equal(await ratio('.event'),'');
    close((await poll('.agenda-entry>.grow')).x,(20+.25)/40);
    assert.equal((await poll('.agenda-entry>.grow')).pointer,'none');
    await page.setViewportSize({width:380,height:610});
    await page.evaluate(()=>{
      document.querySelector('#mini').innerHTML='<div class="mini-list"><div class="mini-row is-now tint1"><div class="mini-slot"><button class="mini-title" data-id="7">准备开会内容</button></div></div></div>';
      update(15);
    });
    assert.equal(await ratio('.agenda-entry'),'');
    close((await poll('.mini-slot')).x,(20+.25)/40);
    assert.equal((await poll('.mini-slot')).pointer,'none');
    for(const kind of ['open','complete']){
      await page.evaluate(kind=>{document.querySelector('.mini-slot').className='mini-slot '+kind;update(15)},kind);
      assert.equal(await ratio('.mini-slot'),'');
    }
    await page.evaluate(()=>{
      document.querySelector('.mini-slot').className='mini-slot';
      update(0,{now:940});
    });
    assert.equal(await ratio('.mini-slot'),'');
    assert.deepEqual(errors,[]);assert.deepEqual(requests,[]);
    console.log('PASS offline time passage, fractional minute, elapsed tints, hit testing, visibility, pause, reduced motion and view switches');
  }finally{await browser.close();}
}
run().catch(e=>{console.error(e);process.exitCode=1});
