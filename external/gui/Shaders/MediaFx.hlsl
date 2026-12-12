// Background image / video effects: black & white, theme-colour tint, brightness.
// Compiled to ps_2_0 (Shaders/MediaFx.ps) so WPF can also run it in software.
sampler2D input : register(s0);
float Mono       : register(c0);   // 0 = full colour, 1 = black & white
float4 TintColor : register(c1);   // theme colour
float Tint       : register(c2);   // 0..1 tint amount
float Bright     : register(c3);   // 1 = unchanged

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 c = tex2D(input, uv);
    float l = dot(c.rgb, float3(0.299, 0.587, 0.114));
    c.rgb = lerp(c.rgb, float3(l, l, l), Mono);
    float3 tinted = saturate(l * TintColor.rgb * 1.7);
    c.rgb = lerp(c.rgb, tinted * c.a, Tint);
    c.rgb = saturate(c.rgb * Bright);
    return c;
}
