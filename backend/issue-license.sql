-- Run only in the Supabase SQL editor as the project administrator.
-- Copy the returned plaintext key to the purchaser securely. It is not stored.
with generated as materialized (
 select upper(encode(extensions.gen_random_bytes(32),'hex')) as license_key
), inserted as (
 insert into public.latte_licenses(key_hash,expires_at)
 select encode(extensions.digest(license_key,'sha256'),'hex'),null from generated
 returning key_hash
)
select license_key from generated join inserted on inserted.key_hash=encode(extensions.digest(license_key,'sha256'),'hex');
