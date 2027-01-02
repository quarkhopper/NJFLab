// The air, the fire and the drops, for the graphics card. The laws are the same as in Air.cs, Fire.cs, Backscatter.cs, SlowSound.cs and
// FuelBits.cs, where they're explained. Change them in both, and GraphicsTests says if they still agree. Numbers have about 7 digits here
// instead of 16. OnGraphics.cs runs these.

cbuffer Values : register(b0)
{
    int Wide, High, Deep, Groups;
    float Cell, Step, Slow, Part;
    int LowX, LowY, LowZ, HighX, HighY, HighZ;  // 0 is a wall, 1 is open and 2 is still air
    int MirrorX, MirrorZ;
    float Heat, Needs, SootBefore, SootAfter, SootBurns, Backscatter;
    int WideX, WideY, WideZ, NarrowX, NarrowY, NarrowZ, Turn;
    float Sign;
    int Second, Lifts, Axis, Places, Drops;
    float Seconds, Depth;  // how thick a layer of cells is, if there's only one
    float Falls0, Falls1, Falls2, Falls3, Weighs0, Weighs1, Weighs2, Weighs3; // for what the air takes along: how fast it falls, and if it weighs on the air
    float Rough, Starts, Gives; // the ground
    float Calm;    // air that's slower than this may sleep (m/s), and 0 works everything out
};

static const float G = 1.4, StillDensity = 1.225, StillPressure = 101325, Cold = 288.15;
static const float OxygenInAir = 0.232, Mixing = 4, Drags = 0.094, Fades = 1.048, Spreading = 2, Gravity = 9.81;
static const float Glowing = 5.670e-8, SootDensity = 1800, SootShade = 1331, SootHeat = 32.8e6, SootNeeds = 2.67, SootSize = 3e-8;

// Mass and momentum, then energy, mass from the bomb, fuel and energy of small eddies, and then soot. All for each m3
StructuredBuffer<float4> A : register(t0);
StructuredBuffer<float4> B : register(t1);
StructuredBuffer<float> C : register(t2);
StructuredBuffer<uint> Covered : register(t3);
RWStructuredBuffer<float4> ToA : register(u0);
RWStructuredBuffer<float4> ToB : register(u1);
RWStructuredBuffer<float> ToC : register(u2);
// What has to add up: energy that left, fuel that burned, its heat, what slower sound sets aside, and energy from lifting. Each group has its own
RWStructuredBuffer<float> Books : register(u3);

groupshared float4 shared4[256];
groupshared float shared1[256];

int Index(int3 at) { return at.x + Wide * (at.y + High * at.z); }
bool Inside(int3 at) { return all(at >= 0) && at.x < Wide && at.y < High && at.z < Deep; }
float Moving(float4 a) { return dot(a.yzw, a.yzw) / (2 * a.x); }
float Temperature(float4 a, float energy)
{
    float heat = Slow * G * (energy - Moving(a)) / a.x - 1005 * Cold;
    return heat < 0 ? Cold + heat / 1005 : Cold + (sqrt(1005.0 * 1005 + 4 * 0.065 * heat) - 1005) / (2 * 0.065);
}
float Oxygen(float4 a, float4 b, float soot) { return OxygenInAir * (a.x - b.y) - Needs * (b.y - b.z) + SootNeeds * soot; }

// ---------------------------------------------------------------- what flows between the cells

struct Gas { float d; float3 v; float p; float4 rest; bool wall, leaves; }; // the first speed is along the axis
struct Flow { float d; float3 v; float e; float4 rest; };

float3 Turned(float3 v, int axis) { return axis == 0 ? v : axis == 1 ? v.yzx : v.zxy; }
float3 Back(float3 v, int axis) { return axis == 0 ? v : axis == 1 ? v.zxy : v.yzx; }

Gas Get(int3 at, int axis)
{
    int length = axis == 0 ? Wide : axis == 1 ? High : Deep, n = axis == 0 ? at.x : axis == 1 ? at.y : at.z, from = n;
    int edge = n < 0 ? (axis == 0 ? LowX : axis == 1 ? LowY : LowZ) : axis == 0 ? HighX : axis == 1 ? HighY : HighZ;
    bool past = n < 0 || n >= length;
    if (past) from = edge == 0 ? (n < 0 ? -1 - n : 2 * length - 1 - n) : clamp(n, 0, length - 1);
    if (axis == 0) at.x = from; else if (axis == 1) at.y = from; else at.z = from;
    int i = Index(at);
    Gas g;
    g.wall = Covered[i] != 0;
    g.leaves = past && edge == 2;
    if (past && edge == 2)
    {
        g.d = StillDensity; g.v = 0; g.p = StillPressure / Slow; g.rest = 0;
        return g;
    }
    float4 a = A[i], b = B[i];
    g.d = a.x;
    g.v = Turned(a.yzw / a.x, axis);
    g.p = (G - 1) * (b.x - Moving(a));
    g.rest = float4(b.yzw, C[i]) / a.x;
    if (past && edge == 0) g.v.x = -g.v.x;
    return g;
}

Gas Mirrored(Gas g) { g.v.x = -g.v.x; return g; }
float HalfSlope(float a, float b) { return a > 0 && b > 0 || a < 0 && b < 0 ? sign(a) * min(abs(a + b) / 4, min(abs(a), abs(b))) : 0; }
float3 HalfSlope(float3 a, float3 b) { return float3(HalfSlope(a.x, b.x), HalfSlope(a.y, b.y), HalfSlope(a.z, b.z)); }
float4 HalfSlope(float4 a, float4 b) { return float4(HalfSlope(a.xyz, b.xyz), HalfSlope(a.w, b.w)); }
// The gas at one end of a cell, with the slope in it. To is 1 for the high end and -1 for the low one
Gas End(Gas low, Gas g, Gas high, float to)
{
    g.d += to * HalfSlope(g.d - low.d, high.d - g.d);
    g.v += to * HalfSlope(g.v - low.v, high.v - g.v);
    g.p += to * HalfSlope(g.p - low.p, high.p - g.p);
    g.rest += to * HalfSlope(g.rest - low.rest, high.rest - g.rest);
    return g;
}

// The pressure of air that hits a wall that stands still, with this speed towards it
float Against(float d, float hit, float p)
{
    if (hit <= 0) return p * pow(max(0, 1 + (G - 1) / 2 * hit / sqrt(G * p / d)), 2 * G / (G - 1));
    float a = 2 / ((G + 1) * d), b = (G - 1) / (G + 1) * p, square = hit * hit;
    return p + (square + sqrt(square * square + 4 * a * square * (p + b))) / (2 * a);
}

// What flows through the side between the second and the third cell
Flow Between(Gas a, Gas b, Gas c, Gas d)
{
    Flow f = (Flow)0;
    if (b.wall && c.wall) return f;
    Gas l = b, r = c;
    if (!b.wall)
    {
        Gas low = a, high = c;
        if (a.wall) low = Mirrored(b);
        if (c.wall) high = Mirrored(b);
        l = End(low, b, high, 1);
    }
    if (!c.wall)
    {
        Gas low = b, high = d;
        if (b.wall) low = Mirrored(c);
        if (d.wall) high = Mirrored(c);
        r = End(low, c, high, -1);
    }
    if (b.wall) { f.v.x = Against(r.d, -r.v.x, r.p); return f; }
    if (c.wall) { f.v.x = Against(l.d, l.v.x, l.p); return f; }

    float cl = sqrt(G * l.p / l.d), cr = sqrt(G * r.p / r.d), z = b.leaves || c.leaves ? 1 : min(1, max(length(l.v) / cl, length(r.v) / cr));
    float3 sum = l.v + r.v, apart = z * (l.v - r.v);
    l.v = (sum + apart) / 2;
    r.v = (sum - apart) / 2;
    float rl = sqrt(l.d), rr = sqrt(r.d), both = 1 / (rl + rr);
    float hl = G / (G - 1) * l.p / l.d + dot(l.v, l.v) / 2, hr = G / (G - 1) * r.p / r.d + dot(r.v, r.v) / 2;
    float3 v = (rl * l.v + rr * r.v) * both;
    float sound = sqrt((G - 1) * ((rl * hl + rr * hr) * both - dot(v, v) / 2));
    float sl = min(l.v.x - cl, v.x - sound), sr = max(r.v.x + cr, v.x + sound);
    float middle = (r.p - l.p + l.d * l.v.x * (sl - l.v.x) - r.d * r.v.x * (sr - r.v.x)) / (l.d * (sl - l.v.x) - r.d * (sr - r.v.x));
    Gas g = l;
    float h = hl, s = sl;
    bool within = sl < 0;
    if (middle < 0) { g = r; h = hr; s = sr; within = sr > 0; }
    float e = g.d * h - g.p;
    f.d = g.d * g.v.x;
    f.v = f.d * g.v + float3(g.p, 0, 0);
    f.e = f.d * h;
    if (within)
    {
        float part = g.d * (s - g.v.x) / (s - middle), more = s * (part - g.d);
        f.v += float3(s * (part * middle - f.d), more * g.v.yz);
        f.e += s * (part * (e / g.d + (middle - g.v.x) * (middle + g.p / (g.d * (s - g.v.x)))) - e);
        f.d += more;
    }
    f.rest = f.d * (f.d > 0 ? l.rest : r.rest);
    return f;
}

// Which group this is, in lists that have one number for each
uint GroupOf(uint3 group) { return group.x + ((uint)Wide + 7) / 8 * (group.y + ((uint)High + 7) / 8 * group.z); }

// Which groups of cells have to be worked out. 0 is asleep
StructuredBuffer<uint> Awake : register(t4);

// One half of a step. The first goes from now to next. The second reads next, and puts the average in now
[numthreads(8, 8, 4)]
void Go(int3 at : SV_DispatchThreadID, uint3 group : SV_GroupID, uint n : SV_GroupIndex)
{
    bool sleeps = Calm > 0 && Awake[GroupOf(group)] == 0;
    shared1[n] = 0;
    // Nothing changes in a group that sleeps. After the first half the other side needs the same numbers, and it still has them after the second
    if (sleeps && !Second && Inside(at))
    {
        int same = Index(at);
        ToA[same] = A[same];
        ToB[same] = B[same];
        ToC[same] = C[same];
    }
    if (!sleeps && Inside(at))
    {
        int i = Index(at);
        float4 a = A[i], b = B[i];
        float c = C[i];
        if (Covered[i] == 0)
        {
            float4 moreA = 0, moreB = 0;
            float moreC = 0;
            [unroll] for (int axis = 0; axis < 3; axis++)
            {
                int place = at[axis], length = axis == 0 ? Wide : axis == 1 ? High : Deep;
                if (length == 1) continue;
                int3 one = int3(axis == 0, axis == 1, axis == 2);
                Gas g0 = Get(at - 2 * one, axis), g1 = Get(at - one, axis), g2 = Get(at, axis), g3 = Get(at + one, axis), g4 = Get(at + 2 * one, axis);
                Flow low = Between(g0, g1, g2, g3), high = Between(g1, g2, g3, g4);
                moreA += float4(low.d - high.d, Back(low.v - high.v, axis));
                moreB += float4(low.e - high.e, low.rest.xyz - high.rest.xyz);
                moreC += low.rest.w - high.rest.w;
                if (place == 0) shared1[n] -= low.e + low.rest.z;
                if (place == length - 1) shared1[n] += high.e + high.rest.z;
            }
            float much = Step / Cell;
            a += much * moreA;
            b += much * moreB;
            c += much * moreC;
            if (Second)
            {
                a = (ToA[i] + a) / 2;
                b = (ToB[i] + b) / 2;
                c = (ToC[i] + c) / 2;
            }
        }
        ToA[i] = a;
        ToB[i] = b;
        ToC[i] = c;
    }
    GroupMemoryBarrierWithGroupSync();
    if (n > 0) return;
    float left = 0;
    for (int k = 0; k < 256; k++) left += shared1[k];
    Books[group.x + (Wide + 7) / 8 * (group.y + (High + 7) / 8 * group.z)] += left * Step / 2 * Cell * Depth; // through the sides in z that's the same, because there are none in a thin scene
}

// ---------------------------------------------------------------- how long a step can be

// The fastest wave, the square of the wind, how far off the pressure is, how fast light cools a cell (1/s), and if something went wrong
RWStructuredBuffer<uint> Stats : register(u4);
RWStructuredBuffer<uint> Stirred : register(u5); // which groups have air that isn't calm

[numthreads(8, 8, 4)]
void Look(int3 at : SV_DispatchThreadID, uint3 group : SV_GroupID, uint n : SV_GroupIndex)
{
    shared4[n] = 0;
    if (Inside(at))
    {
        int i = Index(at);
        float4 a = A[i];
        float3 v = abs(a.yzw / a.x);
        float pressure = (G - 1) * (B[i].x - Moving(a));
        bool good = pressure > 0 && a.x > 0;
        if (good) shared4[n] = float4(dot(v + sqrt(G * pressure / a.x), int3(Wide > 1, High > 1, Deep > 1)), dot(v, v), abs(pressure * Slow / StillPressure - 1), 0);
        else shared4[n] = float4(0, 0, 0, 1);
    }
    GroupMemoryBarrierWithGroupSync();
    if (n > 0) return;
    float4 most = 0;
    for (int k = 0; k < 256; k++) most = max(most, shared4[k]);
    InterlockedMax(Stats[0], asuint(most.x));
    InterlockedMax(Stats[1], asuint(most.y));
    InterlockedMax(Stats[2], asuint(most.z));
    InterlockedMax(Stats[4], asuint(most.w));
    // Sound makes wind and pressure together, so both have to be as weak as in a sound of that strength. Slower sound has the same rule
    if (Calm > 0) Stirred[GroupOf(group)] = most.y > Calm * Calm || most.z > G * Calm * sqrt(Slow * StillDensity / (G * StillPressure));
}

// A group wakes up along with the ones around it. In one step nothing gets further than four cells, and that's how large a group is
StructuredBuffer<uint> Restless : register(t0);
RWStructuredBuffer<uint> Wakes : register(u0);
[numthreads(8, 8, 4)]
void Wake(int3 at : SV_DispatchThreadID)
{
    int3 all = int3((Wide + 7) / 8, (High + 7) / 8, (Deep + 3) / 4);
    if (any(at >= all)) return;
    uint moves = 0;
    for (int z = max(at.z - 1, 0); z <= min(at.z + 1, all.z - 1); z++)
        for (int y = max(at.y - 1, 0); y <= min(at.y + 1, all.y - 1); y++)
            for (int x = max(at.x - 1, 0); x <= min(at.x + 1, all.x - 1); x++) moves |= Restless[x + all.x * (y + all.y * z)];
    Wakes[at.x + all.x * (at.y + all.y * at.z)] = moves;
}

// The pressure in a few cells
StructuredBuffer<int> Cells : register(t4);
RWStructuredBuffer<float> Pressures : register(u4);

[numthreads(8, 1, 1)]
void Measure(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Places) return;
    int i = Cells[id];
    Pressures[id] = Slow * (G - 1) * (B[i].x - Moving(A[i]));
}

// A wall is gone from these cells, and they get air like that of their open neighbors. Without the fuel and soot in it, because those would come from nowhere. Then Free opens them
[numthreads(64, 1, 1)]
void Fill(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Places) return;
    int i = Cells[id];
    int3 at = int3(i % Wide, i / Wide % High, i / (Wide * High));
    float4 a = 0, b = 0;
    float count = 0;
    for (int n = 0; n < 6; n++)
    {
        int side = n % 2 * 2 - 1;
        int3 next = at + int3(n / 2 == 0, n / 2 == 1, n / 2 == 2) * side;
        if (!Inside(next) || Covered[Index(next)] != 0) continue;
        int o = Index(next);
        a += ToA[o];
        b += ToB[o];
        count++;
    }
    if (count == 0) return;
    ToA[i] = a / count;
    ToB[i] = float4(b.x, 0, 0, b.w) / count;
    ToC[i] = 0;
    Pressures[id] = (b.x + b.w) / count;
}
RWStructuredBuffer<uint> Opens : register(u5);
[numthreads(64, 1, 1)]
void Free(uint id : SV_DispatchThreadID)
{
    if (id < (uint)Places) Opens[Cells[id]] = 0;
}

// Slower sound: takes a part of the heat out
[numthreads(8, 8, 4)]
void Divide(int3 at : SV_DispatchThreadID, uint3 group : SV_GroupID, uint n : SV_GroupIndex)
{
    shared1[n] = 0;
    if (Inside(at))
    {
        int i = Index(at);
        float less = (ToB[i].x - Moving(A[i])) * (1 - Part);
        ToB[i].x -= less;
        if (Covered[i] == 0) shared1[n] = less;
    }
    GroupMemoryBarrierWithGroupSync();
    if (n > 0) return;
    float sum = 0;
    for (int k = 0; k < 256; k++) sum += shared1[k];
    Books[3 * Groups + group.x + (Wide + 7) / 8 * (group.y + (High + 7) / 8 * group.z)] += sum * Cell * Cell * Depth;
}

// What the air takes along, in kg/m3. All 0 if there's nothing like that
StructuredBuffer<float4> Dust : register(t5);
bool Dusty(int i) { return any(Dust[i] > 1e-5); }

// ---------------------------------------------------------------- small eddies

StructuredBuffer<float3> Swirls : register(t4);
RWStructuredBuffer<float> ToStirs : register(u4);

bool HasBomb(int3 at) { return Inside(at) && (B[Index(at)].y > 1e-9 || Dusty(Index(at))); }
bool Near(int3 at)
{
    return HasBomb(at) || HasBomb(at - int3(1, 0, 0)) || HasBomb(at + int3(1, 0, 0)) || HasBomb(at - int3(0, 1, 0)) || HasBomb(at + int3(0, 1, 0))
        || HasBomb(at - int3(0, 0, 1)) || HasBomb(at + int3(0, 0, 1));
}
float3 Speed(int3 at) { float4 a = A[Index(at)]; return a.yzw / a.x; }

float Shear(int3 at)
{
    int3 low = max(at - 1, 0), high = min(at + 1, int3(Wide, High, Deep) - 1);
    float3 dx = (Speed(int3(high.x, at.yz)) - Speed(int3(low.x, at.yz))) / (Cell * (high.x - low.x));
    float3 dy = (Speed(int3(at.x, high.y, at.z)) - Speed(int3(at.x, low.y, at.z))) / (Cell * (high.y - low.y));
    float3 dz = (Speed(int3(at.xy, high.z)) - Speed(int3(at.xy, low.z))) / (Cell * (high.z - low.z));
    float3 own = float3(dx.x, dy.y, dz.z);
    own -= (own.x + own.y + own.z) / 3;
    float3 cross = float3(dx.y + dy.x, dy.z + dz.y, dz.x + dx.z);
    return sqrt(2 * dot(own, own) + dot(cross, cross));
}

int Place(int3 at)
{
    at = (Turn == 0 ? at : Turn == 1 ? at.yzx : at.zxy) & 63;
    return at.x + 64 * (at.y + 64 * at.z);
}

// Shear feeds the eddies and they fade, and a part of what they lose pushes the air
[numthreads(8, 8, 4)]
void Stir(int3 at : SV_DispatchThreadID)
{
    if (!Inside(at)) return;
    int i = Index(at);
    float4 a = A[i], b = B[i];
    float stirs = 0;
    if (Covered[i] == 0)
    {
        float shear = Near(at) ? Shear(at) : 0, had = max(0, b.w / a.x);
        if (shear > 0 || had > 0)
        {
            float steady = Drags / Fades * Cell * Cell * shear * shear;
            float more = Drags * Cell * sqrt(max(had, steady)) * shear * shear * Step;
            more = min(more, 0.1 * (b.x - Moving(a)) / a.x);
            float fast = sqrt(had + more);
            fast /= 1 + Fades * fast * Step / (2 * Cell);
            float has = a.x * fast * fast;
            b.x -= has - b.w;
            b.w = has;
            stirs = fast / Cell;
        }
        float left = b.w / a.x;
        if (Backscatter > 0 && left >= 1e-3)
        {
            float speed = Sign * sqrt(2 * Backscatter * Fades * left * sqrt(left) / Cell * Step * 0.5);
            float3 push = speed * (Swirls[Place(at + int3(WideX, WideY, WideZ))] + Swirls[Place(2 * at + int3(NarrowX, NarrowY, NarrowZ))]);
            push = Turn == 0 ? push : Turn == 1 ? push.zxy : push.yzx;
            float along = dot(a.yzw, push), self = a.x * dot(push, push) / 2, most = b.w;
            if (self > 0)
            {
                float part = along + self <= most ? 1 : 2 * most / (along + sqrt(along * along + 4 * self * most));
                a.yzw += a.x * part * push;
                float pays = min(most, part * along + part * part * self);
                b.x += pays;
                b.w -= pays;
            }
        }
    }
    ToA[i] = a;
    ToB[i] = b;
    ToC[i] = C[i];
    ToStirs[i] = stirs;
}

// ---------------------------------------------------------------- mixing, burning and lifting

StructuredBuffer<float> Stirs : register(t4);

float SootRate(float hot, float oxygen)
{
    if (hot < 800) return 0;
    float a = 20 * exp(-15100 / hot), b = 4.46e-3 * exp(-7640 / hot), t = 1.51e5 * exp(-48800 / hot), z = 21.3 * exp(2060 / hot);
    float part = 1 / (1 + t / (b * oxygen));
    return 120 * (part * a * oxygen / (1 + z * oxygen) + b * oxygen * (1 - part));
}

[numthreads(8, 8, 4)]
void Burn(int3 at : SV_DispatchThreadID, uint3 group : SV_GroupID, uint n : SV_GroupIndex)
{
    shared4[n] = 0;
    if (Inside(at))
    {
        int i = Index(at);
        float4 a = A[i], b = B[i];
        float c = C[i];
        if (Covered[i] == 0)
        {
            float d = a.x;
            float4 here = float4(a.yzw, b.x + (G - 1) * (b.x - Moving(a))) / d, rest = float4(b.yzw, c) / d, sum = 0, sumRest = 0;
            [unroll] for (int k = 0; k < 6; k++)
            {
                int3 to = at;
                to[k >> 1] += (k & 1) ? 1 : -1;
                if (!Inside(to)) continue;
                int j = Index(to);
                float4 b2 = B[j];
                if (Covered[j] != 0 || b.y <= 1e-9 && b2.y <= 1e-9 && !Dusty(i) && !Dusty(j)) continue;
                float4 a2 = A[j];
                float flow = Drags * (d * Stirs[i] + a2.x * Stirs[j]) / 2 * Step;
                sum += flow * float4(1, 1, 1, Spreading) * (float4(a2.yzw, b2.x + (G - 1) * (b2.x - Moving(a2))) / a2.x - here);
                sumRest += flow * float4(Spreading, Spreading, 1, Spreading) * (float4(b2.yzw, C[j]) / a2.x - rest);
            }
            a.yzw += sum.xyz;
            b += float4(sum.w, sumRest.xyz);
            c += sumRest.w;

            if (b.z >= 1e-12 || c >= 1e-12)
            {
                float oxygen = Oxygen(a, b, c), mixes = Mixing * Fades * Stirs[i], gives = 0;
                if (oxygen > 0)
                {
                    if (b.z >= 1e-12)
                    {
                        // A small number minus 1 has hardly any digits left, so that's done in another way
                        float x = mixes * Step, burns = min(b.z, oxygen / Needs) * (x < 0.01 ? x - x * x / 2 : 1 - exp(-x));
                        float rich = min(1, b.z * Needs / oxygen), left = burns * SootAfter * rich;
                        b.z -= burns;
                        c += left;
                        oxygen -= burns * Needs - left * SootNeeds;
                        gives = burns * Heat - left * SootHeat;
                        shared4[n].x = burns;
                    }
                    if (SootBurns > 0 && c >= 1e-12 && oxygen > 0 && mixes > 0)
                    {
                        float hot = Temperature(a, b.x), takes = SootBurns * 6 / (SootDensity * SootSize) * SootRate(hot, oxygen / 0.032 * 8.314 * hot / 101325);
                        float x = takes > 0 ? Step / (1 / mixes + 1 / takes) : 0, burns = min(c, oxygen / SootNeeds) * (x < 0.01 ? x - x * x / 2 : 1 - exp(-x));
                        c -= burns;
                        gives += burns * SootHeat;
                    }
                    b.x += gives / Slow;
                    shared4[n].y = gives;
                }
            }

            if (Lifts)
            {
                float push = (StillDensity - a.x - dot(Dust[i], float4(Weighs0, Weighs1, Weighs2, Weighs3))) * Gravity * Step, work = push * (a.z + push / 2) / a.x;
                a.z += push;
                b.x += work;
                shared4[n].z = work;
            }
        }
        ToA[i] = a;
        ToB[i] = b;
        ToC[i] = c;
    }
    GroupMemoryBarrierWithGroupSync();
    if (n > 0) return;
    float4 all = 0;
    for (int k = 0; k < 256; k++) all += shared4[k];
    all *= Cell * Cell * Cell;
    int g = group.x + (Wide + 7) / 8 * (group.y + (High + 7) / 8 * group.z);
    Books[Groups + g] += all.x;
    Books[2 * Groups + g] += all.y;
    Books[3 * Groups + g] += all.y * (1 - 1 / Slow);
    Books[4 * Groups + g] += all.z;
}

// ---------------------------------------------------------------- what the air takes along

RWStructuredBuffer<float4> ToDust : register(u3);
RWStructuredBuffer<float4> Lies : register(u2); // on the ground, in kg/m2

// What goes through the side between two cells next to each other, in kg/m2s
float4 Passes(int3 low, int3 high, int axis)
{
    int3 one = high - low;
    bool inLow = Inside(low), inHigh = Inside(high);
    float4 falls = axis == 1 ? float4(Falls0, Falls1, Falls2, Falls3) : 0;
    if (!inLow || !inHigh)
    {
        // It can leave through an open edge, and nothing comes in there
        int edge = inHigh ? (axis == 0 ? LowX : axis == 1 ? LowY : LowZ) : axis == 0 ? HighX : axis == 1 ? HighY : HighZ, i = Index(inHigh ? high : low);
        if (edge != 2 || Covered[i] != 0) return 0;
        float4 speed = A[i][axis + 1] / A[i].x - falls;
        return Dust[i] * (inHigh ? min(speed, 0) : max(speed, 0));
    }
    int l = Index(low), h = Index(high);
    if (Covered[l] != 0 || Covered[h] != 0) return 0;
    float dl = A[l].x, dh = A[h].x;
    float4 speed = (A[l][axis + 1] / dl + A[h][axis + 1] / dh) / 2 - falls, a = Dust[l], b = Dust[h];
    int3 under = low - one, over = high + one;
    float4 before = Inside(under) && Covered[Index(under)] == 0 ? Dust[Index(under)] : a, after = Inside(over) && Covered[Index(over)] == 0 ? Dust[Index(over)] : b;
    float4 part = 1 - min(1, abs(speed) * Step / Cell);
    float4 up = a + part * HalfSlope(a - before, b - a), down = b - part * HalfSlope(b - a, after - b);
    float mixes = Drags * Spreading * (dl * Stirs[l] + dh * Stirs[h]) / 2 * Cell;
    return max(speed, 0) * up + min(speed, 0) * down - mixes * (b / dh - a / dl);
}

[numthreads(8, 8, 4)]
void Waft(int3 at : SV_DispatchThreadID)
{
    if (!Inside(at)) return;
    int i = Index(at);
    float4 sum = 0;
    if (Covered[i] == 0) [unroll] for (int axis = 0; axis < 3; axis++)
    {
        int3 one = int3(axis == 0, axis == 1, axis == 2);
        sum += Passes(at - one, at, axis) - Passes(at, at + one, axis);
    }
    ToDust[i] = max(0, Dust[i] + sum * Step / Cell);
}

// Dust falls on the ground, and wind takes it from there. The wind right at the ground follows from the one in the middle of the cell, like over any
// rough ground (the law of the wall). It drives sand along (White), and that throws up dust. The air loses the speed that the dust gets, and the speed that it loses by rubbing over the ground.
// That energy goes to the small eddies, and those throw the dust up
[numthreads(8, 8, 1)]
void Raise(int3 id : SV_DispatchThreadID)
{
    if (id.x >= Wide || id.y >= Deep) return;
    int i = Index(int3(id.x, 0, id.y)), floor_ = id.x + Wide * id.y;
    if (Covered[i] != 0) return;
    float4 a = ToA[i], lies = Lies[floor_], flies = ToDust[i];
    float4 settles = flies * (1 - exp(-float4(Falls0, Falls1, Falls2, Falls3) * Step / Cell));
    flies -= settles;
    lies += settles * Cell;
    if (Rough == 0) // no dust lies here, and only what falls down stays
    {
        Lies[floor_] = lies;
        ToDust[i] = flies;
        return;
    }
    float had = Moving(a), slows = 0.4 / max(1, log(Cell / 2 / Rough)), wind = length(a.yw) / a.x, rubs = slows * wind, all = dot(lies, 1);
    a.yw /= 1 + slows * slows * wind * Step / Cell;
    if (rubs > Starts && all > 0)
    {
        float less = Starts / rubs, sand = 2.61 * a.x / Gravity * rubs * rubs * rubs * (1 - less * less) * (1 + less);
        float4 takes = lies * min(1, Gives * sand * Step / all);
        lies -= takes;
        flies += takes / Cell;
        a.yzw *= a.x / (a.x + dot(takes, 1) / Cell);
    }
    float lost = had - Moving(a);
    ToA[i] = a;
    ToB[i] += float4(-lost, 0, 0, lost);
    Lies[floor_] = lies;
    ToDust[i] = flies;
}

// ---------------------------------------------------------------- light

RWStructuredBuffer<float2> Shade : register(u5);  // how much a cell takes, and how much it glows
RWStructuredBuffer<float> Gain : register(u6);
RWStructuredBuffer<float> Rays : register(u7);    // energy that left along each line, and the part of it that was set aside

[numthreads(8, 8, 4)]
void Shine(int3 at : SV_DispatchThreadID)
{
    if (!Inside(at)) return;
    int i = Index(at);
    float soot = Covered[i] != 0 ? 0 : C[i] + SootBefore * B[i].z, hot = soot > 1e-9 ? Temperature(A[i], B[i].x) : 0;
    Gain[i] = 0;
    Shade[i] = soot > 1e-9 ? float2(1 - exp(-2.0 / 3 * SootShade * soot / SootDensity * hot * Cell), Glowing * (hot * hot * hot * hot - Cold * Cold * Cold * Cold)) : 0;
}

RWStructuredBuffer<uint> ToLit : register(u2); // three for each cell: how much light comes in along x, y and z, down in the first half and up in the second, in units of 100 W/m2

void Through(int i, inout float ray, inout float lost)
{
    if (Covered[i] != 0) { lost += ray; ray = 0; return; }
    float2 shade = Shade[i];
    if (shade.x == 0) return;
    float takes = (ray - shade.y) * shade.x;
    Gain[i] += takes;
    ray -= takes;
}

[numthreads(8, 8, 1)]
void Ray(int3 id : SV_DispatchThreadID)
{
    int length = Axis == 0 ? Wide : Axis == 1 ? High : Deep, inner = Axis == 0 ? High : Wide, outer = Axis == 2 ? High : Deep;
    if (id.x >= inner || id.y >= outer) return;
    int stride = Axis == 0 ? 1 : Axis == 1 ? Wide : Wide * High, start = Axis == 0 ? Wide * (id.x + High * id.y) : Axis == 1 ? id.x + Wide * High * id.y : id.x + Wide * id.y;
    bool bounce = Axis == 0 ? MirrorX : Axis == 2 ? MirrorZ : false;
    float ray = 0, lost = 0;
    int c;
    [loop] for (c = length - 1; c >= 0; c--)
    {
        ToLit[3 * (start + c * stride) + Axis] = f32tof16(clamp(ray, 0, 6e6) / 100);
        Through(start + c * stride, ray, lost);
    }
    if (!bounce) { lost += ray; ray = 0; }
    [loop] for (c = 0; c < length; c++)
    {
        ToLit[3 * (start + c * stride) + Axis] |= f32tof16(clamp(ray, 0, 6e6) / 100) << 16;
        Through(start + c * stride, ray, lost);
    }
    lost += ray;
    int line_ = id.x + inner * id.y;
    uint lines, size;
    Rays.GetDimensions(lines, size);
    Rays[line_] += lost * Cell * Cell * Seconds;
    Rays[line_ + lines / 2] += lost * Cell * Cell * Seconds * (1 - 1 / Slow);
}

[numthreads(8, 8, 4)]
void Take(int3 at : SV_DispatchThreadID)
{
    if (!Inside(at)) return;
    int i = Index(at);
    float change = Gain[i] / Cell / Slow;
    if (change == 0) return;
    float4 b = ToB[i];
    InterlockedMax(Stats[3], asuint(abs(change) / b.x));
    ToB[i].x = b.x + change * Seconds;
}

// ---------------------------------------------------------------- drops

struct Drop { float3 place; float mass; float3 speed; float size; float drops; float fell; int gone; int cell; };
struct Gift { float3 push; float vapor; float work; };

RWStructuredBuffer<Drop> Bits : register(u3);
RWStructuredBuffer<Gift> Gifts : register(u4);
RWStructuredBuffer<uint> Slots : register(u5);  // which drop keeps the sums of a cell
RWStructuredBuffer<uint> Sums : register(u6);   // five numbers of 64 bits for each drop. Whole numbers, because then the order doesn't matter

static const float Density = 800, Drag = 0.44, Thin = 1.8e-5, Spread = 5e-5, Evaporates = 3e5, Boils = 480, Pi = 3.14159265;

int CellAt(float3 at)
{
    int3 c = (int3)floor(at / Cell);
    return Inside(c) ? Index(c) : -1;
}
bool Blocked(float3 at)
{
    int i = CellAt(at);
    return i >= 0 && Covered[i] != 0;
}

// If there's a way around where two walls only touch with an edge. Reaches in Fire.cs says why
bool Reaches(float3 was, float3 to)
{
    if (CellAt(was) == CellAt(to)) return true;
    bool x = !Blocked(float3(to.x, was.yz)), y = !Blocked(float3(was.x, to.y, was.z)), z = !Blocked(float3(was.xy, to.z));
    bool xy = !Blocked(float3(to.xy, was.z)), xz = !Blocked(float3(to.x, was.y, to.z)), yz = !Blocked(float3(was.x, to.yz));
    return (x && (xy || xz)) || (y && (xy || yz)) || (z && (xz || yz));
}

void Bounce(float3 before, inout float3 place, inout float3 speed)
{
    bool into = Blocked(place);
    if (into || !Reaches(before, place))
    {
        if (!into || !Blocked(before))
        {
            float3 at = before;
            if (Blocked(float3(place.x, at.yz))) speed.x = 0; else at.x = place.x;
            if (Blocked(float3(at.x, place.y, at.z))) speed.y = 0; else at.y = place.y;
            if (Blocked(float3(at.xy, place.z))) speed.z = 0; else at.z = place.z;
            place = at;
        }
        else
        {
            bool done = false;
            [loop] for (int n = 0; n < 24 && !done; n++)
            {
                uint way = (uint)n % 6, axis = way / 2;
                float3 to = place + float3(axis == 0, axis == 1, axis == 2) * (((way & 1) ? -1.0 : 1.0) * ((uint)n / 6 + 1) * Cell);
                if (CellAt(to) >= 0 && !Blocked(to)) { place = to; speed = 0; done = true; }
            }
        }
    }
    if (place.x < 0 && MirrorX) { place.x = -place.x; speed.x = -speed.x; }
    if (place.z < 0 && MirrorZ) { place.z = -place.z; speed.z = -speed.z; }
    if (place.y < 0 && LowY == 0) { place.y = 0; speed = 0; }
}

[numthreads(64, 1, 1)]
void Fly(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Drops) return;
    Drop b = Bits[id];
    Gift gift = (Gift)0;
    if (b.mass > 0 && !b.gone)
    {
        if (Blocked(b.place))
        {
            float3 had = b.speed;
            Bounce(b.place, b.place, b.speed);
            b.speed = had;
        }
        b.cell = CellAt(b.place);
        if (b.cell < 0) b.gone = 1;
        else if (Covered[b.cell] == 0)
        {
            float4 a = A[b.cell], f = B[b.cell];
            float3 wind = a.yzw / a.x, against = b.speed - wind;
            float oxygen = max(0, Oxygen(a, f, C[b.cell]) / a.x), fast = length(against), reynolds = a.x * fast * b.size / Thin;
            float slows = 3 * (Drag + 24 / max(reynolds, 1e-3)) * a.x * fast / (4 * Density * b.size);
            float3 before = b.speed, speed = wind + against / (1 + slows * Step);
            float heat = (oxygen * Heat / Needs + 1005 * max(0, Temperature(a, f.x) - Boils)) / Evaporates;
            gift.vapor = min(b.mass, b.drops * 2 * Pi * b.size * Spread * (1 + 0.3 * sqrt(reynolds) * 0.9) * log(1 + heat) * Step);
            float mass = b.mass - gift.vapor;
            gift.vapor = b.mass - mass; // what was really taken, after rounding
            gift.push = gift.vapor * before + mass * (before - speed);
            gift.work = (gift.vapor * dot(before, before) + mass * dot(before - speed, before + speed)) / 2;
            b.mass = mass;
            b.size = pow(mass / (b.drops * Density * Pi / 6), 1.0 / 3);
            float falls = Lifts ? Gravity * Step : 0;
            b.fell += mass * falls * (falls / 2 - speed.y);
            b.speed = speed - float3(0, falls, 0);
            float3 was = b.place;
            b.place += b.speed * Step;
            float moving = dot(b.speed, b.speed);
            Bounce(was, b.place, b.speed);
            gift.work += mass * (moving - dot(b.speed, b.speed)) / 2;
            uint had;
            InterlockedCompareExchange(Slots[b.cell], 0, id + 1, had);
        }
        else b.cell = -1;
        Bits[id] = b;
    }
    else if (b.cell >= 0) { b.cell = -1; Bits[id] = b; }
    Gifts[id] = gift;
}

static const float Fine = 1099511627776.0, FineWork = 1073741824.0, Carry = 4294967296.0; // 2 to the 40th, 30th and 32nd

void Count(uint at, float much, float scale)
{
    float whole = abs(much) * scale;
    uint up = (uint)(whole / Carry), low = (uint)(whole - up * Carry), was;
    if (much < 0) { low = ~low + 1; up = ~up + (low == 0 ? 1 : 0); }
    InterlockedAdd(Sums[at], low, was);
    InterlockedAdd(Sums[at + 1], up + (was + low < was ? 1 : 0));
}
float Counted(uint at, float scale)
{
    uint low = Sums[at], up = Sums[at + 1];
    Sums[at] = Sums[at + 1] = 0;
    bool less = (int)up < 0;
    if (less) { low = ~low + 1; up = ~up + (low == 0 ? 1 : 0); }
    float whole = (up * Carry + low) / scale;
    return less ? -whole : whole;
}

// A lot of drops are in the same cell, so first their gifts are added up
[numthreads(64, 1, 1)]
void AddUp(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Drops || Bits[id].cell < 0) return;
    Gift gift = Gifts[id];
    uint at = 10 * (Slots[Bits[id].cell] - 1);
    Count(at, gift.vapor, Fine);
    Count(at + 2, gift.push.x, Fine);
    Count(at + 4, gift.push.y, Fine);
    Count(at + 6, gift.push.z, Fine);
    Count(at + 8, gift.work, FineWork);
}

[numthreads(64, 1, 1)]
void Give(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Drops) return;
    int i = Bits[id].cell;
    if (i < 0 || Slots[i] != id + 1) return;
    Slots[i] = 0;
    uint at = 10 * id;
    float each = 1 / (Cell * Cell * Cell), vapor = Counted(at, Fine) * each;
    float3 push = float3(Counted(at + 2, Fine), Counted(at + 4, Fine), Counted(at + 6, Fine)) * each;
    float work = Counted(at + 8, FineWork) * each;
    float4 a = ToA[i], b = ToB[i], c = a + float4(vapor, push);
    float wakes = max(0, work - (Moving(c) - Moving(a)));
    ToA[i] = c;
    ToB[i] = b + float4(work - wakes, vapor, vapor, wakes);
}
