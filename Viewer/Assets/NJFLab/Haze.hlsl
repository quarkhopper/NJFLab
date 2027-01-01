// Air that's a bit hazy, and lights up around up to eight parts of a fire. That sum has an exact answer
float4 _FiresAt[8], _FiresStrong[8];

// What the air between the eye and this far away sends back
float3 HazeUpTo(float3 eye, float3 way, float far, float sees)
{
    float3 sum = 0;
    for (int n = 0; n < 8; n++)
    {
        if (_FiresStrong[n].r <= 0) continue;
        float3 from = eye - _FiresAt[n].xyz;
        float along = dot(way, from);
        // The fire isn't really a point, so it doesn't get brighter within its own size
        float aside = 1 / sqrt(max(dot(from, from) - along * along, 0) + _FiresAt[n].w * _FiresAt[n].w);
        sum += _FiresStrong[n].rgb * aside * (atan((far + along) * aside) - atan(along * aside));
    }
    // You can see as far as where 2% of the light is left (3.9), and it's spread to all sides
    return sum * 3.9 / sees / (4 * 3.14159265);
}
