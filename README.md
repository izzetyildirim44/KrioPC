# KrioPC

**KrioPC** is a fast, lightweight, **100% free & open-source (MIT)** hybrid system protection application for Windows 10 and Windows 11 (all editions: Home, Pro, Pro Education, Education, Enterprise, and LTSC). Built for school computer labs, classrooms, and interactive whiteboards, it resets system changes on every reboot and supports classroom-wide **LAN management**.

## How It Works (Hybrid Protection Architecture)

KrioPC automatically detects the installed Windows edition and selects the strongest protection engine available for that machine:

1. **UWF Full Disk Protection** *(Windows 10/11 Education, Enterprise, LTSC)*: Manages Microsoft's built-in kernel-level *Unified Write Filter* driver. All changes written to protected volumes (`C:`, `D:`, etc.) are discarded in seconds upon restart.
2. **Smart Shield Engine** *(Windows 10/11 Home, Pro, Pro Education)*: Uses a lightweight startup service (`KrioPC.Service`) to restore protected folders and user workspaces back to a clean baseline snapshot before the desktop appears.

## Key Features (v0.9.7 — 100% Free & Open Source)

* **MIT Open Source License:** Completely free and unrestricted for schools, teachers, labs, and educational institutions.
* **Zero-Close Automatic Background Updates:** Checks `https://evrakhane.com.tr/kriopc/version.json`, verifies SHA-256 integrity, and applies updates in the background without closing the application — persisting changes directly to disk even when protection is active (`uwfmgr file commit` & built-in Smart Shield exclusions).
* **20 European Languages (Live Switching):** Defaults to English and supports instant switching (without restart) across English, Turkish, German, French, Spanish, Italian, Portuguese, Dutch, Polish, Russian, Ukrainian, Czech, Hungarian, Romanian, Swedish, Greek, Bulgarian, Danish, Finnish, and Norwegian — including the Settings panel and 5-section Visual User Guide.
* **One-Time Thaw:** Temporarily unfreezes the machine for a single boot to install software or updates; protection automatically re-engages on the following restart.
* **Scheduled Maintenance Calendar:** Automatically thaws during a configured weekly window (e.g., Fridays `17:00 – 18:00`) for Windows Updates and refreezes when the window ends.
* **USB Storage Lock (Local & Classroom-Wide):** Blocks USB flash drives with one click during exams without affecting keyboards, mice, or printers.
* **Classroom Management (Teacher LAN Console):** Automatically discovers all KrioPC clients on the local network via UDP broadcast and sends bulk **Freeze / Thaw / Lock USB / Unlock USB / Restart** commands.
* **HMAC-SHA256 Network Security:** All LAN commands are authenticated with a shared *Network Security Key* and a `±120 s` timestamp window.
* **System Tray & Global Hotkey:** Runs quietly in the system tray with color-coded status icons and opens with password authentication via **`Ctrl+Alt+Shift+K`**.
* **Multi-Language Installer (`KrioPC_Kurulum_v0.9.7.exe`):** Inno Setup 6 wizard supporting 21 European languages with password-protected uninstall.
* **Automated GitHub Actions Release Pipeline:** Transparent cloud builds and releases via `.github/workflows/release.yml`.
* **Landing Page & Embeddable Widget:** `web/evrakhane-kriopc/` contains the 20-language landing page (`https://www.evrakhane.com.tr/kriopc/`) and a one-line embed widget (`embed-widget.js`).

## Project Structure

```text
KrioPC/
├── docs/
│   └── MIMARI.md               # Technical architecture and security documentation
├── installer/
│   └── KrioPC.iss              # Multi-language Inno Setup 6 installer script
├── scripts/
│   ├── publish.ps1             # Self-contained single-file (.exe) publish script
│   ├── build-installer.ps1     # Installer (.exe) and patch (.zip) build script
│   ├── sign-binaries.ps1       # Optional Authenticode signing helper
│   └── create-school-cert.ps1  # Local school/lab self-signed certificate helper
├── src/
│   ├── KrioPC.Core/            # Hybrid protection engines, LAN protocol, USB, maintenance, i18n, updater
│   ├── KrioPC.Service/         # Startup restore, scheduled maintenance, and LAN agent service
│   └── KrioPC.App/             # WPF desktop UI, system tray, visual user guide, and teacher console
├── tests/
│   └── KrioPC.Core.Tests/      # xUnit unit and integration tests (42 tests)
├── web/
│   └── evrakhane-kriopc/       # 20-language web landing page & update manifest
├── KrioPC.sln                  # .NET 10.0 solution file
└── README.md
```

## Build, Test, and Create Installer

```powershell
# Build the solution
dotnet build KrioPC.sln --configuration Release

# Run all unit and integration tests
dotnet test KrioPC.sln --configuration Release

# Build the installer (KrioPC_Kurulum_v0.9.7.exe) and patch package (.zip):
# (If Inno Setup 6 is not installed: winget install JRSoftware.InnoSetup)
powershell -ExecutionPolicy Bypass -File .\scripts\build-installer.ps1

# Optionally build with an Authenticode code-signing certificate (.pfx):
powershell -ExecutionPolicy Bypass -File .\scripts\build-installer.ps1 -PfxPath ".\private-keys\cert.pfx" -PfxPassword "PASSWORD"

# Generate a local code-signing certificate for internal school/lab deployments:
powershell -ExecutionPolicy Bypass -File .\scripts\create-school-cert.ps1
```

## License

* **License:** [MIT License](LICENSE) — 100% free and open source for schools, teachers, and educational institutions.
