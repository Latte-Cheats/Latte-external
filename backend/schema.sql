-- Server-only licensing state. Clients have no direct table or RPC access.
create extension if not exists pgcrypto with schema extensions;
create table public.latte_accounts (
 user_id uuid primary key references auth.users(id) on delete cascade,
 device text, device_changed timestamptz, attempt_at timestamptz,
 lease uuid, lease_until timestamptz, last_used timestamptz);
create table public.latte_licenses (
 key_hash text primary key, user_id uuid unique references auth.users(id),
 expires_at timestamptz, revoked boolean not null default false);
create table public.latte_releases (
 version text primary key, object_path text not null, sha256 text not null check(length(sha256)=64),
 active boolean not null default false);
alter table public.latte_accounts enable row level security;
alter table public.latte_licenses enable row level security;
alter table public.latte_releases enable row level security;
revoke all on public.latte_accounts, public.latte_licenses, public.latte_releases from anon, authenticated;
grant all on public.latte_accounts, public.latte_licenses, public.latte_releases to service_role;
create or replace function public.latte_action(p_user uuid,p_action text,p_device text,p_key text default '',p_lease uuid default null)
returns jsonb language plpgsql security invoker set search_path='' as $$
declare a public.latte_accounts; l public.latte_licenses; r public.latte_releases;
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
 select * into l from public.latte_licenses where user_id=p_user;
 if not found or l.revoked or l.expires_at<=now() then return jsonb_build_object('licensed',false); end if;
 if p_action='device' or a.device is null then
  if a.device is distinct from p_device and a.device_changed>now()-interval '7 days' then
   return jsonb_build_object('error','Device changes are limited to once every seven days','next_change',a.device_changed+interval '7 days'); end if;
  if a.device is distinct from p_device then
   update public.latte_accounts set device=p_device,device_changed=now(),lease=null,lease_until=null where user_id=p_user;
  end if;
 end if;
 select * into a from public.latte_accounts where user_id=p_user;
 if p_action='status' or p_action='redeem' or p_action='device' then
  return jsonb_build_object('licensed',true,'device_matches',a.device=p_device,'next_change',a.device_changed+interval '7 days'); end if;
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
  return jsonb_build_object('object_path',r.object_path,'sha256',r.sha256,'version',r.version);
 else return jsonb_build_object('error','Unknown action'); end if;
 return jsonb_build_object('licensed',true,'lease',a.lease,'expires',a.lease_until);
end $$;
revoke all on function public.latte_action(uuid,text,text,text,uuid) from public,anon,authenticated;
grant execute on function public.latte_action(uuid,text,text,text,uuid) to service_role;
insert into storage.buckets(id,name,public) values('latte-releases','latte-releases',false) on conflict do nothing;
