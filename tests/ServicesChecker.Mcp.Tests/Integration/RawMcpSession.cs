using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ServicesChecker.Mcp.Tests.Integration;

/// <summary>
/// A minimal MCP client over the standard handles of a real <c>ServicesChecker.exe --mcp</c> process. It reads the
/// raw bytes of standard output and checks every line: UTF-8 without a byte order mark, one JSON-RPC 2.0 message.
/// Anything else is kept in <see cref="InvalidLines"/>, so a test can prove that standard output carries only the protocol.
/// </summary>
internal sealed class RawMcpSession : IDisposable
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly Process _process;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly List<string> _lines = [];
    private readonly List<string> _invalidLines = [];
    private readonly StringBuilder _standardError = new();
    private readonly Task _reader;
    private long _nextId;

    private RawMcpSession(Process process)
    {
        _process = process;
        _process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null)
                return;
            lock (_standardError)
                _standardError.AppendLine(e.Data);
        };
        _process.BeginErrorReadLine();
        _reader = Task.Run(ReadOutputAsync);
    }

    public int ProcessId => _process.Id;

    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_lines)
                return [.. _lines];
        }
    }

    public IReadOnlyList<string> InvalidLines
    {
        get
        {
            lock (_lines)
                return [.. _invalidLines];
        }
    }

    public string StandardError
    {
        get
        {
            lock (_standardError)
                return _standardError.ToString();
        }
    }

    public static RawMcpSession Start(
        string executable, string workingDirectory, IReadOnlyDictionary<string, string>? environment = null)
    {
        var info = new ProcessStartInfo(executable)
        {
            ArgumentList = { "--mcp" },
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            UseShellExecute = false,
            CreateNoWindow = true
        };
        // The profile path of the machine running the tests must not leak into the test configuration.
        info.Environment.Remove("SERVICESCHECKER_PROFILE");
        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
            info.Environment[name] = value;
        return new RawMcpSession(Process.Start(info) ?? throw new InvalidOperationException("ServicesChecker.exe did not start"));
    }

    /// <summary>Runs the initialize handshake; returns the result of <c>initialize</c>.</summary>
    public async Task<JsonElement> InitializeAsync()
    {
        var result = await RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "integration-test", ["version"] = "1.0" }
        });
        Send(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" });
        return result;
    }

    public async Task<JsonElement> RequestAsync(string method, JsonObject? parameters = null, TimeSpan? timeout = null) =>
        await WaitForResponseAsync(SendRequest(method, parameters), timeout);

    /// <summary>Sends a request without waiting for the answer; returns its id.</summary>
    public long SendRequest(string method, JsonObject? parameters = null)
    {
        var id = Interlocked.Increment(ref _nextId);
        _pending[id] = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
        if (parameters is not null)
            message["params"] = parameters;
        Send(message);
        return id;
    }

    public long SendToolCall(string tool, JsonObject? arguments = null) =>
        SendRequest("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = arguments ?? new JsonObject() });

    public async Task<ToolCallResult> CallToolAsync(string tool, JsonObject? arguments = null, TimeSpan? timeout = null) =>
        ToolCallResult.From(await WaitForResponseAsync(SendToolCall(tool, arguments), timeout));

    public async Task<JsonElement> WaitForResponseAsync(long id, TimeSpan? timeout = null)
    {
        try
        {
            return await _pending[id].Task.WaitAsync(timeout ?? DefaultTimeout);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"no answer to request {id}. Standard error:\n{StandardError}");
        }
    }

    /// <summary>Closes standard input: the client ends the session.</summary>
    public void CloseInput() => _process.StandardInput.Close();

    public async Task<int> WaitForExitAsync(TimeSpan? timeout = null)
    {
        await _process.WaitForExitAsync().WaitAsync(timeout ?? DefaultTimeout);
        await _reader.WaitAsync(DefaultTimeout);
        return _process.ExitCode;
    }

    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
                _process.Kill(entireProcessTree: true);
            _process.WaitForExit(10_000);
        }
        catch (InvalidOperationException)
        {
            // already gone
        }

        _process.Dispose();
    }

    private void Send(JsonObject message)
    {
        _process.StandardInput.Write(message.ToJsonString() + "\n");
        _process.StandardInput.Flush();
    }

    private async Task ReadOutputAsync()
    {
        var stream = _process.StandardOutput.BaseStream;
        var buffer = new byte[8192];
        var line = new List<byte>();
        int read;
        while ((read = await stream.ReadAsync(buffer)) > 0)
        {
            for (var i = 0; i < read; i++)
            {
                if (buffer[i] == (byte)'\n')
                {
                    HandleLine([.. line]);
                    line.Clear();
                }
                else
                {
                    line.Add(buffer[i]);
                }
            }
        }

        if (line.Count > 0)
            HandleLine([.. line]);

        foreach (var pending in _pending.Values)
            pending.TrySetException(new InvalidOperationException($"the server closed its output. Standard error:\n{StandardError}"));
    }

    private void HandleLine(byte[] bytes)
    {
        string text;
        try
        {
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                throw new FormatException("byte order mark");
            text = StrictUtf8.GetString(bytes).TrimEnd('\r');
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            lock (_lines)
                _invalidLines.Add($"<{ex.Message}> {Convert.ToHexString(bytes)}");
            return;
        }

        lock (_lines)
            _lines.Add(text);

        JsonElement message;
        try
        {
            using var document = JsonDocument.Parse(text);
            message = document.RootElement.Clone();
            if (message.ValueKind != JsonValueKind.Object
                || !message.TryGetProperty("jsonrpc", out var version) || version.GetString() != "2.0"
                || !(message.TryGetProperty("id", out _) || message.TryGetProperty("method", out _)))
            {
                throw new JsonException("not a JSON-RPC 2.0 message");
            }
        }
        catch (JsonException)
        {
            lock (_lines)
                _invalidLines.Add(text);
            return;
        }

        if (message.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number
            && !message.TryGetProperty("method", out _)
            && _pending.TryGetValue(id.GetInt64(), out var pending))
        {
            if (message.TryGetProperty("error", out var error))
                pending.TrySetException(new InvalidOperationException($"JSON-RPC error: {error}"));
            else
                pending.TrySetResult(message.GetProperty("result"));
        }
    }
}

/// <summary>The text and error flag of a <c>tools/call</c> result.</summary>
internal sealed record ToolCallResult(string Text, bool IsError)
{
    public static ToolCallResult From(JsonElement result)
    {
        var text = string.Join("\n", result.GetProperty("content").EnumerateArray()
            .Where(c => c.GetProperty("type").GetString() == "text")
            .Select(c => c.GetProperty("text").GetString()));
        var isError = result.TryGetProperty("isError", out var flag) && flag.ValueKind == JsonValueKind.True;
        return new ToolCallResult(text, isError);
    }
}
