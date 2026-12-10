using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using SalahAIBridge.Commands;

namespace SalahAIBridge
{
    /// <summary>
    /// Loopback-only HTTP listener that exposes the open ArcGIS Pro session to the
    /// MCP server. One endpoint, <c>POST /cmd</c>, plus a <c>GET /health</c> for
    /// liveness. Loopback-only (127.0.0.1), no token — local use. This class only
    /// does transport, JSON (de)serialization and routing; each <see cref="ICommand"/>
    /// handler runs its Pro-SDK work on the Main CIM Thread via <c>QueuedTask.Run(...)</c>.
    ///
    /// Wire contract: docs/PROTOCOL.md. Every reply is the universal envelope
    /// <c>{"ok": true, "data": ...}</c> or <c>{"ok": false, "error": ...}</c>, so
    /// the agent sees one contract across all layers.
    ///
    /// No token does not mean "anything may call it": a web page open in the user's browser can also
    /// reach 127.0.0.1. A request that carries an <c>Origin</c> header (every browser sends one on a
    /// cross-site POST) or whose body is not declared as JSON is refused, so a page cannot post a
    /// <c>run_gp</c> with a simple form or a no-cors fetch.
    /// </summary>
    public sealed class BridgeServer
    {
        /// <summary>Bumped on breaking protocol changes; surfaced by <c>ping</c>.</summary>
        public const string ProtocolVersion = "1";

        /// <summary>The add-in's version (Config.daml), surfaced by <c>ping</c> so the client knows which
        /// commands exist.</summary>
        public const string AddinVersion = "0.1.9";

        /// <summary>A command is a small JSON document; anything larger is not ours.</summary>
        private const long MaxBodyBytes = 8 * 1024 * 1024;

        /// <summary>The last thing that went wrong in the transport itself (not in a command), with its time:
        /// shown by <c>ping</c>, because nothing else can tell why a connection was dropped.</summary>
        public static string LastTransportError { get; private set; }

        private static void Note(string where, Exception ex) =>
            LastTransportError = $"{DateTime.Now:HH:mm:ss} {where}: {ex.GetType().Name}: {ex.Message}";

        private readonly int _port;
        private readonly Dictionary<string, ICommand> _commands;

        private HttpListener _listener;
        private CancellationTokenSource _cts;

        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            // Payload keys are authored snake_case already — don't rename them.
            PropertyNamingPolicy = null,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            // an empty layer has NaN in its extent: say so as JSON rather than fail to answer
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };

        public BridgeServer(int port)
        {
            _port = port;
            _commands = new Dictionary<string, ICommand>(StringComparer.OrdinalIgnoreCase)
            {
                ["ping"]          = new PingCommand(),
                ["list_layers"]   = new ListLayersCommand(),
                ["zoom_to"]       = new ZoomToCommand(),
                ["query"]         = new QueryCommand(),
                ["run_gp"]        = new RunGpCommand(),
                ["add_layer"]     = new AddLayerCommand(),
                ["export_layout"] = new ExportLayoutCommand(),
                ["get_request"]   = new GetRequestCommand(),
                ["add_toolbox"]   = new AddToolboxCommand(),
                ["add_database"]  = new AddDatabaseCommand(),
                ["selection"]     = new SelectionCommand(),
                ["layer_info"]    = new LayerInfoCommand(),
                ["layer_set"]     = new LayerSetCommand(),
                ["edit_features"] = new EditFeaturesCommand(),
                ["edit_session"]  = new EditSessionCommand(),
            };
        }

        public int Port => _port;

        public bool IsListening => _listener?.IsListening == true;

        /// <summary>Bind the loopback prefix and start the accept loop.</summary>
        public void Start()
        {
            if (IsListening) return;

            _listener = new HttpListener();
            // Loopback only — never a routable interface. Binding a concrete
            // 127.0.0.1 host (not '+'/'*') avoids needing an admin URL ACL.
            _listener.Prefixes.Add($"http://127.0.0.1:{_port}/");
            _listener.Start();

            _cts = new CancellationTokenSource();
            _ = Task.Run(() => AcceptLoopAsync(_listener, _cts.Token));
        }

        /// <summary>Stop accepting and release the listener. Best effort.</summary>
        public void Stop()
        {
            try { _cts?.Cancel(); } catch { /* ignore */ }
            try { _listener?.Stop(); } catch { /* ignore */ }
            try { _listener?.Close(); } catch { /* ignore */ }
            _listener = null;
        }

        private async Task AcceptLoopAsync(HttpListener listener, CancellationToken ct)
        {
            int failures = 0;
            while (!ct.IsCancellationRequested && listener.IsListening)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await listener.GetContextAsync().ConfigureAwait(false);
                    failures = 0;
                }
                catch (Exception) when (ct.IsCancellationRequested || !listener.IsListening)
                {
                    break;                         // stopped on purpose
                }
                catch (Exception ex)
                {
                    // One bad connection must not end the loop while IsListening still says true
                    // (the bridge would look alive and answer nothing). Give up only if it keeps failing.
                    Note("accept", ex);
                    if (++failures > 20) break;
                    await Task.Delay(50).ConfigureAwait(false);
                    continue;
                }

                // Fan out so one slow handler can't block accepting the next request.
                _ = Task.Run(() => HandleAsync(ctx));
            }
        }

        private async Task HandleAsync(HttpListenerContext ctx)
        {
            try
            {
                var path = ctx.Request.Url?.AbsolutePath ?? "/";

                // A browser page: not a client of ours (see the class comment).
                if (!string.IsNullOrEmpty(ctx.Request.Headers["Origin"]))
                {
                    WriteJson(ctx, 403, Err("requests from a web page are not accepted"));
                    return;
                }

                // --- GET /health : liveness -----------------------------------
                if (ctx.Request.HttpMethod == "GET" &&
                    path.Equals("/health", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, 200, Ok("alive"));
                    return;
                }

                // --- only POST /cmd beyond this point -------------------------
                if (ctx.Request.HttpMethod != "POST" ||
                    !path.Equals("/cmd", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, 404, Err("not found"));
                    return;
                }
                string contentType = ctx.Request.ContentType ?? "";
                if (!contentType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, 415, Err("bad request: Content-Type must be application/json"));
                    return;
                }
                if (ctx.Request.ContentLength64 > MaxBodyBytes)
                {
                    WriteJson(ctx, 413, Err("bad request: the command is larger than 8 MB"));
                    return;
                }

                string body = await ReadBodyAsync(ctx.Request).ConfigureAwait(false);
                if (body == null)
                {
                    WriteJson(ctx, 413, Err("bad request: the command is larger than 8 MB"));
                    return;
                }

                JsonElement root;
                try
                {
                    using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
                    // Clone so the element stays valid after the document is disposed.
                    root = doc.RootElement.Clone();
                }
                catch (JsonException jx)
                {
                    WriteJson(ctx, 400, Err($"bad request: {jx.Message}"));
                    return;
                }
                if (root.ValueKind != JsonValueKind.Object)
                {
                    WriteJson(ctx, 400, Err("bad request: the body must be a JSON object {\"command\": ..., \"params\": {...}}"));
                    return;
                }

                string command = root.TryGetProperty("command", out var c) && c.ValueKind == JsonValueKind.String
                    ? c.GetString() : null;
                if (string.IsNullOrWhiteSpace(command))
                {
                    WriteJson(ctx, 400, Err("bad request: missing 'command'"));
                    return;
                }

                JsonElement @params = root.TryGetProperty("params", out var p) ? p : default;

                if (!_commands.TryGetValue(command, out var handler))
                {
                    // An older add-in talking to a newer server: say which add-in this is and what it knows.
                    WriteJson(ctx, 200, Err(
                        $"unknown command '{command}' (SalahAIBridge {AddinVersion} knows: " +
                        string.Join(", ", _commands.Keys.OrderBy(k => k)) + ")"));
                    return;
                }

                try
                {
                    object data = await handler.ExecuteAsync(@params).ConfigureAwait(false);
                    WriteJson(ctx, 200, Ok(data));
                }
                catch (Exception hx)
                {
                    // Handler threw (e.g. "Layer 'cities' not found.") -> app-level
                    // error envelope, still HTTP 200 per the protocol. "where" carries the first
                    // stack frame: a bare "Object reference not set" from run_gp could not be
                    // located without it.
                    while (hx is AggregateException agg && agg.InnerException != null) hx = agg.InnerException;
                    var err = Err(hx.Message, hx.GetType().Name);
                    string where = (hx.StackTrace ?? "").Split(new[] { '\n' }).Select(l => l.Trim())
                        .FirstOrDefault(l => l.StartsWith("at "));
                    if (where != null) err["where"] = where;
                    WriteJson(ctx, 200, err);
                }
            }
            catch (Exception ex)
            {
                Note("request", ex);
                try { WriteJson(ctx, 500, Err(ex.Message, ex.GetType().Name)); }
                catch (Exception ex2)
                {
                    Note("reply", ex2);
                    try { ctx.Response.Abort(); } catch { /* client went away */ }
                }
            }
        }

        /// <summary>The request body as text, or null when it is larger than <see cref="MaxBodyBytes"/>.</summary>
        private static async Task<string> ReadBodyAsync(HttpListenerRequest request)
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await request.InputStream.ReadAsync(chunk.AsMemory(0, chunk.Length)).ConfigureAwait(false)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxBodyBytes) return null;
            }
            return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length).TrimStart((char)0xFEFF);
        }

        // --- envelope builders ---------------------------------------------------

        private static Dictionary<string, object> Ok(object data) =>
            new() { ["ok"] = true, ["data"] = data };

        private static Dictionary<string, object> Err(string message, string type = null)
        {
            var d = new Dictionary<string, object> { ["ok"] = false, ["error"] = message };
            if (type != null) d["type"] = type;
            return d;
        }

        private static void WriteJson(HttpListenerContext ctx, int status, object envelope)
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOpts);
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            ctx.Response.ContentLength64 = bytes.Length;
            try
            {
                using var os = ctx.Response.OutputStream;
                os.Write(bytes, 0, bytes.Length);
            }
            finally
            {
                try { ctx.Response.Close(); } catch { /* already closed */ }
            }
        }
    }
}
