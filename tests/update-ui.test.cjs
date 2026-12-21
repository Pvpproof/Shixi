// Synthetic WebView replies only. No network, system settings, downloads or calendar writes.
const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const path=require('node:path');
const {pathToFileURL}=require('node:url');
const url=pathToFileURL(path.resolve(__dirname,'../ui/index.html')).href;

function host(){
  let receive;
  const prefs={feed:'https://example.invalid/test/',version:'0.5.0',canUpdate:true,pin:false,tray:false,
    ...JSON.parse(new URL(location.href).searchParams.get('fixture')||'{}')};
  const stub=window.updates={
    prefs,ops:[],id:0,offer:null,failNext:'',
    send(data){receive({data});},
    progress(received,id=this.id){this.send({op:'update-progress',id,received,total:this.offer.size});},
    finish(result){this.send({id:this.id,ok:true,result});}
  };
  window.chrome=window.chrome||{};
  window.chrome.webview={
    addEventListener(type,cb){if(type==='message')receive=cb;},
    postMessage(msg){
      const {id,op}=msg;
      stub.ops.push(msg);
      if(stub.failNext===op){
        stub.failNext='';
        return queueMicrotask(()=>stub.send({id,ok:false,error:'操作失败，请重试。'}));
      }
      let result;
      switch(op){
        case 'init':result={days:'{}',prefs:{...prefs}};break;
        case 'prefs':
          Object.assign(prefs,{feed:msg.feed,pin:msg.pin,tray:msg.tray});
          result={...prefs};
          break;
        case 'check':result=stub.offer;break;
        case 'download':stub.id=id;return;
        case 'download-cancel':break;
        default:throw Error('Unexpected host command');
      }
      queueMicrotask(()=>stub.send({id,ok:true,result}));
    }
  };
}

async function run(){
  const channel=process.env.SHIXI_BROWSER||(process.platform==='win32'&&!process.env.CI?'msedge':undefined);
  const browser=await chromium.launch({channel,headless:true});
  try {
    const context=await browser.newContext({locale:'zh-CN',viewport:{width:1220,height:780},reducedMotion:'reduce'});
    await context.setOffline(true);
    const page=await context.newPage();
    let errors=0;
    page.on('pageerror',()=>{errors++;});
    page.setDefaultTimeout(5000);
    await page.addInitScript(host);
    await page.goto(url);
    await page.waitForSelector('html[data-ready=true]');
    const loc=id=>page.locator('#sx-'+id);
    const press=key=>page.keyboard.press(key);
    const check=async(notes,size=657408)=>{
      await page.evaluate(offer=>{window.updates.offer=offer;},{version:'0.5.1',notes,size});
      await loc('check').click();
      await loc('release').waitFor();
    };
    const layout=async()=>{
      assert.equal(await page.evaluate(()=>[...document.querySelectorAll(
        '#sx-options,.sx-scroll,.sx-source,.sx-feed-head,.sx-controls,#sx-release,.sx-release-info,.sx-transfer'
      )].every(el=>el.scrollWidth<=el.clientWidth+1)),true,'Update UI overflow');
    };
    const start=async()=>{
      await loc('install').focus();
      await press('Enter');
      await page.waitForFunction(()=>window.updates.id>0);
      await page.evaluate(()=>window.updates.progress(0));
      await loc('meter').waitFor();
      assert.equal(await loc('stop').evaluate(n=>document.activeElement===n),true);
      assert.equal(await page.evaluate(()=>{
        const bounds=document.querySelector('.sx-scroll').getBoundingClientRect();
        return ['.sx-release-info','#sx-meter','#sx-stop'].every(selector=>{
          const box=document.querySelector(selector).getBoundingClientRect();
          return box.top>=bounds.top && box.bottom<=bounds.bottom;
        });
      }),true,'The version, meter and cancellation control should remain visible');
      assert.equal(await loc('percent').innerText(),'0%');
      assert.equal(await loc('check').isDisabled(),true);
    };
    const cancel=async(byKey,again=false)=>{
      const id=await page.evaluate(()=>window.updates.id);
      if(byKey)await press('Escape');else await loc('stop').click();
      await page.waitForFunction(id=>window.updates.ops.some(m=>m.op==='download-cancel'&&m.download===id),id);
      assert.equal(await loc('stop').isDisabled(),true);
      await page.evaluate(recheck=>{
        window.updates.progress(window.updates.offer.size);
        window.updates.finish({cancelled:true,recheck});
        window.updates.id=0;
      },again);
      await loc('meter').waitFor({state:'hidden'});
      assert.equal(await loc('options').isVisible(),true);
      assert.equal(await loc('install').isVisible(),!again);
      assert.match(await loc('feedback').innerText(),/已取消下载/);
      assert.equal(await loc(again?'check':'install').evaluate(el=>document.activeElement===el),true);
      return id;
    };
    await page.evaluate(()=>window.shixi.settings());
    await loc('tab-general').focus();
    await press('End');
    assert.equal(await loc('updates').isVisible(),true);
    assert.deepEqual(await page.evaluate(()=>window.updates.ops.map(m=>m.op)),['init']);
    assert.equal(await loc('restore-feed').isVisible(),false,'Legacy hosts have no default to restore');

    await check('增量更新\n优化待办列表的键盘操作。');
    assert.equal(await loc('release').locator('b').innerText(),'可用版本 0.5.1');
    assert.equal(await loc('size').innerText(),'642.0 KiB');
    assert.equal(await loc('notes').innerText(),'优化待办列表的键盘操作。');
    assert.equal((await loc('release').innerText()).match(/增量更新/g).length,1);
    assert.match(await loc('reuse').innerText(),/完整.*复用.*缺失.*询问.*修复/);
    await layout();
    await start();
    await page.evaluate(()=>window.updates.progress(328704));
    assert.equal(await loc('amount').innerText(),'321.0 KiB / 642.0 KiB');
    assert.equal(await loc('percent').innerText(),'50%');
    assert.equal(await loc('meter').evaluate(el=>el.position),.5);
    assert.match(await loc('meter').getAttribute('aria-valuetext'),/50%/);
    const stale=await cancel(true);

    await page.setViewportSize({width:340,height:470});
    await check('增量更新\r\n更快地打开回顾，支持搜索小待办。',512);
    assert.equal(await loc('size').innerText(),'0.5 KiB');
    assert.equal(await loc('notes').innerText(),'更快地打开回顾，支持搜索小待办。');
    await layout();
    await start();
    await page.evaluate(id=>window.updates.progress(512,id),stale);
    assert.equal(await loc('percent').innerText(),'0%');
    await page.evaluate(()=>window.updates.progress(256));
    await layout();
    await cancel(false,true);
    await check('增量更新',2);
    assert.equal(await loc('notes').isVisible(),false);
    assert.equal(await loc('size').innerText(),'< 0.01 KiB');
    for(const notes of ['增量更新说明','日程细节\n增量更新','<b>更新</b>','']){
      await check(notes,1048576);
      assert.equal(await loc('incremental').isVisible(),false);
      assert.equal(await loc('reuse').isVisible(),false);
      assert.equal(await loc('notes').textContent(),notes);
      assert.equal(await loc('notes').locator('b').count(),0);
      assert.equal(await loc('size').innerText(),'1.0 MiB');
    }
    await check('完整安装包\n'+'A'.repeat(1800),235929600);
    await page.setViewportSize({width:320,height:450});
    await layout();
    await start();
    await page.evaluate(()=>window.updates.progress(235929600));
    assert.equal(await loc('amount').innerText(),'225.0 MiB / 225.0 MiB');
    assert.equal(await loc('percent').innerText(),'100%');
    assert.match(await loc('feedback').innerText(),/校验安装包/);
    await layout();
    await cancel(false);
    await loc('feed').fill('');
    assert.equal(await loc('release').isVisible(),false);
    await loc('set').click();
    assert.match(await loc('feedback').innerText(),/关闭更新源/);
    await press('Escape');
    await loc('options').waitFor({state:'hidden'});
    const commands=await page.evaluate(()=>window.updates.ops.map(msg=>[msg.op,Object.keys(msg).sort().join(',')]));
    for(const [op,keys] of commands){
      const allowed={init:'id,op',prefs:'feed,id,op,pin,tray',check:'id,op',download:'id,op','download-cancel':'download,id,op'};
      assert.equal(keys,allowed[op]);
    }

    const official='https://official.invalid/planner/', custom='https://custom.invalid/shixi/';
    const ops=()=>page.evaluate(()=>window.updates.ops.map(m=>m.op));
    const persisted=()=>page.evaluate(()=>window.updates.prefs);
    const open=async values=>{
      await page.goto(url+'?fixture='+encodeURIComponent(JSON.stringify(values)));
      await page.waitForSelector('html[data-ready=true]');
      await page.evaluate(()=>window.shixi.settings());
      await loc('tab-updates').click();
      assert.deepEqual(await ops(),['init']);
      await layout();
    };
    const focus=async id=>assert.equal(await loc(id).evaluate(el=>document.activeElement===el),true,id);
    const restore=loc('restore-feed');

    await open({officialFeed:official,feed:official,pin:true});
    assert.equal(await loc('feed').inputValue(),official);
    assert.equal(await loc('set').isVisible(),false);
    assert.equal(await restore.isVisible(),false);
    await loc('check').click();
    assert.deepEqual(await ops(),['init','check'],'No preference write on the default path');
    await check('新版');
    await page.evaluate(()=>{window.updates.failNext='check';});
    await loc('check').click();
    assert.equal(await loc('release').isVisible(),false,'A failed recheck invalidates any previous download');
    await focus('check');
    assert.match(await loc('feedback').innerText(),/重试/);

    // A typed address is a draft. A rejected save must leave the text available to retry.
    await loc('feed').fill(custom);
    assert.equal(await restore.isVisible(),true);
    await layout();
    await page.evaluate(()=>{window.updates.failNext='prefs';});
    await press('Enter');
    assert.equal((await persisted()).feed,official);
    assert.equal(await loc('feed').inputValue(),custom);
    await focus('set');
    await press('Enter');
    assert.equal((await persisted()).feed,custom);
    await focus('check');
    assert.equal(await restore.isVisible(),true);
    await loc('feed').fill('');
    assert.equal(await loc('check').isDisabled(),true);
    await loc('set').click();
    await focus('restore-feed');
    assert.equal((await persisted()).feed,'');
    assert.deepEqual(await ops(),['init','check','check','check','prefs','prefs','prefs']);

    // Simulate restart with a deliberately blank feed. Restoration is a local write only.
    await open(await persisted());
    assert.equal(await loc('feed').inputValue(),'');
    assert.equal(await loc('check').isDisabled(),true);
    assert.equal(await restore.isVisible(),true);
    await page.evaluate(()=>{window.updates.failNext='prefs';});
    await restore.click();
    await focus('restore-feed');
    assert.equal((await persisted()).feed,'');
    assert.match(await loc('feedback').innerText(),/重试/);
    await press('Enter');
    assert.equal(await loc('feed').inputValue(),official);
    assert.equal(await restore.isVisible(),false);
    await focus('check');
    assert.deepEqual(await ops(),['init','prefs','prefs']);
    assert.equal((await persisted()).pin,true);
    await loc('feed').fill('https://unfinished.invalid/');
    await restore.click();
    assert.equal(await loc('feed').inputValue(),official);
    assert.deepEqual(await ops(),['init','prefs','prefs','prefs']);
    await press('Enter');
    assert.deepEqual(await ops(),['init','prefs','prefs','prefs','check']);

    await open({officialFeed:official,feed:custom,tray:true});
    await loc('check').click();
    assert.deepEqual(await ops(),['init','check']);
    await restore.click();
    assert.equal((await persisted()).tray,true);
    assert.equal((await persisted()).feed,official);
    assert.deepEqual(await ops(),['init','check','prefs']);

    await open({officialFeed:'',feed:'',canUpdate:false});
    assert.equal(await loc('check').isDisabled(),true);
    assert.equal(await restore.isVisible(),false);
    assert.match(await loc('feed-note').innerText(),/不支持在线更新/);
    await loc('tab-general').click();
    await loc('pin').click();
    await loc('tab-updates').click();
    assert.equal(await loc('check').isDisabled(),true);
    assert.deepEqual(await ops(),['init','prefs']);
    assert.equal(errors,0);
    console.log('PASS offline update UI: official/custom/disabled feeds, retry, privacy, package size, progress, cancel, keyboard and compact layout');
  } finally {
    await browser.close();
  }
}
run().catch(error=>{console.error(error);process.exitCode=1;});
