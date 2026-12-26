using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace PhotonBypass.Test.Initializer;

/// <summary>Value of the <c>Acct-Status-Type</c> attribute (RFC 2866 §5.1).</summary>
internal enum AcctStatus : byte
{
    Start = 1,

    Stop = 2,

    InterimUpdate = 3,
}

/// <summary>The counters of one accounting packet: <c>Acct-Input-Octets</c>, <c>Acct-Output-Octets</c> and <c>Acct-Session-Time</c>.</summary>
internal sealed record NasAccounting(long InputOctets, long OutputOctets, uint SessionSeconds);

/// <summary>
/// One RADIUS answer: <see cref="Code"/> (5 = Accounting-Response, 2 = Access-Accept,
/// 3 = Access-Reject), the router <see cref="Address"/> and <see cref="Port"/> that sent
/// it, the <see cref="RoundTrip"/>, whether its Response Authenticator verifies against
/// the secret the request was signed with, and the same for its <c>Message-Authenticator</c>
/// (null: none sent).
/// </summary>
internal sealed record RadiusReply(int Code, IPAddress Address, int Port, TimeSpan RoundTrip, bool AuthenticatorValid, bool? MessageAuthenticatorValid,
    IReadOnlyList<RadiusAttribute> Attributes);

/// <summary>
/// One attribute of a RADIUS answer (Docs/50 D8 probe): the type and the raw value. A probe
/// reads <see cref="Describe"/> to learn which profile's limits the router applied — a
/// four-byte value prints as a number (Session-Timeout and the like), anything else as text.
/// </summary>
internal sealed record RadiusAttribute(byte Type, byte[] Value)
{
    public string Describe()
    {
        return Value.Length == 4 ? $"{Type}={BinaryPrimitives.ReadUInt32BigEndian(Value)}" : $"{Type}={Encoding.UTF8.GetString(Value)}";
    }
}

/// <summary>
/// A minimal RADIUS client (RFC 2865/2866/2869) standing in for the NAS of a User
/// Manager router: it sends Accounting-Start/Interim-Update/Stop and PAP
/// Access-Request packets for a user, so sessions appear in
/// <c>/user-manager/session</c> without a PPP client (Docs/27 §9).
/// Two rules of RouterOS 7.20.6 (Docs/27 §9) are built in: an Access-Request carries
/// a <c>Message-Authenticator</c> (RFC 2869 §5.14) — without one it is dropped — and
/// an Accounting-Request carries none — with one it is dropped.
/// A fixture tool next to <see cref="TestVmAdmin"/>, not code under test. One instance
/// owns one UDP socket and serves one caller at a time.
/// </summary>
internal sealed class FakeNas(IPAddress nasAddress, string sharedSecret) : IDisposable
{
    public const byte AccessRequest = 1;

    public const byte AccessAccept = 2;

    public const byte AccessReject = 3;

    public const byte AccountingRequest = 4;

    public const byte AccountingResponse = 5;

    private const int HeaderLength = 20;

    private const int LengthOffset = 2;

    private const int AuthenticatorOffset = 4;

    private const int AuthenticatorLength = 16;

    private const int AttributeHeaderLength = 2;

    private const int MaxAttributeValueLength = 253;

    private const int ReplyBufferSize = 4096;

    private const int StationIdLength = 12;

    private const int NotFound = -1;

    /// <summary><c>NAS-Port-Type</c> Ethernet.</summary>
    private const uint EthernetPortType = 15;

    /// <summary><c>Service-Type</c> Framed-User.</summary>
    private const uint FramedUserService = 2;

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

    private readonly object gate = new();

    private Socket? socket;

    private byte nextId;

    /// <summary>Sends one Accounting-Request and waits for its answer; null when none arrived within <paramref name="timeout"/>.</summary>
    public Task<RadiusReply?> AccountingAsync(
        IPEndPoint radius, AcctStatus status, string user, string sessionId, NasAccounting? counters = null,
        TimeSpan? timeout = null, CancellationToken ct = default) =>
        ExchangeAsync(radius, Accounting(status, user, sessionId, counters), timeout ?? DefaultTimeout, ct);

    /// <summary>Sends one Access-Request (PAP) and waits for its answer; null when none arrived within <paramref name="timeout"/>.</summary>
    public Task<RadiusReply?> AccessAsync(
        IPEndPoint radius, string user, string password, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        // RFC 2865 §3: the Request Authenticator of an Access-Request is 16 unpredictable octets, and the hidden password uses it
        var authenticator = RandomNumberGenerator.GetBytes(AuthenticatorLength);

        var request = Request(AccessRequest, authenticator,
        [
            Text(AttributeType.UserName, user),
            Password(password, authenticator),
            Bytes(AttributeType.NasIpAddress, nasAddress.GetAddressBytes()),
            Number(AttributeType.ServiceType, FramedUserService),
            Number(AttributeType.NasPortType, EthernetPortType),
        ]);

        return ExchangeAsync(radius, request, timeout ?? DefaultTimeout, ct);
    }

    /// <summary>Sends one Accounting-Request without waiting for its answer (bulk seeding).</summary>
    public Task SendAccountingAsync(
        IPEndPoint radius, AcctStatus status, string user, string sessionId, NasAccounting? counters = null, CancellationToken ct = default) =>
        SendAsync(radius, Accounting(status, user, sessionId, counters), ct);

    /// <summary>
    /// The address the host routes from towards <paramref name="radius"/>: what the
    /// router sees as the source of the packets, which must be the address of its
    /// <c>/user-manager/router</c> entry.
    /// </summary>
    public static IPAddress ObserveSourceAddress(IPEndPoint radius)
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

        probe.Connect(radius);

        return (probe.LocalEndPoint as IPEndPoint)?.Address ?? IPAddress.None;
    }

    public void Dispose()
    {
        lock (gate)
        {
            socket?.Dispose();
            socket = null;
        }
    }

    // An Accounting-Request with no Message-Authenticator: the authenticator per RFC 2866 §3
    private byte[] Accounting(AcctStatus status, string user, string sessionId, NasAccounting? counters)
    {
        var attributes = new List<byte[]>
        {
            Text(AttributeType.UserName, user),
            Bytes(AttributeType.NasIpAddress, nasAddress.GetAddressBytes()),
            Number(AttributeType.NasPortType, EthernetPortType),
            Text(AttributeType.CallingStationId, StationOf(sessionId)),
            Number(AttributeType.AcctStatusType, (uint)status),
            Number(AttributeType.AcctDelayTime, 0),
        };

        if (counters != null)
        {
            attributes.Add(Number(AttributeType.AcctInputOctets, (uint)counters.InputOctets));
            attributes.Add(Number(AttributeType.AcctOutputOctets, (uint)counters.OutputOctets));
        }

        attributes.Add(Text(AttributeType.AcctSessionId, sessionId));

        if (counters != null) attributes.Add(Number(AttributeType.AcctSessionTime, counters.SessionSeconds));

        return Request(AccountingRequest, null, [.. attributes]);
    }

    // One request. Its authenticator is given (Access-Request) or computed per RFC 2866 §3 — MD5 over the
    // packet with a zero authenticator, plus the secret (Accounting-Request). An Access-Request then ends
    // with a Message-Authenticator (RFC 2869 §5.14): HMAC-MD5 with the secret over the packet with a zero value.
    private byte[] Request(byte code, byte[]? authenticator, byte[][] attributes)
    {
        var signed = code == AccessRequest;
        byte[][] all = signed ? [.. attributes, MessageAuthenticator()] : attributes;
        var packet = new byte[HeaderLength + all.Sum(attribute => attribute.Length)];

        packet[0] = code;
        packet[1] = NextId();
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(LengthOffset, sizeof(ushort)), (ushort)packet.Length);

        var offset = HeaderLength;

        foreach (var attribute in all)
        {
            attribute.CopyTo(packet, offset);
            offset += attribute.Length;
        }

        var secret = Encoding.UTF8.GetBytes(sharedSecret);

        (authenticator ?? MD5.HashData([.. packet, .. secret])).CopyTo(packet, AuthenticatorOffset);

        if (signed) HMACMD5.HashData(secret, packet).CopyTo(packet, offset - AuthenticatorLength);

        return packet;
    }

    private static byte[] Attribute(byte type, ReadOnlySpan<byte> value)
    {
        if (value.Length > MaxAttributeValueLength)
            throw new ArgumentOutOfRangeException(nameof(value), $"A RADIUS attribute holds at most {MaxAttributeValueLength} octets.");

        var attribute = new byte[AttributeHeaderLength + value.Length];

        attribute[0] = type;
        attribute[1] = (byte)attribute.Length;
        value.CopyTo(attribute.AsSpan(AttributeHeaderLength));

        return attribute;
    }

    private static byte[] Text(byte type, string value) => Attribute(type, Encoding.ASCII.GetBytes(value));

    private static byte[] Bytes(byte type, byte[] value) => Attribute(type, value);

    private static byte[] Number(byte type, uint value)
    {
        Span<byte> octets = stackalloc byte[sizeof(uint)];

        BinaryPrimitives.WriteUInt32BigEndian(octets, value);

        return Attribute(type, octets);
    }

    private static byte[] MessageAuthenticator() => Attribute(AttributeType.MessageAuthenticator, new byte[AuthenticatorLength]);

    // RFC 2865 §5.2: c1 = p1 XOR MD5(S + RA), c2 = p2 XOR MD5(S + c1), ...; the password is padded with nulls to a multiple of 16
    private byte[] Password(string password, byte[] requestAuthenticator)
    {
        var secret = Encoding.UTF8.GetBytes(sharedSecret);
        var plain = Encoding.UTF8.GetBytes(password);
        var paddedLength = Math.Max(AuthenticatorLength, (plain.Length + AuthenticatorLength - 1) / AuthenticatorLength * AuthenticatorLength);
        var hidden = new byte[paddedLength];

        for (var offset = 0; offset < paddedLength; offset += AuthenticatorLength)
        {
            var previous = offset == 0 ? requestAuthenticator : hidden[(offset - AuthenticatorLength)..offset];
            var hash = MD5.HashData([.. secret, .. previous]);

            for (var index = 0; index < AuthenticatorLength; index++)
            {
                var octet = offset + index < plain.Length ? plain[offset + index] : 0;

                hidden[offset + index] = (byte)(hash[index] ^ octet);
            }
        }

        return Attribute(AttributeType.UserPassword, hidden);
    }

    // the station id is the (hex) session id read as a MAC address: 4954a1000001 -> 49:54:a1:00:00:01, one shape for every packet of a session
    private static string StationOf(string sessionId) =>
        string.Join(":", sessionId.PadLeft(StationIdLength, '0')[..StationIdLength].Chunk(2).Select(pair => new string(pair).ToLowerInvariant()));

    private async Task<RadiusReply?> ExchangeAsync(IPEndPoint radius, byte[] packet, TimeSpan timeout, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);

        limit.CancelAfter(timeout);

        try
        {
            var watch = Stopwatch.StartNew();

            await SendAsync(radius, packet, limit.Token);

            var buffer = new byte[ReplyBufferSize];
            var any = new IPEndPoint(IPAddress.Any, 0);

            while (true)
            {
                var received = await Socket.ReceiveFromAsync(buffer, SocketFlags.None, any, limit.Token);
                var reply = Reply(buffer.AsSpan(0, received.ReceivedBytes), packet, (IPEndPoint)received.RemoteEndPoint);

                if (reply != null) return reply with { RoundTrip = watch.Elapsed };
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    // RFC 2865 §3: Response Authenticator = MD5(code + id + length + Request Authenticator + attributes + secret).
    // RFC 2869 §5.14: a Message-Authenticator, when sent, is HMAC-MD5 with the secret over the same bytes with its value zeroed.
    // A datagram of another id is not the answer to this request. The sender is not checked against the request's
    // destination: RouterOS answers from the primary address of the interface, which need not be the one asked.
    private RadiusReply? Reply(ReadOnlySpan<byte> datagram, byte[] request, IPEndPoint sender)
    {
        if (datagram.Length < HeaderLength || datagram[1] != request[1]) return null;

        var length = BinaryPrimitives.ReadUInt16BigEndian(datagram[LengthOffset..HeaderLength]);

        if (length > datagram.Length) return null;

        // code + id + length + Request Authenticator + attributes
        var signed = datagram[..length].ToArray();

        request.AsSpan(AuthenticatorOffset, AuthenticatorLength).CopyTo(signed.AsSpan(AuthenticatorOffset));

        var secret = Encoding.UTF8.GetBytes(sharedSecret);
        var authenticator_valid = CryptographicOperations.FixedTimeEquals(
            MD5.HashData([.. signed, .. secret]), datagram.Slice(AuthenticatorOffset, AuthenticatorLength));

        var message_authenticator = FindAttribute(signed, AttributeType.MessageAuthenticator);
        bool? message_authenticator_valid = null;

        if (message_authenticator != NotFound)
        {
            signed.AsSpan(message_authenticator, AuthenticatorLength).Clear();

            message_authenticator_valid = CryptographicOperations.FixedTimeEquals(
                HMACMD5.HashData(secret, signed), datagram.Slice(message_authenticator, AuthenticatorLength));
        }

        var attributes = new List<RadiusAttribute>();

        for (var offset = HeaderLength; offset + AttributeHeaderLength <= length;)
        {
            var attribute_length = datagram[offset + 1];

            if (attribute_length < AttributeHeaderLength || offset + attribute_length > length) break;

            attributes.Add(new RadiusAttribute(datagram[offset], datagram.Slice(offset + AttributeHeaderLength,
                attribute_length - AttributeHeaderLength).ToArray()));

            offset += attribute_length;
        }

        return new RadiusReply(datagram[0], sender.Address, sender.Port, TimeSpan.Zero, authenticator_valid,
            message_authenticator_valid, attributes);
    }

    // Offset of an attribute's value inside a datagram, or -1
    private static int FindAttribute(byte[] datagram, byte type)
    {
        for (var offset = HeaderLength; offset + AttributeHeaderLength <= datagram.Length;)
        {
            var attribute_length = datagram[offset + 1];

            if (attribute_length < AttributeHeaderLength || offset + attribute_length > datagram.Length) return NotFound;

            if (datagram[offset] == type) return offset + AttributeHeaderLength;

            offset += attribute_length;
        }

        return NotFound;
    }

    private async Task SendAsync(IPEndPoint radius, byte[] packet, CancellationToken ct) =>
        await Socket.SendToAsync(packet, SocketFlags.None, radius, ct);

    private byte NextId()
    {
        lock (gate)
        {
            return nextId++;
        }
    }

    private Socket Socket
    {
        get
        {
            lock (gate)
            {
                if (socket != null) return socket;

                socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.Bind(new IPEndPoint(IPAddress.Any, 0));

                return socket;
            }
        }
    }

    private static class AttributeType
    {
        public const byte UserName = 1;

        public const byte UserPassword = 2;

        public const byte NasIpAddress = 4;

        public const byte ServiceType = 6;

        public const byte CallingStationId = 31;

        public const byte AcctStatusType = 40;

        public const byte AcctDelayTime = 41;

        public const byte AcctInputOctets = 42;

        public const byte AcctOutputOctets = 43;

        public const byte AcctSessionId = 44;

        public const byte AcctSessionTime = 46;

        public const byte NasPortType = 61;

        public const byte MessageAuthenticator = 80;
    }
}
