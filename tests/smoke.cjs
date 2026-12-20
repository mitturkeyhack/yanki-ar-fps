// Run against the assembled offline assets in CI. Never requires a physical camera.
const {chromium}=require('playwright-core');
const fs=require('node:fs'), path=require('node:path'),http=require('node:http');
const root=path.resolve('android-app/app/src/main/assets');
const server=http.createServer((req,res)=>{
  if(req.url.startsWith('/ar-input')){
    const image=Buffer.alloc(8+320*180*4,120);image.writeUInt32LE(320);image.writeUInt32LE(180,4);
    res.setHeader('Content-Type','application/octet-stream');res.end(image);return;
  }
  const file=path.resolve(root,'.'+new URL(req.url,'http://localhost').pathname);
  if(!file.startsWith(root+'/') || !fs.existsSync(file) || !fs.statSync(file).isFile()){
    res.writeHead(404);return res.end();
  }
  const mime={'.html':'text/html; charset=utf-8','.js':'text/javascript','.wasm':'application/wasm','.webp':'image/webp'};
  res.setHeader('Content-Type',mime[path.extname(file)]||'application/octet-stream');
  fs.createReadStream(file).pipe(res);
});
(async()=>{
  await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve));
  const browser=await chromium.launch({executablePath:'/usr/bin/google-chrome',args:['--use-fake-device-for-media-stream','--use-fake-ui-for-media-stream','--enable-unsafe-swiftshader']});
  try{
    const page=await browser.newPage({viewport:{width:800,height:360}});
    const errors=[];
    page.on('pageerror',e=>{errors.push(e.message);console.error(e.message)});
    page.on('console',m=>{if(['error','warning'].includes(m.type()))console.log(m.text().slice(0,300))});
    await page.goto('http://127.0.0.1:'+server.address().port+'/index.html');
    const save=async name=>page.screenshot({path:process.env.RUNNER_TEMP+'/sync-stage/'+name+'.jpg',quality:76});
    await page.waitForSelector('.wep-tile',{state:'attached',timeout:10000});
    await save('login');
    await page.click('#lanMode');
    await page.click('#btnEnterLobby');
    await page.click('#rankMode');
    await save('lobby');
    await page.click('#freeMode');
    await page.click('#btnOpenSettings');
    await page.fill('#cfgMaxHp','175');await page.fill('#cfgShot','23');
    await save('rules');await page.click('#btnModalSave');
    await page.click('#openScan');await page.click('#closeScan');
    await page.click('#btnOpenArmory');await page.waitForTimeout(1200);await save('armory');
    await page.click('#btnEquipAndFight');await page.waitForTimeout(2200);await save('combat');
    if(!(await page.locator('#liveRules').innerText()).includes('23 HP'))throw Error('Damage setting not applied');
    await page.click('#btnCombatMenu');await page.waitForSelector('#scrLobby');
    await page.setViewportSize({width:1152,height:720});
    await save('tablet');
    await page.click('#reviewLobby');
    await page.waitForSelector('#coachPanel');
    await save('metrics');
    await page.click('#coachClose');
    const api='https://wpdktslokvltfvzffifn.supabase.co/functions/v1/yanki-coach';
    const probe=await page.request.post(api,{headers:{'x-yanki-access':'invalid-test-only'},data:{}});
    if(probe.status()!==401 || (await probe.json()).error!=='auth')throw Error('API rejection failed: '+probe.status());
    console.log('PASS: deployed YANKI endpoint rejected invalid access before model call');
    const photos=['person','room','sofa'].map(name=>'data:image/jpeg;base64,'+
      fs.readFileSync(process.env.RUNNER_TEMP+'/'+name+'.jpg').toString('base64'));
    const samples=await page.evaluate(async photos=>{
      const strip=document.createElement('canvas');
      strip.width=3*200;strip.height=160;
      const brush=strip.getContext('2d');
      const counts=[];
      for (const photo of photos) {
        const img=new Image();img.src=photo;await img.decode();
        const scale=Math.min(200/img.width,160/img.height);
        brush.drawImage(img,counts.length*200,0,img.width*scale,img.height*scale);
        const canvas=document.createElement('canvas');
        canvas.width=640;canvas.height=Math.round(640*img.height/img.width);
        const ctx=canvas.getContext('2d');
        const worker=new Worker('detector-worker.js');
        const send=(data,transfer=[])=>new Promise((resolve,reject)=>{
          const timer=setTimeout(()=>reject(Error('pose timeout')),25000);
          worker.onerror=e=>reject(Error(e.message));
          worker.onmessage=({data})=>{
            clearTimeout(timer);
            data.error ? reject(Error(data.error)) : resolve(data);
          };
          worker.postMessage(data,transfer);
        });
        await send({pose:new URL('vendor/mediapipe/pose.task',location.href).href,
          wasmRoot:new URL('vendor/mediapipe/wasm',location.href).href});
        const hits=[];
        for(let i=0;i<4;i++){
          ctx.drawImage(img,i-2,0,canvas.width+2,canvas.height);
          const frame=await createImageBitmap(canvas);
          const r=await send({frame,time:100+200*i,threshold:.8,ranked:i>=2},[frame]);
          if (counts.length===0 && i===0) {
            const d=r.detections[0];
            const paint=document.createElement('canvas');
            paint.width=canvas.width;paint.height=canvas.height;
            const c=paint.getContext('2d');
            c.fillStyle='red';c.fillRect(0,0,paint.width,paint.height);
            const split=Math.max(d.points[23].y,d.points[24].y)*paint.height;
            c.fillStyle='blue';c.fillRect(0,split,paint.width,paint.height);
            const patch=document.createElement('canvas');patch.width=8;patch.height=12;
            const sample=YankiPose.describe(d.points,paint,.8,patch.getContext('2d'));
            if (sample.upper.length!==4 || !sample.upper.every(rgb=>rgb[0]>230) ||
              sample.lower.length!==2 || !sample.lower.every(rgb=>rgb[2]>230)) throw Error('Outfit sampling failed');
            console.log('PASS: upper and lower garment patches');
          }
          hits.push(r.detections.filter(d=>d.verified && d.upper?.length===4).length);
        }
        worker.terminate();counts.push(hits);
      }
      return {counts,preview:strip.toDataURL('image/jpeg')};
    },photos);
    const {counts,preview}=samples;
    fs.writeFileSync(process.env.RUNNER_TEMP+'/sync-stage/checks.jpg',Buffer.from(preview.split(',')[1],'base64'));
    console.log('Pose counts (person, room, sofa)',JSON.stringify(counts));
    if(counts[0].some(n=>n<1)||counts.slice(1).flat().some(Boolean)||errors.length)
      throw Error('UI or detector failed: '+errors.join(','));
    console.log('PASS: lobby, armory, combat, tablet, pose worker');
    async function testRooms(local){
    const duo=await Promise.all([0,1].map(async i=>{
      const tab=await browser.newPage({viewport:{width:800,height:360}});
      tab.on('pageerror',e=>{console.error(e.message);errors.push(e.message)});
      tab.on('websocket',ws=>ws.on('socketerror',err=>console.log('Relay error',String(err).slice(0,120))));
      if(local){
        await tab.route('**/mqtt.min.js',r=>r.fulfill({contentType:'application/javascript',body:'window.mqtt={connect(){throw Error("offline test")}}'}));
        await tab.exposeFunction('sendLocal',raw=>{
          for(const peer of local) if(peer!==tab) peer.evaluate(msg=>window.onYankiUdpPacket?.(msg),raw).catch(()=>{});
        });
        await tab.addInitScript(()=>window.YankiNative={setLocalPlay(){},setGps(){},sendUdp(raw){window.sendLocal(raw)}});
        local.push(tab);
      }
      await tab.goto(page.url());
      await tab.waitForSelector('.wep-tile',{state:'attached'});
      await tab.fill('#inpUser','TEST'+i);
      return tab;
    }));
    const [host,guest]=duo;
    const invite=await host.inputValue('#inpRoom');
    if(invite.length!==23) throw Error('Invite generation');
    await guest.click('#btnTeamOrange');await guest.click('#btnRoleJoin');
    await guest.fill('#inpRoom',invite);
    await Promise.all(duo.map(t=>t.click('#btnEnterLobby')));
    await host.selectOption('#shirt','red');await guest.selectOption('#shirt','blue');
    try {
      await Promise.all(duo.map(t=>t.waitForFunction(()=>document.querySelector('#roomStatus').textContent.includes('BAĞLI · 2') &&
        !document.querySelector('#btnPlayAR').disabled,null,{timeout:35000})));
      if(local) console.log('PASS: two hybrid rooms connected via simulated local transport while internet disabled');
      else console.log('PASS: two separate browser contexts, encrypted internet relay, two-way room and outfits');
      await host.screenshot({path:process.env.RUNNER_TEMP+'/sync-stage/'+(local?'hybrid':'online')+'.jpg',quality:85});
      await host.click('#rankMode');
      await guest.waitForSelector('#pants',{state:'visible',timeout:9000});
      await Promise.all(duo.map(t=>t.click('#btnBackLogin')));
      if(errors.length)throw Error('page errors');
    } catch(err) {
      for(const t of duo) console.log('Room diagnostics',await t.locator('#roomStatus').innerText(),await t.locator('#lobbyNetInfo').innerText());
      throw err;
    }
    await Promise.all(duo.map(t=>t.close()));
    }
    const ar=await browser.newPage({viewport:{width:800,height:360}});
    ar.on('pageerror',e=>{console.error(e.message);errors.push(e.message)});
    await ar.addInitScript(()=>{
      window.YankiNative={sendUdp(){},vibrate(){},arena(cmd,token){
        if(cmd===1)window.arSignal(token,'first');
        if(cmd===2){
          const cloud=Array.from({length:576},(_,i)=>(i%24===4||i>=120&&i<138)?'5':'0').join('');
          const update=()=>window.arSignal(token,'p,100,145,10,30,200,'+cloud);
          update();window.timer=setInterval(update,120);
        } else if(cmd===0){
          clearInterval(window.timer);
        }
      }};
    });
    await ar.goto(page.url());await ar.waitForSelector('.wep-tile',{state:'attached'});
    for (const id of ['lanMode','btnEnterLobby','mapChoice','mapYes','btnPlayAR','markFloor','arMap']){
      try{await ar.click('#'+id,{timeout:15000});}
      catch(e){console.error('AR error',id,await ar.locator('#arStatusPill').textContent(),await ar.locator('#markFloor').textContent(),await ar.locator('#feedBox').textContent());throw e;}
    }
    await ar.waitForSelector('#arMap.big',{timeout:4000});
    await ar.waitForTimeout(500);
    await ar.screenshot({path:process.env.RUNNER_TEMP+'/sync-stage/map.jpg',quality:85});
    await ar.click('#arMap');await ar.click('#btnCombatMenu');await ar.close();
    console.log('PASS: simulated AR frame, calibration, live map and camera teardown');
    await testRooms([]);
    await testRooms(null);
  }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1}).finally(()=>server.close());
