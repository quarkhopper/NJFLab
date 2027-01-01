using System.Globalization;
using NJFLab.Simulator;

namespace NJFLab.Runner;

/// <summary>Makes one page of the saved frames of a run, that plays them in 3D. It needs nothing from the internet.</summary>
static class Film
{
    const double Visible = 0.0005; // m. Cracks that are less open than this at the end aren't drawn

    public static void Make(string title, string[] files, string page)
    {
        Frame first = Frame.Load(files[0]), last = Frame.Load(files[^1]);
        // A side of a tetrahedron is on the outside if it was there from the start, or if it came off its neighbor
        int[][] corners = [[1, 2, 3], [0, 3, 2], [0, 1, 3], [0, 2, 1]];
        var at = new Dictionary<(int, int, int), (int Tet, int Away)>();
        var outside = new List<int>();
        var broken = new List<int>();
        for (int t = 0; t < first.Tets.Length / 4; t++)
            for (int away = 0; away < 4; away++)
            {
                int[] c = [.. corners[away].Select(n => first.Tets[t * 4 + n]).Order()];
                if (!at.Remove((c[0], c[1], c[2]), out var other)) { at.Add((c[0], c[1], c[2]), (t, away)); continue; }
                // Both sides have the same points at the start, and at the end that shows how far they are apart
                double apart = corners[away].Max(n =>
                {
                    int p = first.Tets[t * 4 + n], m = Array.IndexOf(first.Tets, p, other.Tet * 4, 4);
                    return Math.Sqrt(Vec3.Dot(Point(last, t * 4 + n) - Point(last, m), Point(last, t * 4 + n) - Point(last, m)));
                });
                if (apart < Visible) continue;
                broken.AddRange(corners[away].Select(n => t * 4 + n));
                broken.AddRange(corners[other.Away].Select(n => other.Tet * 4 + n));
            }
        foreach (var (t, away) in at.Values) outside.AddRange(corners[away].Select(n => t * 4 + n));

        // One point for each place that's used, by the number it has at the end. Every frame knows those by their
        // place in a tetrahedron, because that never changes
        var number = new Dictionary<int, int>();
        var places = new List<int>();
        int[] indices = [.. outside.Concat(broken).Select(place =>
        {
            if (!number.TryGetValue(last.Tets[place], out int n)) { number[last.Tets[place]] = n = places.Count; places.Add(place); }
            return n;
        })];
        Vec3 low = new(1e9, 1e9, 1e9), high = low * -1;
        foreach (int place in places)
        {
            Vec3 p = Point(first, place);
            low = new(Math.Min(low.X, p.X), Math.Min(low.Y, p.Y), Math.Min(low.Z, p.Z));
            high = new(Math.Max(high.X, p.X), Math.Max(high.Y, p.Y), Math.Max(high.Z, p.Z));
        }
        Vec3 middle = (low + high) * 0.5;
        double reach = 3 * Math.Max(high.X - low.X, Math.Max(high.Y - low.Y, high.Z - low.Z)); // numbers go up to here from the middle

        var moves = new byte[files.Length * places.Count * 6];
        var times = new double[files.Length];
        Parallel.For(0, files.Length, f =>
        {
            var frame = Frame.Load(files[f]);
            times[f] = frame.Time;
            var to = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(moves.AsSpan(f * places.Count * 6, places.Count * 6));
            for (int i = 0; i < places.Count; i++)
            {
                Vec3 p = (Point(frame, places[i]) - middle) * (32767 / reach);
                (to[i * 3], to[i * 3 + 1], to[i * 3 + 2]) = (Short(p.X), Short(p.Y), Short(p.Z));
            }
        });
        // Loose chunks fly almost straight on, so only what differs from that is kept, and that packs well.
        // All low bytes come first and then all high ones, for the same reason
        var packed = new byte[moves.Length];
        int count = places.Count * 3;
        Parallel.For(0, files.Length, f =>
        {
            var all = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(moves);
            for (int i = f * count; i < (f + 1) * count; i++)
            {
                int guess = f == 0 ? 0 : f == 1 ? all[i - count] : 2 * all[i - count] - all[i - 2 * count];
                int off = all[i] - guess;
                packed[i] = (byte)off;
                packed[all.Length + i] = (byte)(off >> 8);
            }
        });
        var shape = new byte[indices.Length * 4];
        Buffer.BlockCopy(indices, 0, shape, 0, shape.Length);
        File.WriteAllText(page, Page
            .Replace("TITLE", title)
            .Replace("TIMES", string.Join(",", times.Select(t => t.ToString("R", CultureInfo.InvariantCulture))))
            .Replace("POINTS", places.Count.ToString(CultureInfo.InvariantCulture))
            .Replace("OUTSIDE", outside.Count.ToString(CultureInfo.InvariantCulture))
            .Replace("REACH", reach.ToString("R", CultureInfo.InvariantCulture))
            .Replace("SIZE", (reach / 3).ToString("R", CultureInfo.InvariantCulture))
            .Replace("SHAPE", Pack(shape))
            .Replace("MOVES", Pack(packed)));

        static string Pack(byte[] list)
        {
            using var to = new MemoryStream();
            using (var zip = new System.IO.Compression.GZipStream(to, System.IO.Compression.CompressionLevel.Optimal)) zip.Write(list);
            return Convert.ToBase64String(to.ToArray());
        }
        static short Short(double x) => (short)Math.Round(Math.Clamp(x, -32767, 32767));
        static Vec3 Point(Frame f, int place)
        {
            int p = f.Tets[place] * 3;
            return new(f.Points[p], f.Points[p + 1], f.Points[p + 2]);
        }
    }

    const string Page = """
        <!doctype html><html lang=en><meta charset=utf-8><meta name=viewport content="width=device-width"><title>TITLE</title>
        <style>
        html,body{margin:0;height:100%;background:#000;color:#ccc;font:14px system-ui,sans-serif;overflow:hidden}
        canvas{display:block;width:100vw;height:100vh;cursor:grab;touch-action:none}
        form{position:fixed;left:0;right:0;bottom:0;display:flex;gap:12px;align-items:center;padding:12px 16px;background:#000a}
        #at{flex:1;accent-color:#ccc}button,select{background:#222;color:#ddd;border:1px solid #555;border-radius:4px;padding:4px 10px;font:inherit}
        output{min-width:5em;text-align:right;font-variant-numeric:tabular-nums}
        </style>
        <canvas id=c></canvas>
        <form onsubmit="return false"><button type=button id=play>Pause</button><input id=at type=range min=0 max=1 step=any value=0 aria-label=Time><output id=time></output>
        <label>Speed <select id=speed><option value=0.002>1/500<option value=0.005 selected>1/200<option value=0.02>1/50</select></label>
        <button type=button id=front>Bomb side</button><button type=button id=back>Other side</button></form>
        <script id=shape type=text/plain>SHAPE</script><script id=moves type=text/plain>MOVES</script>
        <script type=module>
        const times=[TIMES],points=POINTS,outside=OUTSIDE,reach=REACH,size=SIZE,$=id=>document.getElementById(id)
        const bytes=id=>{const s=atob($(id).textContent);const b=new Uint8Array(s.length);for(let i=0;i<s.length;i++)b[i]=s.charCodeAt(i);$(id).remove();return new Response(new Blob([b]).stream().pipeThrough(new DecompressionStream('gzip'))).arrayBuffer()}
        const straight=b=>{const n=points*3,c=new Uint8Array(b),m=new Int16Array(c.length/2);for(let i=0;i<m.length;i++)m[i]=(c[i]|c[m.length+i]<<8)+(i<n?0:i<2*n?m[i-n]:2*m[i-n]-m[i-2*n]);return m}
        const gl=$('c').getContext('webgl2',{antialias:true});if(!gl)document.body.textContent='This browser can\'t show 3D'
        const make=(type,text)=>{const s=gl.createShader(type);gl.shaderSource(s,text);gl.compileShader(s);if(!gl.getShaderParameter(s,gl.COMPILE_STATUS))throw gl.getShaderInfoLog(s);return s}
        const p=gl.createProgram()
        gl.attachShader(p,make(gl.VERTEX_SHADER,`#version 300 es
        layout(location=0) in vec3 a;layout(location=1) in vec3 b;uniform float part,reach;uniform mat4 view;out vec3 place;
        void main(){place=mix(a,b,part)*reach;gl_Position=view*vec4(place,1);}`))
        gl.attachShader(p,make(gl.FRAGMENT_SHADER,`#version 300 es
        precision highp float;in vec3 place;uniform vec3 eye,color;out vec4 o;
        void main(){vec3 n=normalize(cross(dFdx(place),dFdy(place))),e=normalize(eye-place);if(dot(n,e)<0.)n=-n;
        float key=max(dot(n,normalize(e*.25+vec3(0.,.65,.75))),0.),side=max(dot(n,normalize(vec3(0.,-.3,-1.)+e*.2)),0.);
        o=vec4(pow(color*(key*key*1.8+side*.1+.006),vec3(1./2.2)),1);}`))
        gl.linkProgram(p);gl.useProgram(p);const u=n=>gl.getUniformLocation(p,n)
        const moves=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,moves);gl.bufferData(gl.ARRAY_BUFFER,straight(await bytes('moves')),gl.STATIC_DRAW)
        const shape=await bytes('shape'),all=shape.byteLength/4;gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,gl.createBuffer());gl.bufferData(gl.ELEMENT_ARRAY_BUFFER,shape,gl.STATIC_DRAW)
        gl.enable(gl.DEPTH_TEST);gl.enableVertexAttribArray(0);gl.enableVertexAttribArray(1);gl.uniform1f(u('reach'),reach)
        let turn=.6,lift=.25,far=1.7*size,now=0,playing=true,last=0
        const end=times[times.length-1]
        function draw(t){
          const step=Math.min((t-last)/1000,.1);last=t
          if(playing){now+=step*$('speed').value;if(now>end+.3*$('speed').value*3)now=0;$('at').value=Math.min(now/end,1)}
          const c=$('c'),w=c.clientWidth*devicePixelRatio|0,h=c.clientHeight*devicePixelRatio|0;if(c.width!=w||c.height!=h){c.width=w;c.height=h}
          gl.viewport(0,0,w,h);gl.clearColor(0,0,0,1);gl.clear(gl.COLOR_BUFFER_BIT|gl.DEPTH_BUFFER_BIT)
          let f=0;while(f<times.length-2&&times[f+1]<=now)f++
          const g=Math.min(f+1,times.length-1),part=g>f?Math.min(Math.max((now-times[f])/(times[g]-times[f]),0),1):0
          gl.vertexAttribPointer(0,3,gl.SHORT,true,0,f*points*6);gl.vertexAttribPointer(1,3,gl.SHORT,true,0,g*points*6);gl.uniform1f(u('part'),part)
          const cy=Math.cos(lift),e=[Math.cos(turn)*cy*far,Math.sin(lift)*far,Math.sin(turn)*cy*far],z=e.map(x=>x/far),x=[z[2],0,-z[0]],l=Math.hypot(...x);x.forEach((_,i)=>x[i]/=l)
          const y=[z[1]*x[2]-z[2]*x[1],z[2]*x[0]-z[0]*x[2],z[0]*x[1]-z[1]*x[0]],s=2.2,n=far/50,b=far*6,a=w/h,k=(b+n)/(n-b),q=2*b*n/(n-b)
          gl.uniformMatrix4fv(u('view'),false,[s*x[0]/a,s*y[0],k*z[0],-z[0],s*x[1]/a,s*y[1],k*z[1],-z[1],s*x[2]/a,s*y[2],k*z[2],-z[2],0,0,-k*far+q,far])
          gl.uniform3fv(u('eye'),e)
          gl.uniform3f(u('color'),.5,.49,.47);gl.drawElements(gl.TRIANGLES,outside,gl.UNSIGNED_INT,0)
          gl.uniform3f(u('color'),.72,.69,.64);gl.drawElements(gl.TRIANGLES,all-outside,gl.UNSIGNED_INT,outside*4)
          $('time').value=(Math.min(now,end)*1000).toFixed(1)+' ms';requestAnimationFrame(draw)}
        $('c').onpointermove=e=>{if(e.buttons){turn+=e.movementX*.006;lift=Math.max(-1.5,Math.min(1.5,lift+e.movementY*.006))}}
        $('c').onpointerdown=e=>$('c').setPointerCapture(e.pointerId)
        $('c').onwheel=e=>{far=Math.max(.3*size,Math.min(6*size,far*Math.exp(e.deltaY*.001)));e.preventDefault()}
        const set=on=>{playing=on;$('play').textContent=on?'Pause':'Play'}
        $('play').onclick=()=>{if(!playing&&now>=end)now=0;set(!playing)};$('at').oninput=()=>{set(false);now=$('at').value*end}
        $('front').onclick=()=>{turn=Math.PI-.5;lift=.15};$('back').onclick=()=>{turn=.6;lift=.25}
        requestAnimationFrame(draw)
        </script></html>
        """;
}
