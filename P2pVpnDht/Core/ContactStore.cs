using System.Collections.Concurrent;
using System.Text.Json;
using System.IO;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace P2pVpnDht.Core;

public sealed class UserProfile
{
    public string DisplayName { get; set; } = "User";
    public string AvatarColor { get; set; } = "#5865f2";
    public string StatusText { get; set; } = "";
    public string StatusEmoji { get; set; } = "";
    public string UserStatus { get; set; } = "online";
    public string AvatarInitial => string.IsNullOrEmpty(DisplayName) ? "?" : DisplayName[..1].ToUpper();
    public string NodeId { get; init; } = "";
    public string VirtualIp { get; init; } = "";
}

public sealed class Contact
{
    public string NodeId { get; init; } = "";
    public string VirtualIp { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string AvatarColor { get; set; } = "#5865f2";
    public bool IsFriend { get; set; }
    public bool IsBlocked { get; set; }
    public DateTime AddedAt { get; init; } = DateTime.UtcNow;
    public DateTime LastSeen { get; set; } = DateTime.UtcNow;
}

public sealed class ContactStore
{
    private readonly string _path;
    private UserProfile _myProfile;
    private readonly List<Contact> _contacts = new();
    private readonly object _lock = new();
    private readonly ILogger<ContactStore> _logger;
    private static readonly string[] AvatarColors = {
        "#5865f2", "#ed4245", "#fee75c", "#57f287", "#eb459e",
        "#f47b67", "#e67e22", "#1abc9c", "#3498db", "#9b59b6"
    };

    public ContactStore(string? configDir = null)
    {
        var dir = configDir ?? System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Constants.AppDataFolder);
        Directory.CreateDirectory(dir);
        _path = System.IO.Path.Combine(dir, "contacts.json");
        _myProfile = new UserProfile { NodeId = "unknown", AvatarColor = AvatarColors[0] };
        _logger = NullLogger<ContactStore>.Instance;
        Load();
    }

    public UserProfile MyProfile => _myProfile;

    public void SetMyProfile(string nodeId, string displayName, string? avatarColor = null, string? statusText = null, string? statusEmoji = null)
    {
        lock (_lock)
        {
            _myProfile = new UserProfile
            {
                NodeId = nodeId,
                DisplayName = displayName,
                AvatarColor = avatarColor ?? _myProfile.AvatarColor,
                StatusText = statusText ?? _myProfile.StatusText,
                StatusEmoji = statusEmoji ?? _myProfile.StatusEmoji,
                UserStatus = _myProfile.UserStatus
            };
            Save();
        }
    }

    public void SetUserStatus(string status)
    {
        lock (_lock)
        {
            _myProfile.UserStatus = status;
            Save();
        }
    }

    public IReadOnlyList<Contact> GetContacts()
    {
        lock (_lock) return _contacts.ToList();
    }

    public Contact GetOrCreateContact(string nodeId, string virtualIp, string? displayName = null)
    {
        lock (_lock)
        {
            var existing = _contacts.FirstOrDefault(c => c.NodeId == nodeId);
            if (existing != null)
            {
                existing.LastSeen = DateTime.UtcNow;
                if (!string.IsNullOrEmpty(virtualIp))
                    existing.VirtualIp = virtualIp;
                return existing;
            }

            var contact = new Contact
            {
                NodeId = nodeId,
                VirtualIp = virtualIp,
                DisplayName = displayName ?? nodeId[..8],
                AvatarColor = AvatarColors[Math.Abs(nodeId.GetHashCode()) % AvatarColors.Length]
            };
            _contacts.Add(contact);
            Save();
            return contact;
        }
    }

    public void SetDisplayName(string nodeId, string name)
    {
        lock (_lock)
        {
            var c = _contacts.FirstOrDefault(c => c.NodeId == nodeId);
            if (c != null)
            {
                c.DisplayName = name;
                Save();
            }
        }
    }

    public void ToggleFriend(string nodeId)
    {
        lock (_lock)
        {
            var c = _contacts.FirstOrDefault(c => c.NodeId == nodeId);
            if (c != null)
            {
                c.IsFriend = !c.IsFriend;
                Save();
            }
        }
    }

    public void ToggleBlock(string nodeId)
    {
        lock (_lock)
        {
            var c = _contacts.FirstOrDefault(c => c.NodeId == nodeId);
            if (c != null)
            {
                c.IsBlocked = !c.IsBlocked;
                Save();
            }
        }
    }

    public void RemoveContact(string nodeId)
    {
        lock (_lock)
        {
            _contacts.RemoveAll(c => c.NodeId == nodeId);
            Save();
        }
    }

    public bool IsBlocked(string nodeId)
    {
        lock (_lock) return _contacts.Any(c => c.NodeId == nodeId && c.IsBlocked);
    }

    public string GetDisplayName(string nodeId, string virtualIp)
    {
        lock (_lock)
        {
            var c = _contacts.FirstOrDefault(c => c.NodeId == nodeId);
            if (c != null && !string.IsNullOrEmpty(c.DisplayName))
                return c.DisplayName;
            return nodeId.Length >= 8 ? nodeId[..8] : nodeId;
        }
    }

    public string GetAvatarColor(string nodeId)
    {
        lock (_lock)
        {
            var c = _contacts.FirstOrDefault(c => c.NodeId == nodeId);
            if (c != null) return c.AvatarColor;
            return AvatarColors[Math.Abs(nodeId.GetHashCode()) % AvatarColors.Length];
        }
    }

    private void Load()
    {
        try
        {
            if (System.IO.File.Exists(_path))
            {
                var json = System.IO.File.ReadAllText(_path);
                var data = JsonSerializer.Deserialize<ContactData>(json);
                if (data != null)
                {
                    _myProfile = data.MyProfile ?? _myProfile;
                    _contacts.AddRange(data.Contacts);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load contacts from {Path}", _path);
        }
    }

    private void Save()
    {
        try
        {
            var data = new ContactData { MyProfile = _myProfile, Contacts = _contacts.ToList() };
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            System.IO.File.WriteAllText(_path, json);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save contacts to {Path}", _path);
        }
    }

    private sealed class ContactData
    {
        public UserProfile? MyProfile { get; set; }
        public List<Contact> Contacts { get; set; } = new();
    }
}
