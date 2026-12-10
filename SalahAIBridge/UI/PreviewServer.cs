using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace SalahAIBridge
{
    /// <summary>
    /// The local preview of a generated web app: a static file server on 127.0.0.1, inside ArcGIS Pro.
    ///
    /// It replaces <c>python -m http.server</c>, which had three faults that were measured, not guessed:
    /// a second server started on a port that was already taken WITHOUT an error (two servers on one port:
    /// every request was answered by the old one, so the browser showed the previous project's app under a
    /// "generated and previewing" message); the browser was opened at once while Python needed 1.2 to 3.2 s
    /// before it listened; and the Python process outlived ArcGIS Pro. Here the port is bound before the
    /// browser opens (if it is taken, a free one is used), and the listener dies with the add-in.
    /// One preview at a time.
    /// </summary>
    internal static class PreviewServer
    {
        private static HttpListener _listener;
        private static string _root;

        public static string Url { get; private set; }
        public static bool IsRunning => _listener?.IsListening == true;

        private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
        {
            [".html"] = "text/html; charset=utf-8", [".htm"] = "text/html; charset=utf-8",
            [".js"] = "text/javascript; charset=utf-8", [".mjs"] = "text/javascript; charset=utf-8",
            [".css"] = "text/css; charset=utf-8", [".json"] = "application/json; charset=utf-8",
            [".map"] = "application/json; charset=utf-8", [".svg"] = "image/svg+xml", [".png"] = "image/png",
            [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".gif"] = "image/gif", [".webp"] = "image/webp",
            [".ico"] = "image/x-icon", [".txt"] = "text/plain; charset=utf-8", [".woff"] = "font/woff",
            [".woff2"] = "font/woff2", [".geojson"] = "application/geo+json; charset=utf-8",
        };

        /// <summary>Serve <paramref name="folder"/>; returns the address. Replaces any earlier preview.</summary>
        public static string Start(string folder, int preferredPort)
        {
            Stop();
            _root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

            foreach (int port in new[] { preferredPort, FreePort() })
            {
                var listener = new HttpListener();
                listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                try
                {
                    listener.Start();
                }
                catch (HttpListenerException)
                {
                    try { listener.Close(); } catch { /* ignore */ }
                    continue;                      // the port is taken: use a free one
                }
                _listener = listener;
                Url = $"http://127.0.0.1:{port}/";
                _ = Task.Run(() => LoopAsync(listener));
                return Url;
            }
            throw new InvalidOperationException("No local port could be opened for the preview.");
        }

        public static void Stop()
        {
            var listener = _listener;
            _listener = null;
            Url = null;
            try { listener?.Stop(); } catch { /* ignore */ }
            try { listener?.Close(); } catch { /* ignore */ }
        }

        private static int FreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private static async Task LoopAsync(HttpListener listener)
        {
            while (listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync().ConfigureAwait(false); }
                catch { if (!listener.IsListening) break; continue; }
                _ = Task.Run(() => Serve(ctx));
            }
        }

        private static void Serve(HttpListenerContext ctx)
        {
            try
            {
                string relative = Uri.UnescapeDataString(ctx.Request.Url?.AbsolutePath ?? "/").TrimStart('/');
                if (relative.Length == 0 || relative.EndsWith('/')) relative += "index.html";
                string path = Path.GetFullPath(Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar)));

                // only files inside the generated folder
                if (!path.StartsWith(_root, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                {
                    ctx.Response.StatusCode = 404;
                    ctx.Response.Close();
                    return;
                }

                byte[] bytes = File.ReadAllBytes(path);
                ctx.Response.ContentType = Types.TryGetValue(Path.GetExtension(path), out var type)
                    ? type : "application/octet-stream";
                ctx.Response.Headers["Cache-Control"] = "no-store";     // a regenerated app must show at once
                ctx.Response.ContentLength64 = bytes.Length;
                if (ctx.Request.HttpMethod != "HEAD")
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                ctx.Response.Close();
            }
            catch
            {
                try { ctx.Response.Abort(); } catch { /* the browser went away */ }
            }
        }
    }
}
