// node tests/network.cjs — four isolated copies of the shipped script.
// Simulate two transports, packet loss and delayed packets without a camera.
const fs = require('node:fs'), vm = require('node:vm'), assert = require('node:assert/strict');
const path = fs.existsSync('index.html')?'index.html':'android-app/app/src/main/assets/index.html';
const src=fs.readFileSync(path,'utf8').split('<script type="module">')[1].split('</script>')[0]
  .replace(/^\s*import .* from .*;$/gm,'');
const noop=()=>{}, queue=[], errors=[];
let time=100;
function client(id,team,host=false){
  const elements=new Map();
  function element(){
    return {classList:{toggle:noop,add:noop,remove:noop},style:{},dataset:{},value:'',
      addEventListener:noop,querySelectorAll:()=>[],querySelector:element,setAttribute:noop,
      appendChild:noop,prepend:noop,getContext:noop};
  }
  const $=key=>{if(!elements.has(key))elements.set(key,element());return elements.get(key)};
  const win={innerWidth:640,innerHeight:360,addEventListener:noop,YankiNative:{vibrate:noop,sendUdp:raw=>queue.push(JSON.parse(raw))}};
  const ctx={window:win,document:{...element(),getElementById:$,createElement:element},
    setTimeout:noop,setInterval:noop,clearTimeout:noop,clearInterval:noop,requestAnimationFrame:noop,
    location:{href:'https://appassets.androidplatform.net/assets/index.html'},URL,
    localStorage:{getItem:noop,setItem:noop},GLTFLoader:class{},performance:{now:()=>time},
    console:{warn:(...a)=>errors.push(a)},Date:{now:()=>time}};
  const api=vm.runInNewContext(src+`
    let live;
    video.readyState=4;video.videoWidth=640;
    const YankiPose={describe(){return live}};
    startRearCamera=()=>{};loadCombatWeapon=()=>{};refreshArmoryModel=()=>{};
    ({state,ui:$,setTeam,openSession,gotoScreen,heartbeat,sendMyState,request,selectWeapon,ARSENAL,
      rejoinCombatNow,newHostRound,pickActiveEnemyPeer,fireWeapon,
      tracks,aligned,damageFor,
      go3d(value=true){arenaLive=value;},
      send3d(v,grid){ownPose=v;surfaceMap=grid;broadcastPose(true);},
      signal:window.yankiSignal,unionGrids,swap(rgb){live.upper=Array(4).fill(rgb)},
      see(rgb,lower=[20,20,20],extra=[],uncertain=false){
        state.camReady=true;state.aiState='ready';lastResult=performance.now();
        const body=live={points:[],verified:true,upper:[rgb,rgb,rgb,rgb],lower:[lower,lower],
          boundingBox:{originX:240,originY:110,width:160,height:160}};
        showDetections({detections:[body,...extra],uncertain},640,360);
      },
      aim(rgb){
        this.see(rgb);this.see(rgb);
      },
      receive:window.onYankiUdpPacket})
  `,ctx);
  Object.assign(api.state,{id,user:id,team,isHost:host});
  api.openSession();api.gotoScreen('lobby');
  return api;
}
const host=client('PHOST0','blue',true), b=client('PBLUE1','blue'),
      c=client('PRED01','orange'),d=client('PRED02','orange');
const all=[host,b,c,d];
function drain(skip=null){
  let count=0;
  while(queue.length){
    assert.ok(++count<100,'packet loop');
    const packet=JSON.stringify(queue.shift());
    for(const p of all) if(p!==skip){p.receive(packet);p.receive(packet)}
  }
  assert.deepEqual(errors,[]);
}
drain();
function outfit(p,color,bottom='black'){
  p.ui('shirt').value=color;p.ui('pants').value=bottom;p.ui('shirt').onchange();drain();
}
const red=[205,18,20], green=[15,188,25], blue=[20,45,200], yellow=[219,215,20];
all.forEach((p,i)=>outfit(p,['blue','yellow','green','red'][i]));
for(const p of all){p.rejoinCombatNow();drain()}
for(const p of all)assert.equal(p.state.peers.size,3);
assert.equal(b.pickActiveEnemyPeer(),null);
b.aim();b.fireWeapon(time);
assert.equal(queue.length,0,'ambiguous shot cannot damage first enemy');
let viewed=red;
b.aim(red);assert.equal(b.pickActiveEnemyPeer().id,d.state.id);
b.signal('motion');assert.equal(b.pickActiveEnemyPeer(),null);time+=200;
b.ui('gpsToggle').onclick();b.signal('fix',32,25);
b.aim(red);time+=220;assert.equal(b.pickActiveEnemyPeer(),null);
b.signal('weak');b.aim(red);time+=220;assert.equal(b.pickActiveEnemyPeer().id,d.state.id);
b.ui('gpsToggle').onclick();
console.log('PASS: motion clears locks, moving GPS shortens freshness window, weak GPS fallback');
time+=120;b.aim(red);b.swap(green);b.fireWeapon(time);
assert.equal(queue.length,0,'camera switched after last inference');
assert.equal(b.state.aimLock,null);
b.aim(blue);assert.equal(b.pickActiveEnemyPeer(),null);
b.see(green);b.see(red);assert.equal(b.pickActiveEnemyPeer(),null);
b.aim(red);assert.equal(b.pickActiveEnemyPeer().id,d.state.id);
b.see(red,[],[],true);assert.equal(b.pickActiveEnemyPeer(),null);
b.aim(red);b.see(red,[],[{verified:true,upper:Array(4).fill(green),boundingBox:{originX:390,originY:110,width:140,height:160}}]);
assert.equal(b.pickActiveEnemyPeer(),null);
b.aim(red);time+=305;assert.equal(b.pickActiveEnemyPeer(),null);
function shoot(){
  time+=110;
  b.aim(viewed);b.fireWeapon(time);
  assert.equal(queue.length,1);
  return JSON.stringify(queue[0]);
}
const first=shoot();
host.receive(JSON.stringify({...JSON.parse(first),target:c.state.id}));
assert.equal(host.state.peers.get(c.state.id).hp,100);
host.receive(JSON.stringify({...JSON.parse(first),frames:1}));
assert.equal(host.state.peers.get(d.state.id).hp,100);
drain(c);
assert.equal(d.state.hp,66);
assert.equal(c.state.hp,100);
assert.equal(c.state.peers.get(d.state.id).hp,100);
host.heartbeat();drain();
assert.equal(c.state.peers.get(d.state.id).hp,66);
const delayed=shoot();drain();
host.receive(first);drain();
assert.equal(d.state.hp,32);
const stale=shoot();drain();
for(const p of all){assert.equal(p.state.blueScore,1);assert.equal(p.state.orangeScore,0)}
assert.equal(d.state.alive,false);
for(const kind of ['HIT','NEW_ROUND','ELIMINATED','SETTINGS']) {
  host.receive(JSON.stringify({...JSON.parse(first),kind,targetId:host.state.id,dmg:100}));
}
assert.equal(host.state.hp,100);assert.equal(host.state.blueScore,1);
d.gotoScreen('lobby');d.rejoinCombatNow();drain();assert.equal(d.state.hp,0);
time+=7200;
for(const p of all)p.heartbeat();drain();host.heartbeat();drain();
d.rejoinCombatNow();drain();
assert.equal(d.state.hp,100);assert.equal(d.state.screen,'combat');
host.receive(stale);drain();assert.equal(d.state.hp,100);
const fake={...JSON.parse(first),num:102,target:host.state.id};
host.receive(JSON.stringify(fake));drain();assert.equal(host.state.hp,100);
host.newHostRound();drain();host.heartbeat();drain();
assert.equal(b.state.blueScore,0);assert.equal(b.state.mag,30);
host.receive(delayed);drain();assert.equal(d.state.hp,100);
viewed=green;shoot();drain();assert.equal(c.state.hp,66);
c.state.mag=5;c.gotoScreen('armory');c.selectWeapon(c.ARSENAL[1]);c.selectWeapon(c.ARSENAL[0]);
c.rejoinCombatNow();drain();assert.equal(c.state.hp,66);assert.equal(c.state.mag,5);
time+=240100;
for(const p of all.slice(1))p.heartbeat();drain();host.heartbeat();drain();
for(const p of all){assert.equal(p.state.timer,0);assert.equal(p.state.screen,'lobby')}
console.log('PASS: 2v2, dual delivery, automatic targets, conflicting shirt, stale lock, partial and overlapping bodies, lost sync, score, rejoin, team, stale shots, ammo, match end');
// 1v1 requires exactly one visible person. No valid target when the host goes silent.
all.length=0;
const a1=client('PONE11','blue',true), a2=client('PTWO22','orange');
all.push(a1,a2);drain();outfit(a1,"blue");outfit(a2,"red");
for(const p of all){p.rejoinCombatNow();drain()}
a1.aim(green);a1.fireWeapon(time);drain();
assert.equal(a2.state.hp,100);
a1.state.aiPeople=[{}];time+=100;a1.aim(red);a1.fireWeapon(time);
const oldSync=JSON.stringify(queue[0]);
drain();assert.equal(a2.state.hp,66);
time+=120;a1.aim(red);a1.fireWeapon(time);drain();
a2.receive(oldSync);assert.equal(a2.state.hp,32);
a1.state.settings.deathMode='respawn';
time+=120;a1.aim(red);a1.fireWeapon(time);drain();assert.equal(a2.state.hp,0);
time+=3100;a1.heartbeat();drain();
assert.equal(a2.state.hp,100);assert.equal(a1.state.blueScore,1);
a2.state.aiPeople=[{}];a2.aim(blue);a2.fireWeapon(time);
time+=2600;drain();assert.equal(a1.state.hp,100);
time+=1600;assert.equal(a2.pickActiveEnemyPeer(),null);
a2.heartbeat();drain();a1.heartbeat();drain();a2.aim(blue);assert.equal(a2.pickActiveEnemyPeer().id,a1.state.id);
console.log('PASS: 1v1, ambiguous view, snapshot order, automatic respawn, expired shot, host timeout');
// Two phones left on the default room-owner setting, with identical nicknames.
all.length=0;
const left=client('PAA001','blue',true), right=client('PZZ002','orange',true);
left.state.user=right.state.user='F';
all.push(left,right);drain();
for(const p of all)p.heartbeat();drain();
assert.equal(left.state.isHost,true);assert.equal(right.state.isHost,false);
for(const p of all){
  assert.equal(p.state.peers.size,1);
  assert.equal(p.ui('cntBlue').textContent,'1 / 4');
  assert.equal(p.ui('cntOrange').textContent,'1 / 4');
  assert.match(p.ui('listBlue').innerHTML,/001/);
  assert.match(p.ui('listOrange').innerHTML,/002/);
  assert.match(p.ui('roomStatus').textContent,/BAĞLI/);
}
right.setTeam('blue');right.sendMyState();drain();left.heartbeat();drain();
for(const p of all){
  assert.equal(p.ui('cntBlue').textContent,'2 / 4');
  assert.equal(p.ui('cntOrange').textContent,'0 / 4');
  assert.match(p.ui('roomStatus').textContent,/Aynı takımdasınız/);
}
// Discard every reply to simulate the one-way failure reported on the tablet.
all.length=0;
const phone=client('PTEST1','orange',true), tablet=client('PTEST2','blue');
all.push(phone,tablet);drain(tablet);
assert.equal(phone.state.peers.get(tablet.state.id).confirmed,false);
assert.match(phone.ui('roomStatus').textContent,/Yanıt bekleniyor/);
assert.equal(phone.ui('btnPlayAR').disabled,true);
assert.equal(tablet.state.peers.size,0);
time+=1000;tablet.heartbeat();drain();
assert.equal(phone.state.peers.get(tablet.state.id).confirmed,true);
assert.equal(tablet.state.peers.size,1);
assert.equal(phone.ui('btnPlayAR').disabled,true);
outfit(phone,"red");outfit(tablet,"blue");
assert.equal(phone.ui('btnPlayAR').disabled,false);
assert.equal(tablet.ui('btnPlayAR').disabled,false);
time+=5200;tablet.heartbeat();drain(tablet);
assert.equal(phone.state.peers.get(tablet.state.id).confirmed,false);
assert.equal(tablet.state.peers.size,0);
all.length=0;
const restarted=client('PTEST3','orange',true);
all.push(restarted,tablet);tablet.heartbeat();drain();
assert.equal(tablet.state.peers.has(restarted.state.id),true);
assert.equal(restarted.state.peers.get(tablet.state.id).confirmed,true);
console.log('PASS: identical F names, two owners, both blue, one-way link, recovered connection, restarted host');
// Two isolated clients play competitive mode with synthetic pose results.
all.length=0;
const bluePlayer=client('PBLU10','blue',true), redPlayer=client('PRED10','orange');
all.push(bluePlayer,redPlayer);drain();
bluePlayer.ui('rankMode').onclick();drain();
assert.equal(redPlayer.state.settings.mode,'ranked');
for (const p of all) {
  outfit(p,'blue');
}
bluePlayer.heartbeat();drain();
assert.equal(bluePlayer.ui('btnPlayAR').disabled,true);
redPlayer.ui('shirt').value='red';redPlayer.ui('shirt').onchange();drain();
for (const p of all) {
  assert.equal(p.ui('btnPlayAR').disabled,false);
  p.rejoinCombatNow();drain();
}
bluePlayer.see(red,blue);time+=215;bluePlayer.see(red,blue);assert.equal(bluePlayer.state.aimLock,null);
bluePlayer.see([200,20,20]);assert.equal(bluePlayer.state.aimLock,null);
time+=250;bluePlayer.see([220,23,15]);assert.equal(bluePlayer.pickActiveEnemyPeer().id,redPlayer.state.id);
bluePlayer.fireWeapon(time);drain();
assert.equal(redPlayer.state.hp,66);
time+=220;bluePlayer.see([20,30,240]);assert.equal(bluePlayer.state.aimLock,null);
time+=250;bluePlayer.see([20,30,240]);assert.equal(bluePlayer.state.aimLock,null);
time+=210;bluePlayer.see([110,110,110]);assert.equal(bluePlayer.state.aimLock,null);
assert.equal(bluePlayer.unionGrids(['1'.repeat(144),'4'.repeat(144),'bad']),'5'.repeat(144));
assert.equal(bluePlayer.unionGrids(['bad']),'');
console.log('PASS: duplicate shirts, two-frame consensus, team and uncertain colors, room grid union');

const owner=all.find(p=>p.state.isHost);
owner.ui('btnOpenSettings').onclick();
owner.ui('cfgMaxHp').value='150';owner.ui('cfgShot').value='25';
owner.ui('btnModalSave').onclick();drain();
for(const p of all){
  assert.equal(p.state.settings.maxHp,150);
  assert.equal(p.damageFor(p.ARSENAL[1]),25);
  assert.equal(p.damageFor(p.ARSENAL[2],true),25);
  p.go3d();
}
assert.equal(redPlayer.state.hp,99);
const v=[-130,142,85,22,200];
redPlayer.send3d(v,'4'.repeat(576));const previous=JSON.stringify(queue[0]);drain();
assert.deepEqual([...bluePlayer.tracks.get(redPlayer.state.id).v],v);
assert.equal(bluePlayer.tracks.get(redPlayer.state.id).surface.length,576);
assert.ok(bluePlayer.aligned(v,[100,160,70,40,207]));
assert.ok(!bluePlayer.aligned(v,[100,160,70,40,302]));
redPlayer.send3d(null,'');drain();
bluePlayer.receive(previous);
assert.equal(bluePlayer.tracks.size,0);
redPlayer.send3d([NaN,10,55,55,201],'');drain();assert.equal(bluePlayer.tracks.size,0);
bluePlayer.go3d(false);redPlayer.go3d(false);owner.heartbeat();drain();
for(let i=0;i<4;i++){
 time+=150;bluePlayer.aim(red);bluePlayer.fireWeapon(time);drain();
}
assert.equal(redPlayer.state.hp,0);
assert.match(bluePlayer.ui('damageCard').textContent,/−24 HP · 0/);
assert.match(redPlayer.ui('damageCard').textContent,/−24 HP · 0/);
console.log('PASS: 3D room, invalid and reordered poses, alignment, shared HP and damage, capped last hit');
