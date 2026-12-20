const assert=require('node:assert/strict'),{EventEmitter}=require('node:events');
global.window={};
const clients=[],frames=[];
function deliver(topic,bytes){for(const c of clients)if(c.topic===topic&&c.connected)c.emit('message',topic,bytes,{retain:false})}
window.mqtt={connect(){
 const c=new EventEmitter();clients.push(c);
 Object.assign(c,{connected:true,subscribe(topic,o,cb){this.topic=topic;cb(null,[{qos:0}])},
  end(){this.connected=false},publish(topic,data){const bytes=Buffer.from(data);frames.push([topic,bytes]);deliver(topic,bytes)}});
 setImmediate(()=>c.emit('connect'));return c;
}};
require(require('node:fs').existsSync('./internet.js')?'./internet.js':'../android-app/app/src/main/assets/internet.js');
const net=window.YankiInternet;
const wait=ms=>new Promise(r=>setTimeout(r,ms));
(async()=>{
 const code=net.code(),other=net.code(),a=[],b=[],bad=[];
 assert.equal(net.normalize(net.format(code)),code);assert.equal(net.normalize('4826'),'');
 const open=(s,list)=>net.connect(s,x=>list.push(x),()=>{});
 const alice=open(code,a),bob=open(code,b),eve=open(other,bad);
 await wait(80);alice.send('player_a');await wait(60);
 assert.deepEqual(b,['player_a']);assert.equal(bad.length,0);
 const [topic,frame]=frames[0];
 assert.ok(!frame.toString().includes('player_a'));assert.ok(!topic.includes(code));
 deliver(topic,frame);deliver(clients.find(c=>c.topic!==topic).topic,frame);await wait(60);
 assert.equal(b.length,1);assert.equal(bad.length,0);
 const tampered=Buffer.from(frame.toString(),'base64');tampered[3]^=2;
 deliver(topic,Buffer.from(tampered.toString('base64')));await wait(50);assert.equal(b.length,1);
 bob.close();alice.send('later');await wait(50);assert.equal(b.length,1);
 alice.close();eve.close();
 const group=net.code(),received=[],pipes=[];
 const make=(cb)=>net.connect(group,cb,()=>{},{
   started(){},send(frame){for(const pipe of pipes){pipe.ingest(frame);pipe.ingest(frame)}}
 });
 pipes.push(make(()=>{}),make(body=>received.push(body)));
 await wait(100);
 pipes[0].send('both');await wait(60);assert.deepEqual(received,['both']);
 for(const c of clients){c.connected=false;c.emit('close')}
 pipes[0].send('local only');await wait(60);
 assert.deepEqual(received,['both','local only']);
 const back=pipes.pop();
 for(const c of clients.slice(-2)){c.connected=true;c.emit('connect')}
 pipes[0].send('internet only');await wait(60);
 assert.deepEqual(received,['both','local only','internet only']);
 back.close();pipes[0].close();
 console.log('PASS: hybrid deduplication, internet outage, local outage');console.log('PASS: encrypted room, different invite, tamper, replay, close');
})().catch(e=>{console.error(e);process.exitCode=1})
