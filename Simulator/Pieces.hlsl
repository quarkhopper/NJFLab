
// ================================================================ walls that break
// Pieces.cs says what a wall is here, and runs these. A wall cracks after hundredths of a millimeter and can be 20 m from the middle, and 7 digits
// can't do both. So a piece knows how far it is from its place, in two parts (Far and Rest).

cbuffer WallValues : register(b0)
{
    int Pieces, Joints, Buckets, AirWide;
    int AirHigh, AirDeep;
    float Large, Tick;              // how large the pieces are, and the step
    float AirSlow, AirCell, ZeroX, ZeroY;
    float ZeroZ;
    int Carries;                    // while it finds out how it carries itself, nothing breaks
    float Lasts;                    // how long the push of the air goes on (s)
    float Burning, Lamp;            // how much gas comes off, against what's real, and light from nowhere (W/m2), for tests
    float FuelHeat, FuelNeeds;      // J, and kg of oxygen, for each kg of fuel in the air
    int Every;                      // after how many steps they look again at who is close
};
// How hard it rubs, and how fast it comes back after bumping. Then how much harder it is to slide two pieces apart than to pull them apart. All assumptions.
// And what stands has to carry itself with some room to spare
static const float Rubs = 0.6, GivesBack = 0.2, Sliding = 2, Spare = 1.5;

struct Piece { float3 Far, Rest; float4 Turn; float3 Speed, Spin; };        // Turn is x, y, z, w
struct About { float3 Place, Sunk, Normal; float Mass, Inertia, Thick, Size; int Held, First, Last; float Grip; int Limb, LimbUp; float Floor; }; // Floor: how high the ground is for it. What stood there when it all began stays at that height // Held: 1 is fixed to the ground, and 2 only until something pulls or pushes it harder than Grip (N)
struct Joint { int A, B; float3 Way, Arm, Up, Side; float Area, Stiff, Slips, First, Last, Apart, Damp; float3 Pivot; float Rubs; int Limp; }; // Limp: it also lets go when it's pressed or bent. With Rubs (Nms) it hangs on one place, Pivot from the middle, and can turn around it. // m2 for each place, Pa/m, Pa/m, and then in m: how far it opens when it starts to let go, when it's through, and when it's gone for good
struct Crack { float4 Opened, Later; float Energy, Faded, Holds, Rate, Load; int Gone; }; // Later: how much later each place starts to let go, as a factor. Rate: how fast it was torn apart (1/s). Load: how hard it's pulled now, as a part of what it can take before it cracks
struct Pulls { float3 Push, TurnA, TurnB; };
struct Hits { float3 Push, Turn; float Fast; }; // Fast: how fast something came at it (m/s)

StructuredBuffer<Piece> Now : register(t0);
StructuredBuffer<About> Info : register(t1);

float3 More(float4 q, float3 a) { float3 c = cross(q.xyz, a); return 2 * (q.w * c + cross(q.xyz, c)); } // how much turning moves it
float3 Turned3(float4 q, float3 a) { return a + More(q, a); }
float3 Where(int n) { return Info[n].Place + Now[n].Far; }
bool Fixed(int n) { int h = Info[n].Held; return h == 1 || h == 2 && all(Now[n].Far == 0); } // what let go has moved
float Away(int n) { return length(Now[n].Far - Info[n].Sunk); }

StructuredBuffer<Joint> JointList : register(t2);
RWStructuredBuffer<Crack> Cracks : register(u0);
RWStructuredBuffer<Pulls> ToPulls : register(u1);

float Left(float far, float first, float last)
{
    last = max(last, first * 1.01);
    return far <= first ? 1 : far >= last ? 0 : first / far * (last - far) / (last - first);
}

// What each joint does
[numthreads(64, 1, 1)]
void Pull(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Joints) return;
    Pulls sum = (Pulls)0;
    Crack c = Cracks[id];
    if (c.Gone == 0)
    {
        Joint b = JointList[id];
        Piece p = Now[b.A], q = Now[b.B];
        float3 between = (q.Far - p.Far) + (q.Rest - p.Rest), drift = q.Speed - p.Speed, wayA = Turned3(p.Turn, b.Way), wayB = Turned3(q.Turn, b.Way), way = wayA + wayB;
        c.Load = 0;
        float both = 1 / max(length(way), 1e-3), most = 0, held = 0, furthest = 0, fades = 0, fastest = 0;
        way *= both; wayA *= both; wayB *= both;
        [unroll] for (int k = 0; k < 4; k++)
        {
            float3 spot = b.Pivot + b.Up * ((k & 1) * 2 - 1) + b.Side * ((k & 2) - 1), atA = b.Arm + spot, atB = spot - b.Arm, moreA = More(p.Turn, atA), moreB = More(q.Turn, atB);
            float3 apart = between + moreB - moreA, a = atA + moreA, e = atB + moreB, speed = drift + cross(q.Spin, e) - cross(p.Spin, a);
            float opens = dot(apart, way), pulls = b.Limp != 0 ? abs(opens) : max(opens, 0), first = b.First * c.Later[k];
            float3 slides = apart - way * opens;
            // How far it opened, counted as if it was pulled straight apart
            float square = dot(slides, slides), now = sqrt(pulls * pulls + square * (b.Rubs > 0 ? 1 : b.Slips / b.Stiff / (Sliding * Sliding))), left = Left(c.Opened[k], first, b.Last);
            if (now > c.Opened[k] && Carries == 0)
            {
                float less = Left(now, first, b.Last);
                c.Energy += b.Area / 2 * (left - less) * (b.Stiff * pulls * pulls + b.Slips * square);
                c.Opened[k] = now;
                left = less;
            }
            c.Load = max(c.Load, left < 1 ? 1 : now / first);
            most = max(most, left);
            fastest = max(fastest, length(speed));
            // Pressed together it holds, also when it's cracked. When the pieces turn, what counts as apart and what as sliding turns along, and that takes work too
            float stiff = (opens < 0 && b.Limp == 0 ? 1 : left) * b.Stiff, slips = left * b.Slips, turns = b.Area * (stiff - slips) * opens;
            held += b.Area / 2 * (stiff * opens * opens + slips * square);
            furthest = max(furthest, dot(apart, apart));
            float3 slows = speed * (left * b.Damp * b.Area), pull = (way * (stiff * opens) + slides * slips) * b.Area + slows;
            fades += dot(slows, speed);
            sum.Push += pull;
            sum.TurnA += cross(a, pull) - cross(wayA, slides) * turns;
            sum.TurnB -= cross(e, pull) + cross(wayB, slides) * turns;
        }
        float3 spins = (q.Spin - p.Spin) * b.Rubs;
        sum.TurnA += spins;
        sum.TurnB -= spins;
        fades += dot(spins, q.Spin - p.Spin);
        c.Holds = held;
        // From here on they only bump. A wall that folds open around one edge lets go there too, like in Cracks.cs
        if (Carries == 0 && (most == 0 || furthest > b.Apart * b.Apart))
        {
            c.Gone = 1;
            c.Energy += held;
            c.Holds = 0;
            c.Rate = fastest / (2 * length(b.Arm));
            sum = (Pulls)0;
        }
        else if (Carries == 0) c.Faded += fades * Tick;
        Cracks[id] = c;
    }
    ToPulls[id] = sum;
}

// It carries its own weight now, so that can't break it
[numthreads(64, 1, 1)]
void Keep(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Joints) return;
    Joint b = JointList[id];
    Piece p = Now[b.A], q = Now[b.B];
    float3 way = normalize(Turned3(p.Turn, b.Way) + Turned3(q.Turn, b.Way));
    float4 later = 1;
    [unroll] for (int k = 0; k < 4; k++)
    {
        float3 spot = b.Pivot + b.Up * ((k & 1) * 2 - 1) + b.Side * ((k & 2) - 1), apart = (q.Far - p.Far) + (q.Rest - p.Rest) + More(q.Turn, spot - b.Arm) - More(p.Turn, b.Arm + spot);
        float opens = dot(apart, way);
        float3 slides = apart - way * opens;
        opens = max(opens, 0);
        later[k] = max(1, Spare * sqrt(opens * opens + dot(slides, slides) * (b.Slips / b.Stiff) / (Sliding * Sliding)) / b.First);
    }
    Cracks[id].Later = later;
}

// ---------------------------------------------------------------- bumping

StructuredBuffer<uint> Heads : register(t2);
StructuredBuffer<uint> Nexts : register(t3);
StructuredBuffer<int3> Cellars : register(t4); // in which cell each piece was
RWStructuredBuffer<uint> ToHeads : register(u0);
RWStructuredBuffer<uint> ToNexts : register(u1);
RWStructuredBuffer<int3> ToCellars : register(u2);
RWStructuredBuffer<Hits> ToHits : register(u0);

uint Bucket(int3 c) { uint n = (uint)c.x * 0x9E3779B1 ^ (uint)c.y * 0x85EBCA77 ^ (uint)c.z * 0xC2B2AE3D; return (n ^ n >> 15) & (uint)(Buckets - 1); }

[numthreads(64, 1, 1)]
void Sort(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Pieces) return;
    int3 c = (int3)floor(Where(id) / (1.05 * Large));
    ToCellars[id] = c;
    uint had;
    InterlockedExchange(ToHeads[Bucket(c)], id + 1, had);
    ToNexts[id] = had;
}

// Like a spring that gives back less than it took, and rubbing
float3 Touch(float3 way, float3 speed, float deep, float heavy, inout float hardest)
{
    float slow = 20 * Tick, apart = dot(speed, way), push = max(0, heavy / (slow * slow) * deep * (apart < 0 ? 1 : GivesBack * GivesBack));
    hardest = max(hardest, -apart);
    float3 slides = speed - way * apart;
    float fast = length(slides);
    float3 rubs = fast < 1e-9 ? 0 : slides * (-min(Rubs * push, heavy * fast / slow) / fast);
    return way * push + rubs;
}

// Piles of small bits are crowded, and looking through all of them at each step took more time than all of the air. So each piece keeps a list of
// those that can get to it before the next time. First how many, and with more than fit it looks through all of them after all
static const int Most = 31;
StructuredBuffer<uint> Nears : register(t5);
RWStructuredBuffer<uint> ToNears : register(u0);

[numthreads(64, 1, 1)]
void Near(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Pieces) return;
    uint many = 0;
    About me = Info[id];
    if (!Fixed(id))
    {
        float3 at = Where(id), speed = Now[id].Speed;
        int3 mine = Cellars[id];
        for (int n = 0; n < 27 && many <= (uint)Most; n++)
        {
            int3 c = mine + int3(n % 3, n / 3 % 3, n / 9) - 1;
            for (uint next = Heads[Bucket(c)], guard = 0; next != 0 && guard < 4096 && many <= (uint)Most; next = Nexts[next - 1], guard++)
            {
                int o = (int)next - 1;
                if (o == (int)id || any(Cellars[o] != c)) continue;
                // How fast they go now, and 30 m/s more for what happens in between
                float3 way = Where(o) - at;
                float reach = 0.45 * (me.Size + Info[o].Size) + (length(Now[o].Speed - speed) + 30) * Tick * Every;
                if (dot(way, way) >= reach * reach) continue;
                if (many < (uint)Most) ToNears[id * (Most + 1) + 1 + many] = (uint)o;
                many++;
            }
        }
    }
    ToNears[id * (Most + 1)] = many;
}

void Bump(int id, int o, About me, Piece p, float3 at, float units, float turns, inout int3 push, inout int3 turn, inout float fast)
{
    float3 way = Where(o) - at;
    float far2 = dot(way, way);
    if (far2 >= 0.81 * Large * Large || far2 == 0) return;
    About other = Info[o];
    if (me.Limb != 0 && other.Limb != 0 && (me.Limb == other.LimbUp || me.LimbUp == other.Limb)) return;
    float close = 0.45 * (me.Size + other.Size);
    // Pieces in a corner of the building can be closer than that from the start. Those only bump when they get closer still
    float far = sqrt(far2), deep = min(close, length(other.Place - me.Place)) - far;
    if (deep <= 0) return;
    way /= far;
    Piece q = Now[o];
    float heavy = Fixed(o) ? me.Mass : me.Mass * other.Mass / (me.Mass + other.Mass);
    float3 arm = way * (far / 2), push1 = Touch(-way, p.Speed + cross(p.Spin, arm) - q.Speed - cross(q.Spin, -arm), deep, heavy, fast);
    push += (int3)round(clamp(push1 / units, -1e8, 1e8));
    turn += (int3)round(clamp(cross(arm, push1) / turns, -1e8, 1e8));
}

[numthreads(64, 1, 1)]
void Hit(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Pieces) return;
    Hits h = (Hits)0;
    About me = Info[id];
    if (!Fixed(id))
    {
        Piece p = Now[id];
        float3 at = Where(id);
        float units = me.Mass * 0.01, turns = me.Inertia * 0.05;
        // The card finds them in any order. As whole numbers the sum is the same each time
        int3 push = 0, turn = 0;
        uint many = Nears[id * (Most + 1)];
        if (many <= (uint)Most)
            for (uint m = 0; m < many; m++) Bump(id, (int)Nears[id * (Most + 1) + 1 + m], me, p, at, units, turns, push, turn, h.Fast);
        else
        {
            int3 mine = Cellars[id];
            for (int n = 0; n < 27; n++)
            {
                int3 c = mine + int3(n % 3, n / 3 % 3, n / 9) - 1;
                for (uint next = Heads[Bucket(c)], guard = 0; next != 0 && guard < 4096; next = Nexts[next - 1], guard++)
                {
                    int o = (int)next - 1;
                    if (o != (int)id && all(Cellars[o] == c)) Bump(id, o, me, p, at, units, turns, push, turn, h.Fast);
                }
            }
        }
        h.Push = push * units;
        h.Turn = turn * turns;
        // The ground feels the real corners
        if (at.y < Large + me.Thick)
        {
            float3 through = Turned3(p.Turn, me.Normal), along = Turned3(p.Turn, cross(me.Normal, abs(me.Normal.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0))), over = cross(through, along);
            along *= me.Size / 2 / length(along);
            over *= me.Size / 2 / length(over);
            for (int k = 0; k < 4; k++)
            {
                float3 arm = along * ((k & 1) * 2 - 1) + over * ((k & 2) - 1) + through * (through.y > 0 ? -me.Thick / 2 : me.Thick / 2);
                float deep = me.Floor - at.y - arm.y;
                if (deep <= 0) continue;
                float3 push1 = Touch(float3(0, 1, 0), p.Speed + cross(p.Spin, arm), deep, me.Mass / 4, h.Fast);
                h.Push += push1;
                h.Turn += cross(arm, push1);
            }
        }
    }
    ToHits[id] = h;
}

// ---------------------------------------------------------------- moving

StructuredBuffer<int> Touching : register(t2);  // the joints of each piece, and +1 or -1 for which end it is
StructuredBuffer<Pulls> PullList : register(t3);
StructuredBuffer<Hits> HitList : register(t4);
StructuredBuffer<float4> Outside : register(t5);
RWStructuredBuffer<Piece> ToNow : register(u0);
RWStructuredBuffer<float4> Totals : register(u1); // what falling gave, what the air gave, and what bumping took (J). Then how fast the hardest hit was (m/s)

[numthreads(64, 1, 1)]
void Move(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Pieces) return;
    About me = Info[id];
    if (me.Held == 1) return;
    Piece p = ToNow[id];
    float3 force = HitList[id].Push, turn = HitList[id].Turn;
    for (int n = me.First; n < me.Last; n++)
    {
        int j = Touching[n];
        if (j > 0) { force += PullList[j - 1].Push; turn += PullList[j - 1].TurnA; }
        else { force -= PullList[-j - 1].Push; turn += PullList[-j - 1].TurnB; }
    }
    float3 was = p.Speed, spun = p.Spin, outside = Outside[id].xyz;
    if (me.Held == 2 && all(p.Far == 0))
    {
        // Pressed down it just stands there
        float3 pulls = force + outside - float3(0, 9.81 * me.Mass, 0);
        pulls.y = max(0, pulls.y);
        if (Carries != 0 || length(pulls) < me.Grip) return;
    }
    p.Speed += (force + outside) * (Tick / me.Mass) - float3(0, 9.81 * Tick, 0);
    p.Spin += turn * (Tick / me.Inertia);
    float3 mid = (was + p.Speed) * (Tick / 2);
    // Bumping takes what its pushes do against the motion. Counted from the speed before each push, it came out up to 6% too high
    Totals[id].w = max(Totals[id].w, HitList[id].Fast);
    Totals[id].xyz += float3(-me.Mass * 9.81 * mid.y, dot(outside, mid), -dot(HitList[id].Push, mid) - dot(HitList[id].Turn, (spun + p.Spin) * (Tick / 2)));
    // What gets rounded off is kept for the next time
    precise float3 goes = p.Speed * Tick + p.Rest, far = p.Far + goes, rest = goes - (far - p.Far);
    p.Far = far;
    p.Rest = rest;
    float3 w = p.Spin * (Tick / 2);
    float4 q = p.Turn;
    q = float4(q.xyz + w * q.w + cross(w, q.xyz), q.w - dot(w, q.xyz));
    p.Turn = q / length(q);
    ToNow[id] = p;
}

[numthreads(64, 1, 1)]
void Stop(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Pieces) return;
    ToNow[id].Speed = 0;
    ToNow[id].Spin = 0;
}

// For each group: the energy of moving, and how fast it goes compared with one step of falling
RWStructuredBuffer<float2> Moves : register(u0);
groupshared float2 each[64];
[numthreads(64, 1, 1)]
void Watch(uint id : SV_DispatchThreadID, uint3 group : SV_GroupID, uint n : SV_GroupIndex)
{
    each[n] = 0;
    if (id < (uint)Pieces && Info[id].Held == 0)
    {
        Piece p = Now[id];
        each[n] = float2((Info[id].Mass * dot(p.Speed, p.Speed) + Info[id].Inertia * dot(p.Spin, p.Spin)) / 2, length(p.Speed) / (9.81 * Tick));
    }
    GroupMemoryBarrierWithGroupSync();
    if (n > 0) return;
    float2 sum = 0;
    for (int k = 0; k < 64; k++) sum += each[k];
    Moves[group.x] = sum;
}

// ---------------------------------------------------------------- the air

StructuredBuffer<float4> AirA : register(t2);
StructuredBuffer<float4> AirB : register(t3);
StructuredBuffer<int> Sides : register(t4); // six for each piece: the open cell on that side, or -1. The first is -2 if the piece is out of its place
RWStructuredBuffer<float4> ToOutside : register(u0);

// Loose pieces push the air as hard as it pushes them, so a roof that falls takes air along and blows the rest out from under it. In six whole numbers
// for each cell, because pieces come in any order: how much of its air they'd take along in this step, then the momentum and the energy that it gets,
// and how much of the cell they close off
StructuredBuffer<uint> ShutCells : register(t5);
RWStructuredBuffer<int> Meets : register(u1);
static const float Share = 1e5, Nudge = 1e-4, Warms = 0.01; // what 1 stands for: 1 / Share of the air, kg/m2/s and J/m3
int AirAt(uint id)
{
    int3 c = (int3)floor((Where(id) + float3(ZeroX, ZeroY, ZeroZ)) / AirCell);
    if (Sides[6 * id] != -2 || Info[id].Held != 0 || any(c < 0) || any(c >= int3(AirWide, AirHigh, AirDeep))) return -1;
    int i = c.x + AirWide * (c.y + AirHigh * c.z);
    return ShutCells[i] != 0 ? -1 : i;
}
// How much of it faces the wind (m2): a board that lies along it hardly catches any
float Faces(uint id, float3 wind)
{
    About me = Info[id];
    return me.Size * (me.Size * abs(dot(Turned3(Now[id].Turn, me.Normal), wind)) / max(length(wind), 1e-6) + me.Thick);
}

[numthreads(64, 1, 1)]
void Crowd(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Pieces) return;
    int i = AirAt(id);
    if (i < 0) return;
    float3 wind = AirA[i].yzw / AirA[i].x - Now[id].Speed;
    float area = Faces(id, wind);
    InterlockedAdd(Meets[6 * i], (int)min(1e7, length(wind) * area * Lasts / (2 * AirCell * AirCell * AirCell) * Share) + 1);
    InterlockedAdd(Meets[6 * i + 5], (int)min(1e7, area / (AirCell * AirCell) * Share));
}

[numthreads(64, 1, 1)]
void Blow(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Pieces) return;
    float3 push = 0;
    if (Sides[6 * id] == -2)
    {
        int3 c = clamp((int3)floor((Where(id) + float3(ZeroX, ZeroY, ZeroZ)) / AirCell), 0, int3(AirWide, AirHigh, AirDeep) - 1);
        float4 a = AirA[c.x + AirWide * (c.y + AirHigh * c.z)];
        float3 wind = a.yzw / a.x - Now[id].Speed;
        int i = AirAt(id);
        // What closes off most of a cell leaves only gaps, and the wind has to go through those faster. So it pushes harder, like on a screen or a whole roof.
        // All of them in one cell can't take more than half of the difference away in one step
        float open = i < 0 ? 1 : 1 - min(0.9, Meets[6 * i + 5] / Share), part = i < 0 ? 1 : min(1 / (open * open), 0.5 * Share / max(1, Meets[6 * i]));
        push = wind * min(a.x * length(wind) * Faces(id, wind) / 2 * part, Info[id].Mass / (20 * Tick));
        if (i >= 0)
        {
            float3 gets = -push * (Lasts / (AirCell * AirCell * AirCell));
            int3 moves = (int3)round(clamp(gets / Nudge, -1e7, 1e7));
            InterlockedAdd(Meets[6 * i + 1], moves.x);
            InterlockedAdd(Meets[6 * i + 2], moves.y);
            InterlockedAdd(Meets[6 * i + 3], moves.z);
            InterlockedAdd(Meets[6 * i + 4], (int)round(clamp(dot(gets, Now[id].Speed + push * (Lasts / (2 * Info[id].Mass))) / Warms, -1e7, 1e7)));
        }
    }
    else
        for (int n = 0; n < 6; n++)
        {
            int i = Sides[6 * id + n];
            if (i < 0) continue;
            float4 a = AirA[i];
            float over = (AirSlow * 0.4 * (AirB[i].x - dot(a.yzw, a.yzw) / (2 * a.x)) - 101325) * AirCell * AirCell;
            push += over * float3((n == 0) - (n == 1), (n == 2) - (n == 3), (n == 4) - (n == 5));
        }
    ToOutside[id] = float4(push, 0);
}

// The first piece in a cell brings what all of them gave to the air
RWStructuredBuffer<float4> ToAirA : register(u2);
RWStructuredBuffer<float4> ToAirB : register(u3);
[numthreads(64, 1, 1)]
void GiveBack(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)Pieces) return;
    int i = AirAt(id), had;
    if (i < 0) return;
    InterlockedExchange(Meets[6 * i], 0, had);
    if (had == 0) return;
    int4 gets;
    InterlockedExchange(Meets[6 * i + 5], 0, had);
    InterlockedExchange(Meets[6 * i + 1], 0, gets.x);
    InterlockedExchange(Meets[6 * i + 2], 0, gets.y);
    InterlockedExchange(Meets[6 * i + 3], 0, gets.z);
    InterlockedExchange(Meets[6 * i + 4], 0, gets.w);
    ToAirA[i].yzw += gets.xyz * Nudge;
    ToAirB[i].x += gets.w * Warms;
}

// How many pieces have left their place since the last time
StructuredBuffer<int> SidesToo : register(t2);
RWStructuredBuffer<uint> Leaving : register(u0);
[numthreads(64, 1, 1)]
void Leave(uint id : SV_DispatchThreadID)
{
    if (id < (uint)Pieces && SidesToo[6 * id] != -2 && Away(id) > 0.4 * Large) InterlockedAdd(Leaving[0], 1);
}
