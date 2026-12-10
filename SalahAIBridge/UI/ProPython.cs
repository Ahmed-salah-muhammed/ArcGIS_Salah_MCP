using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SalahAIBridge
{
    /// <summary>
    /// Runs the Python side of the ribbon buttons. The ArcGIS Pro .NET SDK has no publishing API and the web
    /// app generator is Python, so Publish, Create Web App, Create Dashboard and Deploy shell out to ArcGIS
    /// Pro's Python. This is the one place that knows how (it used to be copied into four files):
    /// <list type="bullet">
    /// <item>which interpreter: the ARCGIS_PRO_PYTHON variable, then Pro's ACTIVE environment
    /// (proenv.txt), then the default arcgispro-py3;</item>
    /// <item>UTF-8 on every pipe. Python's piped stdout otherwise uses the machine's ANSI code page with
    /// strict errors, and a layer with an Arabic name failed with "'charmap' codec can't encode" on an
    /// English-locale Windows before the publish even started;</item>
    /// <item>secrets and long text go in on stdin as JSON, never on the command line;</item>
    /// <item>progress lines (<c>SALAH_PROGRESS:</c>) are passed on as they arrive and the one result line
    /// (<c>SALAH_RESULT:</c>) is parsed; stdout and stderr are both drained, so a chatty library cannot
    /// block the child;</item>
    /// <item>the work can be cancelled, and nothing started here outlives ArcGIS Pro.</item>
    /// </list>
    /// </summary>
    internal static class ProPython
    {
        public const string ProgressMarker = "SALAH_PROGRESS:";
        public const string ResultMarker = "SALAH_RESULT:";
        private const string DefaultPython = @"C:\Program Files\ArcGIS\Pro\bin\Python\envs\arcgispro-py3\python.exe";

        private static readonly object Gate = new();
        private static readonly HashSet<Process> Running = new();

        public sealed class Result
        {
            public bool Ok;
            public bool Cancelled;
            /// <summary>The <c>data</c> of the result envelope (or the whole result when it is not an envelope).</summary>
            public JsonElement Data;
            /// <summary>One sentence for the user.</summary>
            public string Error;
            /// <summary>The raw output behind it (a traceback), for the Details expander.</summary>
            public string Details;
        }

        /// <summary>Every interpreter worth trying, best first.</summary>
        public static List<string> Candidates()
        {
            var list = new List<string>();
            void Add(string path)
            {
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path) &&
                    !list.Contains(path, StringComparer.OrdinalIgnoreCase))
                    list.Add(path);
            }

            Add(Environment.GetEnvironmentVariable("ARCGIS_PRO_PYTHON"));
            Add(Environment.GetEnvironmentVariable("CLI_ANYTHING_ARCGIS_PYTHON"));

            string bin = null;
            try { bin = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule?.FileName); }
            catch { /* MainModule can be inaccessible */ }

            // Pro's active environment: a user who cloned arcgispro-py3 and installed the package there.
            foreach (var proenv in new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ESRI", "conda", "envs", "proenv.txt"),
                bin == null ? null : Path.Combine(bin, "Python", "proenv.txt"),
            })
            {
                try
                {
                    if (proenv != null && File.Exists(proenv))
                        Add(Path.Combine(File.ReadAllText(proenv).Trim(), "python.exe"));
                }
                catch { /* unreadable: the default environment is still tried */ }
            }

            if (bin != null) Add(Path.Combine(bin, "Python", "envs", "arcgispro-py3", "python.exe"));
            Add(DefaultPython);
            return list;
        }

        /// <summary>Run <c>python -m module</c> with <paramref name="payload"/> as JSON on stdin.</summary>
        public static Task<Result> RunModuleAsync(string module, object payload, Action<string> onProgress,
            CancellationToken cancel) =>
            RunAsync(new[] { "-m", module }, JsonSerializer.Serialize(payload), onProgress, cancel);

        /// <summary>Run a script file with <paramref name="payload"/> as JSON on stdin.</summary>
        public static Task<Result> RunScriptAsync(string scriptPath, object payload, Action<string> onProgress,
            CancellationToken cancel) =>
            RunAsync(new[] { scriptPath }, JsonSerializer.Serialize(payload), onProgress, cancel);

        private static async Task<Result> RunAsync(string[] args, string stdin, Action<string> onProgress,
            CancellationToken cancel)
        {
            var candidates = Candidates();
            if (candidates.Count == 0)
                return new Result
                {
                    Error = "ArcGIS Pro's Python was not found.",
                    Details = "Set the environment variable ARCGIS_PRO_PYTHON to the full path of python.exe in the " +
                              "arcgispro-py3 environment, then restart ArcGIS Pro.",
                };

            Result last = null;
            foreach (var python in candidates)
            {
                last = await RunOnceAsync(python, args, stdin, onProgress, cancel);
                // The package is installed in ONE environment; if this one does not have it, try the next.
                bool missingPackage = !last.Ok && !last.Cancelled &&
                    (last.Details ?? "").Contains("No module named 'arcgis_pro_salah_mcp", StringComparison.OrdinalIgnoreCase);
                if (!missingPackage) return last;
            }

            last.Error = "The Salah MCP Python package is not installed in ArcGIS Pro's Python.";
            last.Details = "Install it once, from the folder you cloned:\n\n" +
                           $"\"{candidates[0]}\" -m pip install -e \".[portal]\"\n\n" + last.Details;
            return last;
        }

        private static async Task<Result> RunOnceAsync(string python, string[] args, string stdin,
            Action<string> onProgress, CancellationToken cancel)
        {
            var utf8 = new UTF8Encoding(false);
            var psi = new ProcessStartInfo
            {
                FileName = python,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = utf8,
                StandardErrorEncoding = utf8,
                StandardInputEncoding = utf8,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var arg in args) psi.ArgumentList.Add(arg);
            psi.Environment["PYTHONIOENCODING"] = "utf-8";
            psi.Environment["PYTHONUTF8"] = "1";
            psi.Environment["PYTHONUNBUFFERED"] = "1";

            using var proc = new Process { StartInfo = psi };
            try { proc.Start(); }
            catch (Exception ex)
            {
                return new Result { Error = "ArcGIS Pro's Python could not be started.", Details = $"{python}\n{ex.Message}" };
            }
            lock (Gate) Running.Add(proc);
            using var registration = cancel.Register(() => Kill(proc));

            try
            {
                var errTask = proc.StandardError.ReadToEndAsync();
                try
                {
                    await proc.StandardInput.WriteAsync(stdin ?? "");
                    proc.StandardInput.Close();
                }
                catch (IOException) { /* the child died before reading: its stderr says why */ }

                string resultJson = null;
                var other = new StringBuilder();
                string line;
                while ((line = await proc.StandardOutput.ReadLineAsync()) != null)
                {
                    if (line.StartsWith(ProgressMarker, StringComparison.Ordinal))
                        onProgress?.Invoke(line[ProgressMarker.Length..]);
                    else if (line.StartsWith(ResultMarker, StringComparison.Ordinal))
                        resultJson = line[ResultMarker.Length..];
                    else if (other.Length < 4000)
                        other.AppendLine(line);
                }
                string stderr = await errTask;
                await proc.WaitForExitAsync();

                if (cancel.IsCancellationRequested)
                    return new Result { Cancelled = true, Error = "Cancelled." };

                if (string.IsNullOrWhiteSpace(resultJson))
                {
                    string raw = (string.IsNullOrWhiteSpace(stderr) ? other.ToString() : stderr).Trim();
                    return new Result { Error = Explain(raw), Details = raw.Length == 0 ? "(Python gave no output.)" : raw };
                }

                try
                {
                    using var doc = JsonDocument.Parse(resultJson.Trim());
                    var root = doc.RootElement.Clone();
                    if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("ok", out var ok) &&
                        (ok.ValueKind == JsonValueKind.True || ok.ValueKind == JsonValueKind.False))
                    {
                        if (ok.GetBoolean())
                            return new Result { Ok = true, Data = root.TryGetProperty("data", out var d) ? d : default };
                        string error = root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String
                            ? e.GetString() : "The operation failed.";
                        return new Result { Error = error, Data = root };
                    }
                    return new Result { Ok = true, Data = root };
                }
                catch (JsonException jx)
                {
                    return new Result { Error = "Python's answer could not be read.", Details = jx.Message + "\n" + resultJson };
                }
            }
            finally
            {
                lock (Gate) Running.Remove(proc);
            }
        }

        /// <summary>The last line of a traceback is the message; a few common ones get plain words.</summary>
        private static string Explain(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Python stopped without saying why.";
            if (raw.Contains("No module named 'arcgis'", StringComparison.OrdinalIgnoreCase))
                return "The ArcGIS API for Python is not installed in ArcGIS Pro's Python.";
            if (raw.Contains("No module named", StringComparison.OrdinalIgnoreCase))
                return "A Python package is missing in ArcGIS Pro's Python.";
            if (raw.Contains("getaddrinfo failed", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains("Max retries exceeded", StringComparison.OrdinalIgnoreCase))
                return "The portal or GitHub could not be reached. Check the internet connection.";
            string lastLine = raw.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? raw;
            return lastLine.Length > 300 ? lastLine[..300] + "…" : lastLine;
        }

        private static void Kill(Process proc)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); }
            catch { /* already gone */ }
        }

        /// <summary>Stop every child still running: called when ArcGIS Pro unloads the add-in.</summary>
        public static void KillAll()
        {
            List<Process> procs;
            lock (Gate) procs = Running.ToList();
            foreach (var proc in procs) Kill(proc);
        }
    }

    /// <summary>
    /// What one ribbon action hands to the next within a session: Publish returns item ids, Create Web App
    /// needs one; Create Web App writes a folder, Deploy pushes it. They used to be copied by hand from a
    /// browser, and Deploy's default folder was not the folder just generated.
    /// </summary>
    internal static class Session
    {
        public static string LastWebMapId;
        public static List<string> LastLayerItemIds = new();
        public static string LastOutputDir;
        public static string LastAppKind;          // "web app" | "dashboard"
        public static readonly Dictionary<string, string> Remembered = new(StringComparer.OrdinalIgnoreCase);

        public static string Recall(string key, string fallback) =>
            Remembered.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;

        public static void Remember(string key, string value) => Remembered[key] = value ?? "";
    }
}
