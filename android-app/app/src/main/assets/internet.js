// Authenticated, ephemeral broadcasts. Only the invite holders have the room key.
// Like LAN play this is a trusted group: any member can act as a player.
window.YankiInternet=(()=>{
  const alphabet='ABCDEFGHJKLMNPQRSTUVWXYZ23456789';
  const random=n=>crypto.getRandomValues(new Uint8Array(n));
  const code=()=>Array.from(random(20),v=>alphabet[v&31]).join('');
  function normalize(s) {
    const value=s.toUpperCase().replace(/[\s-]/g,'');
    return value.length===20 && [...value].every(c=>alphabet.includes(c)) ? value : '';
  }
  const format=s=>s.match(/.{1,5}/g)?.join('-')||'';
  const hex=data=>Array.from(new Uint8Array(data),n=>n.toString(16).padStart(2,'0')).join('');
  function connect(invite,receive,status,local=null) {
    const enc=new TextEncoder(),dec=new TextDecoder();
    let stopped=false,ready=false,client,key,topic,epoch=0;
    let outgoing=Promise.resolve(),incoming=Promise.resolve(),queued=0;
    const seen=new Map();
    const notify=(flag,msg)=>{
      if(stopped)return;
      ready=flag;
      status(flag,msg);
    };
    // Both transports carry the exact same authenticated ciphertext.
    // A shared IV cache suppresses the second delivery, even after MQTT reconnects.
    function accept(data,route) {
      if(stopped || !key || data.length<30 || data.length>12000 || queued>=48)return;
      queued++;
      incoming=incoming.then(async()=>{
        if(stopped)return;
        const wire=Uint8Array.from(atob(data),c=>c.charCodeAt(0));
        const iv=wire.subarray(0,12),id=hex(iv);
        if(seen.has(id))return;
        const raw=await crypto.subtle.decrypt({name:'AES-GCM',iv},key,wire.subarray(12));
        const envelope=JSON.parse(dec.decode(raw));
        if(!Number.isSafeInteger(envelope.time)||Math.abs(Date.now()-envelope.time)>20000||
          stopped||typeof envelope.body!=='string')return;
        seen.set(id,Date.now());
        if(seen.size>2048)seen.delete(seen.keys().next().value);
        receive(envelope.body,route);
      }).catch(()=>{}).finally(()=>queued--);
    }
    async function start(){
      if(!normalize(invite))throw Error('invite');
      const base=await crypto.subtle.importKey('raw',enc.encode(normalize(invite)),'HKDF',false,['deriveBits']);
      const material=new Uint8Array(await crypto.subtle.deriveBits({name:'HKDF',hash:'SHA-256',
        salt:enc.encode('YANKI-online-v1'),info:enc.encode('room + transport')},base,384));
      topic='yanki/v1/'+hex(material.slice(32));
      key=await crypto.subtle.importKey('raw',material.slice(0,32),'AES-GCM',false,['encrypt','decrypt']);
      if(stopped)return;
      if(local)local.started();
      client=window.mqtt.connect('wss://broker.emqx.io:8084/mqtt',{
        clientId:'yk'+hex(random(10)),clean:true,protocolVersion:4,keepalive:12,
        connectTimeout:9000,reconnectPeriod:2400,resubscribe:false,queueQoSZero:false
      });
      client.on('connect',()=>{
        const generation=++epoch;
        client.subscribe(topic,{qos:0},(err,granted)=>{
          if(stopped||generation!==epoch)return;
          if(err||!granted?.length||granted[0].qos>2){
            notify(false,'Oda açılamadı · Yeniden bağlanılıyor');
            client.reconnect();return;
          }
          notify(true,'İnternet bağlı · Şifreli oda');
        });
      });
      client.on('close',()=>{epoch++;notify(false,'Bağlantı kesildi · Tekrar deneniyor')});
      client.on('error',()=>notify(false,'Sunucuya ulaşılamadı · Tekrar deneniyor'));
      client.on('message',(name,data,packet)=>{
        if(ready && !stopped && name===topic && !packet.retain && data.length<=12000)
          accept(dec.decode(data),'internet');
      });
    }
    start().catch(()=>notify(false,'Bağlantı açılamadı · Profilden tekrar dene'));
    return {
      ingest(line){
        if(local && topic && typeof line==='string' && line.startsWith(topic+'|'))
          accept(line.slice(topic.length+1),'local');
      },
      send(body){
        if(!key||stopped||(!local&&!ready)||typeof body!=='string'||body.length>6000)return;
        const generation=epoch,time=Date.now();
        outgoing=outgoing.then(async()=>{
          const iv=random(12);
          const bytes=enc.encode(JSON.stringify({time,body}));
          const encrypted=await crypto.subtle.encrypt({name:'AES-GCM',iv},key,bytes);
          if(stopped||Date.now()-time>450)return;
          const packet=new Uint8Array(encrypted.byteLength+12);
          packet.set(iv);packet.set(new Uint8Array(encrypted),12);
          const wire=btoa(String.fromCharCode(...packet));
          if(local)try{local.send(topic+'|'+wire)}catch{}
          if(ready && client?.connected && generation===epoch)
            client.publish(topic,wire,{qos:0,retain:false});
        }).catch(()=>{if(!stopped)client?.reconnect()});
      },
      close(){stopped=true;ready=false;epoch++;client?.end(true);seen.clear()}
    };
  }
  return {code,normalize,format,connect};
})();
