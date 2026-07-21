using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;
using P2pVpnDht.Transport;
using P2pVpnDht.Logging;
using System.IO;

namespace P2pVpnDht.Features;

internal static class FileShareServiceConstants
{
    public const int MaxPacketSize = Constants.FileChunkSize + 1024;
}

/// <summary>
/// File sharing over VPN tunnel. Chunk-based transfer with progress tracking.
/// </summary>
public sealed class FileShareService
{
    private readonly Node _node;
    private readonly ILogger _logger;
    private readonly string _sharedDir;
    private readonly string _tempDir;
    private readonly Dictionary<string, FileTransfer> _activeTransfers = new();
    private readonly Dictionary<string, IncomingTransfer> _incomingTransfers = new();
    private readonly object _lock = new();

    public event Action<FileTransfer>? OnTransferStarted;
    public event Action<FileTransfer>? OnTransferProgress;
    public event Action<FileTransfer>? OnTransferCompleted;

    public IReadOnlyList<FileTransfer> ActiveTransfers
    {
        get { lock (_lock) return _activeTransfers.Values.ToList(); }
    }

    public FileShareService(Node node, ILogger logger, string? sharedDir = null)
    {
        _node = node;
        _logger = logger;
        _sharedDir = sharedDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Constants.AppDataFolder, "shared");
        _tempDir = Path.Combine(_sharedDir, ".temp");
        Directory.CreateDirectory(_sharedDir);
        Directory.CreateDirectory(_tempDir);
    }

    public string SharedDirectory => _sharedDir;

    public async Task ShareFileAsync(string filePath, CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
        {
            _logger.LogWarning("File not found: {Name}", Path.GetFileName(filePath));
            return;
        }

        var fileInfo = new FileInfo(filePath);
        var fileName = Path.GetFileName(filePath);
        var fileHash = ComputeFileHash(filePath);

        var nameBytes = Encoding.UTF8.GetBytes(fileName);
        var hashBytes = Encoding.UTF8.GetBytes(fileHash);
        var header = new byte[1 + 2 + 8 + 2 + nameBytes.Length + hashBytes.Length];
        header[0] = Constants.MsgFileAnnounce;
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(1), 0x0001);
        BinaryPrimitives.WriteInt64BigEndian(header.AsSpan(3), fileInfo.Length);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(11), (ushort)nameBytes.Length);
        nameBytes.CopyTo(header, 13);
        hashBytes.CopyTo(header, 13 + nameBytes.Length);

        await _node.BroadcastMessageAsync(header, ct);
        _logger.LogInformation("Shared file announcement: {Name} ({Size} bytes)", fileName, fileInfo.Length);
    }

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

        var readBuf = ArrayPool<byte>.Shared.Rent(Constants.FileChunkSize);
        var packetPool = ArrayPool<byte>.Create(FileShareServiceConstants.MaxPacketSize, 16);
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: Constants.FileChunkSize * 2, useAsync: true);
            int chunkIndex = 0;
            long bytesSent = 0;

            while (bytesSent < fs.Length && !ct.IsCancellationRequested)
            {
                var read = await fs.ReadAsync(readBuf.AsMemory(0, Constants.FileChunkSize), ct);
                if (read == 0) break;

                var packet = packetPool.Rent(FileShareServiceConstants.MaxPacketSize);
                try
                {
                    packet[0] = Constants.MsgFileChunk;
                    BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(1), chunkIndex);
                    readBuf.AsSpan(0, read).CopyTo(packet.AsSpan(5));

                    var targetConn = _node.Connections.Values.FirstOrDefault(c => c.VirtualIp == virtualIp);
                    if (targetConn != null)
                        await _node.SendMessageToPeerAsync(targetConn.Record.Endpoint, packet[..(5 + read)], ct);
                }
                finally
                {
                    packetPool.Return(packet);
                }

                bytesSent += read;
                chunkIndex++;

                transfer.BytesTransferred = bytesSent;
                transfer.Progress = (double)bytesSent / fs.Length * 100;
                OnTransferProgress?.Invoke(transfer);

                await Task.Delay(10, ct);
            }

            var donePacket = packetPool.Rent(FileShareServiceConstants.MaxPacketSize);
            try
            {
                try
                {
                    donePacket[0] = Constants.MsgFileDone;
                    BinaryPrimitives.WriteInt32BigEndian(donePacket.AsSpan(1), chunkIndex);
                    var doneTarget = _node.Connections.Values.FirstOrDefault(c => c.VirtualIp == virtualIp);
                    if (doneTarget != null)
                        await _node.SendMessageToPeerAsync(doneTarget.Record.Endpoint, donePacket, ct);

                    transfer.Status = TransferStatus.Completed;
                    transfer.Progress = 100;
                    OnTransferCompleted?.Invoke(transfer);

                    _logger.LogInformation("File sent: {Name} to {Ip}", transfer.FileName, virtualIp.MaskIp());
                }
                finally
                {
                    packetPool.Return(donePacket);
                }
            }
            catch
            {
                packetPool.Return(donePacket);
                throw;
            }
        }
        catch (Exception ex)
        {
            transfer.Status = TransferStatus.Failed;
            _logger.LogError(ex, "File send failed: {Name}", transfer.FileName);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(readBuf);
            lock (_lock)
            {
                _activeTransfers.Remove(transfer.Id);
            }
        }
    }

    public void HandleMessage(byte[] data, string senderIp)
    {
        if (data.Length < 2) return;

        switch (data[0])
        {
            case Constants.MsgFileAnnounce: HandleAnnouncement(data, senderIp); break;
            case Constants.MsgFileChunk: HandleChunk(data, senderIp); break;
            case Constants.MsgFileDone: HandleDone(data, senderIp); break;
        }
    }

    private void HandleAnnouncement(byte[] data, string senderIp)
    {
        if (data.Length < 13) return;

        var fileSize = BinaryPrimitives.ReadInt64BigEndian(data.AsSpan(3));
        var nameLen = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(11));
        if (13 + nameLen > data.Length) return;

        var fileName = Encoding.UTF8.GetString(data.AsSpan(13, nameLen));

        var transferKey = $"{senderIp}:{fileName}";
        lock (_lock)
        {
            _incomingTransfers[transferKey] = new IncomingTransfer
            {
                FileName = fileName,
                FileSize = fileSize,
                SenderIp = senderIp,
                TempPath = Path.Combine(_tempDir, $"{Guid.NewGuid():N}_{fileName}")
            };
        }

        _logger.LogInformation("File shared: {Name} ({Size})", fileName, fileSize);
    }

    private void HandleChunk(byte[] data, string senderIp)
    {
        if (data.Length < 5) return;

        var chunkIndex = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(1));
        var chunkData = data.AsSpan(5);
        
        if (chunkData.Length == 0)
        {
            _logger.LogDebug("Received chunk {Index} with no data from {Ip}", chunkIndex, senderIp);
            return;
        }

        IncomingTransfer? transfer = null;
        bool shouldFinalize = false;

        lock (_lock)
        {
            transfer = _incomingTransfers.Values
                .FirstOrDefault(t => t.SenderIp == senderIp);

            if (transfer != null)
            {
                try
                {
                    // Записываем чанк по точному смещению, а не через Append
                    using var fs = new FileStream(transfer.TempPath, FileMode.OpenOrCreate, FileAccess.Write,
                        FileShare.None, Constants.FileChunkSize, useAsync: false);
                    long offset = (long)chunkIndex * Constants.FileChunkSize;
                    fs.Seek(offset, SeekOrigin.Begin);
                    fs.Write(chunkData);
                    transfer.ReceivedChunks++;
                    transfer.BytesReceived += chunkData.Length;

                    // Проверяем, получены ли все чанки (если ExpectedChunks уже известен из Done-пакета)
                    if (transfer.ExpectedChunks > 0 && transfer.ReceivedChunks >= transfer.ExpectedChunks)
                        shouldFinalize = true;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to write chunk {Index}", chunkIndex);
                }
            }
        }

        if (shouldFinalize && transfer != null)
            FinalizeTransfer(transfer, senderIp);
    }

    private void HandleDone(byte[] data, string senderIp)
    {
        if (data.Length < 5) return;
        var chunkCount = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(1));
        
        if (chunkCount <= 0)
        {
            _logger.LogDebug("Received Done packet with invalid chunk count {Count} from {Ip}", chunkCount, senderIp);
            return;
        }
        
        if (chunkCount <= 0)
        {
            _logger.LogDebug("Received Done packet with invalid chunk count {Count} from {Ip}", chunkCount, senderIp);
            return;
        }

        IncomingTransfer? transfer = null;
        bool shouldFinalize = false;

        lock (_lock)
        {
            transfer = _incomingTransfers.Values
                .FirstOrDefault(t => t.SenderIp == senderIp);

            if (transfer != null)
            {
                transfer.ExpectedChunks = chunkCount;

                // Если все чанки уже получены, финализируем сразу
                if (transfer.ReceivedChunks >= transfer.ExpectedChunks)
                    shouldFinalize = true;
            }
        }

        if (shouldFinalize && transfer != null)
            FinalizeTransfer(transfer, senderIp);
    }

    /// <summary>
    /// Перемещает завершённый временный файл в общую директорию.
    /// </summary>
    private void FinalizeTransfer(IncomingTransfer transfer, string senderIp)
    {
        string? destPath;

        lock (_lock)
        {
            destPath = Path.Combine(_sharedDir, transfer.FileName);

            if (File.Exists(destPath))
            {
                var nameOnly = Path.GetFileNameWithoutExtension(transfer.FileName);
                var ext = Path.GetExtension(transfer.FileName);
                destPath = Path.Combine(_sharedDir, $"{nameOnly}_{DateTime.Now:yyyyMMdd_HHmmss}{ext}");
            }

            _incomingTransfers.Remove($"{senderIp}:{transfer.FileName}");
        }

        if (File.Exists(transfer.TempPath))
        {
            try
            {
                File.Move(transfer.TempPath, destPath);
                _logger.LogInformation("File received: {Name} ({Chunks} chunks, {Size} bytes)",
                    transfer.FileName, transfer.ExpectedChunks, transfer.BytesReceived);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to finalize file {Name}", transfer.FileName);
            }
        }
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

internal sealed class IncomingTransfer
{
    public string FileName { get; set; } = "";
    public long FileSize { get; set; }
    public long BytesReceived { get; set; }
    public int ReceivedChunks { get; set; }
    public int ExpectedChunks { get; set; }
    public string SenderIp { get; set; } = "";
    public string TempPath { get; set; } = "";
}

public enum TransferStatus
{
    Pending,
    Sending,
    Receiving,
    Completed,
    Failed
}
