using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace NJFLab.Viewer
{
    /// <summary>
    /// Lets other programs on this PC steer the app, over http. It can't be reached from another PC, and web pages
    /// can't use it either: a browser always says which page asks (Origin), and under which name it found us (Host).
    /// It also takes a key, that's new each time the app starts and is in a file with the projects. The MCP server reads it there.
    /// </summary>
    public sealed class Api : IDisposable
    {
        public const int Port = 17017;
        /// <summary>Another one with -port on the command line, to test next to a Porkshop that's open.</summary>
        public static int Use { get { string[] all = Environment.GetCommandLineArgs(); int n = Array.IndexOf(all, "-port"); return n >= 0 && n + 1 < all.Length && int.TryParse(all[n + 1], out int port) ? port : Port; } }

        public sealed class Request
        {
            public string what, body;
            HttpListenerResponse to;
            internal Request(HttpListenerContext from)
            {
                what = from.Request.HttpMethod + " " + from.Request.Url.AbsolutePath;
                using (var read = new StreamReader(from.Request.InputStream, Encoding.UTF8)) body = read.ReadToEnd();
                to = from.Response;
            }
            public void Answer(string json, int code = 200) => Answer(Encoding.UTF8.GetBytes(json), "application/json", code);
            public void Answer(byte[] data, string kind, int code = 200)
            {
                try
                {
                    (to.StatusCode, to.ContentType, to.ContentLength64) = (code, kind, data.Length);
                    to.OutputStream.Write(data, 0, data.Length);
                    to.Close();
                }
                catch (Exception e) when (e is IOException or HttpListenerException or ObjectDisposedException or InvalidOperationException) { } // who asked is gone
            }
        }

        readonly HttpListener listener = new();
        readonly ConcurrentQueue<Request> waiting = new();

        readonly string key;
        /// <param name="keyFile">Where the key goes.</param>
        public Api(string keyFile)
        {
            listener.Prefixes.Add($"http://127.0.0.1:{Use}/");
            listener.Start();
            var random = new byte[32];
            using (var dice = System.Security.Cryptography.RandomNumberGenerator.Create()) dice.GetBytes(random);
            key = BitConverter.ToString(random).Replace("-", "");
            File.WriteAllText(keyFile, key);
            new Thread(Listen) { IsBackground = true }.Start();
        }

        void Listen()
        {
            while (listener.IsListening)
                try
                {
                    var asked = listener.GetContext();
                    bool ours = IPAddress.IsLoopback(asked.Request.RemoteEndPoint.Address) && asked.Request.Headers["Origin"] == null
                        && asked.Request.Headers["X-Porkshop-Key"] == key
                        && asked.Request.Headers["Host"] == $"127.0.0.1:{Use}" && asked.Request.ContentLength64 < 1 << 20;
                    if (ours) waiting.Enqueue(new Request(asked));
                    else { asked.Response.StatusCode = 403; asked.Response.Close(); }
                }
                catch (Exception e) when (e is IOException or HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
        }

        /// <summary>The next request, if there is one. The app answers them one by one, in between drawing.</summary>
        public bool Next(out Request request) => waiting.TryDequeue(out request);

        public void Dispose() => listener.Close();
    }
}
