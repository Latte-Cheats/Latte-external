import { createClient } from 'npm:@supabase/supabase-js@2.57.4';
const url = Deno.env.get('SUPABASE_URL')!;
const admin = createClient(url,Deno.env.get('SUPABASE_SERVICE_ROLE_KEY')!);
Deno.serve(async req => {
 const reply=(data:unknown,status=200)=>new Response(JSON.stringify(data),{status,headers:{'Content-Type':'application/json','Cache-Control':'no-store'}});
 if(req.method!=='POST')return reply({error:'POST required'},405);
 try {
  const jwt=req.headers.get('Authorization')?.replace(/^Bearer /,'');
  if(!jwt)return reply({error:'Sign in required'},401);
  const {data:{user},error}=await admin.auth.getUser(jwt);
  if(error||!user?.email_confirmed_at)return reply({error:'Verified account required'},401);
  if(Number(req.headers.get('Content-Length'))>4096)return reply({error:'Request too large'},413);
  const body=await req.text();if(body.length>4096)return reply({error:'Request too large'},413);
  const b=JSON.parse(body);
  if(!/^[a-f0-9]{64}$/.test(b.device??'')||!['status','redeem','device','download','start','heartbeat','stop'].includes(b.action))return reply({error:'Invalid request'},400);
  const {data,error:dbError}=await admin.rpc('latte_action',{p_user:user.id,p_action:b.action,p_device:b.device,p_key:String(b.key??'').slice(0,128),p_lease:b.lease??null});
  if(dbError)return reply({error:'Licensing service unavailable'},503);
  if(data.error)return reply(data,409);
  if(b.action==='download'&&data.object_path){
   const urls=[];
   for(const path of data.object_path.split('|')){
    const {data:signed,error:e}=await admin.storage.from('latte-releases').createSignedUrl(path,60);
    if(e)return reply({error:'Release unavailable'},503);
    urls.push(signed.signedUrl);
   }
   return reply({...data,urls});
  }
  return reply(data);
 }catch{return reply({error:'Invalid request'},400);}
});
