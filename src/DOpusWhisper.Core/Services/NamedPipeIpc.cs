using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using DOpusWhisper.Core.Models;

namespace DOpusWhisper.Core.Services;

public sealed class NamedPipeIpcServer : IDisposable
{
    public static string GetPipeName()
    {
        var user = Environment.UserName;
        var safeUser = new string(user.Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-').ToArray());
        if (string.IsNullOrEmpty(safeUser)) safeUser = "user";
        return $"DOpusWhisper_IPC_{safeUser}";
    }

    private readonly string _pipeName;
    private CancellationTokenSource? _cts;
    private Task? _listenTask;

    public event EventHandler<IpcMessage>? MessageReceived;

    public NamedPipeIpcServer(string? pipeName = null)
    {
        _pipeName = pipeName ?? GetPipeName();
    }

    public void Start()
    {
        if (_listenTask is not null) return;
        _cts = new CancellationTokenSource();
        _listenTask = Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.In,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                using var reader = new StreamReader(server, Encoding.UTF8);
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(line))
                {
                    var msg = JsonSerializer.Deserialize<IpcMessage>(line, AtomicFileHelper.JsonOptions);
                    if (msg is not null)
                    {
                        MessageReceived?.Invoke(this, msg);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(100, ct).ConfigureAwait(false);
            }
        }
    }

    public static async Task<bool> TrySendAsync(IpcMessage message, string? pipeName = null, int timeoutMs = 600)
    {
        try
        {
            var targetPipe = pipeName ?? GetPipeName();
            await using var client = new NamedPipeClientStream(".", targetPipe, PipeDirection.Out, PipeOptions.Asynchronous);
            await client.ConnectAsync(timeoutMs).ConfigureAwait(false);

            var payload = JsonSerializer.Serialize(message, AtomicFileHelper.JsonOptions);
            await using var writer = new StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true };
            await writer.WriteLineAsync(payload).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _listenTask = null;
    }
}
