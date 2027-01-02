// How soot takes away light and glows. Fire.shader and Smoke.compute both need it.
// Red, green and blue light, in micrometers
static const float3 Waves = float3(0.61, 0.55, 0.465);

// The glow of something black (Planck), compared to red at the temperature that fills the picture
float3 GlowOf(float t, float whiteHot)
{
    const float C = 14388; // micrometer K
    float3 glow = (exp(C / (Waves.r * whiteHot)) - 1) / (exp(min(C / (Waves * max(t, 300)), 80)) - 1);
    return glow * pow(Waves.r / Waves, 5);
}

// The part of the light that soot (g/m3) takes away over this many meters. It takes up 5 / wavelength, times the part of the room it fills (1.8 million g fill 1 m3)
float3 ShadeOf(float soot, float meters) { return 1 - exp(-5e6 / Waves * soot / 1.8e6 * meters); }

// The part of the light that fog (g/m3) turns aside over this many meters. Its drops are about a hundredth of a millimeter wide. They
// don't take light away, so fog is white
float VeilOf(float fog, float meters) { return 1 - exp(-0.3 * fog * meters); }

// The part of the light that dust (g/m3, grains of 0.02 mm) stops over this many meters. Each grain gives most of it back, and dry soil
// only looks darker because light goes from grain to grain there, and loses a bit each time
static const float3 Grain = float3(0.85, 0.75, 0.6);
float DustOf(float dust, float meters) { return 1 - exp(-0.028 * dust * meters); }
