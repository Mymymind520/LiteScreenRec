// WIDTH, HEIGHT and COMPARE are specialized when a recording starts.
// Each thread converts a 2x2 block from BGRA (exposed as RGBA by DXGI)
// to limited-range BT.709 NV12. R16_UINT stores two bytes at a time.
Texture2D<float4> source : register(t0);
RWBuffer<uint> nv12 : register(u0);
RWBuffer<uint> previous : register(u1);
RWBuffer<uint> changed : register(u2);

float3 getPixel(uint2 p, uint2 size)
{
    if (size.x == WIDTH && size.y == HEIGHT)
        return source.Load(int3(p, 0)).rgb;

    // Keep the whole window visible after resizing it during recording.
    float factor = max(size.x / float(WIDTH), size.y / float(HEIGHT));
    float2 q = (float2(p) + 0.5 - float2(WIDTH, HEIGHT) * 0.5) * factor + float2(size) * 0.5;
    if (any(q < 0) || any(q >= float2(size))) return 0;
    return source.Load(int3(q, 0)).rgb;
}

uint pack(float3 rgb)
{
    uint3 u = (uint3)round(rgb * 255.0);
    return u.x | (u.y << 8) | (u.z << 16);
}

uint luma(float3 rgb)
{
    return (uint)round(16.0 + dot(rgb, float3(0.2126, 0.7152, 0.0722)) * 219.0);
}

[numthreads(16, 16, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    uint2 p = id.xy * 2;
    if (p.x >= WIDTH || p.y >= HEIGHT) return;
    uint2 size;
    source.GetDimensions(size.x, size.y);
    float3 a = getPixel(p, size);
    float3 b = getPixel(p + uint2(1,0), size);
    float3 c = getPixel(p + uint2(0,1), size);
    float3 d = getPixel(p + uint2(1,1), size);
    uint i = (p.y * WIDTH + p.x) / 2;
#if COMPARE
    uint j = (id.y * (WIDTH / 2) + id.x) * 4;
    uint4 now = uint4(pack(a),pack(b),pack(c),pack(d));
    uint4 old = uint4(previous[j],previous[j+1],previous[j+2],previous[j+3]);
    if (all(old == now)) return;
    previous[j] = now.x;
    previous[j+1] = now.y;
    previous[j+2] = now.z;
    previous[j+3] = now.w;
    InterlockedOr(changed[0], 1);
#endif
    nv12[i] = luma(a) | (luma(b) << 8);
    nv12[i + WIDTH/2] = luma(c) | (luma(d) << 8);
    float3 avg = (a+b+c+d)*0.25;
    uint u = (uint)round(128.0 + 224.0*dot(avg, float3(-0.114572, -0.385428, 0.5)));
    uint v = (uint)round(128.0 + 224.0*dot(avg, float3(0.5, -0.454153, -0.045847)));
    nv12[WIDTH*HEIGHT/2 + id.y*(WIDTH/2) + id.x] = u | (v << 8);
}
