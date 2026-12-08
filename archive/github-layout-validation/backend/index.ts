import { createClient } from 'npm:@supabase/supabase-js@2.57.4';
import {verifyProof,bytes} from './proof.ts';
const admin=createClient(Deno.env.get('SUPABASE_URL')!,Deno.env.get('SUPABASE_SERVICE_ROLE_KEY')!);
const actions=['status','redeem','device','download','start','heartbeat','stop','claim'];
const uuid=/^[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$/i;
Deno.serve(async req=>{
 const reply=(data:unknown,status=200)=>Response.json(data,{status,headers:{'Cache-Control':'no-store'}});
 if(req.method!=='POST')return reply({error:'POST required'},405);
 try{
  const jwt=req.headers.get('Authorization')?.replace(/^Bearer /,'');if(!jwt)return reply({error:'Sign in required'},401);
  const {data:{user},error}=await admin.auth.getUser(jwt);if(error||!user?.email_confirmed_at)return reply({error:'Verified account required'},401);
  const claims=JSON.parse(new TextDecoder().decode(bytes(jwt.split('.')[1].replace(/-/g,'+').replace(/_/g,'/'))));
  if(!uuid.test(claims.session_id??''))return reply({error:'Sign in again'},401);
  const reader=req.body?.getReader();if(!reader)return reply({error:'Request body required'},400);
  const chunks:Uint8Array[]=[];let size=0;
  while(true){const {done,value}=await reader.read();if(done)break;size+=value.length;if(size>8192){await reader.cancel();return reply({error:'Request too large'},413);}chunks.push(value);}
  const all=new Uint8Array(size);let at=0;for(const chunk of chunks){all.set(chunk,at);at+=chunk.length;}
  const b=JSON.parse(new TextDecoder().decode(all));
  if(b.version!==3)return reply({error:'Update Latte Launcher to continue'},426);
  if(typeof b.device!=='string'||!/^[a-f0-9]{64}$/.test(b.device)||typeof b.public_key!=='string'||b.public_key.length>1000||b.public_key.length<300)return reply({error:'Invalid device proof'},400);
  const action=b.action==='challenge'?b.for_action:b.action;if(!actions.includes(action))return reply({error:'Invalid action'},400);
  if(b.action==='challenge'){
   const {data,error}=await admin.rpc('latte_challenge',{p_user:user.id,p_session:claims.session_id,p_action:action,p_device:b.device,p_public_key:b.public_key});
   if(error)return reply({error:'Licensing service unavailable'},503);return reply(data,data.error?409:200);
  }
  const key=b.key??'',lease=b.lease??null;
  if(typeof key!=='string'||key.length>128||(lease!==null&&(typeof lease!=='string'||!uuid.test(lease)))||typeof b.nonce!=='string'||!uuid.test(b.nonce)||typeof b.signature!=='string'||b.signature.length>800)return reply({error:'Invalid request'},400);
  if(!await verifyProof(b.public_key,b.signature,b.nonce,action,b.device,key,lease))return reply({error:'Device signature rejected'},403);
  const {data,error:dbError}=await admin.rpc('latte_secure_action',{p_user:user.id,p_session:claims.session_id,p_action:action,p_device:b.device,p_key:key,p_lease:lease,p_public_key:b.public_key,p_nonce:b.nonce});
  if(dbError)return reply({error:'Licensing service unavailable'},503);if(data.error)return reply(data,409);
  if(action==='download'&&data.object_path){
   const urls=[];for(const path of data.object_path.split('|')){const {data:signed,error}=await admin.storage.from('latte-releases').createSignedUrl(path,60);if(error)return reply({error:'Release unavailable'},503);urls.push(signed.signedUrl);}return reply({...data,urls});
  }
  return reply(data);
 }catch{return reply({error:'Invalid request'},400);}
});
