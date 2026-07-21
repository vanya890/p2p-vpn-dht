namespace P2pVpnDht.Core;

/// <summary>
/// Конфигурация узла P2P VPN.
/// </summary>
public sealed record Config
{
    /// <summary>Имя VPN-сети (общее для всех пиров одной сети).</summary>
    public required string NetworkName { get; init; }

    /// <summary>P-256 (nistP256) private scalar в hex (32 байта = 64 hex chars). Если null — генерируется новый.</summary>
    public string? PrivateKeyHex { get; init; }

    /// <summary>UDP порт для listening (по умолчанию 9876).</summary>
    public int UdpPort { get; init; } = 9876;

    /// <summary>Bootstrap-пиры в формате "ip:port".</summary>
    public IReadOnlyList<string> BootstrapPeers { get; init; } = Array.Empty<string>();

    /// <summary>MTU виртуального адаптера (по умолчанию 1400).</summary>
    public int Mtu { get; init; } = 1400;

    /// <summary>Интервал DHT refresh в секундах (по умолчанию 60).</summary>
    public int DhtRefreshIntervalSec { get; init; } = 60;

    /// <summary>Интервал PEX broadcast в секундах (по умолчанию 30).</summary>
    public int PexIntervalSec { get; init; } = 30;

    /// <summary>Максимальное количество пиров в таблице маршрутизации (по умолчанию 200).</summary>
    public int MaxPeers { get; init; } = 200;

    /// <summary>Таймаут DHT запросов в миллисекундах (по умолчанию 3000).</summary>
    public int DhtTimeoutMs { get; init; } = 3000;

    /// <summary>Включить логирование отладки.</summary>
    public bool DebugLogging { get; init; } = false;

    /// <summary>Включить автоматическое обнаружение NAT (STUN).</summary>
    public bool EnableNatTraversal { get; init; } = true;

    /// <summary>Включить шифрование VPN-трафика.</summary>
    public bool EnableEncryption { get; init; } = true;

    /// <summary>Включить встроенный чат.</summary>
    public bool EnableChat { get; init; } = true;

    /// <summary>Включить обмен файлами.</summary>
    public bool EnableFileSharing { get; init; } = true;

    /// <summary>Список известных сетей (для восстановления после перезапуска).</summary>
    public IReadOnlyList<string> KnownNetworks { get; init; } = Array.Empty<string>();

    /// <summary>Максимальное количество участников в сети (по умолчанию 100).</summary>
    public int MaxNetworkMembers { get; init; } = 100;
}
