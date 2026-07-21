using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Dht;

namespace P2pVpnDht.ViewModels;

public partial class MainViewModel : ObservableObject
{
    public ObservableCollection<PeerViewModel> Peers { get; } = new();
    public ILogger<MainViewModel> Logger { get; }

    public MainViewModel(ILogger logger)
    {
        try
        {
            Logger = logger as ILogger<MainViewModel>;
            if (Logger == null)
            {
                var loggerFactory = LoggerFactory.Create(builder => { });
                Logger = loggerFactory.CreateLogger<MainViewModel>();
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"MainViewModel constructor error: {ex.Message}", ex);
        }
    }

    public void UpdatePeers(IReadOnlyList<NodeRecord> records)
    {
        // Обновляем список пиров в UI
        var existingIds = Peers.ToDictionary(p => p.NodeIdFull);
        
        foreach (var record in records)
        {
            var idHex = Convert.ToHexString(record.NodeId);
            if (!existingIds.ContainsKey(idHex))
            {
                Peers.Add(new PeerViewModel(record));
            }
            else
            {
                // Обновляем существующего пира
                var existing = existingIds[idHex];
                existing.Update(record);
            }
        }

        // Удаляем пиров, которых больше нет
        var currentIds = records.Select(r => Convert.ToHexString(r.NodeId)).ToHashSet();
        for (int i = Peers.Count - 1; i >= 0; i--)
        {
            if (!currentIds.Contains(Peers[i].NodeIdFull))
                Peers.RemoveAt(i);
        }
    }
}

public partial class PeerViewModel : ObservableObject
{
    [ObservableProperty] private string _nodeIdShort;
    [ObservableProperty] private string _nodeIdFull;
    [ObservableProperty] private string _ipAddress;
    [ObservableProperty] private string _endpoint;
    [ObservableProperty] private string _ping;
    [ObservableProperty] private string _status;
    [ObservableProperty] private string _lastSeen;

    public PeerViewModel(NodeRecord record)
    {
        _nodeIdFull = Convert.ToHexString(record.NodeId);
        _nodeIdShort = _nodeIdFull[..8];
        _ipAddress = record.Endpoint.Address.ToString();
        _endpoint = record.Endpoint.ToString();
        _ping = "-";
        _status = record.IsAlive ? "Онлайн" : "Оффлайн";
        _lastSeen = record.LastSeen.ToString("HH:mm:ss");
    }

    public void Update(NodeRecord record)
    {
        IpAddress = record.Endpoint.Address.ToString();
        Endpoint = record.Endpoint.ToString();
        Status = record.IsAlive ? "Онлайн" : "Оффлайн";
        LastSeen = record.LastSeen.ToString("HH:mm:ss");
    }
}
