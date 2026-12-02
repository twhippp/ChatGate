using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using ChatGate.Models;

namespace ChatGate.Services;

public class PythonBridge : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly ConcurrentDictionary<string, Process> _processes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<Process, byte> _intentionalStops = new();
    private readonly List<Task> _pendingStops = [];
    private readonly object _stopLock = new();

    public event Action<string>? MessageReceived;
    public event Action<string, double, bool>? StatsUpdated;
    public event Action<string, string>? StatusChanged;
    public event Action<string>? Disconnected;

    public void StartYouTube(string handle, double threshold, string bypass, FilterSettings filters)
    {
        StartProcess("youtube", "youtube_chat.py", handle, threshold, bypass, filters);
    }

    public void StartTikTok(string handle, double threshold, string bypass, FilterSettings filters)
    {
        StartProcess("tiktok", "tiktok_chat.py", handle, threshold, bypass, filters);
    }

    public void StopYouTube() => StopProcess("youtube");
    public void StopTikTok() => StopProcess("tiktok");

    public void StopAll()
    {
        StopProcess("youtube");
        StopProcess("tiktok");
    }

    private void StartProcess(string platform, string scriptName, string handle, double threshold, string bypass, FilterSettings filters)
    {
        StopProcess(platform);

        string pythonExe = FindPython();
        string scriptPath = Path.Combine(AppContext.BaseDirectory, "Python", scriptName);

        var startInfo = new ProcessStartInfo
        {
            FileName = pythonExe,
            Arguments = $"\"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            HandleLine(platform, e.Data);
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
                Debug.WriteLine($"[PythonBridge:{platform}] stderr: {e.Data}");
        };

        process.Exited += (_, _) =>
        {
            // A replaced process must not evict the one that replaced it.
            bool current = _processes.TryGetValue(platform, out var registered) && ReferenceEquals(registered, process);
            if (current) _processes.TryRemove(platform, out _);

            bool intentional = _intentionalStops.TryRemove(process, out _);

            try { process.Dispose(); } catch { }

            // A stop we asked for stays stopped; an unexpected exit still reconnects.
            if (current && !intentional)
                Disconnected?.Invoke(platform);
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        _processes[platform] = process;

        var connectCmd = new
        {
            cmd = "connect",
            channel = handle,
            threshold,
            bypass,
            filters
        };

        SendCommand(platform, connectCmd);
    }

    private void StopProcess(string platform)
    {
        if (!_processes.TryRemove(platform, out var process)) return;

        // Mark before anything else: the exit handler must not schedule a reconnect.
        _intentionalStops[process] = 0;

        var stop = Task.Run(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    // The graceful disconnect is only delivered if it is sent before the
                    // process is forgotten, which is why this no longer goes through
                    // SendCommand (it looks the process up in the dictionary).
                    string json = JsonSerializer.Serialize(new { cmd = "disconnect" }, JsonOpts);
                    process.StandardInput.WriteLine(json);
                    process.StandardInput.Flush();
                }

                if (!process.WaitForExit(2000))
                    process.Kill(entireProcessTree: true);
            }
            catch { }
            finally
            {
                _intentionalStops.TryRemove(process, out _);
                try { process.Dispose(); } catch { }
            }
        });

        lock (_stopLock) _pendingStops.Add(stop);
        stop.ContinueWith(t =>
        {
            lock (_stopLock) _pendingStops.Remove(t);
        }, TaskScheduler.Default);
    }

    private void SendCommand(string platform, object command)
    {
        if (!_processes.TryGetValue(platform, out var process)) return;
        if (process.HasExited) return;

        try
        {
            string json = JsonSerializer.Serialize(command, JsonOpts);
            process.StandardInput.WriteLine(json);
            process.StandardInput.Flush();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PythonBridge:{platform}] SendCommand failed: {ex.Message}");
        }
    }

    private void HandleLine(string platform, string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;

        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;

            if (!root.TryGetProperty("type", out var typeProp)) return;
            string type = typeProp.GetString() ?? "";

            switch (type)
            {
                case "chat":
                    if (root.TryGetProperty("html", out var htmlProp))
                        MessageReceived?.Invoke(htmlProp.GetString() ?? "");
                    break;

                case "stats":
                    double mps = 0;
                    bool filtering = false;
                    if (root.TryGetProperty("mps", out var mpsProp))
                        mps = mpsProp.GetDouble();
                    if (root.TryGetProperty("filtering", out var filterProp))
                        filtering = filterProp.GetBoolean();
                    StatsUpdated?.Invoke(platform, mps, filtering);
                    break;

                case "status":
                    if (root.TryGetProperty("text", out var textProp))
                        StatusChanged?.Invoke(platform, textProp.GetString() ?? "");
                    break;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PythonBridge:{platform}] JSON parse error: {ex.Message}");
        }
    }

    private static string FindPython()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "python3",
                Arguments = "--version",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(2000);
            if (p != null && p.ExitCode == 0) return "python3";
        }
        catch { }

        return "python";
    }

    public void Dispose()
    {
        StopAll();

        // Do not let a sidecar outlive the app; the graceful stop above runs off the UI thread.
        Task[] pending;
        lock (_stopLock) pending = [.. _pendingStops];
        try { Task.WaitAll(pending, 3000); } catch { }

        GC.SuppressFinalize(this);
    }
}
