// Grit: small variations with contrast in fire, smoke, dust and fog. They're made up, and only change the picture. They belong to the
// air itself and not to the screen, so the wind carries, turns and stretches them.

// Where this bit of air is in the grit of each trail of Shell.cs, how much it got squeezed since that one started, and how much it shows
struct Place { float3 at[4]; float4 squeezed, show; };

Place PlaceOf(float3 uv, float3 moved)
{
    uv += moved / _Size.xyz;
    float3 here = _GritLow.xyz + uv * _Size.xyz;
    float4 trail[4] = { _Trail0.SampleLevel(sampler_linear_clamp, uv, 0), _Trail1.SampleLevel(sampler_linear_clamp, uv, 0),
        _Trail2.SampleLevel(sampler_linear_clamp, uv, 0), _Trail3.SampleLevel(sampler_linear_clamp, uv, 0) };
    Place place;
    for (int n = 0; n < 4; n++) place.at[n] = here + trail[n].xyz + 31.7 * _GritNumbers[n] + 17.3 * n; // each starts with other grit
    place.squeezed = max(float4(trail[0].w, trail[1].w, trail[2].w, trail[3].w), 1);
    // Grains that are pulled out far look like hair, so those fade. Where the slow ones do, the quick ones take over
    float4 show = _GritNow * (1 - smoothstep(1.15, 1.8, place.squeezed));
    float slow = dot(show.xy, show.xy) / dot(_GritNow.xy, _GritNow.xy);
    show.xy /= length(_GritNow.xy);
    show.zw *= sqrt(1 - slow) / length(_GritNow.zw);
    place.show = show;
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
    float size = _GritSize[kind], patches = _GritPatches[kind], rough = 0, wide = 0;
    for (int n = 0; n < 4; n++)
    {
        if (place.show[n] < 0.01) continue;
        rough += place.show[n] * Rough(place.at[n], size, fine * place.squeezed[n]);
        if (patches > 0) wide += place.show[n] * Dice(place.at[n], size * 7, fine);
    }
    float strong = _GritStrong[kind];
    if (patches > 0) strong *= exp(1.5 * patches * (wide - 0.3 * patches)); // some places get more grit, and others stay smooth
    return 1.5 * tanh(strong * rough / 1.5); // never so strong that clumps look cut out
}

// How much more there is in a clump, and how much more light it gives back than the gaps between them, that are in its shade
float Clumps(float grit) { return exp(grit); }
float Sheen(float grit) { return 1 + 0.5 * tanh(0.8 * grit); }
