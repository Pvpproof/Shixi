// Isolated, synthetic settings. No network, microphone, real application profile or schedule.
const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const path=require('node:path');
const {pathToFileURL}=require('node:url');
const url=pathToFileURL(path.resolve(__dirname,'../ui/index.html')).href;

function host(){
  const initial=JSON.parse(new URL(location.href).searchParams.get('fixture'));
  let receive;
  const sim=window.syntheticPrefs={
    prefs:{feed:'',version:'0.2.5',pin:false,tray:false,...initial},
    calls:[],requests:[],links:0,refuse:false
  };
  window.chrome=window.chrome||{};
  window.chrome.webview={
    addEventListener(type,cb){if(type==='message')receive=cb;},
    postMessage({id,op,...values}){
      let result,ok=true;
      if(op==='init'){
        const render=window.setLakeScene;
        window.setLakeScene=(...args)=>{sim.calls.push(args);return render?.(...args);};
        result={days:'{}',prefs:{...sim.prefs}};
      }else if(op==='desktop-shortcut'){
        if(!sim.prefs.canCreateShortcut||Object.keys(values).length)throw Error('Unexpected desktop request');
        sim.links++;
        if(sim.refuse)ok=false;
        else result='时汐 (Shixi)';
      }else if(op==='prefs'){
        sim.requests.push(values);
        if(sim.refuse)ok=false;
        else result=sim.prefs={...sim.prefs,...values};
      }else throw Error('Unexpected host request');
      queueMicrotask(()=>receive({data:{id,ok,result,error:'测试保存失败'}}));
    }
  };
}

async function run(){
  const channel=process.env.SHIXI_BROWSER||(process.platform==='win32'&&!process.env.CI?'msedge':undefined);
  const browser=await chromium.launch({channel,headless:true});
  try{
    const ctx=await browser.newContext({viewport:{width:1280,height:780},locale:'zh-CN',reducedMotion:'reduce'});
    await ctx.setOffline(true);
    const p=await ctx.newPage();
    p.setDefaultTimeout(5000);
    let errors=0;
    p.on('pageerror',()=>{errors++;});
    const open=async()=>{
      await p.evaluate(async()=>{await window.shixi.ready;window.shixi.settings()});
      await p.locator('#sx-options').waitFor();
    };
    await p.addInitScript(host);
    const seed=async prefs=>{
      await p.goto(url+'?fixture='+encodeURIComponent(JSON.stringify(prefs)));
      await open();
    };
    const read=()=>p.evaluate(()=>({
      scene:document.querySelector('[name=sx-scene]:checked').value,
      motion:document.querySelector('#sx-motion').checked,
      pause:window.shixi.pauseSeconds,
      choice:Number(document.querySelector('[name=sx-pause]:checked').value),
      applied:window.syntheticPrefs.calls.at(-1)
    }));
    const verify=async(scene,motion,pause)=>{
      await p.waitForFunction(()=>document.querySelector('#sx-options').getAttribute('aria-busy')!=='true');
      assert.deepEqual(await read(),{scene,motion,pause,choice:pause,applied:[scene,motion]});
    };
    const capture=async name=>{
      const overflow=await p.evaluate(()=>[...document.querySelectorAll(
        '#sx-options,.sx-scroll,.sx-setting,.sx-skies,.sx-speech,.sx-delays,.sx-keys'
      )].some(n=>n.scrollWidth>n.clientWidth+1));
      assert.equal(overflow,false,'Settings overflow');
      if(process.env.SHIXI_SHOTS){
        await p.mouse.move(0,0);
        await p.locator('#sx-options').screenshot({path:path.join(process.env.SHIXI_SHOTS,name+'.png'),animations:'disabled'});
      }
    };
    await seed({});
    await verify('auto',true,6);
    assert.equal(await p.locator('.sx-sky-thumb').count(),5);
    await capture('general');
    const scene=id=>p.locator('#sx-scene-'+id);
    const pause=n=>p.locator('#sx-pause-'+n);
    await scene('auto').focus();
    for(const name of ['dawn','day','dusk','night']){
      await p.keyboard.press('ArrowRight');
      await verify(name,true,6);
      assert.equal(await scene(name).evaluate(el=>el===document.activeElement),true);
    }
    await p.locator('#sx-motion').click();
    await verify('night',false,6);
    await pause(10).click();
    await verify('night',false,10);
    await p.locator('#sx-pin').click();
    await verify('night',false,10);
    await p.keyboard.press('Escape');
    await open();
    await verify('night',false,10);
    await p.setViewportSize({width:320,height:465});
    await capture('compact');
    await p.locator('#sx-tab-updates').click();
    await p.locator('#sx-feed').fill('https://example.invalid/unsaved/');
    await p.locator('#sx-tab-general').click();
    await scene('dawn').click();
    await pause(3).click();
    await verify('dawn',false,3);
    assert.equal(await p.evaluate(()=>window.syntheticPrefs.requests.every(req=>req.feed==='')),true);
    await p.evaluate(()=>{window.syntheticPrefs.refuse=true;});
    for(const target of [pause(6),scene('auto'),p.locator('#sx-motion')]){
      await target.click();
      await verify('dawn',false,3);
      assert.equal(await p.locator('#sx-feedback.negative').isVisible(),true);
    }
    await seed({scene:'night',motion:false,pauseSeconds:10});
    await verify('night',false,10);
    await seed({scene:'missing',pauseSeconds:5});
    await verify('auto',true,6);
    await p.keyboard.press('Escape');
    await p.setViewportSize({width:1280,height:800});
    await p.locator('#watch .watch').waitFor({state:'visible'});
    const dial=p.locator('.watch-seconds:visible');
    assert.equal(await dial.count(),0,'OS reduced motion hides seconds');
    await p.emulateMedia({reducedMotion:'no-preference'});
    await dial.waitFor({state:'visible'});
    assert.equal(await dial.count(),1);
    const at=(h,m,s=15)=>p.evaluate(([h,m,s])=>{
      window.syncLakeClock(new Date(2026,5,1,h,m,s));
      const scene=document.querySelector('.watch .scenery');
      return [scene.dataset.layers,scene.dataset.lake,document.querySelector('.watch-seconds').innerText.trim()];
    },[h,m,s]);
    assert.deepEqual(await at(0,20,2),['night','night','02']);
    assert.deepEqual(await at(5,12),['night dawn','night','15']);
    assert.deepEqual(await at(6,30),['dawn','dawn','15']);
    assert.deepEqual(await at(8,20),['dawn day','dawn','15']);
    assert.deepEqual(await at(8,25),['dawn day','day','15']);
    assert.deepEqual(await at(12,0),['day','day','15']);
    assert.deepEqual(await at(17,22),['day dusk','dusk','15']);
    assert.deepEqual(await at(18,3),['dusk','dusk','15']);
    assert.deepEqual(await at(18,50),['dusk night','dusk','15']);
    assert.deepEqual(await at(23,59,59),['night','night','59']);
    await p.evaluate(()=>setLakeScene('dawn',false));
    assert.equal(await dial.count(),0);
    assert.equal((await at(23,59))[0],'dawn');
    await p.evaluate(()=>setLakeScene('day',true));
    const visible=flag=>p.evaluate(detail=>window.dispatchEvent(new CustomEvent('shixi:visible',{detail})),flag);
    await visible(false);
    assert.equal(await p.locator('html[data-paused]').count(),1);
    const stamp=await dial.innerText();
    assert.equal((await at(10,10,Number(stamp)===40?30:40))[2],stamp,'hidden window stays paused');
    await visible(true);
    assert.equal(await p.locator('html[data-paused]').count(),0);
    assert.equal((await at(10,10,35))[2],'35');
    await p.keyboard.press('ArrowRight');
    assert.equal(await dial.count(),0,'future day has no ticking dial');
    await p.keyboard.press('t');
    assert.equal(await dial.count(),1);
    // The restore action only exists in an installed copy and takes no path from the page.
    await seed({canCreateShortcut:false});
    assert.equal(await p.locator('#sx-desktop').count(),0);
    await p.setViewportSize({width:360,height:480});
    await seed({canCreateShortcut:true});
    const shortcut=p.locator('#sx-desktop');
    await shortcut.click();
    await p.waitForFunction(()=>document.querySelector('#sx-feedback').textContent.includes('时汐 (Shixi)'));
    assert.equal(await p.evaluate(()=>window.syntheticPrefs.links),1);
    assert.equal(await shortcut.evaluate(e=>e.closest('.sx-setting').scrollWidth<=e.closest('.sx-setting').clientWidth+1),true);
    await p.evaluate(()=>{window.syntheticPrefs.refuse=true;});
    await shortcut.click();
    await p.locator('#sx-feedback.negative').waitFor();
    assert.equal(await shortcut.isEnabled(),true);
    assert.equal(await p.evaluate(()=>window.syntheticPrefs.requests.length),0);
    assert.equal(errors,0);
    console.log('PASS time backgrounds, voice pause, desktop restore, compact settings and rollback');
  }finally{await browser.close();}
}
run().catch(err=>{console.error(err);process.exitCode=1;});
