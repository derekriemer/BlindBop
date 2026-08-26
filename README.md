# BlindBop

BlindBop is a tiny Windows MPD client focused on NVDA-friendly standard WPF controls.

## Current UI

- Two-pane main window: library on the left, queue on the right.
- Bottom player strip with now playing, previous, play/pause, stop, next, elapsed time, and volume.
- Status bar with connection state, playback state, queue count, and the latest operation.
- Startup/connect dialog for host, port, optional password, and remembering host/port.
- Library tree grouped as artist, album, track.
- Search results switch the library pane to a flat list.
- Queue rows include position, and the current song position is prefixed with `Playing:`.

## Keyboard

- `F6`: cycle library, queue, player.
- `Shift+F6`: cycle backward.
- `Alt+L`: focus library.
- `Alt+Q`: focus queue.
- `Alt+P`: focus player.
- `Enter`: play selected track or queue item.
- `Ctrl+Enter`: add selected library/search track to the queue.
- `Shift+Enter`: add selected search result next.
- `Delete`: remove selected queue item.
- `Alt+Up` / `Alt+Down`: move selected queue item.
- `Alt+Home` / `Alt+End`: move selected queue item to top or bottom.
- `F11`: toggle player mode.

## MPD Library

The app uses `MpcNET` instead of implementing an MPD protocol layer.

## Building

BlindBop is a Windows WPF app targeting .NET 8. Build it from the repository root:

```powershell
dotnet restore
dotnet build BlindBop.csproj
```

For a release build:

```powershell
dotnet build BlindBop.csproj -c Release
```

During local testing, if the app is already running, Windows may keep the normal debug executable locked. A scratch output build avoids that:

```powershell
dotnet build BlindBop.csproj --no-restore `
  /p:OutDir=C:\Users\driem\blindBop\bin\Scratch\ `
  /p:IntermediateOutputPath=C:\Users\driem\blindBop\obj\Scratch\
```

## Packaging

For early testers, the simplest package is a self-contained Windows publish folder zipped up with `BlindBop.exe` inside:

```powershell
dotnet publish BlindBop.csproj -c Release -r win-x64 --self-contained true `
  /p:PublishSingleFile=true `
  /p:IncludeNativeLibrariesForSelfExtract=true
```

That keeps distribution low-friction because users do not need to install .NET separately.

Likely packaging path:

- Start with a self-contained `win-x64` zip for testing.
- Add an Inno Setup installer when the UI and behavior settle.
- Consider MSIX later if Store-style install/update behavior becomes useful.

Other reasonable options are WiX Toolset, NSIS, ClickOnce, or MSIX. For this project, a zip first and an Inno Setup installer next is the least fussy path.

## Logs

Runtime errors are written to `%AppData%\BlindBop\blindbop.log`.
