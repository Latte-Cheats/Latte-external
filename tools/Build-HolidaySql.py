from pathlib import Path
p=Path(__file__).resolve().parents[1]
schema=(p/'backend/schema.sql').read_text(encoding='utf-8-sig')
base=schema[schema.index('create or replace function public.latte_action'):schema.index('revoke all on function public.latte_action')]
base=base.replace('r public.latte_releases;','r public.latte_releases; ent jsonb; campaign public.latte_promotions;')
start=base.index(' select * into l from public.latte_licenses where user_id=p_user;')
end=base.index(" if p_action='device'",start)
base=base[:start]+''' if p_action='claim' then
  select * into campaign from public.latte_promotions where enabled and starts_at<=now() and ends_at>now() order by starts_at desc limit 1;
  if not found then return jsonb_build_object('error','The Christmas promotion is not available'); end if;
  insert into public.latte_promo_claims(user_id,campaign_id,expires_at) values(p_user,campaign.id,campaign.ends_at) on conflict(user_id,campaign_id) do nothing;
 end if;
 ent:=public.latte_entitlement(p_user);
 if ent->>'licensed'<>'true' then return ent; end if;
''' +base[end:]
base=base.replace("p_action='status' or p_action='redeem' or p_action='device'","p_action='status' or p_action='redeem' or p_action='device' or p_action='claim'")
base=base.replace("return jsonb_build_object('licensed',true,'device_matches'","return ent||jsonb_build_object('licensed',true,'device_matches'")
base=base.replace("return jsonb_build_object('object_path'","return ent||jsonb_build_object('object_path'")
base=base.replace("return jsonb_build_object('licensed',true,'lease'","return ent||jsonb_build_object('licensed',true,'lease'")
proof=(p/'backend/device-proof.sql').read_text(encoding='utf-8-sig')
challenge=proof[proof.index('create or replace function public.latte_challenge'):proof.index('create or replace function public.latte_secure_action')].replace("'heartbeat','stop'","'heartbeat','stop','claim'")
secure=proof[proof.index('create or replace function public.latte_secure_action'):proof.rindex('commit;')]
secure=secure.replace("return jsonb_build_object('licensed',exists(select 1 from public.latte_licenses where user_id=p_user and not revoked and (expires_at is null or expires_at>now())),'device_matches',false,'next_change',a.device_changed+interval '7 days');","return public.latte_entitlement(p_user)||jsonb_build_object('device_matches',false,'next_change',a.device_changed+interval '7 days');")
secure=secure.replace(' return result;\nend $$;'," if p_action='claim' then update public.latte_promo_claims set device_key_hash=encode(extensions.digest(p_public_key,'sha256'),'hex') where user_id=p_user and expires_at>now() and device_key_hash is null; end if;\n return result;\nend $$;")
head='''begin;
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
'''
(p/'backend/holiday.sql').write_text(head+'\n'+base+'\n'+challenge+'\n'+secure+'\ncommit;\n',encoding='utf-8')
