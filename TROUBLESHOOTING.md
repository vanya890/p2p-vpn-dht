# Troubleshooting Guide

## Build Errors

### Error: Package Not Found
If you see errors like "Package 'X' not found", it means the NuGet package doesn't exist or the source is unavailable.

**Solution:**
```bash
# Clear NuGet cache
dotnet nuget locals all --clear

# Restore packages
dotnet restore
```

### Error: Project Not Found
If you get "Unable to find executable project", the project file doesn't exist or path is wrong.

**Solution:**
1. Verify project structure exists:
```bash
# List files
dir src\P2PVPN.UI

# Should see:
# - P2PVPN.UI.csproj
# - App.xaml
# - App.xaml.cs
# - MainWindow.xaml
# - MainWindow.xaml.cs
```

2. Build entire solution first:
```bash
# From root directory
dotnet build P2PVPN.Solution.sln
```

3. Then run specific project:
```bash
dotnet run --project src/P2PVPN.UI/P2PVPN.UI.csproj
```

## Common Issues

### Issue: Solution file references wrong projects
**Fix:** Use the correct solution file:
```bash
dotnet build P2PVPN.Solution.sln -v normal
```

### Issue: Path separator wrong (/ vs \)
**Fix:** Use correct separators for your OS:
```bash
# Windows
dotnet run --project src\P2PVPN.UI\P2PVPN.UI.csproj

# Linux/Mac
dotnet run --project src/P2PVPN.UI/P2PVPN.UI.csproj
```

### Issue: .NET SDK not installed
**Fix:** Install .NET 8.0:
```bash
# Check current version
dotnet --version

# If not 8.0, download from:
# https://dotnet.microsoft.com/download/dotnet/8.0
```

## Build Steps

1. **Clean** (remove old artifacts):
```bash
dotnet clean
```

2. **Restore** (download dependencies):
```bash
dotnet restore P2PVPN.Solution.sln
```

3. **Build** (compile code):
```bash
dotnet build P2PVPN.Solution.sln -c Release
```

4. **Test** (run tests):
```bash
dotnet test P2PVPN.Solution.sln
```

5. **Run UI** (launch application):
```bash
dotnet run --project src/P2PVPN.UI/P2PVPN.UI.csproj -c Release
```

## Verify Installation

Check if everything is set up correctly:

```bash
# Check .NET version
dotnet --version
# Should output: 8.0.x or later

# Check SDK list
dotnet --list-sdks

# List installed workloads
dotnet workload list
```

## Network Issues

If peers aren't connecting:

1. Check Windows Firewall:
```powershell
# List rules
Get-NetFirewallRule -DisplayName "P2P VPN" -ErrorAction SilentlyContinue

# Add rule (if needed)
netsh advfirewall firewall add rule name="P2P VPN UDP" dir=in action=allow protocol=udp
```

2. Test connectivity:
```bash
# Check if port is listening
netstat -an | find "LISTENING"
```

3. Check logs:
- Application logs go to console
- Check for error messages starting with [ERROR]

## Performance Issues

If the application runs slowly:

1. **Release build** (faster than Debug):
```bash
dotnet run --project src/P2PVPN.UI/P2PVPN.UI.csproj -c Release
```

2. **Check peer count**:
- Low peer count = slower discovery
- Wait 1-2 minutes for DHT to stabilize

3. **Monitor resources**:
- Open Task Manager
- Check CPU and Memory usage
- Ensure no other VPN software is running

## Still Having Issues?

1. Check repository issues: https://github.com/vanya890/p2p-vpn-dht/issues
2. Review ARCHITECTURE.md for design details
3. Check CONTRIBUTING.md for development setup
4. Enable verbose logging:
```bash
dotnet build -v diagnostic
```

## Support

For additional help:
- GitHub Issues: Report bugs and request features
- Discussions: Ask questions and share ideas
- Pull Requests: Contribute fixes and improvements
