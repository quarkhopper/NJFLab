// Grit: small variations with contrast in fire, smoke, dust and fog. They're made up, and only change the picture. They belong to the
// air itself and not to the screen, so the wind carries, turns and stretches them.

// The same bit of air in both trails of Shell.cs, and how much it got squeezed since each started
struct Place { float3 first, second; float2 squeezed; };

Place PlaceOf(float3 uv, float3 moved)
{
    uv += moved / _Size.xyz;
    float4 a = _Trail.SampleLevel(sampler_linear_clamp, uv, 0), b = _Trail2.SampleLevel(sampler_linear_clamp, uv, 0);
    float3 here = _GritLow.xyz + uv * _Size.xyz;
    Place place;
    place.first = here + a.xyz + 31.7 * _GritNow.z; // each trail starts with other grit
    place.second = here + b.xyz + 47.3 * _GritNow.w;
    place.squeezed = max(float2(a.w, b.w), 1);
    return place;
}

// Random numbers around 0, that are smooth over this many meters. What's finer than what can be drawn fades to 0, or it would flicker
float Dice(float3 at, float meters, float fine)
{
    const float Wide = 64;
    at = at / meters - 0.5;
    float blur = max(log2(max(fine / meters, 1e-3)) + 1, 0);
    float3 whole = floor(at), part = at - whole;
    part = lerp(part * part * (3 - 2 * part), part, saturate(blur));
    return _Dice.SampleLevel(sampler_trilinear_repeat, (whole + part + 0.5) / Wide, blur).r;
}

// Turned, so the rows of the numbers don't line up between sizes
static const float3x3 Turn = float3x3(0.36, 0.48, -0.8, -0.8, 0.6, 0, 0.48, 0.64, 0.6);

float Rough(float3 at, float size, float fine)
{
    float sum = 0, strong = 1;
    for (int n = 0; n < 3; n++)
    {
        at = mul(Turn, at);
        sum += strong * Dice(at, size, fine);
        size /= 2.3;
        strong *= 0.8;
    }
    return sum;
}

// How much more or less there is here, times the strength. For fire (0), smoke (1), dust (2) or fog (3)
float Grit(Place place, int kind, float fine)
{
    float size = _GritSize[kind], patches = _GritPatches[kind];
    // Grains that are pulled out far look like hair, so those fade
    float2 holds = 1 - smoothstep(1.15, 1.8, place.squeezed), show = _GritNow.xy * holds;
    if (dot(show, 1) < 1e-3) return 0;
    float2 rough = float2(Rough(place.first, size, fine * place.squeezed.x), Rough(place.second, size, fine * place.squeezed.y));
    float strong = _GritStrong[kind] * length(show) / length(_GritNow.xy);
    if (patches > 0) // some places get more grit, and others stay smooth
    {
        float2 wide = float2(Dice(place.first, size * 7, fine), Dice(place.second, size * 7, fine));
        strong *= exp(1.5 * patches * (dot(show, wide) / length(show) - 0.3 * patches));
    }
    return 1.5 * tanh(strong * dot(show, rough) / length(show) / 1.5); // never so strong that clumps look cut out. And as strong while one trail turns in to the other
}

// How much more there is in a clump, and how much more light it gives back than the gaps between them, that are in its shade
float Clumps(float grit) { return exp(grit); }
float Sheen(float grit) { return 1 + 0.5 * tanh(0.8 * grit); }
