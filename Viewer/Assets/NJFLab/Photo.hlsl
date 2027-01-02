// The photo behind the explosion, as the camera of the film sees it. It fills the picture from edge to edge
TEXTURE2D(_Photo);
SAMPLER(sampler_Photo);
float4 _PhotoShape; // how wide the photo and the film are, compared to how high. And 1 if it shows

// The height of the picture is the same in the window and in the film, so a wider window shows nothing at its sides
float3 PhotoAt(float2 screen)
{
    float2 at = float2((screen.x - 0.5) * _ScaledScreenParams.x / _ScaledScreenParams.y / _PhotoShape.y, screen.y - 0.5);
    if (any(abs(at) > 0.5)) return 0.01;
    at *= _PhotoShape.y > _PhotoShape.x ? float2(1, _PhotoShape.x / _PhotoShape.y) : float2(_PhotoShape.y / _PhotoShape.x, 1);
    return SAMPLE_TEXTURE2D_LOD(_Photo, sampler_Photo, at + 0.5, 0).rgb;
}
