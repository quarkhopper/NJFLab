using System.Globalization;
using System.Net;
using System.Text;
using NJFLab.Simulator;

namespace NJFLab.Runner;

/// <summary>The numbers of a ladder, to compare a later one with.</summary>
public sealed record Baseline(List<Baseline.Entry> Entries)
{
    public sealed record Entry(Dictionary<string, double> Dials, Dictionary<string, double> Numbers);

    public static Baseline Of(IEnumerable<Climb> climbs) => new([.. climbs.SelectMany(c => c.Rungs).Select(r =>
        new Entry(r.Dials.ToDictionary(), r.Result.Numbers.ToDictionary(n => n.Name, n => n.Value)))]);

    /// <summary>What the number was before with exactly the same dials, if that's known.</summary>
    public double? Find(Dials dials, string number)
    {
        // A dial that came later stood at its normal value back then
        Dictionary<string, double> now = dials.ToDictionary(), usual = new Dials().ToDictionary();
        var entry = Entries.FirstOrDefault(e => now.All(d => d.Value == (e.Dials.TryGetValue(d.Key, out double v) ? v : usual[d.Key])));
        return entry != null && entry.Numbers.TryGetValue(number, out double value) ? value : null;
    }
}

/// <summary>One page with everything about a ladder. It has no links to anything, so it opens without internet.</summary>
public static class LadderPage
{
    public static string Make(IScene scene, Dials dials, List<Climb> climbs, List<string> skipped, Baseline? before)
    {
        var html = new StringBuilder();
        html.Append($"<!DOCTYPE html><html lang=en><meta charset=utf-8><meta name=viewport content='width=device-width'><title>Ladder: {Safe(scene.Name)}</title><style>{Style}</style>");
        html.Append($"<main><h1>Ladder: {Safe(scene.Name)}</h1><p>{Safe(scene.What)}.</p>");
        foreach (var climb in climbs) Section(html, climb, before);

        html.Append("<h2>About this ladder</h2><ul>");
        foreach (string note in climbs.SelectMany(c => c.Rungs).SelectMany(r => r.Result.Notes).Distinct()) html.Append($"<li>{Safe(note)}</li>");
        if (skipped.Count > 0) html.Append($"<li>Not climbed, because this scene does nothing with it: {Safe(string.Join(", ", skipped))}.</li>");
        foreach (string unused in Scenes.Unused(scene, dials)) html.Append($"<li>{Safe(unused)} was set, but does nothing in this scene.</li>");
        html.Append(before == null ? "<li>There are no kept numbers to compare with yet.</li>" : "");
        html.Append($"<li>Dials: {Safe(string.Join(", ", dials.ToDictionary().Where(d => scene.Uses.Contains(d.Key)).Select(d => $"{d.Key} {Dials.Text(d.Value)}")))} at the coarsest.</li></ul>");
        return html.Append($"</main><div id=tip hidden></div><script>{Script}</script></html>").ToString();
    }

    static void Section(StringBuilder html, Climb climb, Baseline? before)
    {
        html.Append($"<h2>Finer {Safe(climb.Title)}</h2><ul class=verdicts>");
        foreach (var v in Ladder.Judge(climb))
            html.Append($"<li><b class={(v.Good ? "good" : "wrong")}>{(v.Good ? "✓ Good" : "✗ Wrong")}</b> {Safe(v.Text)}</li>");
        html.Append("</ul>");

        for (int m = 0; m < climb.Rungs[0].Result.Pictures.Count; m++)
        {
            var pictures = climb.Rungs.Select(r => r.Result.Pictures[m]).ToList();
            if (pictures[0].Map is { } map)
            {
                html.Append($"<h3>{Safe(pictures[0].Moment)}: {Safe(map.Scale)}</h3><div class=row>");
                for (int r = 0; r < pictures.Count; r++)
                    html.Append($"<figure><img src='{Image(pictures[r].Map!)}' alt='The scene at {Safe(climb.Label(climb.Rungs[r]))}'><figcaption>{Safe(climb.Label(climb.Rungs[r]))}</figcaption></figure>");
                html.Append("</div>");
                continue;
            }
            var all = pictures.SelectMany(p => p.Lines).SelectMany(l => l).ToList();
            double x0 = all.Min(p => p.X), x1 = all.Max(p => p.X), y0 = all.Min(p => p.Y), y1 = all.Max(p => p.Y);
            double edge = (x1 - x0) * 0.02;
            html.Append($"<h3>{Safe(pictures[0].Moment)}</h3><div class=row>");
            for (int r = 0; r < pictures.Count; r++)
            {
                html.Append($"<figure><svg viewBox='{N(x0 - edge)} {N(-y1 - edge)} {N(x1 - x0 + 2 * edge)} {N(y1 - y0 + 2 * edge)}' role=img aria-label='The scene at {Safe(climb.Label(climb.Rungs[r]))}'><path class=mesh d='");
                foreach (var line in pictures[r].Lines)
                    html.Append('M').AppendJoin('L', line.Select(p => $"{N(p.X)} {N(-p.Y)}"));
                html.Append($"'/></svg><figcaption>{Safe(climb.Label(climb.Rungs[r]))}</figcaption></figure>");
            }
            html.Append("</div>");
        }

        html.Append("<h3>Numbers against the resolution</h3><div class=row>");
        foreach (var first in climb.Rungs[0].Result.Numbers)
            Chart(html, climb, first.Name, first.Unit, [.. climb.Values(first.Name).Select(v => v.Value)], first.Exact);
        Chart(html, climb, "Time it took", "s", [.. climb.Rungs.Select(r => r.Seconds)], null);
        html.Append("</div><h3>All numbers</h3><div class=scroll><table><tr><th>");
        foreach (var rung in climb.Rungs) html.Append($"<th>{Safe(climb.Label(rung))}");
        foreach (var first in climb.Rungs[0].Result.Numbers)
        {
            Row(first.Name, first.Unit, r => Dials.Text(r.Result.Numbers.First(n => n.Name == first.Name).Value));
            if (first.Exact != null)
            {
                Row("— exact answer", first.Unit, r => Dials.Text(r.Result.Numbers.First(n => n.Name == first.Name).Exact!.Value));
                if (first.Exact != 0) Row("— difference", "%", r => { var n = r.Result.Numbers.First(n => n.Name == first.Name); return Change(n.Value, n.Exact!.Value); });
            }
            if (before != null && first.Settles)
                Row("— change since the kept ladder", "%", r => before.Find(r.Dials, first.Name) is { } old ? Change(r.Result.Numbers.First(n => n.Name == first.Name).Value, old) : "not known");
        }
        Row("Energy that went in", "J", r => Dials.Text(r.Result.EnergyIn));
        foreach (var (where, _) in climb.Rungs[0].Result.EnergyOut)
            Row("— " + where, "J", r => Dials.Text(r.Result.EnergyOut.First(e => e.Where == where).Joule));
        Row("— missing or from nowhere", "%", r => (100 * Ladder.EnergyOff(r)).ToString("0.0e0", CultureInfo.InvariantCulture));
        Row("Time it took", "s", r => r.Seconds.ToString("0.00", CultureInfo.InvariantCulture));
        html.Append("</table></div>");

        void Row(string name, string unit, Func<Rung, string> value)
        {
            html.Append($"<tr><td>{Safe(name)}{(unit == "" ? "" : $" ({unit})")}");
            foreach (var rung in climb.Rungs) html.Append($"<td>{Safe(value(rung))}");
        }
    }

    /// <summary>A picture that's in the page itself, from light to dark blue. It's a BMP, because that's the least work.</summary>
    static string Image(Map map)
    {
        int row = (map.Wide + 3) / 4 * 4, start = 14 + 40 + 1024;
        var bytes = new byte[start + row * map.High];
        using var to = new BinaryWriter(new MemoryStream(bytes));
        to.Write("BM"u8); to.Write(bytes.Length); to.Write(0); to.Write(start);
        to.Write(40); to.Write(map.Wide); to.Write(map.High); to.Write((short)1); to.Write((short)8);
        for (int i = 0; i < 6; i++) to.Write(0);
        (int R, int G, int B)[] blues = [(255, 255, 255), (0xb6, 0xd5, 0xf8), (0x51, 0x9c, 0xed), (0x23, 0x70, 0xcd), (0x0e, 0x3d, 0x7e)];
        for (int i = 0; i < 256; i++)
        {
            double at = i / 255.0 * (blues.Length - 1);
            int n = Math.Min((int)at, blues.Length - 2);
            var (a, b) = (blues[n], blues[n + 1]);
            to.Write((byte)(a.B + (at - n) * (b.B - a.B))); to.Write((byte)(a.G + (at - n) * (b.G - a.G))); to.Write((byte)(a.R + (at - n) * (b.R - a.R))); to.Write((byte)0);
        }
        for (int y = 0; y < map.High; y++)
            for (int x = 0; x < map.Wide; x++) bytes[start + y * row + x] = (byte)(255 * map.Values[y * map.Wide + x]);
        return "data:image/bmp;base64," + Convert.ToBase64String(bytes);
    }

    static string Change(double now, double then) => (100 * (now / then - 1)).ToString("+0.0000;-0.0000;0", CultureInfo.InvariantCulture);

    static void Chart(StringBuilder html, Climb climb, string name, string unit, double[] values, double? exact)
    {
        const double left = 62, right = 330, top = 24, bottom = 150;
        double low = values.Min(), high = values.Max();
        if (exact is { } e) { low = Math.Min(low, e); high = Math.Max(high, e); }
        else low = Math.Min(low, 0);
        double room = high > low ? (high - low) * 0.12 : Math.Max(Math.Abs(high) * 0.01, 1e-9);
        high += room;
        if (exact != null) low -= room;
        double tick = Math.Pow(10, Math.Floor(Math.Log10((high - low) / 3)));
        while ((high - low) / tick > 5) tick *= (high - low) / tick > 10 ? 5 : 2;

        html.Append($"<figure><figcaption>{Safe(name)}{(unit == "" ? "" : $" ({unit})")}</figcaption><svg class=chart viewBox='0 0 380 180' role=img aria-label='{Safe(name)}, the numbers are in the table'>");
        for (double t = Math.Ceiling(low / tick); t * tick <= high; t++)
            html.Append($"<line class=grid x1={left} x2={right} y1={N(Y(t * tick))} y2={N(Y(t * tick))} /><text x={left - 8} y={N(Y(t * tick) + 4)} text-anchor=end>{Dials.Text(t * tick + 0.0)}</text>");
        if (exact is { } known)
            html.Append($"<line class=exact x1={left} x2={right} y1={N(Y(known))} y2={N(Y(known))} /><text x={left} y=12>- - exact: {Dials.Text(known)}</text>");
        html.Append($"<polyline class=line points='{string.Join(' ', values.Select((v, i) => $"{N(X(i))},{N(Y(v))}"))}'/>");
        for (int i = 0; i < values.Length; i++)
        {
            string label = Safe(climb.Label(climb.Rungs[i]));
            string tip = $"{label}: {Dials.Text(values[i])} {unit}{(exact is { } x ? $", exact {Dials.Text(x)}" : "")}";
            html.Append($"<text x={N(X(i))} y=170 text-anchor=middle>{label}</text><circle class=dot cx={N(X(i))} cy={N(Y(values[i]))} r=5 /><circle class=hit cx={N(X(i))} cy={N(Y(values[i]))} r=16 tabindex=0 data-tip='{tip}' aria-label='{tip}'/>");
        }
        html.Append("</svg></figure>");

        double X(int i) => left + 20 + (right - left - 40) * i / (values.Length - 1);
        double Y(double v) => bottom - (v - low) / (high - low) * (bottom - top);
    }

    static string N(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
    static string Safe(string text) => WebUtility.HtmlEncode(text);

    const string Style = """
        :root{color-scheme:light dark;--page:#f9f9f9;--card:#fff;--ink:#191919;--ink2:#666;--grid:#e7e7e7;--series:#257de0;--good:#006c10;--wrong:#c22}
        @media(prefers-color-scheme:dark){:root{--page:#0b0b0b;--card:#191919;--ink:#efefef;--ink2:#9c9c9c;--grid:#303030;--series:#338ced;--good:#53c556;--wrong:#ff7b7b}}
        body{margin:0;background:var(--page);color:var(--ink);font:16px/1.5 system-ui,"Segoe UI",sans-serif}
        main{max-width:1180px;margin:auto;padding:24px}
        h1,h2,h3{line-height:1.2}h2{margin-top:40px}h3{margin:28px 0 10px;font-size:16px}
        .verdicts{list-style:none;padding:0}.good{color:var(--good)}.wrong{color:var(--wrong)}
        .row{display:grid;grid-template-columns:repeat(auto-fit,minmax(300px,1fr));gap:12px}
        figure{margin:0;padding:12px;background:var(--card);border-radius:8px}figcaption{font-size:14px}
        svg,img{display:block;width:100%;max-height:420px;object-fit:contain}img{image-rendering:pixelated}
        .mesh{fill:none;stroke:var(--ink);stroke-width:.8px;vector-effect:non-scaling-stroke}
        .chart text{font-size:12px;fill:var(--ink2);font-variant-numeric:tabular-nums}
        .grid{stroke:var(--grid)}.exact{stroke:var(--ink2);stroke-width:1.5;stroke-dasharray:6 4}
        .line{fill:none;stroke:var(--series);stroke-width:2;stroke-linejoin:round}
        .dot{fill:var(--series);stroke:var(--card);stroke-width:2}.hit{fill:transparent}
        .scroll{overflow-x:auto}table{border-collapse:collapse;background:var(--card);font-size:14px}
        td,th{padding:6px 14px;border-bottom:1px solid var(--grid);text-align:right;font-variant-numeric:tabular-nums}td:first-child{text-align:left}
        #tip{position:fixed;padding:6px 10px;border-radius:6px;background:var(--ink);color:var(--page);font-size:13px;pointer-events:none}
        """;

    const string Script = """
        const tip=document.getElementById('tip');
        const show=e=>{const t=e.target.dataset?.tip;tip.hidden=!t;if(!t)return;tip.textContent=t;const b=e.target.getBoundingClientRect();
        tip.style.top=b.top-30+'px';tip.style.left=Math.max(4,Math.min(innerWidth-tip.offsetWidth-4,b.left+b.width/2-tip.offsetWidth/2))+'px'};
        document.addEventListener('mouseover',show);document.addEventListener('focusin',show);
        """;
}
