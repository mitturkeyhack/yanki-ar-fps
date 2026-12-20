// Run with node tests/perf.cjs. Exercise the shipped game loop with a deterministic
// clock and stand-ins for the DOM, audio, native bridge and inference worker.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const root = fs.existsSync('index.html') ? '.' : 'android-app/app/src/main/assets';
const html = fs.readFileSync(root + '/index.html','utf8');
const source = html.split('<script type="module">')[1].split('</script>')[0]
  .replace(/^\s*import .* from .*;$/gm,'');
const noop=()=>{};
const elements=new Map();
class Element extends EventTarget {
  style={}; dataset={}; classList={toggle:noop,add:noop,remove:noop};
  getContext(){return {clearRect:noop}}
  querySelectorAll(){return []}
  appendChild(){} prepend(){} remove(){}
  getElementById(id){if(!elements.has(id))elements.set(id,new Element());return elements.get(id)}
  createElement(){return new Element()}
}
let audioBuffers=0;
class Audio {
  sampleRate=48000;currentTime=0;
  createBuffer(_,n){audioBuffers++;return {getChannelData:()=>new Float32Array(n)}}
  createBufferSource(){return {connect:noop,start:noop}}
  createBiquadFilter(){return {frequency:{},connect:noop}}
  createGain(){return {gain:{setValueAtTime:noop,exponentialRampToValueAtTime:noop},connect:noop}}
}
const win=Object.assign(new Element(),{innerWidth:900,innerHeight:480,devicePixelRatio:3,AudioContext:Audio});
const ctx={window:win,document:new Element(),navigator:{},GLTFLoader:class{},console,
  performance:{now:()=>ctx.clock},clock:0,location:{href:'https://appassets.androidplatform.net/assets/index.html'},
  requestAnimationFrame:noop,localStorage:{getItem:noop},setTimeout:noop,clearTimeout:noop,
  setInterval:noop,setImmediate,URL,Event,assert,bufferCount:()=>audioBuffers,
  createImageBitmap:async()=>({width:640,height:360,close:noop})};
async function tests(){
  const fire=(type,id=1)=>btnFire.dispatchEvent(Object.assign(new Event(type),{pointerId:id}));
  state.screen='combat';state.camReady=true;
  const counts=[];
  for(const fps of [60,45,30,15,10]){
    state.mag=30;state.nextShotAt=0;clock=0;fire('pointerdown');
    for(let i=0;i<2*fps;i++)loop(clock=i*1000/fps);
    counts.push(30-state.mag);fire('pointerup');
  }
  console.log('AR-7 / 2s at 60,45,30,15,10 fps:', counts);
  assert.deepEqual(counts,[22,22,22,22,20]);
  assert.equal(bufferCount(),1);
  state.mag=30;clock=3000;fire('pointerdown');loop(clock=6000);loop(clock=6001);
  assert.equal(state.mag,28);
  fire('pointercancel');loop(clock=7000);assert.equal(state.mag,28);
  fire('pointerdown');window.dispatchEvent(new Event('blur'));loop(clock=8000);
  assert.equal(state.mag,27);
  startReload();loop(clock=9349);assert.equal(state.mag,27);
  loop(clock=9350);assert.equal(state.mag,30);
  let sizes=0;
  const renderer={domElement:{},getPixelRatio(){return this.ratio},setDrawingBufferSize(w,h,d){
    this.ratio=d;this.domElement={width:Math.floor(w*d),height:Math.floor(h*d)};sizes++;
  }};
  for(let i=0;i<100;i++)fitRenderer(renderer,1280,800);
  const {width,height}=renderer.domElement;
  assert.equal(sizes,1);assert.ok(width*height<=1500000);
  Object.assign(video,{readyState:3,currentTime:1,videoWidth:1280,videoHeight:720});
  state.aiState='ready';
  let sent=0;
  detectorWorker={postMessage(){sent++}};
  const response={data:{detections:[{verified:true,boundingBox:{originX:250,originY:80,width:140,height:200}}]}};
  const first=runHumanDetectionFrame();
  await new Promise(setImmediate);
  await runHumanDetectionFrame();assert.equal(sent,1);
  detectorWorker.onmessage(response);await first;assert.equal(state.aimLock,null);assert.equal(document.getElementById("arStatusPill").textContent,"KONTROL EDİLİYOR");
  clock+=215;showDetections(response.data,640,360);assert.ok(state.aimLock);
  showDetections({detections:[]},640,360);assert.equal(state.aimLock,null);
  const box=response.data.detections[0];
  for(let i=0;i<4;i++) showDetections({detections:[{boundingBox:box.boundingBox}]},640,360);
  assert.equal(state.aimLock,null);
  state.settings.aiSens=.9;
  for(let i=1;i<=3;i++){clock+=210;showDetections(response.data,640,360);assert.equal(!!state.aimLock,i===3)}
  showDetections({detections:[box,box]},640,360);assert.equal(state.aimLock,null);
  state.settings.aiSens=.8;
  for(let i=0;i<2;i++){clock+=200;showDetections(response.data,640,360)}
  assert.ok(state.aimLock);
  loop(clock+=401);assert.equal(state.aimLock,null);
  video.currentTime++;
  const pending=runHumanDetectionFrame();
  await new Promise(setImmediate);assert.equal(sent,2);
  stopRearCamera();detectorWorker.onmessage(response);await pending;
  assert.equal(state.aimLock,null);assert.equal(state.aiPeople.length,0);
  freshMetrics();statsStart=0;lastT=clock;
  for(let i=0;i<90;i++){clock+=50;samplePerformance(clock);lastT=clock;}
  assert.ok(pixels<1);assert.equal(report().fps,20);
  assert.deepEqual(Object.keys(report()).sort(),['analysis','fps','motion','quality','seconds','stalls']);
  for(let i=0;i<500;i++){clock+=20;samplePerformance(clock);lastT=clock;}
  assert.equal(pixels,1);
  console.log('PASS: adaptive rendering, recovery, numeric telemetry');
  console.log('PASS: audio reuse, stall, release, reload, sizing, frame backlog, stale results');
}
vm.runInNewContext(source+'\n('+tests.toString()+')()',ctx)
  .catch(e=>{console.error(e);process.exitCode=1});

// Exercise the same anatomy checks used by the worker and WebView.
require(require('node:path').resolve(root,'pose-check.js'));
const posePoints=Array.from({length:33},()=>({x:.5,y:.15,visibility:.98}));
for(const [i,x,y] of [[11,.59,.3],[12,.41,.31],[23,.56,.69],[24,.44,.7],[13,.63,.5]])
  posePoints[i]={x,y,visibility:.98};
const describe=pts=>YankiPose.describe(pts,{width:640,height:360},.8);
assert.ok(describe(posePoints)?.verified);
for(const [i,change] of [[0,{y:.55}],[0,{visibility:.2}],[11,{visibility:.4}],
    [23,{x:.32}],[24,{y:.1}],[12,{x:NaN}],[11,{x:.42}],[24,{y:1.5}]]){
  const bad=posePoints.map(p=>({...p}));
  Object.assign(bad[i],change);
  assert.equal(describe(bad),null);
}
console.log('PASS: valid pose and eight inconsistent, obscured or invalid landmark sets');
