// A fleck of soot or burning stuff in the fire. Shell.compute moves them and Bits.shader draws them
struct Bit
{
    float3 at; float heat;     // m, K
    float3 place; float wide;  // where it would be without the shell, and how wide it is (m)
    float3 was; float life;    // where it was half a frame ago, and how many seconds it still has. 0 is an empty place
    float3 older; float shown; // and a whole frame ago, and how much it shows, from 0 to 1
};