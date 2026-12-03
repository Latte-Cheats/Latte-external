begin;
create schema if not exists latte_private;
revoke all on schema latte_private from public,anon,authenticated;
grant usage on schema latte_private to service_role;
create or replace function latte_private.session_alive(u uuid,s uuid) returns boolean
language sql stable security definer set search_path='' as $$
 select exists(select 1 from auth.sessions where user_id=u and id=s and (not_after is null or not_after>now()));
$$;
revoke all on function latte_private.session_alive(uuid,uuid) from public,anon,authenticated;
grant execute on function latte_private.session_alive(uuid,uuid) to service_role;
create table public.latte_device_keys(user_id uuid primary key references auth.users(id) on delete cascade,public_key text not null);
create table public.latte_challenges(id uuid primary key default gen_random_uuid(),user_id uuid not null references auth.users(id) on delete cascade,session_id uuid not null,action text not null,device text not null,public_key text not null,expires_at timestamptz not null default now()+interval '2 minutes');
create index latte_challenge_user on public.latte_challenges(user_id);
alter table public.latte_device_keys enable row level security;
alter table public.latte_challenges enable row level security;
revoke all on public.latte_device_keys,public.latte_challenges from public,anon,authenticated;
grant all on public.latte_device_keys,public.latte_challenges to service_role;
create or replace function public.latte_challenge(p_user uuid,p_session uuid,p_action text,p_device text,p_public_key text) returns jsonb
language plpgsql security invoker set search_path='' as $$
declare nonce uuid;
begin
 if not latte_private.session_alive(p_user,p_session) then return jsonb_build_object('error','Sign in again'); end if;
 if p_action not in ('status','redeem','device','download','start','heartbeat','stop') or p_device!~'^[a-f0-9]{64}$' or length(p_public_key)>1000 then return jsonb_build_object('error','Invalid request'); end if;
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
  if p_action='status' then return jsonb_build_object('licensed',exists(select 1 from public.latte_licenses where user_id=p_user and not revoked and (expires_at is null or expires_at>now())),'device_matches',false,'next_change',a.device_changed+interval '7 days'); end if;
  if p_action<>'device' then return jsonb_build_object('error','This computer does not hold your registered device key'); end if;
  if a.device_changed>now()-interval '7 days' then return jsonb_build_object('error','Device changes are limited to once every seven days'); end if;
  if a.lease_until>now() then return jsonb_build_object('error','Close the active Latte session before changing devices'); end if;
  switching:=true;
 elsif registered is null and a.device is not null and a.device<>p_device and p_action<>'device' then
  if p_action='status' then return jsonb_build_object('licensed',exists(select 1 from public.latte_licenses where user_id=p_user and not revoked and (expires_at is null or expires_at>now())),'device_matches',false,'next_change',a.device_changed+interval '7 days'); end if;
  return jsonb_build_object('error','Use your remembered computer or change the registered device');
 end if;
 result:=public.latte_action(p_user,p_action,p_device,p_key,p_lease);
 if result?'error' or result->>'licensed'='false' then return result; end if;
 if switching then update public.latte_accounts set device_changed=now(),lease=null,lease_until=null where user_id=p_user; end if;
 insert into public.latte_device_keys(user_id,public_key) values(p_user,p_public_key) on conflict(user_id) do update set public_key=excluded.public_key;
 return result;
end $$;
revoke all on function public.latte_secure_action(uuid,uuid,text,text,text,uuid,text,uuid) from public,anon,authenticated;
grant execute on function public.latte_secure_action(uuid,uuid,text,text,text,uuid,text,uuid) to service_role;
commit;
