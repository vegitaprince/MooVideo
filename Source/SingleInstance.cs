using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace MooVideo;

public sealed class SingleInstance : IDisposable
{
    const string DefaultMutexName = "Local\\MooVideo_SingleInstance_v1";
    const string DefaultPipeName = "MooVideo_SingleInstance_Pipe_v1";

    readonly Mutex? mutex;
    readonly bool ownsMutex;
    CancellationTokenSource? listenCts;
    bool disposed;

    public SingleInstance()
    {
    }

    SingleInstance(Mutex mutex, bool ownsMutex)
    {
        this.mutex = mutex;
        this.ownsMutex = ownsMutex;
    }

    public static SingleInstance? TryAcquireOrForward(string[] args)
    {
        Mutex mutex;
        bool createdNew;
        try
        {
            mutex = new Mutex(true, DefaultMutexName, out createdNew);
        }
        catch (AbandonedMutexException)
        {
            mutex = new Mutex(true, DefaultMutexName, out createdNew);
            createdNew = true;
        }
        catch
        {
            return new SingleInstance();
        }

        if (createdNew)
        {
            return new SingleInstance(mutex, ownsMutex: true);
        }

        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (TryForward(DefaultPipeName, args, timeoutMs: 500))
            {
                mutex.Dispose();
                return null;
            }
            Thread.Sleep(150);
        }

        // If the existing instance holds the mutex but cannot accept messages (e.g., exiting),
        // avoid blocking the user from opening the app while not leaking the mutex handle.
        mutex.Dispose();
        return new SingleInstance();
    }

    public static bool TryForward(string pipeName, string[] args, int timeoutMs = 1500)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out);
            client.Connect(timeoutMs);
            string payload = JsonSerializer.Serialize(args) + "\n";
            byte[] bytes = Encoding.UTF8.GetBytes(payload);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void StartListening(Action<string[]> onMessage, string? customPipeName = null)
    {
        Stop();
        string pipeName = customPipeName ?? DefaultPipeName;
        var cts = new CancellationTokenSource();
        listenCts = cts;
        var token = cts.Token;

        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        pipeName,
                        PipeDirection.In,
                        NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(token);
                    using var reader = new StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                    string? line = await reader.ReadLineAsync(token);
                    if (!string.IsNullOrEmpty(line))
                    {
                        var received = JsonSerializer.Deserialize<string[]>(line);
                        if (received != null) onMessage(received);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch
                {
                    try { await Task.Delay(100, token); } catch { break; }
                }
            }
        }, token);
    }

    public void Stop()
    {
        var cts = Interlocked.Exchange(ref listenCts, null);
        if (cts != null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Stop();
        if (mutex != null)
        {
            if (ownsMutex)
            {
                try { mutex.ReleaseMutex(); } catch { }
            }
            mutex.Dispose();
        }
    }
}
