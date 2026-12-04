import {createClient} from 'npm:@supabase/supabase-js@2.57.4';
const repo='Latte-Cheats/Latte-external';
Deno.serve(async req=>{
 const reply=(data:unknown,status=200)=>Response.json(data,{status,headers:{'Cache-Control':'no-store'}});
 if(req.method!=='POST')return reply({error:'POST required'},405);
 try{
  const text=await req.text();if(text.length>2048)return reply({error:'Invalid request'},400);const body=JSON.parse(text);
  if(!['app','launcher'].includes(body.product))return reply({error:'Invalid product'},400);
  const token=Deno.env.get('GITHUB_RELEASE_TOKEN');if(!token)return reply({configured:false});
  if(body.product==='app'){
   const admin=createClient(Deno.env.get('SUPABASE_URL')!,Deno.env.get('SUPABASE_SERVICE_ROLE_KEY')!);
   const jwt=req.headers.get('Authorization')?.replace(/^Bearer /,'')??'';
   const {data:{user},error}=await admin.auth.getUser(jwt);if(error||!user?.email_confirmed_at)return reply({error:'Sign in to update Latte External'},401);
   const claim=JSON.parse(atob(jwt.split('.')[1].replace(/-/g,'+').replace(/_/g,'/')));
   if(!/^[a-f0-9]{64}$/.test(body.device??'')||typeof body.public_key!=='string'||body.public_key.length>1000)return reply({error:'Invalid device'},400);
   const {data:challenge,error:sessionError}=await admin.rpc('latte_challenge',{p_user:user.id,p_session:claim.session_id,p_action:'status',p_device:body.device,p_public_key:body.public_key});
   if(sessionError||!challenge?.nonce)return reply({error:'Sign in again'},401);
   await admin.from('latte_challenges').delete().eq('id',challenge.nonce).eq('user_id',user.id);
   const {data:ent,error:entError}=await admin.rpc('latte_entitlement',{p_user:user.id});if(entError)return reply({error:'Unable to verify update access'},503);if(ent?.licensed!==true)return reply({configured:true,version:body.current});
  }
  const headers={Authorization:`Bearer ${token}`,Accept:'application/vnd.github+json','X-GitHub-Api-Version':'2022-11-28','User-Agent':'Latte-Updates'};
  const latest=await fetch(`https://api.github.com/repos/${repo}/releases/latest`,{headers});
  if(latest.status===404)return reply({configured:true,version:body.current});if(!latest.ok){const issue=await latest.json().catch(()=>({}));return reply({error:'GitHub update check failed ('+latest.status+'): '+(issue.message??'Retry shortly')},502);}
  const release=await latest.json();if(release.draft||release.prerelease||!/^v?\d+\.\d+\.\d+(\.\d+)?$/.test(release.tag_name))return reply({error:'Invalid release version'},502);
  const name=body.product==='app'?'Latte.exe':'LatteLauncher.exe';const asset=release.assets.find((a:any)=>a.name===name&&a.state==='uploaded');
  if(!asset||!/^sha256:[a-f0-9]{64}$/i.test(asset.digest??''))return reply({error:'Release is incomplete or missing its SHA-256 digest'},502);
  const binary=await fetch(`https://api.github.com/repos/${repo}/releases/assets/${asset.id}`,{headers:{...headers,Accept:'application/octet-stream'},redirect:'manual'});
  const location=binary.headers.get('Location');await binary.body?.cancel();
  if(!location||new URL(location).protocol!=='https:'||new URL(location).hostname!=='release-assets.githubusercontent.com')return reply({error:'Private release download unavailable'},502);
  return reply({configured:true,version:release.tag_name.replace(/^v/,''),sha256:asset.digest.slice(7),url:location,size:asset.size,mandatory:/\[mandatory\]/i.test(release.body??'')});
 }catch{return reply({error:'Unable to check updates. Please retry.'},503);}
});
