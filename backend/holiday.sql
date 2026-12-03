begin;
create table if not exists public.latte_promotions(id text primary key,starts_at timestamptz not null,ends_at timestamptz not null,enabled boolean not null default true,check(ends_at>starts_at));
create table if not exists public.latte_promo_claims(user_id uuid references auth.users(id) on delete cascade,campaign_id text references public.latte_promotions(id),claimed_at timestamptz not null default now(),expires_at timestamptz not null,device_key_hash text,primary key(user_id,campaign_id),unique(campaign_id,device_key_hash));
alter table public.latte_promotions enable row level security;
alter table public.latte_promo_claims enable row level security;
revoke all on public.latte_promotions,public.latte_promo_claims from public,anon,authenticated;
grant all on public.latte_promotions,public.latte_promo_claims to service_role;
insert into public.latte_promotions(id,starts_at,ends_at) values('christmas-2026','2026-11-01 00:00:00 Australia/Sydney','2027-01-01 00:00:00 Australia/Sydney') on conflict do nothing;
create or replace function public.latte_entitlement(p_user uuid) returns jsonb language plpgsql stable security invoker set search_path='' as $$
declare paid public.latte_licenses; promo public.latte_promotions; claim public.latte_promo_claims; data jsonb;
begin
 select * into promo from public.latte_promotions where enabled and starts_at<=now() and ends_at>now() order by starts_at desc limit 1;
 select * into paid from public.latte_licenses where user_id=p_user and not revoked and (expires_at is null or expires_at>now());
 data:=jsonb_build_object('server_now',now(),'promo_available',promo.id is not null,'promo_end',promo.ends_at,'cleanup_required',false);
 if exists(select 1 from public.latte_licenses where user_id=p_user and revoked) then return data||jsonb_build_object('licensed',false,'entitlement','revoked','promo_available',false); end if;
 if paid.user_id is not null then return data||jsonb_build_object('licensed',true,'entitlement','paid','expires_at',paid.expires_at); end if;
 select * into claim from public.latte_promo_claims where user_id=p_user order by expires_at desc limit 1;
 if claim.user_id is not null then
  if claim.expires_at>now() and exists(select 1 from public.latte_promotions where id=claim.campaign_id and enabled and starts_at<=now() and ends_at>now()) then
   return data||jsonb_build_object('licensed',true,'entitlement','holiday','expires_at',claim.expires_at);
  end if;
  return data||jsonb_build_object('licensed',false,'entitlement','holiday_expired','expires_at',claim.expires_at,'cleanup_required',true);
 end if;
 return data||jsonb_build_object('licensed',false,'entitlement','none');
end $$;
revoke all on function public.latte_entitlement(uuid) from public,anon,authenticated;
grant execute on function public.latte_entitlement(uuid) to service_role;

create or replace function public.latte_action(p_user uuid,p_action text,p_device text,p_key text default '',p_lease uuid default null)
returns jsonb language plpgsql security invoker set search_path='' as $$
declare a public.latte_accounts; l public.latte_licenses; r public.latte_releases; ent jsonb; campaign public.latte_promotions;
begin
 if p_user is null or length(p_device)<>64 then return jsonb_build_object('error','Invalid device'); end if;
 insert into public.latte_accounts(user_id) values(p_user) on conflict do nothing;
 select * into a from public.latte_accounts where user_id=p_user for update;
 if p_action='redeem' then
  if a.attempt_at>now()-interval '1 minute' then return jsonb_build_object('error','Wait one minute before trying another key'); end if;
  update public.latte_accounts set attempt_at=now() where user_id=p_user;
  select * into l from public.latte_licenses where key_hash=encode(extensions.digest(upper(trim(p_key)),'sha256'),'hex') for update;
  if not found or l.revoked or l.expires_at<=now() or (l.user_id is not null and l.user_id<>p_user) then
   return jsonb_build_object('error','License key is invalid or unavailable'); end if;
  if exists(select 1 from public.latte_licenses where user_id=p_user and key_hash<>l.key_hash) then
   return jsonb_build_object('error','Account already has a license'); end if;
  update public.latte_licenses set user_id=p_user where key_hash=l.key_hash;
 end if;
 if p_action='claim' then
  select * into campaign from public.latte_promotions where enabled and starts_at<=now() and ends_at>now() order by starts_at desc limit 1;
  if not found then return jsonb_build_object('error','The Christmas promotion is not available'); end if;
  insert into public.latte_promo_claims(user_id,campaign_id,expires_at) values(p_user,campaign.id,campaign.ends_at) on conflict(user_id,campaign_id) do nothing;
 end if;
 ent:=public.latte_entitlement(p_user);
 if ent->>'licensed'<>'true' then return ent; end if;
 if p_action='device' or a.device is null then
  if a.device is distinct from p_device and a.device_changed>now()-interval '7 days' then
   return jsonb_build_object('error','Device changes are limited to once every seven days','next_change',a.device_changed+interval '7 days'); end if;
  if a.device is distinct from p_device then
   update public.latte_accounts set device=p_device,device_changed=now(),lease=null,lease_until=null where user_id=p_user;
  end if;
 end if;
 select * into a from public.latte_accounts where user_id=p_user;
 if p_action='status' or p_action='redeem' or p_action='device' or p_action='claim' then
  return ent||jsonb_build_object('licensed',true,'device_matches',a.device=p_device,'next_change',a.device_changed+interval '7 days'); end if;
 if a.device<>p_device then return jsonb_build_object('error','This computer is not the remembered device'); end if;
 if p_action='start' then
  if a.lease_until>now() then return jsonb_build_object('error','Latte is already running. Close it or wait two minutes after a disconnect'); end if;
  update public.latte_accounts set lease=gen_random_uuid(),lease_until=now()+interval '2 minutes',last_used=now() where user_id=p_user returning * into a;
 elsif p_action in ('heartbeat','stop') then
  if a.lease is distinct from p_lease or a.lease_until<=now() then return jsonb_build_object('error','Session expired'); end if;
  update public.latte_accounts set lease_until=case when p_action='stop' then now() else now()+interval '2 minutes' end,last_used=now() where user_id=p_user returning * into a;
 elsif p_action='download' then
  select * into r from public.latte_releases where active limit 1;
  if not found then return jsonb_build_object('error','The download has not been published yet'); end if;
  return ent||jsonb_build_object('object_path',r.object_path,'sha256',r.sha256,'version',r.version);
 else return jsonb_build_object('error','Unknown action'); end if;
 return ent||jsonb_build_object('licensed',true,'lease',a.lease,'expires',a.lease_until);
end $$;

create or replace function public.latte_challenge(p_user uuid,p_session uuid,p_action text,p_device text,p_public_key text) returns jsonb
language plpgsql security invoker set search_path='' as $$
declare nonce uuid;
begin
 if not latte_private.session_alive(p_user,p_session) then return jsonb_build_object('error','Sign in again'); end if;
 if p_action not in ('status','redeem','device','download','start','heartbeat','stop','claim') or p_device!~'^[a-f0-9]{64}$' or length(p_public_key)>1000 then return jsonb_build_object('error','Invalid request'); end if;
 insert into public.latte_accounts(user_id) values(p_user) on conflict do nothing;
 perform 1 from public.latte_accounts where user_id=p_user for update;
 delete from public.latte_challenges where expires_at<=now();
 if (select count(*) from public.latte_challenges where user_id=p_user)>=30 then return jsonb_build_object('error','Too many requests. Wait two minutes'); end if;
 insert into public.latte_challenges(user_id,session_id,action,device,public_key) values(p_user,p_session,p_action,p_device,p_public_key) returning id into nonce;
 return jsonb_build_object('nonce',nonce);
end $$;
revoke all on function public.latte_challenge(uuid,uuid,text,text,text) from public,anon,authenticated;
grant execute on function public.latte_challenge(uuid,uuid,text,text,text) to service_role;

create or replace function public.latte_secure_action(p_user uuid,p_session uuid,p_action text,p_device text,p_key text,p_lease uuid,p_public_key text,p_nonce uuid) returns jsonb
language plpgsql security invoker set search_path='' as $$
declare c public.latte_challenges; a public.latte_accounts; registered text; result jsonb; switching boolean:=false;
begin
 if not latte_private.session_alive(p_user,p_session) then return jsonb_build_object('error','Sign in again'); end if;
 select * into a from public.latte_accounts where user_id=p_user for update;
 if not found then return jsonb_build_object('error','Challenge required'); end if;
 delete from public.latte_challenges where id=p_nonce and user_id=p_user and session_id=p_session and action=p_action and device=p_device and public_key=p_public_key and expires_at>now() returning * into c;
 if not found then return jsonb_build_object('error','Challenge expired or already used'); end if;
 select public_key into registered from public.latte_device_keys where user_id=p_user;
 if registered is not null and registered<>p_public_key then
  if p_action='status' then return public.latte_entitlement(p_user)||jsonb_build_object('device_matches',false,'next_change',a.device_changed+interval '7 days'); end if;
  if p_action<>'device' then return jsonb_build_object('error','This computer does not hold your registered device key'); end if;
  if a.device_changed>now()-interval '7 days' then return jsonb_build_object('error','Device changes are limited to once every seven days'); end if;
  if a.lease_until>now() then return jsonb_build_object('error','Close the active Latte session before changing devices'); end if;
  switching:=true;
 elsif registered is null and a.device is not null and a.device<>p_device and p_action<>'device' then
  if p_action='status' then return public.latte_entitlement(p_user)||jsonb_build_object('device_matches',false,'next_change',a.device_changed+interval '7 days'); end if;
  return jsonb_build_object('error','Use your remembered computer or change the registered device');
 end if;
 result:=public.latte_action(p_user,p_action,p_device,p_key,p_lease);
 if result?'error' or result->>'licensed'='false' then return result; end if;
 if switching then update public.latte_accounts set device_changed=now(),lease=null,lease_until=null where user_id=p_user; end if;
 insert into public.latte_device_keys(user_id,public_key) values(p_user,p_public_key) on conflict(user_id) do update set public_key=excluded.public_key;
 if p_action='claim' then update public.latte_promo_claims set device_key_hash=encode(extensions.digest(p_public_key,'sha256'),'hex') where user_id=p_user and expires_at>now() and device_key_hash is null; end if;
 return result;
end $$;
revoke all on function public.latte_secure_action(uuid,uuid,text,text,text,uuid,text,uuid) from public,anon,authenticated;
grant execute on function public.latte_secure_action(uuid,uuid,text,text,text,uuid,text,uuid) to service_role;

commit;
