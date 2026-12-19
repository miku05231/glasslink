struct VSOut
{
    float4 pos : SV_POSITION;
    float2 uv : TEXCOORD0;
};

VSOut VSMain(uint id : SV_VertexID)
{
    VSOut o;
    float2 uv = float2((id << 1) & 2, id & 2);
    o.uv = uv;
    o.pos = float4(uv * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}

Texture2D<float> texY : register(t0);
Texture2D<float> texU : register(t1);
Texture2D<float> texV : register(t2);
SamplerState samp : register(s0);

float4 PSMain(VSOut i) : SV_Target
{
    float y = texY.Sample(samp, i.uv).r;
    float u = texU.Sample(samp, i.uv).r - 0.5;
    float v = texV.Sample(samp, i.uv).r - 0.5;
    y = (y - 16.0 / 255.0) * 1.16438356;
    float r = y + 1.79274107 * v;
    float g = y - 0.21324861 * u - 0.53290933 * v;
    float b = y + 2.11240179 * u;
    return float4(saturate(r), saturate(g), saturate(b), 1.0);
}
