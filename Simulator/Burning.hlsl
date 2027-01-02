// ================================================================ walls that get hot, burn and give off dust
// Burning.cs says what's going on, and runs these, with the values of Pieces.hlsl.

struct Burns { float Carries, Holds, First, Boils, Takes, Fuels, Smokes, Chars; }; // W/mK, J/m3K, m, K above cold, J for each kg of gas, kg of our fuel for each kg of gas, the part that's smoke, and how well char insulates (m2K/W for each kg/m2 of gas that's gone)
// Front is the side that Normal points to. Four layers, each 4 times thicker than the one before, in K above cold. Gone: gas that came off (kg/m2).
// Edge is all around it, where it broke off, and Bare how much of that is open to the air (m2)
// Took: heat from the wind (J), and that again as the air counts it when sound is slowed down. Fuel and smoke (kg) that it gave. Dust (kg) is still on it
struct Warm { float4 Front, Back, Edge; float2 Skin, Gone, Took; float Gas, Smoke, Fine, Coarse, SkinE, GoneE, Bare, Unused; float4 Near; }; // Near: heat of the thin flame that's still on its way to the front, the back and the edge (J/m2), and gas that burned in it (kg)

StructuredBuffer<uint> Lit : register(t6);      // three for each cell: how much light comes in along x, y and z, from both ways
StructuredBuffer<Burns> BurnList : register(t7);
RWStructuredBuffer<Warm> Warms3 : register(u0);
// Seven whole numbers for each cell, because pieces come in any order: heat that it loses, fuel, smoke, fine dust and coarse dust that it gets, if there's anything, and gas that burned already
RWStructuredBuffer<int> Meals : register(u1);
// A flame next to a wall is a few cm thick, far less than a cell, and it heats the wall that feeds it. So a part of the gas burns right there, as long
// as there's oxygen, and its heat goes back in to the wall. Burning.cs says where these numbers come from
static const float FlameBack = 0.15, FlameMost = 25e3; // the part, and W/m2
static const float Joule = 0.01, Gram = 1e-9, Soots = 0.88, Hundred = 100; // J/m3, kg/m3, the part of the light that it takes and gives, and W/m2

// One side during one step. Gives the heat from the wind and the gas that comes off, for each m2
float2 Side(inout float4 t, inout float skin, inout float gone, inout float near, Burns b, float light, float blows, float gas, float step)
{
    float flame = near / step;
    near = 0;
    // The layers all at once, so thin ones don't need small steps. From the deepest up, each one follows from the one above it
    float4 thick = b.First * float4(1, 4, 16, 64), holds = b.Holds * thick / step;
    // Four layers can't follow how steep it is inside them, and made the surface 12 to 19% too hot. 1.35 fits the exact answer best (BurningTests)
    float3 through = 1.35 * 2 * b.Carries / (thick.xyz + thick.yzw);
    float resists = b.First / (2 * b.Carries) + gone * b.Chars;
    float4 mid = holds + float4(1 / resists + through.x, through.x + through.y, through.y + through.z, through.z), right = holds * t;
    mid.z -= through.z * through.z / mid.w; right.z += right.w * through.z / mid.w;
    mid.y -= through.y * through.y / mid.z; right.y += right.z * through.y / mid.z;
    mid.x -= through.x * through.x / mid.y; right.x += right.y * through.x / mid.y;
    // The surface itself holds nothing: what comes in goes through the char to the first layer. Newton's way, and it can't overshoot for long
    float passes = (1 - 1 / (resists * mid.x)) / resists, comes = Soots * light + blows * gas + flame + right.x / (mid.x * resists);
    [unroll] for (int n = 0; n < 6; n++)
    {
        float hot = skin + 288.15, rays = Soots * 5.670e-8 * hot * hot * hot;
        skin = max(0, skin - (rays * hot - Soots * 5.670e-8 * 6.8939e9 + (blows + passes) * skin - comes) / (4 * rays + blows + passes));
    }
    t.x = (right.x + skin / resists) / mid.x;
    t.y = (right.y + through.x * t.x) / mid.y;
    t.z = (right.z + through.y * t.y) / mid.z;
    t.w = (right.w + through.z * t.z) / mid.w;
    float vapor = 0;
    if (b.Boils > 0)
    {
        float4 over = max(0, t - b.Boils);
        t -= over;
        vapor = dot(over, b.Holds * thick) / b.Takes;
        gone += vapor;
    }
    return float2(blows * (gas - skin) * step, vapor);
}

int CellOf(uint id)
{
    int3 c = (int3)floor((Where(id) + float3(ZeroX, ZeroY, ZeroZ)) / AirCell);
    return any(c < 0) || any(c >= int3(AirWide, AirHigh, AirDeep)) ? -1 : c.x + AirWide * (c.y + AirHigh * c.z);
}

// How hot the air is (K above cold), and how well it heats what it blows over (W/m2K)
float2 Breath(int i, float3 speed)
{
    if (i < 0) return 0;
    float4 a = AirA[i], b = AirB[i];
    if (a.x <= 0) return 0;
    float heat = AirSlow * 1.4 * (b.x - dot(a.yzw, a.yzw) / (2 * a.x)) / a.x - 1005 * 288.15;
    float3 wind = a.yzw / a.x - speed;
    return float2(heat < 0 ? heat / 1005 : (sqrt(1005.0 * 1005 + 4 * 0.065 * heat) - 1005) / (2 * 0.065), 5 + 0.003 * 1005 * a.x * sqrt(dot(wind, wind) + 2 * max(0, b.w) / a.x));
}

// Takes what burns right at the wall out of the gas (kg/m2), and keeps its heat for the next step. Gives how much that was
float Lick(inout float gas, inout float near, float air, float step)
{
    float heat = min(FlameBack * gas * FuelHeat, FlameMost * step) * air, burned = heat / FuelHeat;
    gas -= burned;
    near = heat;
    return burned;
}

// How much oxygen there is, against fresh air
float Fresh(int i)
{
    if (Lamp > 0) return 1;
    if (i < 0) return 0;
    float4 b = AirB[i];
    return saturate((0.232 * (AirA[i].x - b.y) - FuelNeeds * (b.y - b.z)) / (0.232 * max(AirA[i].x, 1e-6)));
}

void Feed(int i, float heat, float fuel, float smoke, float ash, float2 dust)
{
    if (i < 0) return;
    float each = 1 / (AirCell * AirCell * AirCell);
    InterlockedAdd(Meals[6 * i], (int)round(clamp(heat * each / Joule, -1e8, 1e8)));
    InterlockedAdd(Meals[6 * i + 1], (int)round(min(1e8, fuel * each / Gram)));
    InterlockedAdd(Meals[6 * i + 2], (int)round(min(1e8, smoke * each / Gram)));
    InterlockedAdd(Meals[6 * i + 3], (int)round(min(1e8, dust.x * each / Gram)));
    InterlockedAdd(Meals[6 * i + 4], (int)round(min(1e8, dust.y * each / Gram)));
    InterlockedAdd(Meals[6 * i + 5], 1);
    InterlockedAdd(Meals[AirWide * AirHigh * AirDeep * 6 + i], (int)round(min(1e8, ash * each / Gram)));
}

[numthreads(64, 1, 1)]
void Cook(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Pieces || Lasts <= 0 || Where(id).y < -1e5) return;
    Burns b = BurnList[id];
    About me = Info[id];
    float3 normal = Turned3(Now[id].Turn, me.Normal), speed = Now[id].Speed;
    int mine = CellOf(id), own = AirAt(id), front = own, back = own;
    if (Sides[6 * id] != -2)
    {
        // A wall that stands has a different cell on each side
        float best = 0.3, least = -0.3;
        [unroll] for (int n = 0; n < 6; n++)
        {
            int i = Sides[6 * id + n];
            float faces = (n & 1 ? 1 : -1) * normal[n >> 1];
            if (i >= 0 && faces > best) { best = faces; front = i; }
            if (i >= 0 && faces < least) { least = faces; back = i; }
        }
    }
    float2 light = float2(Lamp, 0);
    float around = 0; // on an edge that can point any way along the wall, on average
    if (mine >= 0) [unroll] for (int axis = 0; axis < 3; axis++)
    {
        uint both = Lit[3 * mine + axis];
        float down = f16tof32(both) * Hundred, up = f16tof32(both >> 16) * Hundred, n = normal[axis];
        light += abs(n) * (n > 0 ? float2(down, up) : float2(up, down));
        around += sqrt(max(0, 1 - n * n)) * (down + up) / 3.14159265;
    }
    Warm w = Warms3[id];
    float area = me.Size * me.Size;
    float2 a = Breath(front, speed), c = Breath(back, speed);
    float2 one = Side(w.Front, w.Skin.x, w.Gone.x, w.Near.x, b, light.x, a.y, a.x, Lasts) * area, two = Side(w.Back, w.Skin.y, w.Gone.y, w.Near.y, b, light.y, c.y, c.x, Lasts) * area;
    int beside = front >= 0 ? front : back;
    float2 three = 0;
    if (w.Bare > 0)
    {
        float2 e = Breath(beside, speed);
        three = Side(w.Edge, w.SkinE, w.GoneE, w.Near.z, b, around, e.y, e.x, Lasts) * w.Bare;
    }
    w.Took += (one.x + two.x + three.x) * float2(1, 1 / AirSlow);
    float part = Burning * (1 - b.Smokes) * b.Fuels, smokes = Burning * b.Smokes;
    float3 gas = float3(one.y, two.y, three.y) * part, over = float3(area, area, max(w.Bare, 1e-9)), each = gas / over, ash;
    ash.x = Lick(each.x, w.Near.x, Fresh(front), Lasts);
    ash.y = Lick(each.y, w.Near.y, Fresh(back), Lasts);
    ash.z = Lick(each.z, w.Near.z, Fresh(beside), Lasts);
    ash *= over;
    gas -= ash;
    w.Near.w += ash.x + ash.y + ash.z;
    w.Gas += gas.x + gas.y + gas.z;
    w.Smoke += (one.y + two.y + three.y) * smokes;
    float2 dust = float2(w.Fine, w.Coarse);
    if (front >= 0 || back >= 0)
    {
        w.Fine = w.Coarse = 0;
        Feed(front >= 0 ? front : back, 0, 0, 0, 0, dust);
    }
    Feed(front, one.x, gas.x, one.y * smokes, ash.x, 0);
    Feed(back, two.x, gas.y, two.y * smokes, ash.y, 0);
    Feed(beside, three.x, gas.z, three.y * smokes, ash.z, 0);
    Warms3[id] = w;
}

RWStructuredBuffer<float> ToAirC : register(u4);
RWStructuredBuffer<float4> ToAirDust : register(u5);
// The first one that gets there brings what all of them gave
void Bring(int i)
{
    if (i < 0) return;
    int had;
    InterlockedExchange(Meals[6 * i + 5], 0, had);
    if (had == 0) return;
    int heat;
    int4 gets;
    InterlockedExchange(Meals[6 * i], 0, heat);
    InterlockedExchange(Meals[6 * i + 1], 0, gets.x);
    InterlockedExchange(Meals[6 * i + 2], 0, gets.y);
    InterlockedExchange(Meals[6 * i + 3], 0, gets.z);
    InterlockedExchange(Meals[6 * i + 4], 0, gets.w);
    int burned;
    InterlockedExchange(Meals[AirWide * AirHigh * AirDeep * 6 + i], 0, burned);
    float fuel = gets.x * Gram, smoke = gets.y * Gram, ash = burned * Gram;
    ToAirA[i].x += fuel + smoke + ash;
    ToAirB[i] += float4(-heat * Joule / AirSlow, fuel + smoke + ash, fuel, 0);
    ToAirC[i] += smoke;
    ToAirDust[i].xy += gets.zw * Gram;
}

[numthreads(64, 1, 1)]
void Serve(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Pieces) return;
    if (Sides[6 * id] == -2) { Bring(AirAt(id)); return; }
    for (int n = 0; n < 6; n++) Bring(Sides[6 * id + n]);
}
