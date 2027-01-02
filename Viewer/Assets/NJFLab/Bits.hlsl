// A fleck of soot or burning stuff that the fire carries along. Shell.compute moves them and Bits.shader draws them
struct Bit
{
    float3 at; float heat;    // m, K
    float3 speed; float wide; // m/s, m
    float3 was; float life;   // where it was half a frame ago, and how many seconds it still has. 0 is an empty place
    float3 older; float not;  // and a whole frame ago
};