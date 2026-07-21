using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;

namespace P2pVpnDht.Transport;

/// <summary>
/// STUN client for NAT traversal. Discovers external IP and port mapping.
/// Supports RFC 5389 STUN binding requests.
/// </summary>
public sealed class StunClient : IDisposable
{
    private readonly ILogger _logger;
    private readonly UdpClient _udp;
    private bool _disposed;

    private static readonly IPAddress[] StunServers = new[]
    {
        IPAddress.Parse("149.154.159.36"),   // Telegram STUN
        IPAddress.Parse("149.154.167.91"),   // Telegram STUN 2
        IPAddress.Parse("64.233.160.0"),     // Google STUN (may fail)
    };

    public StunClient(ILogger logger)
    {
        _logger = logger;
        _udp = new UdpClient(0);
    }

    /// <summary>
    /// Discovers external IP:port as seen by STUN server.
    /// Returns null if all STUN servers fail.
    /// </summary>
    public async Task<IPEndPoint?> DiscoverExternalEndpointAsync(CancellationToken ct = default)
    {
        foreach (var server in StunServers)
        {
            try
            {
                var result = await QueryStunAsync(new IPEndPoint(server, Constants.DefaultStunPort), ct);
                if (result != null)
                {
                    _logger.LogInformation("STUN discovered: {External}", result);
                    return result;
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "STUN query to {Server} failed", server);
            }
        }

        _logger.LogWarning("All STUN servers failed");
        return null;
    }

    /// <summary>
    /// Attempts UDP hole punching to a remote peer.
    /// Both peers send packets to each other simultaneously.
    /// Returns the external endpoint if hole punching succeeds.
    /// </summary>
    public async Task<bool> HolePunchAsync(IPEndPoint remoteExternal, IPEndPoint remoteLocal, CancellationToken ct = default)
    {
        var punchPacket = new byte[8];
        BinaryPrimitives.WriteInt32BigEndian(punchPacket, Constants.HolePunchMagic);

        var sentCount = 0;
        var receivedCount = 0;

        // Send to both external and local addresses
        var targets = new[] { remoteExternal, remoteLocal }.Distinct().ToList();

        for (int attempt = 0; attempt < Constants.HolePunchAttempts && !ct.IsCancellationRequested; attempt++)
        {
            foreach (var target in targets)
            {
                try
                {
                    await _udp.SendAsync(punchPacket, punchPacket.Length, target);
                    sentCount++;
                }
<<<<<<< HEAD
                catch (Exception ex) {
                    _logger.LogDebug(ex, "Hole punch send failed to {Target}", target);
=======
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Failed to send hole punch packet to {Target}", target);
>>>>>>> buttery-gas-origin/buttery-gas
                }
            }

            try
            {
                if (_udp.Available > 0)
                {
                    var result = await _udp.ReceiveAsync(ct);
                    if (result.Buffer.Length >= 4)
                    {
                        var magic = BinaryPrimitives.ReadInt32BigEndian(result.Buffer);
                        if (magic == Constants.HolePunchMagic)
                        {
                            _logger.LogInformation("Hole punch succeeded with {Remote}", result.RemoteEndPoint);
                            return true;
                        }
                    }
                    receivedCount++;
                }
            }
<<<<<<< HEAD
            catch (Exception ex) {
                _logger.LogDebug(ex, "Hole punch receive error");
=======
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to receive hole punch response from {Target}", target);
>>>>>>> buttery-gas-origin/buttery-gas
            }

            await Task.Delay(Constants.HolePunchDelayMs, ct);
        }

        _logger.LogDebug("Hole punch completed: sent={Sent}, received={Received}", sentCount, receivedCount);
        return receivedCount > 0;
    }

    private async Task<IPEndPoint?> QueryStunAsync(IPEndPoint server, CancellationToken ct)
    {
        // STUN Binding Request (RFC 5389)
        var request = new byte[20];
        BinaryPrimitives.WriteUInt16BigEndian(request, Constants.StunBindingRequest);
        BinaryPrimitives.WriteUInt16BigEndian(request[2..], 0x0008); // Message length = 8
        BinaryPrimitives.WriteInt32BigEndian(request[4..], Constants.StunMagicCookie);
        var txId = new byte[12];
        RandomNumberGenerator.Fill(txId);
        txId.CopyTo(request, 8);

        // XOR-MAPPED-ADDRESS attribute
        var xorAttr = new byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(xorAttr, Constants.StunXorMappedAddress);
        BinaryPrimitives.WriteUInt16BigEndian(xorAttr[2..], 0x0008); // Length = 8
        xorAttr[4] = 0x00; // Reserved
        xorAttr[5] = 0x01; // IPv4

        _udp.Client.ReceiveTimeout = Constants.StunReceiveTimeoutMs;
        await _udp.SendAsync(request, request.Length, server.Address.ToString(), server.Port);

        using var timeoutCts = new CancellationTokenSource(Constants.StunReceiveTimeoutMs);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

        var result = await _udp.ReceiveAsync(linkedCts.Token);

        if (result.Buffer.Length < Constants.StunMinResponseSize) return null;

        var msgType = BinaryPrimitives.ReadUInt16BigEndian(result.Buffer);
        if (msgType != Constants.StunBindingRequest) return null;

        // Parse XOR-MAPPED-ADDRESS from response
        var offset = 20;
        while (offset + 4 <= result.Buffer.Length)
        {
            var attrType = BinaryPrimitives.ReadUInt16BigEndian(result.Buffer[offset..]);
            var attrLen = BinaryPrimitives.ReadUInt16BigEndian(result.Buffer[(offset + 2)..]);
            offset += 4;

            if (attrType == Constants.StunXorMappedAddress && attrLen >= 8)
            {
                var family = result.Buffer[offset + 1];
                if (family == 0x01) // IPv4
                {
                    // XOR-MAPPED-ADDRESS: port and address are XORed with the
                    // 32-bit STUN magic cookie (0x2112A442), per RFC 5389.
                    var xport = BinaryPrimitives.ReadUInt16BigEndian(result.Buffer[(offset + 2)..]);
                    var port = (ushort)(xport ^ Constants.StunMagicCookie);
                    var ip = new byte[4];
                    // Magic cookie as big-endian bytes: 21 12 A4 42
                    byte[] cookie = [0x21, 0x12, 0xA4, 0x42];
                    for (int i = 0; i < 4; i++)
                        ip[i] = (byte)(result.Buffer[offset + 4 + i] ^ cookie[i]);

                    return new IPEndPoint(new IPAddress(ip), port);
                }
            }

            offset += (attrLen + 3) & ~3; // Align to 4 bytes
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _udp.Dispose();
    }
}

/// <summary>
/// Manages NAT traversal coordination between peers.
/// </summary>
public sealed class NatTraversal : IDisposable
{
    private readonly StunClient _stun;
    private readonly UdpTransport _transport;
    private readonly ILogger _logger;
    private IPEndPoint? _externalEndpoint;

    public IPEndPoint? ExternalEndpoint => _externalEndpoint;

    public NatTraversal(UdpTransport transport, ILogger logger)
    {
        _transport = transport;
        _logger = logger;
        _stun = new StunClient(logger);
    }

    public async Task<IPEndPoint?> DiscoverExternalAsync(CancellationToken ct = default)
    {
        _externalEndpoint = await _stun.DiscoverExternalEndpointAsync(ct);
        return _externalEndpoint;
    }

    public async Task<bool> TryConnectAsync(IPEndPoint remoteExternal, IPEndPoint remoteLocal, CancellationToken ct = default)
    {
        return await _stun.HolePunchAsync(remoteExternal, remoteLocal, ct);
    }

    public void Dispose()
    {
        _stun.Dispose();
    }
}
