// Offline startup and recovery. Only synthetic WebView2 messages and a temporary browser profile.
const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const path=require('node:path');
const {pathToFileURL}=require('node:url');
const url=pathToFileURL(path.resolve(__dirname,'../ui/index.html')).href;

function host(){
  const mode=new URL(location.href).searchParams.get('mode');
  let receive;
  const task={id:1,title:'初始安排',start:null,mins:30,tint:1,kind:'slides',done:false};
  const fixture=window.fixture={
    ids:[],other:[],listeners:0,
    reply(days,error,id=this.ids.at(-1)){
      const result={prefs:{version:'test',feed:'',canUpdate:false,tray:true,zoom:120},
        days:days??JSON.stringify({'2026-12-21':[task]})};
      receive({data:{id,ok:!error,result,error}});
    },
    attach(){
      window.chrome=window.chrome||{};
      window.chrome.webview={
        addEventListener(type,cb){if(type==='message'){receive=cb;fixture.listeners++;}},
        postMessage({op,id}){
          if(op!=='init'){fixture.other.push(op);return;}
          fixture.ids.push(id);
          if(fixture.ids.length>1)return;
          if(mode==='blocked')throw Error('fixture transport unavailable');
          if(mode==='busy')fixture.reply(null,'本机日程库正忙，请稍后重试。');
          if(mode==='bad')fixture.reply(null,'本机日程库损坏，请保留原文件。');
          if(mode==='broken')fixture.reply('{');
          if(mode==='normal')fixture.reply('{}');
          if(mode==='paint'){
            const scene=window.scenery;
            window.scenery=()=>{window.scenery=scene;throw Error('fixture paint failure');};
            fixture.reply();
          }
        }
      };
    }
  };
  if(mode!=='missing')fixture.attach();
}

async function run(){
  const channel=process.env.SHIXI_BROWSER||(process.platform==='win32'&&!process.env.CI?'msedge':undefined);
  const browser=await chromium.launch({channel,headless:true});
  try{
    const ctx=await browser.newContext({viewport:{width:1040,height:740},locale:'zh-CN',reducedMotion:'reduce'});
    await ctx.setOffline(true);
    const p=await ctx.newPage();
    p.setDefaultTimeout(4000);
    let failures=0;
    p.on('pageerror',()=>failures++);
    await p.clock.install({time:new Date('2026-12-21T12:00:00')});
    await p.addInitScript(host);
    const load=mode=>p.goto(url+'?mode='+mode);
    const ready=()=>p.waitForSelector('html[data-ready=true]');
    const dialog=p.locator('#sx-recovery[open]');
    const button=dialog.locator('button');
    const check=async message=>{
      await dialog.waitFor();
      assert.match(await dialog.innerText(),message);
      assert.match(await dialog.innerText(),/托盘.*退出/);
      assert.equal(await dialog.evaluate(el=>el.scrollWidth<=el.clientWidth+1),true);
    };
    const calls=async n=>assert.deepEqual(await p.evaluate(()=>[
      fixture.ids.length,fixture.listeners,fixture.other
    ]),[n,1,[]]);
    await load('normal');await ready();await calls(1);
    assert.equal(await dialog.count(),0);

    await load('busy');await check(/正忙/);
    await p.keyboard.press('Escape');
    await p.keyboard.press('n');
    assert.equal(await p.locator('#modal[open]').count(),0);
    assert.equal(await p.evaluate(()=>{
      let denied=0;
      for(const operation of [()=>shixi.read('2026-12-21'),()=>shixi.keys(),()=>shixi.write({'2026-12-21':[]})])
        try{operation();}catch{denied++;}
      return denied;
    }),3);
    await button.press('Enter');
    await button.dispatchEvent('click');
    assert.equal(await button.isDisabled(),true);
    await p.evaluate(()=>fixture.reply());
    await ready();await calls(2);
    assert.equal(await p.locator('#tasks [data-item="1"]').count(),1);
    assert.equal(await p.evaluate(()=>shixi.view.zoom),120);

    await load('broken');await check(/不完整/);
    for(const invalid of ['null','[]','{"2026-12-21":null}','{"2026-12-21":[null]}']){
      await button.click();
      await p.evaluate(days=>fixture.reply(days),invalid);
      await check(/不完整/);
    }
    await calls(5);
    await load('paint');await check(/无法显示/);
    await button.click();await ready();await calls(1);

    await p.setViewportSize({width:320,height:465});
    await load('bad');await check(/损坏/);
    await p.clock.fastForward(45000);await calls(1);
    await load('missing');await check(/连接/);
    await p.evaluate(()=>fixture.attach());
    await button.click();await p.evaluate(()=>fixture.reply());
    await ready();await calls(1);
    await load('blocked');await check(/连接/);
    await button.click();await p.evaluate(()=>fixture.reply());
    await ready();await calls(2);

    await load('timeout');
    await p.clock.fastForward(16000);await check(/连接/);await calls(1);
    await button.click();
    await p.evaluate(()=>fixture.reply());
    await ready();
    await p.keyboard.press('n');
    await p.locator('#sentence').fill('保留草稿');
    await p.evaluate(async()=>{
      fixture.reply('{}',null,fixture.ids[0]);
      fixture.reply(null,'过期错误',fixture.ids[0]);
      await shixi.retryInit();
    });
    assert.equal(await p.locator('#sentence').inputValue(),'保留草稿');
    assert.equal(await p.evaluate(()=>shixi.read('2026-12-21')[0].title),'初始安排');
    await calls(2);
    assert.equal(failures,0);
    console.log('PASS isolated initial load, read-only retry, timeout, stale replies and draft preservation');
  }finally{await browser.close();}
}
run().catch(error=>{console.error(error);process.exitCode=1;});
