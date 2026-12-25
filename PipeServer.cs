/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: https://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace SiaUpdater;

/// <summary>
/// Локальный именованный канал \\.\pipe\sia.updater без IP-портов.
/// Протокол: одна строка JSON — запрос, одна строка JSON — ответ.
/// </summary>
public sealed class UpdaterPipe : IDisposable
{
    public const string PipeName = "sia.updater";
    private readonly CancellationTokenSource _stop = new();
    private Func<JsonObject, CancellationToken, Task<JsonObject>>? _handler;
    private int _connections;
    public bool Listening { get; private set; }
    public int Connections => Volatile.Read(ref _connections);
    public event Action? StateChanged;

    public UpdaterPipe(Func<JsonObject, CancellationToken, Task<JsonObject>> handler)
    {
        _handler = handler;
    }

    public void Start()
    {
        _ = Task.Run(LoopAsync);
        Log.Write("канал: \\\\.\\pipe\\" + PipeName + " запущен");
    }

    private async Task LoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 6, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                Listening = true;
                StateChanged?.Invoke();
                await server.WaitForConnectionAsync(_stop.Token);
                var accepted = server;
                server = null;
                Interlocked.Increment(ref _connections);
                StateChanged?.Invoke();
                _ = Task.Run(async () =>
                {
                    try { await ServeAsync(accepted); }
                    finally
                    {
                        Interlocked.Decrement(ref _connections);
                        StateChanged?.Invoke();
                    }
                });
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                try { server?.Dispose(); } catch { }
                if (!_stop.IsCancellationRequested) Log.Write("канал: " + ex.Message);
                await Task.Delay(250);
            }
        }
        Listening = false;
        StateChanged?.Invoke();
    }

    private async Task ServeAsync(NamedPipeServerStream server)
    {
        try
        {
            using var reader = new StreamReader(server, new UTF8Encoding(false), false, 8192, leaveOpen: true);
            using var writer = new StreamWriter(server, new UTF8Encoding(false), 8192, leaveOpen: true) { AutoFlush = true };
            while (server.IsConnected && !_stop.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync();
                if (line is null) break;
                if (line.Trim().Length == 0) continue;
                JsonObject answer;
                try
                {
                    var request = JsonNode.Parse(line) as JsonObject ?? new JsonObject();
                    answer = _handler is null
                        ? new JsonObject { ["ok"] = false, ["error"] = "handler not ready" }
                        : await _handler(request, _stop.Token);
                }
                catch (Exception ex)
                {
                    answer = new JsonObject { ["ok"] = false, ["error"] = ex.Message };
                }
                await writer.WriteLineAsync(answer.ToJsonString(new System.Text.Json.JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                }));
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            try { server.Dispose(); } catch { }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
