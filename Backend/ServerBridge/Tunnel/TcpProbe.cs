using System.Net.Sockets;

namespace PhotonBypass.ServerBridge.Tunnel;

internal readonly record struct TcpProbeResult(bool Passed, int Milliseconds, string? Error);

/// <summary>
/// One outbound TCP connect with a bounded wait and an immediate close:
/// the <c>tcp</c> step of the connection test (Docs/25 D9).
/// </summary>
internal static class TcpProbe
{
    public static async Task<TcpProbeResult> ConnectAsync(
        string host, int port, TimeSpan timeout, TimeProvider time_provider, CancellationToken ct)
    {
        var started = time_provider.GetTimestamp();

        string? error = null;

        try
        {
            using var client = new TcpClient();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);

            limit.CancelAfter(timeout);

            await client.ConnectAsync(host, port, limit.Token);
        }
        catch (SocketException failure)
        {
            error = failure.SocketErrorCode.ToString();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            error = "Timeout";
        }
        catch (Exception failure)
        {
            error = failure.GetType().Name;
        }

        return new TcpProbeResult(
            error == null,
            (int)time_provider.GetElapsedTime(started).TotalMilliseconds,
            error);
    }
}
