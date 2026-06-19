using System.Buffers.Binary;
using System.Text;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;
using P2pVpnDht.Transport;

namespace P2pVpnDht.Features;

/// <summary>
/// File sharing over VPN tunnel. Chunk-based transfer with progress tracking.
/// Message type 0x05 = file transfer.
/// </summary>
public sealed class FileShareService
{
    private readonly Node _node;
    private readonly ILogger _logger;
    private readonly string _sharedDir;
    private readonly Dictionary<string, FileTransfer> _activeTransfers = new();
    private readonly object _lock = new();

    public event Action<FileTransfer>? OnTransferStarted;
    public event Action<FileTransfer>? OnTransferProgress;
    public event Action<FileTransfer>? OnTransferCompleted;

    public IReadOnlyList<FileTransfer> ActiveTransfers
    {
        get { lock (_lock) return _activeTransfers.Values.ToList(); }
    }

    private const int ChunkSize = 4096;

    public FileShareService(Node node, ILogger logger, string? sharedDir = null)
    {
        _node = node;
        _logger = logger;
        _sharedDir = sharedDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "P2pVpnDht", "shared");
        Directory.CreateDirectory(_sharedDir);
    }

    public string SharedDirectory => _sharedDir;

    /// <summary>
    /// Shares a file with all connected peers.
    /// </summary>
    public async Task ShareFileAsync(string filePath, CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
        {
            _logger.LogWarning("File not found: {Path}", filePath);
            return;
        }

        var fileInfo = new FileInfo(filePath);
        var fileName = Path.GetFileName(filePath);
        var fileHash = ComputeFileHash(filePath);

        var header = new byte[1 + 2 + 8 + 2 + Encoding.UTF8.GetByteCount(fileName) + 32];
        header[0] = 0x05; // File type
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(1), 0x0001); // VERSION
        BinaryPrimitives.WriteInt64BigEndian(header.AsSpan(3), fileInfo.Length);

        var nameBytes = Encoding.UTF8.GetBytes(fileName);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(11), (ushort)nameBytes.Length);
        nameBytes.CopyTo(header, 13);
        Encoding.UTF8.GetBytes(fileHash).CopyTo(header, 13 + nameBytes.Length);

        foreach (var conn in _node.Connections.Values)
        {
            try
            {
                await _node.SendDataAsync(conn.VirtualIp, header, ct);
                _logger.LogInformation("Shared file announcement: {Name} ({Size} bytes) -> {Ip}",
                    fileName, fileInfo.Length, conn.VirtualIp);
            }
            catch { }
        }
    }

    /// <summary>
    /// Sends file content to a specific peer.
    /// </summary>
    public async Task SendFileAsync(string virtualIp, string filePath, CancellationToken ct = default)
    {
        if (!File.Exists(filePath)) return;

        var transfer = new FileTransfer
        {
            FileName = Path.GetFileName(filePath),
            FileSize = new FileInfo(filePath).Length,
            Status = TransferStatus.Sending,
            TargetIp = virtualIp
        };

        lock (_lock)
        {
            _activeTransfers[transfer.Id] = transfer;
        }

        OnTransferStarted?.Invoke(transfer);

        try
        {
            using var fs = File.OpenRead(filePath);
            var buffer = new byte[ChunkSize];
            int chunkIndex = 0;
            long bytesSent = 0;

            while (bytesSent < fs.Length && !ct.IsCancellationRequested)
            {
                var read = await fs.ReadAsync(buffer, ct);
                if (read == 0) break;

                var packet = new byte[1 + 4 + read];
                packet[0] = 0x06; // File data
                BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(1), chunkIndex);
                buffer.AsSpan(0, read).CopyTo(packet.AsSpan(5));

                await _node.SendDataAsync(virtualIp, packet, ct);

                bytesSent += read;
                chunkIndex++;

                transfer.BytesTransferred = bytesSent;
                transfer.Progress = (double)bytesSent / fs.Length * 100;
                OnTransferProgress?.Invoke(transfer);

                await Task.Delay(10, ct); // Throttle
            }

            var donePacket = new byte[1 + 4];
            donePacket[0] = 0x07; // File done
            BinaryPrimitives.WriteInt32BigEndian(donePacket.AsSpan(1), chunkIndex);
            await _node.SendDataAsync(virtualIp, donePacket, ct);

            transfer.Status = TransferStatus.Completed;
            transfer.Progress = 100;
            OnTransferCompleted?.Invoke(transfer);

            _logger.LogInformation("File sent: {Name} to {Ip}", transfer.FileName, virtualIp);
        }
        catch (Exception ex)
        {
            transfer.Status = TransferStatus.Failed;
            _logger.LogError(ex, "File send failed: {Name}", transfer.FileName);
        }
        finally
        {
            lock (_lock)
            {
                _activeTransfers.Remove(transfer.Id);
            }
        }
    }

    /// <summary>
    /// Handles incoming file transfer data.
    /// </summary>
    public void HandleMessage(byte[] data, string senderIp)
    {
        if (data.Length < 2) return;

        var subType = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(1));

        switch (data[0])
        {
            case 0x05: // File announcement
                HandleAnnouncement(data, senderIp);
                break;
            case 0x06: // File data chunk
                HandleChunk(data, senderIp);
                break;
            case 0x07: // File done
                HandleDone(data, senderIp);
                break;
        }
    }

    private void HandleAnnouncement(byte[] data, string senderIp)
    {
        if (data.Length < 13) return;

        var fileSize = BinaryPrimitives.ReadInt64BigEndian(data.AsSpan(3));
        var nameLen = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(11));
        if (13 + nameLen > data.Length) return;

        var fileName = Encoding.UTF8.GetString(data.AsSpan(13, nameLen));
        var fileHash = Encoding.UTF8.GetString(data.AsSpan(13 + nameLen, 32));

        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine($"  [Share] {senderIp} is sharing: {fileName} ({fileSize} bytes)");
        Console.ResetColor();

        _logger.LogInformation("File shared by {Ip}: {Name} ({Size})", senderIp, fileName, fileSize);
    }

    private void HandleChunk(byte[] data, string senderIp)
    {
        // Simplified: in full implementation, write chunks to temp file
        _logger.LogDebug("Received chunk from {Ip}, size={Size}", senderIp, data.Length - 5);
    }

    private void HandleDone(byte[] data, string senderIp)
    {
        var chunkCount = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(1));
        _logger.LogInformation("File transfer complete from {Ip}, {Chunks} chunks", senderIp, chunkCount);

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"  [Share] File transfer complete from {senderIp}");
        Console.ResetColor();
    }

    private static string ComputeFileHash(string filePath)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(filePath));
        return Convert.ToHexString(hash);
    }
}

public sealed class FileTransfer
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public string FileName { get; init; } = "";
    public long FileSize { get; init; }
    public long BytesTransferred { get; set; }
    public double Progress { get; set; }
    public TransferStatus Status { get; set; }
    public string TargetIp { get; init; } = "";
}

public enum TransferStatus
{
    Pending,
    Sending,
    Receiving,
    Completed,
    Failed
}
