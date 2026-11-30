using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;

namespace PhotonBypass.Test.Initializer;

/// <summary>
/// The session rows the fake NAS plants in a router's User Manager (Docs/27 §9,
/// probes B and C): closed rows (Start + Stop) and open rows (Start only), spread
/// round-robin over the given users and sent by a few sockets in parallel. Whether
/// the router answers the packets — and on which of its RADIUS ports — is learned
/// from the first closed row, because seeding must not wait for answers that never
/// come. Closed rows go first; their session ids and the open rows' never collide.
/// </summary>
internal sealed class FakeNasSessions(
    IPAddress nasAddress, string sharedSecret, IReadOnlyList<IPEndPoint> radiusCandidates, IReadOnlyList<string> users)
{
    public const int DefaultParallelism = 4;

    /// <summary>Open rows are numbered from here, so their session ids stay apart from the closed rows'.</summary>
    private const int OpenRowBase = 0x7000_0000;

    private const uint ClosedSessionSeconds = 600;

    private static readonly TimeSpan PreflightTimeout = TimeSpan.FromSeconds(3);

    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan UnansweredPacing = TimeSpan.FromMilliseconds(1);

    private readonly string prefix = Guid.NewGuid().ToString("N")[..4];

    private bool? answers;

    private int closedRows;

    private int openRows;

    /// <summary>Result of one seeding pass: packets sent, answers received, and the time it took.</summary>
    public sealed record Report(int Packets, int Answered, TimeSpan Elapsed)
    {
        public int Unanswered => Packets - Answered;

        public double PacketsPerSecond => Elapsed.TotalSeconds > 0 ? Packets / Elapsed.TotalSeconds : 0;
    }

    public sealed record Row(string User, string SessionId);

    /// <summary>The RADIUS endpoint in use: the first candidate that answered, else the first candidate.</summary>
    public IPEndPoint Radius { get; private set; } = radiusCandidates[0];

    /// <summary>Null before the pre-flight row; then whether the router answers accounting packets at all.</summary>
    public bool? Answers => answers;

    /// <summary>The open rows in seeding order — what <see cref="StopOpenAsync"/> closes.</summary>
    public IReadOnlyList<Row> Open { get; private set; } = [];

    /// <summary>Plants <paramref name="rows"/> more closed sessions (Start + Stop each). The very first row is the pre-flight.</summary>
    public async Task<Report> AddClosedAsync(int rows, int parallelism = DefaultParallelism, CancellationToken ct = default)
    {
        if (rows < 1) return new Report(0, 0, TimeSpan.Zero);

        var watch = Stopwatch.StartNew();
        var preflight = answers is null;
        var answered = preflight ? await PreFlightAsync(ct) : 0;

        // the pre-flight row is the first of this pass, so the workers continue after it
        answered += await RowsAsync(Enumerable.Range(closedRows + (preflight ? 1 : 0), rows - (preflight ? 1 : 0)), parallelism, SendClosedRowAsync, ct);

        closedRows += rows;

        return new Report(rows * 2, answered, watch.Elapsed);
    }

    /// <summary>Plants <paramref name="rows"/> open sessions (Start only); they stay open until <see cref="StopOpenAsync"/>.</summary>
    public async Task<Report> AddOpenAsync(int rows, int parallelism = DefaultParallelism, CancellationToken ct = default)
    {
        if (answers is null)
        {
            throw new InvalidOperationException(
                "Plant closed rows first: their pre-flight packet decides whether the router answers accounting packets.");
        }

        var watch = Stopwatch.StartNew();
        var planted = new ConcurrentBag<Row>();

        var answered = await RowsAsync(Enumerable.Range(openRows, rows), parallelism, async (nas, row, ct) =>
        {
            var session = Session(row, open: true);
            var sent = await SendAsync(nas, AcctStatus.Start, session, row, stopped: false, ct);

            planted.Add(session);

            return sent ? 1 : 0;
        }, ct);

        openRows += rows;

        Open = [.. Open, .. planted.OrderBy(session => session.SessionId, StringComparer.Ordinal)];

        return new Report(rows, answered, watch.Elapsed);
    }

    /// <summary>Sends the Stop of every open session; each becomes a closed row.</summary>
    public async Task<Report> StopOpenAsync(CancellationToken ct = default)
    {
        var opened = Open;
        var watch = Stopwatch.StartNew();
        var answered = 0;

        using (var nas = NewNas())
        {
            for (var index = 0; index < opened.Count; index++)
            {
                if (await SendAsync(nas, AcctStatus.Stop, opened[index], OpenRowBase + index, stopped: true, ct)) answered++;
            }
        }

        Open = [];

        return new Report(opened.Count, answered, watch.Elapsed);
    }

    // The first closed row: its Start is awaited on every candidate port, so the mode and the port are learned
    // before anything is sent in bulk. Returns how many of its two packets were answered.
    private async Task<int> PreFlightAsync(CancellationToken ct)
    {
        var session = Session(0, open: false);
        var answered = 0;

        using var nas = NewNas();

        foreach (var candidate in radiusCandidates)
        {
            Radius = candidate;

            if (await nas.AccountingAsync(candidate, AcctStatus.Start, session.User, session.SessionId, Counters(0, stopped: false), PreflightTimeout, ct) != null)
            {
                answered++;
                break;
            }
        }

        answers = answered > 0;

        if (await SendAsync(nas, AcctStatus.Stop, session, 0, stopped: true, ct)) answered++;

        return answered;
    }

    private async Task<int> RowsAsync(IEnumerable<int> rows, int parallelism, Func<FakeNas, int, CancellationToken, Task<int>> body, CancellationToken ct)
    {
        var queue = new ConcurrentQueue<int>(rows);

        var workers = Enumerable.Range(0, Math.Max(1, parallelism)).Select(async _ =>
        {
            using var nas = NewNas();

            var answered = 0;

            while (queue.TryDequeue(out var row)) answered += await body(nas, row, ct);

            return answered;
        });

        return (await Task.WhenAll(workers)).Sum();
    }

    private async Task<int> SendClosedRowAsync(FakeNas nas, int row, CancellationToken ct)
    {
        var session = Session(row, open: false);
        var answered = 0;

        if (await SendAsync(nas, AcctStatus.Start, session, row, stopped: false, ct)) answered++;

        if (await SendAsync(nas, AcctStatus.Stop, session, row, stopped: true, ct)) answered++;

        return answered;
    }

    // Acknowledged mode waits for every answer; unanswered mode just sends and keeps a slow enough pace for the router
    private async Task<bool> SendAsync(FakeNas nas, AcctStatus status, Row session, long row, bool stopped, CancellationToken ct)
    {
        var counters = Counters(row, stopped);

        if (answers == true)
            return await nas.AccountingAsync(Radius, status, session.User, session.SessionId, counters, AnswerTimeout, ct) != null;

        await nas.SendAccountingAsync(Radius, status, session.User, session.SessionId, counters, ct);

        await Task.Delay(UnansweredPacing, ct);

        return false;
    }

    private Row Session(long row, bool open) =>
        new(users[(int)(row % users.Count)], $"{prefix}{(open ? OpenRowBase + row : row):x8}");

    private static NasAccounting Counters(long row, bool stopped) =>
        new(1_000_000 + row + (stopped ? 11_000_000 : 0), 2_000_000 + row + (stopped ? 22_000_000 : 0), stopped ? ClosedSessionSeconds : 0);

    private FakeNas NewNas() => new(nasAddress, sharedSecret);
}
