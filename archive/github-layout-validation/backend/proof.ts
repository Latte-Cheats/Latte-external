export function bytes(base64:string):Uint8Array{return Uint8Array.from(atob(base64),c=>c.charCodeAt(0));}
export async function verifyProof(publicKey:string,signature:string,nonce:string,action:string,device:string,key:string,lease:string|null):Promise<boolean>{
 try{
  const rsa=await crypto.subtle.importKey('spki',bytes(publicKey),{name:'RSASSA-PKCS1-v1_5',hash:'SHA-256'},false,['verify']);
  if((rsa.algorithm as RsaHashedKeyAlgorithm).modulusLength<2048)return false;
  return await crypto.subtle.verify('RSASSA-PKCS1-v1_5',rsa,bytes(signature),new TextEncoder().encode([nonce,action,device,key,lease??''].join('\n')));
 }catch{return false;}
}
