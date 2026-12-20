// Supabase Edge Function. The Gemini API key never enters the APK.
// An independent, private operator credential is required on every request.
const cors={
  'Access-Control-Allow-Origin':'https://appassets.androidplatform.net',
  'Access-Control-Allow-Headers':'content-type, x-yanki-access',
  'Access-Control-Allow-Methods':'POST, OPTIONS',
  'Cache-Control':'no-store'
};
const answer=(data,status=200)=>Response.json(data,{status,headers:cors});
let busy=false,next=0;
async function valid(value,expected) {
  if(!expected || !/^[a-f0-9]{64}$/.test(expected))return false;
  const digest=input=>crypto.subtle.digest('SHA-256',new TextEncoder().encode(input));
  const [a,b]=await Promise.all([digest(value),digest(expected)]);
  const x=new Uint8Array(a),y=new Uint8Array(b);
  let diff=0;
  for(let i=0;i<32;i++)diff|=x[i]^y[i];
  return diff===0;
}
export async function coach(req) {
  if(req.method==='OPTIONS')return new Response(null,{status:204,headers:cors});
  if(req.method!=='POST')return answer({error:'method'},405);
  const key=Deno.env.get('YANKI_GEMINI_API_KEY');
  const access=Deno.env.get('YANKI_ACCESS_CODE');
  const value=req.headers.get('x-yanki-access')||'';
  if(!/^[a-f0-9]{64}$/.test(value))return answer({error:'auth'},401);
  if(!access)return answer({error:'setup'},503);
  if(!await valid(value,access))return answer({error:'auth'},401);
  if(!key)return answer({error:'setup'},503);
  if(busy || Date.now()<next)return answer({error:'wait'},429);
  if(Number(req.headers.get('content-length'))>512)return answer({error:'size'},413);
  const raw=await req.text();
  if(raw.length>512)return answer({error:'size'},413);
  let p;
  try {p=JSON.parse(raw)}catch{return answer({error:'data'},400)}
  const caps={fps:240,analysis:5000,stalls:99999,seconds:3600,motion:99999};
  if(!p||Object.keys(p).length!==6 || !['eco','balanced','high'].includes(p.quality) ||
    !Object.entries(caps).every(([k,max])=>Number.isInteger(p[k])&&p[k]>=0&&p[k]<=max))
    return answer({error:'data'},400);
  if(busy||Date.now()<next)return answer({error:'wait'},429);
  busy=true;next=Date.now()+30000;
  try{
    const prompt='YANKI Android kamera oyununda sadece cihaz performansını değerlendir. '+
      'Türkçe en fazla iki kısa cümleyle Ekonomik, Dengeli veya Yüksek görüntü profilinden birini öner ve nedenini söyle. '+
      'analysis ortalama algılama süresi (ms), stalls 70 ms üstü karelerin sayısı, motion ani hareket sayısı, seconds ölçüm süresi. Sıfır analysis ölçüm yok demektir. '+
      JSON.stringify(p);
    const response=await fetch('https://generativelanguage.googleapis.com/v1beta/models/gemini-3.1-flash-lite:generateContent',{
      method:'POST',redirect:'error',signal:AbortSignal.timeout(9500),
      headers:{'x-goog-api-key':key,'content-type':'application/json'},
      body:JSON.stringify({contents:[{parts:[{text:prompt}]}],generationConfig:{maxOutputTokens:512}})
    });
    if(!response.ok)return answer({error:'model'},502);
    const data=await response.json();
    const text=data.candidates?.[0]?.content?.parts?.filter(x=>!x.thought).map(x=>x.text||'').join('').trim();
    return text?answer({tip:text.slice(0,350)}):answer({error:'empty'},502);
  }catch{return answer({error:'timeout'},504)}
  finally{busy=false}
}

