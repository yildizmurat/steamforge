using System.Net.Sockets;
using System.Text;

namespace SteamForge.Core.Ipc;

/// <summary>
/// Receive loops shared by the IPC server and MatchHub. A single client that resets its connection must never
/// end the loop, because the server would then stay up without answering anyone.
/// </summary>
public static class SocketLoops
{
    /// <summary>Accepts clients until <paramref name="ct"/> is cancelled or the listener is stopped.</summary>
    public static async Task AcceptAsync(TcpListener listener, Func<TcpClient, Task> handle, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
            catch (SocketException ex) when (!ct.IsCancellationRequested)
            {
                if (ex.SocketErrorCode is not (SocketError.ConnectionReset or SocketError.ConnectionAborted))
                    await PauseAsync(ct).ConfigureAwait(false); // e.g. out of handles: do not spin.
                continue;
            }
            catch { break; }
            _ = Task.Run(() => handle(client), ct);
        }
    }

    /// <summary>Answers LAN discovery probes until <paramref name="ct"/> is cancelled or the socket is closed.</summary>
    public static async Task AnswerProbesAsync(UdpClient udp, Func<byte[]> buildReply, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var probe = await udp.ReceiveAsync(ct).ConfigureAwait(false);
                var text = Encoding.UTF8.GetString(probe.Buffer);
                if (text.Contains("steamforge", StringComparison.OrdinalIgnoreCase) && text.Contains("probe", StringComparison.OrdinalIgnoreCase))
                    await udp.SendAsync(buildReply(), probe.RemoteEndPoint, ct).ConfigureAwait(false);
            }
            catch (SocketException ex) when (!ct.IsCancellationRequested)
            {
                // Windows reports ConnectionReset on the next receive when an earlier reply hit a closed port.
                if (ex.SocketErrorCode != SocketError.ConnectionReset) await PauseAsync(ct).ConfigureAwait(false);
            }
            catch { break; }
        }
    }

    private static async Task PauseAsync(CancellationToken ct)
    {
        try { await Task.Delay(100, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
    }
}
