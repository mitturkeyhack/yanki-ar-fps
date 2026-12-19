// Run against the assembled offline assets in CI. Never requires a physical camera.
const {chromium}=require('playwright-core');
const fs=require('node:fs'), path=require('node:path'),http=require('node:http');
const root=path.resolve('android-app/app/src/main/assets');
const server=http.createServer((req,res)=>{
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
    await page.click('#btnEnterLobby');
    await page.click('#rankMode');
    await save('lobby');
    await page.click('#freeMode');
    await page.click('#openScan');await page.click('#closeScan');
    await page.click('#btnOpenArmory');await page.waitForTimeout(1200);await save('armory');
    await page.click('#btnEquipAndFight');await page.waitForTimeout(2200);await save('combat');
    await page.click('#btnCombatMenu');await page.waitForSelector('#scrLobby');
    await page.setViewportSize({width:1152,height:720});
    await save('tablet');
    // Load the real offline pose WASM and process a test bitmap.
    const pose=await page.evaluate(async()=>{
      const worker=new Worker('detector-worker.js');
      return new Promise((resolve,reject)=>{
        const timer=setTimeout(()=>reject(Error('pose timeout')),25000);
        worker.onerror=e=>reject(Error(e.message));
        worker.onmessage=async({data})=>{
          if(data.error)return reject(Error(data.error));
          if(data.ready){
            const canvas=new OffscreenCanvas(480,270);
            canvas.getContext('2d').fillRect(0,0,480,270);
            const frame=canvas.transferToImageBitmap();
            worker.postMessage({frame,time:100},[frame]);
          } else {
            clearTimeout(timer);worker.terminate();resolve(Array.isArray(data.detections));
          }
        };
        worker.postMessage({pose:new URL('vendor/mediapipe/pose.task',location.href).href,wasmRoot:new URL('vendor/mediapipe/wasm',location.href).href});
      });
    });
    if (!pose||errors.length) throw Error('UI or detector failed: '+errors.join(','));
    console.log('PASS: lobby, armory, combat, tablet, pose worker');
  }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1}).finally(()=>server.close());
