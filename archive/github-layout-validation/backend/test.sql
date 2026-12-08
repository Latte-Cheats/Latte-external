begin;
do $$
declare u uuid:=gen_random_uuid(); v uuid:=gen_random_uuid(); d text:=repeat('a',64); e text:=repeat('b',64); k text:=encode(extensions.gen_random_bytes(32),'hex'); j jsonb; lease uuid;
begin
 if has_table_privilege('anon','public.latte_licenses','select') or has_table_privilege('authenticated','public.latte_accounts','update') or has_function_privilege('authenticated','public.latte_action(uuid,text,text,text,uuid)','execute') then raise exception 'Client privileges exposed'; end if;
 insert into auth.users(id,email,email_confirmed_at) values(u,'latte-test-'||u||'@example.invalid',now()),(v,'latte-test-'||v||'@example.invalid',now());
 insert into public.latte_licenses(key_hash) values(encode(extensions.digest(upper(k),'sha256'),'hex'));
 j:=public.latte_action(u,'redeem',d,'wrong'); if j->>'error' is null then raise exception 'Invalid key accepted'; end if;
 j:=public.latte_action(u,'redeem',d,k);if j->>'error' not like 'Wait%' then raise exception 'Rate limit failed';end if;
 update public.latte_accounts set attempt_at=now()-interval '61 seconds' where user_id=u;
 j:=public.latte_action(u,'redeem',d,k);if j->>'licensed'<>'true' then raise exception 'Redemption failed: %',j;end if;
 j:=public.latte_action(v,'redeem',e,k);if j->>'error' is null then raise exception 'Key reused';end if;
 j:=public.latte_action(u,'device',e);if j->>'error' is null then raise exception 'Device cooldown failed';end if;
 j:=public.latte_action(u,'download',e);if j->>'error' is null then raise exception 'Wrong device downloaded';end if;
 j:=public.latte_action(u,'start',d);lease:=(j->>'lease')::uuid;
 j:=public.latte_action(u,'start',d);if j->>'error' is null then raise exception 'Concurrent session allowed';end if;
 j:=public.latte_action(u,'heartbeat',d,'',gen_random_uuid());if j->>'error' is null then raise exception 'Wrong lease accepted';end if;
 j:=public.latte_action(u,'heartbeat',d,'',lease);if j->>'licensed'<>'true' then raise exception 'Heartbeat failed';end if;
 update public.latte_licenses set revoked=true where user_id=u;
 j:=public.latte_action(u,'heartbeat',d,'',lease);if j->>'licensed'<>'false' then raise exception 'Revocation failed';end if;
 raise notice 'PASS: access grants, invalid key, minute limit, redemption, reuse, weekly device cooldown, wrong-device download, concurrent session, wrong lease, heartbeat and revocation';
end $$;
rollback;
