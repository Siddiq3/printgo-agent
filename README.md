# printgo-agent

The **PrintGo** Windows app that sits on a print shop's counter PC. It connects to the shop with a 6-digit shop key and prints customer orders automatically on the shop's own printers.

- Runs in the notification area and starts with Windows. There's no main window.
- Pairs once using the shop key from the shop panel. The access token is saved encrypted with Windows DPAPI.
- Reports installed printers (colour, duplex, paper sizes) to the shop panel, where the owner picks one printer for B&W and one for colour.
- Gets new orders instantly over WebSocket and also checks every minute, so nothing is lost when the internet drops or the PC was off.
- Prints one order at a time, in order:
  - **PDFs** through [SumatraPDF](https://www.sumatrapdfreader.org) in silent mode, with page range, copies, colour or B&W, single or double-sided, paper size and orientation. This works with any Windows printer driver.
  - **JPG and PNG** through Windows printing, fitted to the page.
- Reports printed or failed back to the shop panel and deletes the downloaded files right away.
- Tray menu: pause/resume, check for orders now, refresh printers, start with Windows, open shop panel, open logs, disconnect this PC.

Requires Windows 10 or 11 (64-bit). It's a self-contained .NET 8 build, so shops don't need to install .NET.

## Build

The easiest route is GitHub Actions. Every push to `main` builds `PrintGoSetup.exe` as a workflow artifact. Pushing a tag like `v1.0.0` also publishes it as a GitHub Release, which is where the shop panel's **Download for Windows** button points.

Before the first release, set the backend URL for the build: **Settings → Secrets and variables → Actions → Variables**:
- `PRINTGO_API_URL`: the printgo-backend Worker address, e.g. `https://printgo-api.<you>.workers.dev` (or your custom domain such as `https://api.printgo.in`)
- `PRINTGO_WEB_URL`: where printgo-web is hosted, e.g. `https://printgo.in`

Local build on Windows:

```powershell
# 1. put SumatraPDF.exe (64-bit portable) in src\PrintGoAgent\tools\
# 2. set apiUrl / webUrl in src\PrintGoAgent\appsettings.json
dotnet publish src\PrintGoAgent\PrintGoAgent.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" installer\printgo.iss   # → installer\Output\PrintGoSetup.exe
```

The installer is per-user (no admin prompt) and installs to `%LocalAppData%\Programs\PrintGo`.

## Where things are on the shop PC

| Path | What |
|---|---|
| `%LocalAppData%\PrintGo\config.json` | shop, PC name, server, encrypted token, paused flag |
| `%LocalAppData%\PrintGo\logs\` | daily logs, kept for 7 days (tray menu → Open log folder) |
| `%LocalAppData%\PrintGo\jobs\` | files while printing, deleted right after |

## Code

```
src/PrintGoAgent/
  Program.cs                 single instance, error logging, starts the tray app
  UI/TrayApp.cs              notification-area icon + menu, balloons, start with Windows
  UI/PairForm.cs             first-run "enter your shop key" window
  Services/AgentService.cs   heartbeat, polling, WebSocket events, print queue
  Services/ApiClient.cs      printgo-backend /agent/* calls and file downloads
  Services/LiveSocket.cs     WebSocket with reconnect + keep-alive
  Services/AgentConfig.cs    settings + DPAPI-protected token
  Printing/PrinterCatalog.cs installed printers, picks the printer for each job
  Printing/FilePrinter.cs    SumatraPDF for PDFs, System.Drawing for images
  Printing/PageRange.cs      "1-3, 5, 8-" → SumatraPDF page ranges
installer/printgo.iss        Inno Setup script
.github/workflows/build.yml  builds the installer on windows-latest
```

SumatraPDF is GPLv3 and is shipped as a separate, unmodified program that PrintGo runs from the command line.
