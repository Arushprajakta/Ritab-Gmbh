# RiTAB LJ-S8000 3D Vision QC & Dimensional Inspection (.NET 8 x64)

C# ASP.NET Core conversion of the single-file `ritab_3d_vision_qc_dimensional_inspection_system.html` dashboard into a modular **.NET 8 (x64)** solution with:

- A clean `IKeyenceSensorService` hardware abstraction
- Built-in **Simulated** sensor driver (`SimulatedKeyenceSensorService`) for bench testing with no hardware
- Production **Direct LAN** P/Invoke wrapper (`KeyenceLjSDirectLanService` / `KeyenceLjsNativeMethods`) targeting `LJS8_IF.dll`
- Backend REST APIs + real-time **WebSocket** telemetry stream (`/ws/telemetry`)
- Static dark-mode inspection station dashboard served from `wwwroot/` with previously unwired Live buttons fixed (`Connect Bridge`, `Trigger Snapshot`, `Pull Latest`, `Clear Views`)
- xUnit unit tests covering CAD parsing (STEP, ASCII STL, JSON, CSV), metrology evaluation, archive path sanitization, and simulated sensor lifecycle

## Solution Structure

```text
RitabInspection.sln
├── src/
│   ├── RitabInspection.Core/
│   │   ├── Models/
│   │   │   ├── HardwareSpecs.cs               # LJ-S640 / LJ-S320 specs & fallback envelopes
│   │   │   └── InspectionModels.cs            # DTOs & frame/report records
│   │   ├── Services/
│   │   │   ├── IKeyenceSensorService.cs       # Hardware abstraction interface
│   │   │   ├── CadParserService.cs            # STEP / ASCII STL / JSON / CSV parsers
│   │   │   ├── MetrologyEvaluatorService.cs   # CAD comparison, tolerances & verdicts
│   │   │   ├── ReportArchiveService.cs        # Sanitized TIFF paths & JSON archiving
│   │   │   ├── SimulatedKeyenceSensorService.cs
│   │   │   └── SensorServiceRouter.cs         # Runtime switch: Simulated <-> DirectLan
│   │   └── Hardware/
│   │       ├── KeyenceLjsNativeMethods.cs     # x64 LJS8_IF.dll P/Invoke declarations
│   │       └── KeyenceLjSDirectLanService.cs  # Direct Head-to-PC 1000BASE-T service
│   └── RitabInspection.Web/
│       ├── Program.cs                         # Minimal APIs, WebSocket hub & static host
│       ├── appsettings.json                   # Default Sensor:Mode & Archive:RootPath
│       ├── Services/TelemetryWebSocketHub.cs
│       └── wwwroot/
│           ├── index.html
│           ├── css/app.css
│           └── js/app.js
└── tests/
    └── RitabInspection.Tests/
        └── InspectionCoreTests.cs
```

## Quick Start

### Desktop App (Windows WPF + WebView2 `.exe` — Recommended)
```powershell
dotnet run --project src/RitabInspection.Desktop
```
Or in Visual Studio, right-click **`RitabInspection.Desktop`** → **Set as Startup Project** → press **`F5`**.
It launches a native Windows window (menu bar, status bar, shortcuts `F5`/`F9`/`F11`/`F12`) with the ASP.NET Core bridge running invisibly inside the same process.

### Web Host (Browser)
```powershell
dotnet run --project src/RitabInspection.Web
```
Then open **http://localhost:5080** in your browser.

## Switching to Real KEYENCE Hardware (`DirectLan`)

1. Install the licensed x64 KEYENCE **LJ-S8000** SDK and copy `LJS8_IF.dll` (and its native dependencies) next to `RitabInspection.Web.exe` (or on `PATH`).
2. Wire the 3200×3200 height/luminance buffer readout and TIFF writing in `src/RitabInspection.Core/Hardware/KeyenceLjSDirectLanService.cs` (`TriggerAndAcquireAsync`).
3. Set `"Sensor": { "Mode": "DirectLan" }` in `src/RitabInspection.Web/appsettings.json` — or switch at runtime using the **DRIVER** dropdown in the top toolbar (`POST /api/ljs/mode`).

## API Endpoints

| Method | Route | Purpose |
| --- | --- | --- |
| `GET` | `/api/health` | Host health & connected WebSocket client count |
| `GET` | `/api/ljs/status` | Active driver mode, DLL presence, specs & hardware status |
| `POST` | `/api/ljs/mode` | Switch between `Simulated` and `DirectLan` |
| `POST` | `/api/ljs/connect` | Connect active sensor head (`headModel`, `ipAddress`, `port`) |
| `POST` | `/api/ljs/disconnect` | Disconnect active sensor head |
| `POST` | `/api/ljs/trigger` | Acquire snapshot & broadcast over `/ws/telemetry` |
| `GET` | `/api/ljs/frame/latest` | Fetch latest acquired frame (`204` if empty) |
| `POST` | `/api/cad/parse` | Parse `.step`/`.stp`/`.stl`/`.json` CAD reference |
| `POST` | `/api/product/parse-csv` | Parse numeric CSV Z-height matrix |
| `POST` | `/api/inspection/evaluate` | Evaluate measurements against CAD & manual checklist |
| `POST` | `/api/inspection/simulate` | Generate IN-SPEC or OUT-OF-SPEC simulated frame |
| `POST` | `/api/reports/export` | Archive QC report JSON under `Archive:RootPath` |
| `GET` | `/api/bridge/source` | Return `KeyenceLjSDirectLanService.cs` & `Program.cs` source |
| `WS` | `/ws/telemetry` | Real-time JSON telemetry stream |

## Configuration (`appsettings.json`)

```json
{
  "Urls": "http://localhost:5080",
  "Sensor": {
    "Mode": "DirectLan"
  },
  "Archive": {
    "RootPath": "C:\\RiTAB\\Scans"
  }
}
```
