# Electron Integration for P2P VPN UI

## Overview
This React+Vite application has been packaged into a desktop application using Electron.

## Build Output
The Electron app is built to `dist-electron/P2P-VPN-win32-x64/` directory with the following structure:

```
dist-electron/
└── P2P-VPN-win32-x64/
    ├── P2P-VPN.exe          # Main executable
    ├── resources/
    │   ├── app/             # Your Vite app (source files)
    │   ├── app.asar         # Packaged app (production)
    │   └── electron/        # Electron binaries
    └── *.dll                # Required DLLs
```

## Installation

### For End Users
Download and run the installer from the `dist-electron` folder:
```
dist-electron/P2P-VPN-win32-x64-Setup.exe
```

### Manual Installation
The folder `dist-electron/P2P-VPN-win32-x64/` contains a portable version that can be copied to any Windows machine and run directly.

## Commands

### Development
```bash
npm run electron:dev
```
This runs Vite dev server and Electron simultaneously.

### Production Build
```bash
npm run electron:build
```
This:
1. Builds the Vite application (`dist/`)
2. Packages it with Electron using electron-packager
3. Outputs to `dist-electron/P2P-VPN-win32-x64/`

### Release Build
```bash
npm run electron:release
```
This builds and creates an installer using electron-builder.

## Configuration Files

### Electron Files
- `electron/main.js` - Electron main process (entry point)
- `electron/preload.js` - Electron preload script (secure IPC bridge)

### Build Configuration
- `package.json` - Contains `build` field for electron-builder
- `electron-builder.json` - Separate electron-builder config
- `electron-packager` - Used via `electron:build` script

## Features

### Desktop Capabilities
- System tray integration
- Auto-updater support (configurable)
- Native notifications
- Screen/window sharing (via IPC)
- Display detection

### Platform Support
- **Windows**: NSIS installer (x64)
- **macOS**: DMG (requires code signing for distribution)
- **Linux**: AppImage, DEB packages

## Customization

### Application Name
Edit `package.json`:
```json
{
  "productName": "Your App Name"
}
```

### Window Settings
Modify `electron/main.js`:
```javascript
const win = new BrowserWindow({
  width: 1280,
  height: 720,
  // ... other options
});
```

### Adding Icons
Place your icon files in `src/assets/`:
- `icon.ico` (Windows, 256x256)
- `icon.icns` (macOS, 1024x1024)
- `icon.png` (Linux, 256x256)

## Troubleshooting

### Build Fails with "process cannot access file"
Close any running instances of the app, then delete the `dist-electron/` folder and rebuild.

### Missing Dependencies
Ensure you have Node.js 18+ installed and run:
```bash
npm install
```

### TypeScript Errors
The project has existing TypeScript errors in source files. These don't prevent electron packaging but will show in IDE.

## Distribution

### GitHub Releases
Update the `publish` field in `package.json`:
```json
"publish": [
  {
    "provider": "github",
    "owner": "your-username",
    "repo": "your-repo"
  }
]
```

Then run:
```bash
npm run electron:release
```

### Manual Distribution
Zip the `dist-electron/P2P-VPN-win32-x64/` folder and distribute.

## License
Same as your main application.
