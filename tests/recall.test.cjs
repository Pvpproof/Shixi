// Run with node tests/recall.test.cjs and Playwright. Only in-memory fixtures are read.
const {chromium} = require('playwright');
const assert = require('node:assert/strict');
const path = require('node:path');
const {pathToFileURL} = require('node:url');
const url = pathToFileURL(path.resolve(__dirname,'../ui/index.html')).href;
const shots = process.env.SHIXI_SHOTS;
const task = (id,title,start,mins,done=false,extras={}) =>
  ({id,title,start,mins,done,tint:1,kind:'list',...extras});
const child = (id,title,done=false)=>({id,title,done});
const today = '2026-03-09';
const days = {
  '2026-03-10':[task(1,'明天开会',870,30)],
  [today]:[task(1,'确认设计稿',540,45),task(2,'午间散步',750,30),task(3,'取快递',null,15)],
  '2026-03-08':[
    task(3,'整理下周的参考资料',null,30,false,{subtasks:[child(1,'找插画样稿',true),child(2,'整理参考图片')]}),
    task(2,'和林老师通话',960,30),
    task(1,'修改作品集',570,60,true,{original:{start:540,mins:60},actual:{start:575,mins:70},
      subtasks:[child(1,'更新封面',true),child(2,'补充项目背景',true)]})
  ],
  '2026-03-07':[
    task(1,'去图书馆还书',825,25,true),
    task(2,'整理旅行照片',1140,50,false,{subtasks:[child(1,'筛选照片',true),child(2,'调整照片色彩'),child(3,'给家人发相册')]})
  ],
  '2026-03-02':[task(1,'预订周末的车票',null,15,true)],
  '2026-03-01':[task(1,'读完《长日将尽》',1230,60,true)],
  '2026-02-07':[task(1,'整理开题报告',500,50)],
  '2026-02-06':[task(1,'准备开会内容',null,20,true,{subtasks:[child(1,'准备席卡',true),child(2,'准备材料')]})],
  '2025-12-31':[task(1,'跨年倒数',1439,1,true)],
  '2024-02-29':[task(1,'闰日记录',0,40,false,{original:{start:30,mins:40}})],
  '2023-01-02':[task(1,'<em>Travel.*[</em>'+'a'.repeat(90),null,30,false,
    {subtasks:[child(1,'<img src=x>'+ '加'.repeat(95))]})],
  '2022-10-01':Array.from({length:35},(_,n)=>task(n+1,'归档 '+(n+1),null,10))
};

function installHost(seed) {
  let receive;
  window.hostOps=[];
  window.chrome=window.chrome||{};
  window.chrome.webview={
    addEventListener(type,cb){if (type==='message') receive=cb;},
    postMessage({id,op}){
      window.hostOps.push(op);
      queueMicrotask(()=>receive({data:{id,ok:op==='init',result:{days:JSON.stringify(seed),prefs:{}}}}));
    }
  };
}

async function run() {
  const channel = process.env.SHIXI_BROWSER || (process.platform==='win32' && !process.env.CI ? 'msedge' : undefined);
  const browser = await chromium.launch({channel,headless:true});
  try {
    const context = await browser.newContext({locale:'zh-CN', timezoneId:'America/Los_Angeles',
      reducedMotion:'reduce',viewport:{width:1280,height:820}});
    await context.setOffline(true);
    const page = await context.newPage();
    let errors=0;
    page.on('pageerror',()=>{errors++;});
    page.setDefaultTimeout(5000);
    await page.addInitScript(installHost,days);
    // Midnight after the local spring clock change. A fixed number of milliseconds would pick the wrong day.
    await page.clock.setFixedTime(new Date('2026-03-09T00:20:00-07:00'));
    await page.goto(url);
    await page.waitForSelector('html[data-ready=true]');
    const l=s=>page.locator(s), key=k=>page.keyboard.press(k);
    const shot=async name=>{
      if (!shots) return;
      await page.mouse.move(1,1);
      await page.screenshot({path:path.join(shots,name+'.png'),animations:'disabled'});
    };
    const query=l('#rc-query'), status=l('.rc-footer [role=status]'), items=l('.rc-item');
    const choose=value=>l('[data-period="'+value+'"]').click();
    const filter=value=>l('.rc-state select').selectOption(value);
    const dateKeys=()=>l('.rc-group [data-day]').evaluateAll(nodes=>nodes.map(node=>node.dataset.day));
    const layout=async()=>{
      assert.equal(await page.evaluate(()=>[...document.querySelectorAll(
        '#modal,.rc-panel,.rc-filters,.rc-custom:not([hidden]),.rc-group,.rc-item,.rc-meta,.rc-hit,.rc-footer'
      )].every(el=>el.scrollWidth<=el.clientWidth+1)),true,'Horizontal overflow');
    };
    await key('Control+h');
    await query.waitFor();
    await layout();await shot('recall');
    assert.equal(await query.evaluate(n=>n===document.activeElement),true);
    assert.equal(await items.count(),24);
    assert.match(await status.innerText(),/10 天 · 47 项/);
    assert.deepEqual((await dateKeys()).slice(0,3),['2026-03-08','2026-03-07','2026-03-02']);
    assert.deepEqual(await l('.rc-group').first().locator('.rc-title').allTextContents(),
      ['修改作品集','和林老师通话','整理下周的参考资料']);
    assert.deepEqual(await items.first().locator('.rc-meta span').allTextContents(),
      ['计划 09:30–10:30','实际 09:35–10:45','原定 09:00–10:00']);
    assert.match(await items.nth(2).innerText(),/待安排/);
    assert.equal(await page.evaluate(()=>window.shixi.read('2026-03-08')[0].id),3);
    const all = await l('.rc-title').allTextContents();
    await l('[data-rc=next]').click();
    all.push(...await l('.rc-title').allTextContents());
    assert.equal(new Set(all).size,47);
    assert.equal(all.at(-1),'归档 35');
    assert.equal(await l('[data-rc=next]').isDisabled(),true);
    await l('[data-rc=prev]').click();
    assert.equal(await l('[data-rc=prev]').isDisabled(),true);

    await choose('7');
    assert.deepEqual(await dateKeys(),['2026-03-08','2026-03-07','2026-03-02']);
    assert.equal(await items.count(),6);
    await choose('30');
    assert.equal((await dateKeys()).at(-1),'2026-02-07');
    await filter('done');
    assert.equal(await items.count(),4);
    assert.equal(await l('.rc-check.is-done').count(),4);
    await filter('open');
    assert.equal(await items.count(),4);
    assert.equal(await l('.rc-check.is-done').count(),0);
    await filter('all');
    await choose('custom');
    const from=l('[aria-label=开始日期]'),to=l('[aria-label=结束日期]');
    await from.fill('2024-02-29');
    await to.fill('2025-12-31');
    assert.deepEqual(await dateKeys(),['2025-12-31','2024-02-29']);
    assert.match(await items.first().innerText(),/24:00/);
    await to.fill('2024-02-29');
    assert.equal(await items.count(),1);
    await to.fill('2024-02-28');
    assert.match(await l('.rc-empty').innerText(),/开始日期/);
    await to.fill(today);
    assert.match(await l('.rc-empty').innerText(),/今天以前/);
    await to.fill('');
    assert.equal(await items.count(),0);
    await choose('all');
    assert.equal(await items.count(),24);
    for (const term of ['2024-02-29','2024年2月29日','2024/02/29','20240229','闰日']) {
      await query.fill(term);
      assert.deepEqual(await dateKeys(),['2024-02-29']);
    }
    await query.fill('昨天');
    assert.equal(await items.count(),3);
    await query.fill('明天开会');
    assert.equal(await items.count(),0);
    await query.fill('确认设计稿');
    assert.equal(await items.count(),0);
    await l('[data-rc=reset]').click();

    // A partially composed query and IME Enter must not navigate or filter.
    await query.evaluate(input=>{
      input.dispatchEvent(new CompositionEvent('compositionstart',{bubbles:true}));
      input.value='zhao';
      input.dispatchEvent(new InputEvent('input',{bubbles:true,isComposing:true}));
      input.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,isComposing:true}));
    });
    assert.equal(await items.count(),24);
    await query.evaluate(input=>{
      input.value='照片';
      input.dispatchEvent(new CompositionEvent('compositionend',{bubbles:true}));
    });
    assert.equal(await items.count(),1);
    assert.equal(await l('.rc-hit').count(),2);
    assert.equal(await l('.rc-hit mark').count(),2);
    assert.equal(await l('.rc-progress').innerText(),'1/3');
    await shot('recall-hits');
    await query.fill('给家人');
    assert.equal(await l('.rc-title').innerText(),'整理旅行照片');
    assert.equal(await l('.rc-hit').count(),1);
    await key('ArrowDown');
    assert.equal(await items.first().evaluate(el=>el===document.activeElement),true);
    await key('ArrowUp');
    await key('Enter');
    await l('#editor').waitFor();
    assert.equal(await l('#editDay').inputValue(),'2026-03-07');
    assert.equal(await l('#editor [name=title]').inputValue(),'整理旅行照片');
    await key('Escape');
    assert.equal(await query.inputValue(),'给家人');
    assert.equal(await items.first().evaluate(el=>el===document.activeElement),true);
    assert.equal(await page.locator('html').getAttribute('data-date-key'),today);
    await key('Escape');
    await l('.workspace [data-action=search]').click();
    await l('#query').fill('准备材料');
    await l('#modal [data-action=recall]').click();
    assert.equal(await query.inputValue(),'准备材料');
    await filter('open');
    assert.equal(await l('.rc-title').innerText(),'准备开会内容');
    assert.equal(await l('.rc-hit').count(),1);
    await filter('done');
    assert.equal(await items.count(),0);
    await key('Control+k');
    assert.equal(await l('#query').inputValue(),'准备材料');
    await key('Control+h');
    assert.equal(await query.inputValue(),'准备材料');
    await query.fill('准备');
    await shot('recall-meeting');
    await items.first().click();
    await l('[data-action=from-recall]').click();
    assert.equal(await query.inputValue(),'准备');
    await query.fill('更新封面');
    assert.equal(await items.count(),1);
    await l('[data-rc=search]').click();
    await l('#query').waitFor();
    assert.equal(await l('#query').inputValue(),'更新封面');
    await key('Escape');

    await page.setViewportSize({width:354,height:505});
    await l('#mini [data-action=recall]').click();
    await layout();await shot('recall-mini');
    await choose('custom');
    await layout();await shot('recall-mini-range');
    await choose('all');
    await query.fill('travel.*[');
    assert.equal(await items.count(),1);
    assert.equal(await l('.rc-title em').count(),0);
    await query.fill('<img');
    assert.equal(await l('.rc-hit').count(),1);
    assert.equal(await l('.rc-hit img').count(),0);
    await layout();
    await page.setViewportSize({width:320,height:460});
    await layout();
    await l('[data-rc=clear]').click();
    await l('[data-day="2026-03-08"]').click();
    assert.equal(await l('#modal').isVisible(),false);
    assert.match(await l('#mini .date-open').getAttribute('title'),/2026-03-08/);
    await key('Control+h');
    await query.fill('参考图片');
    await items.first().click();
    assert.equal(await l('#editDay').inputValue(),'2026-03-08');
    assert.equal(await l('#editor [name=start]').inputValue(),'');
    await key('Escape');
    assert.equal(await query.inputValue(),'参考图片');
    await key('Control+h');
    await l('[data-rc=close]').click();
    assert.equal(await l('#modal').isVisible(),false);
    assert.deepEqual(await page.evaluate(()=>window.hostOps),['init']);
    await page.evaluate(()=>{window.shixi.keys=()=>[];});
    await key('Control+h');
    assert.match(await l('.rc-empty').innerText(),/还没有以往日程/);
    assert.equal(await items.count(),0);
    assert.equal(errors,0);
    console.log('PASS recall: local dates, ranges, pagination, IME, subtasks, navigation, mini and privacy');
  } finally {
    await browser.close();
  }
}

run().catch(error=>{console.error(error);process.exitCode=1;});
