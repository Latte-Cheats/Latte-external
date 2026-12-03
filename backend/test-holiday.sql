begin;
do $$
declare u uuid:=gen_random_uuid(); s uuid:=gen_random_uuid(); d text:=repeat('c',64); pk text:=repeat('H',400); n uuid; j jsonb; ending timestamptz; original timestamptz; action text;
begin
 insert into auth.users(id,email,email_confirmed_at) values(u,'holiday-test-'||u||'@example.invalid',now());
 insert into auth.sessions(id,user_id,created_at,updated_at) values(s,u,now(),now());
 select ends_at into ending from public.latte_promotions where id='christmas-2026';
 if ending<>'2027-01-01 00:00 Australia/Sydney'::timestamptz then raise exception 'Wrong Sydney campaign end';end if;
 n:=(public.latte_challenge(u,s,'claim',d,pk)->>'nonce')::uuid;
 j:=public.latte_secure_action(u,s,'claim',d,'',null,pk,n);
 if j->>'entitlement'<>'holiday' or (j->>'expires_at')::timestamptz<>ending then raise exception 'Claim failed %',j;end if;
 select expires_at into original from public.latte_promo_claims where user_id=u;
 n:=(public.latte_challenge(u,s,'claim',d,pk)->>'nonce')::uuid;
 j:=public.latte_secure_action(u,s,'claim',d,'',null,pk,n);
 if (select expires_at from public.latte_promo_claims where user_id=u)<>original then raise exception 'Reclaim extended campaign';end if;
 update public.latte_promo_claims set expires_at=now()-interval '1 second' where user_id=u;
 foreach action in array array['status','start','download','heartbeat'] loop
  n:=(public.latte_challenge(u,s,action,d,pk)->>'nonce')::uuid;
  j:=public.latte_secure_action(u,s,action,d,'',null,pk,n);
  if j->>'licensed'<>'false' or j->>'cleanup_required'<>'true' then raise exception 'Expired access accepted % %',action,j;end if;
 end loop;
 insert into public.latte_licenses(key_hash,user_id) values(encode(extensions.digest(u::text,'sha256'),'hex'),u);
 j:=public.latte_entitlement(u);
 if j->>'entitlement'<>'paid' or j->>'cleanup_required'<>'false' then raise exception 'Paid license not protected %',j;end if;
 update public.latte_licenses set revoked=true where user_id=u;
 j:=public.latte_entitlement(u);if j->>'licensed'<>'false' then raise exception 'Revoked license accepted';end if;
 update public.latte_promotions set enabled=false where id='christmas-2026';
 j:=public.latte_action(u,'claim',d);if j->>'error' is null then raise exception 'Disabled offer claim accepted';end if;
 if has_table_privilege('authenticated','public.latte_promo_claims','insert') or has_function_privilege('authenticated','public.latte_entitlement(uuid)','execute') then raise exception 'Client can modify entitlement';end if;
end $$;
select 'PASS fixed Sydney deadline, claim/reclaim, expiry blocks status/start/download/heartbeat, paid override, revocation, closed campaign, client privilege restrictions' result;
rollback;
