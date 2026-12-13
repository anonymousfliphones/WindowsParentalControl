# Parental Control for Windows

> **Vibe Coded Disclaimer**
>
> This application was entirely vibe coded using **Claude Code with Claude Opus 4.6 (High)** and should be treated as such. The code was generated through conversational AI-assisted development â€” no line was hand-written. While functional and tested on the developer's machine, it has not undergone formal code review, security audit, or extensive QA. Use at your own discretion, review the source before deploying in any sensitive environment, and expect rough edges.

> **About this fork**
>
> This is the AFPDevs fork of [robertpin/WindowsParentalControl](https://github.com/robertpin/WindowsParentalControl). It adds multiple lockout windows, an extra-time popup protected by the admin password, locking instead of signing out, an admin password with first-run setup, a master recovery code, and a self-contained installer. It also removes the event/activity log. See [What's new in this fork](#whats-new-in-this-fork).

## Download

Download the latest installer (`ParentalControlSetup.exe`) from the [Releases page](https://github.com/anonymousfliphones/WindowsParentalControl/releases). Run it as administrator and follow the on-screen instructions. You don't need to install .NET first: the runtime is bundled.

---

## What Is This?

Parental Control is a **Windows desktop application** that lets administrators enforce screen time limits and lockout times on local Windows user accounts. It has three parts:

- **Admin UI**: a WPF desktop app, protected by an admin password, where you set each user's daily limit and lockout windows and see today's usage.
- **Background Service**: a Windows Service that runs silently, tracks active sessions, and enforces limits. When time is up it shows the user a popup and then **locks** the session. It does not sign them out, so open apps and unsaved work stay as they are.
- **Extra-Time Popup**: a small app the service opens on the user's desktop. It counts down to the lock and lets a parent type the admin password to give extra minutes.

---

## What's New in This Fork

### Multiple Lockout Windows
- Add **as many lockout windows as you want** per user (e.g. 1:00 AM â€“ 9:00 AM for night-time, 3:00 PM â€“ 4:00 PM for homework)
- Each window can have an optional **label** (e.g. "Bedtime", "Homework")
- Times are shown in **12-hour AM/PM** format
- Windows that cross midnight (e.g. 10:00 PM â€“ 7:00 AM) work as expected
- Add or delete windows one at a time, or remove them all at once
- This replaces the original single "allowed hours" schedule

### Daily Time Limit
- Set a maximum number of minutes per day for each user, or remove the limit
- **Used today** is shown and can be edited (to give back time or correct it)
- Only today's count is stored. It starts again from zero each day, and no usage history is kept.

### Extra-Time Popup (instead of sign-out)
When a restricted user's daily time runs out or a lockout window starts:
1. A popup appears **immediately** on the user's screen, explaining why (e.g. *"The computer is locked from 1:00 AM to 9:00 AM (Bedtime)."*)
2. It counts down **2 minutes** ("Locking in 1:59â€¦") so the user can save their work
3. A parent can choose **15 / 30 / 60 / 120 minutes** or type a number, enter the **admin password**, and click to give extra time. The session stays unlocked for that long.
4. If no time is given, the session is **locked** (not signed out). All apps and documents stay open.
5. When the user signs back in while still restricted, the popup appears again, this time **full screen** with a **30-second** countdown, so unlocking again doesn't give 2 more free minutes

Other details:
- The popup can't be closed. If it is killed, the service reopens it with the time that was left.
- The countdown belongs to the **user**, not the sign-in, and is saved to disk: signing out and back in, or restarting the PC, continues it instead of starting a fresh 2 minutes. If it ran out in the meantime, the short full-screen countdown is shown.
- **5 wrong passwords** block password entry for **10 minutes**
- The check runs as soon as a user signs in or unlocks, so the popup has no delay
- Timers use the system tick count, so changing the clock doesn't stretch extra time

### Admin Password
- **First launch:** a welcome screen asks you to create the admin password before anything else
- **Every launch** after that asks for the admin password
- **Eye icon** on password fields to show or hide what you type
- **Settings (gear icon) â†’ Change admin password**: you must enter the current password first
- The password is stored only as a SHA-256 hash in `C:\ProgramData\ParentalControl\admin.hash` (folder limited to SYSTEM and Administrators)
- The same password is used in the extra-time popup

### Master Code (recovery)
A master code works anywhere the admin password is accepted (Admin UI and extra-time popup), so a forgotten admin password can be recovered. **It exists only on PCs you install with your own build that includes it:**

- The code itself lives in `installer/master-code.local`, a plain text file that is **gitignored** and read only by `build.ps1`
- `build.ps1` turns it into a **salted PBKDF2-SHA256 hash** (`installer/master.hash.local`, also gitignored), and that installer writes the hash to `C:\ProgramData\ParentalControl\master.hash` on the PC (SYSTEM and Administrators only). The code itself is never on the PC
- **GitHub releases have no master code.** A PC installed from a GitHub release has none. A PC that already has one keeps it when it updates from GitHub, because releases leave `master.hash` alone
- Uninstalling removes it with the rest of `C:\ProgramData\ParentalControl`
- Use a long code (12+ characters, mixed)

### Clock Protection
The service keeps its own clock, so changing the PC's clock or time zone can't end a lockout early or start a fresh day:
- **Its own clock:** the service counts time with Windows' uptime counter, which the clock can't change, starting from a trusted point
- **Internet time:** every 30 minutes, and right away whenever the PC clock jumps, it reads the real time from the `Date` header of an HTTPS response (microsoft.com, cloudflare.com or google.com) and corrects its clock. When offline, it keeps using its own clock and tries again every 5 minutes.
- **Saved time zone:** limits and lockout windows use the time zone saved when the service first ran. Daylight saving switches **only at the zone's real switch times**. Changing the time zone, or turning daylight saving off, has no effect.
- **Caught changes:** if the PC clock moves more than 2 minutes, or the time zone or daylight saving setting changes, while a restricted user is signed in, that user is locked for the **rest of the day**. A parent can still give extra time with the admin password.
- **Admins aren't affected:** changes made while only an admin is signed in (or nobody) carry no penalty. When online, restricted users' limits still follow the real time. When offline, the admin's new time is accepted, and a time zone change by an admin becomes the new saved zone.
- **No false alarms:** if Windows corrects a wrong clock (it now matches internet time), or the clock moves while waking from sleep, that isn't counted as tampering
- **Internet off at night** (e.g. a web filter that blocks it overnight): the service keeps its own clock and retries every 5 minutes with a short timeout, so enforcement isn't held up. Once set from internet time, the service ignores an "internet time" 2+ minutes away from its own clock (such as a block page stamped with the PC's clock).
- **Clock changed while the PC is off:** the service saves the last trusted time every minute. After a restart, it never starts earlier than that. Until internet time confirms the clock (at most 12 hours), restricted users are also limited at the **held time**: the last trusted time plus the time since startup, as if the PC had only just been switched off. So setting the clock forward in the BIOS at 1:30 AM doesn't end a 1â€“9 AM lockout or start a new day. If the PC was really off for hours and starts with no internet, a restricted user may stay locked until the internet is back or a parent gives time.
- A **BIOS password** is still recommended, so the BIOS clock and USB booting can't be changed at all

### Safe Mode
Normally Safe Mode would skip all limits, and it can be reached from the sign-in screen without a password. The installer registers the service to start in Safe Mode too. There it runs only a small guard: if a restricted user signs in, the PC restarts into normal Windows within a few seconds (and any "always start in Safe Mode" setting is cleared). Admins can still use Safe Mode as usual.

### Updates (you choose when)
Updates come from this repository's [GitHub Releases](https://github.com/anonymousfliphones/WindowsParentalControl/releases), but **nothing is installed until an admin says so**:
- A few minutes after the service starts, and then every 6 hours, it checks the latest release. If it's newer than the installed version, it downloads `ParentalControlSetup.exe` into `C:\ProgramData\ParentalControl\update\` (SYSTEM and Administrators only)
- **It is only kept if it's signed with the AFPDevs certificate.** Windows must confirm the signature is intact, and the signing certificate must be exactly the AFPDevs one (pinned by thumbprint in `UpdateVerifier.cs`). Anything else is deleted
- **Admins get a Windows notification:** when an admin signs in, a Windows notification "Parental Control update available" appears (and stays in the notification center for a day) with **Update now** and **Later**. Clicking the notification itself opens a small update window. If Windows notifications can't be shown, that window appears instead. Shown once per sign-in; kids' accounts never see it
- **The Admin UI shows a banner** with an **Update now** button while an update is waiting
- **Update now** asks the service (over its pipe, accepted from admin accounts only) to install it. The signature is checked again, the installer runs silently, and all settings and data are kept. The Admin UI closes during the update; open it again after about a minute
- **Safe updates:** the installer first closes Parental Control's own windows (Admin UI, popups) in every session, stops the service (an update keeps the service and only refreshes its settings), replaces the files, then starts it. If an install fails or is cancelled, it starts the service again before exiting, so a failed update never leaves the PC unprotected
- If GitHub can't be reached (e.g. the internet is off at night), it tries again in an hour
- To publish an update: push a new version tag (e.g. `v1.5.0`). GitHub Actions builds the installer, signs it and creates the release (see [Releasing](#releasing))

### Tracking Removed
- The original **event/audit log** (logins, logouts, sleep/wake, forced logouts and so on) has been removed, and the `events` table is dropped from existing databases
- Only what enforcement needs is stored: users, limits, lockout windows, and **today's** minutes used

### Installer
- **Self-contained**: the .NET 8 runtime is bundled, so it installs with nothing else to download
- **Universal**: one installer for **64-bit, 32-bit and ARM64** Windows 10/11. It carries both a 64-bit and a 32-bit build and installs the one that fits (64-bit and ARM64 Windows 11 get the 64-bit build; 32-bit and ARM64 Windows 10 get the 32-bit one)
- **License agreement page**: the user must accept the terms (`installer/license.txt`) before installing
- **Opens the Admin UI automatically** when installation finishes, ready for first-run setup
- **Code-signed as AFPDevs** (see [Code signing](#code-signing-optional)), so Windows shows AFPDevs instead of "Unknown Publisher"
- Release builds are produced and signed by GitHub Actions when a `v*` tag is pushed (`.github/workflows/release.yml`)

---

## Features

### User Management
- Automatically discovers all local Windows user accounts
- Filters out built-in system accounts (DefaultAccount, WDAGUtilityAccount, Guest)
- Distinguishes between standard users and administrators
- Administrator accounts are protected â€” they cannot be restricted (displayed as read-only in the UI)
- Removing a user also removes their limit, lockout windows and usage

### Automatic Enforcement
- The background service checks all active sessions every 5 seconds, and right away when a user signs in or unlocks
- A restricted user who has used up their daily limit, or is inside a lockout window, gets the extra-time popup and is then locked
- Usage is counted only while the session is unlocked. Locked or disconnected time is not counted.

### Clock Tamper Detection
- See [Clock Protection](#clock-protection): the service uses its own clock and internet time, and a clock or time zone change while a restricted user is signed in locks them for the rest of the day

### Sleep/Wake Awareness
- Usage tracking pauses when the system enters sleep mode
- Resumes accurately on wake â€” sleep time is not counted against the user
- All active session times are flushed to the database before sleep
- Detects missed sleep/hibernate events: a gap of more than 2 minutes in session activity counts as 1 minute

### Security
- The `C:\ProgramData\ParentalControl\` directory is locked via ACLs to SYSTEM and Administrators only
- Restricted users cannot directly access or modify the database or the password hash
- Extra time can only be given with the admin password (or master code), checked by the service, not by the popup

### Service Status Monitoring
- The admin UI polls the Windows Service status every 5 seconds
- Displays a green indicator when the service is running, red when it's down

---

## Architecture

```
+---------------------------+       +-----------------------------+       +---------------------------+
|   ParentalControl.Admin   |       |  ParentalControl.Service    |       |  ParentalControl.Prompt   |
|   (WPF Desktop App)       |       |  (Windows Service, SYSTEM)  |       |  (WPF, runs as the user)  |
|                           |       |                             |       |                           |
|  - Admin password gate    |       |  - Session Tracker          | start |  - Countdown to lock      |
|  - Dashboard View         |       |  - Usage Monitor Worker     |------>|  - Give extra minutes     |
|  - User Detail View       |       |  - Enforcement State        |       |  - Full-screen after lock |
|  - Settings / password    |       |  - Grant Pipe Server        |<------|                           |
|  - Service Status Monitor |       |  - User Session Launcher    | pipe  |                           |
+------------+--------------+       +-------------+---------------+       +---------------------------+
             |                                    |
             |          Shared Library            |
             +--------->  ParentalControl.Core <--+
                        |                      |
                        |  - Data Models       |
                        |  - Repositories      |
                        |  - Database Manager  |
                        |  - Session Manager   |
                        |  - Admin Password    |
                        |  - Master Code       |
                        +----------+-----------+
                                   |
                            SQLite Database
                   (C:\ProgramData\ParentalControl\data.db)
```

The Admin UI and the Service share the same SQLite database, and the Service reads limit changes on its next check. The Service starts the Prompt on the user's desktop (`CreateProcessAsUser`). The Prompt sends the minutes and password back over the named pipe `ParentalControl.Grant`. The Service checks the password and which session sent the request, then gives the extra time.

---

## Tech Stack

| Component | Technology |
|---|---|
| UI Framework | WPF (Windows Presentation Foundation) |
| UI Theme | Material Design Themes for WPF (Indigo/Amber) |
| Architecture Pattern | MVVM (CommunityToolkit.Mvvm) |
| Backend Service | .NET Worker Service (Windows Service) |
| Database | SQLite (Microsoft.Data.Sqlite) |
| Logging | Serilog (rolling file, 30-day retention) |
| Platform Integration | Windows Terminal Services API (P/Invoke) |
| Service â†” Popup IPC | Named pipe |
| Installer | Inno Setup 6 |
| Target Framework | .NET 8.0 (self-contained) |
| Target OS | Windows 10/11: 64-bit, 32-bit and ARM64 (one universal installer) |

---

## Project Structure

```
ParentalControl/
â”œâ”€â”€ src/
â”‚   â”œâ”€â”€ ParentalControl.Admin/           # WPF Admin UI
â”‚   â”‚   â”œâ”€â”€ App.xaml(.cs)                # Startup: first-run setup or password prompt, then main window
â”‚   â”‚   â”œâ”€â”€ MainWindow.xaml(.cs)         # Main window, service status, Settings (gear) menu
â”‚   â”‚   â”œâ”€â”€ Views/
â”‚   â”‚   â”‚   â”œâ”€â”€ WelcomeDialog.xaml(.cs)        # First launch: create the admin password
â”‚   â”‚   â”‚   â”œâ”€â”€ MasterCodeDialog.xaml(.cs)     # Admin password prompt on launch
â”‚   â”‚   â”‚   â”œâ”€â”€ ChangePasswordDialog.xaml(.cs) # Change password (needs the current one)
â”‚   â”‚   â”‚   â”œâ”€â”€ DashboardView.xaml(.cs)        # User list and admin list
â”‚   â”‚   â”‚   â””â”€â”€ UserDetailView.xaml(.cs)       # Daily limit + lockout windows per user
â”‚   â”‚   â”œâ”€â”€ ViewModels/
â”‚   â”‚   â”‚   â”œâ”€â”€ MainViewModel.cs         # Service polling, view navigation
â”‚   â”‚   â”‚   â”œâ”€â”€ DashboardViewModel.cs    # User discovery
â”‚   â”‚   â”‚   â”œâ”€â”€ UserDetailViewModel.cs   # Daily limit, used today, lockout windows
â”‚   â”‚   â”‚   â””â”€â”€ UserRow.cs               # Per-user presentation model
â”‚   â”‚   â”œâ”€â”€ Helpers/
â”‚   â”‚   â”‚   â””â”€â”€ DataGridScrollHelper.cs  # Shared DataGrid scroll behavior
â”‚   â”‚   â””â”€â”€ Services/
â”‚   â”‚       â””â”€â”€ UserDiscovery.cs         # Windows local user enumeration
â”‚   â”‚
â”‚   â”œâ”€â”€ ParentalControl.Core/            # Shared library
â”‚   â”‚   â”œâ”€â”€ Data/
â”‚   â”‚   â”‚   â”œâ”€â”€ DatabaseManager.cs       # SQLite initialization and schema
â”‚   â”‚   â”‚   â”œâ”€â”€ UserRepository.cs        # User CRUD
â”‚   â”‚   â”‚   â”œâ”€â”€ LimitRepository.cs       # Daily limit CRUD
â”‚   â”‚   â”‚   â”œâ”€â”€ LockoutWindowRepository.cs # Lockout window CRUD
â”‚   â”‚   â”‚   â”œâ”€â”€ ClockStateFile.cs        # Saved time zone, today's date, clock-change locks (clock.json)
â”‚   â”‚   â”‚   â””â”€â”€ UsageRepository.cs       # Today's usage
â”‚   â”‚   â”œâ”€â”€ Models/
â”‚   â”‚   â”‚   â”œâ”€â”€ User.cs                  # User model (Id, Sid, Username, IsRestricted)
â”‚   â”‚   â”‚   â”œâ”€â”€ LimitConfig.cs           # Limit model (DailyMinutes)
â”‚   â”‚   â”‚   â””â”€â”€ LockoutWindow.cs         # Lockout window (start, end, label)
â”‚   â”‚   â”œâ”€â”€ Security/
â”‚   â”‚   â”‚   â”œâ”€â”€ AdminPassword.cs         # Password hash: set, verify, change
â”‚   â”‚   â”‚   â””â”€â”€ MasterCode.cs            # Master code check (hash generated by build.ps1)
â”‚   â”‚   â”œâ”€â”€ Platform/
â”‚   â”‚   â”‚   â”œâ”€â”€ SessionManager.cs        # WTS API wrapper (sessions, lock)
â”‚   â”‚   â”‚   â””â”€â”€ NativeMethods.cs         # P/Invoke for wtsapi32.dll
â”‚   â”‚   â””â”€â”€ Logging/
â”‚   â”‚       â””â”€â”€ LoggingConfig.cs         # Serilog configuration
â”‚   â”‚
â”‚   â”œâ”€â”€ ParentalControl.Prompt/          # Popups shown on the user's desktop
â”‚   â”‚   â”œâ”€â”€ App.xaml(.cs)                # Reads --reason, --seconds, --fullscreen, --update
â”‚   â”‚   â”œâ”€â”€ PromptWindow.xaml(.cs)       # Time's up: countdown, minutes, password, sends request to the service
â”‚   â”‚   â””â”€â”€ UpdateWindow.xaml(.cs)       # "Update available" notice for admins
â”‚   â”‚
â”‚   â””â”€â”€ ParentalControl.Service/         # Windows Service
â”‚       â”œâ”€â”€ Program.cs                   # Host setup, DI registration
â”‚       â”œâ”€â”€ ParentalControlServiceLifetime.cs  # Logon/lock/unlock & power event handlers
â”‚       â”œâ”€â”€ SessionTracker.cs            # Active session tracking, usage counting
â”‚       â”œâ”€â”€ UsageMonitorWorker.cs        # Enforcement loop (popup â†’ lock)
â”‚       â”œâ”€â”€ TrustedClock.cs              # Own clock + internet time + saved time zone, catches clock changes
â”‚       â”œâ”€â”€ SafeModeGuard.cs             # In Safe Mode: restarts the PC if a restricted user signs in
â”‚       â”œâ”€â”€ EnforcementState.cs          # Extra-time grants, popups, wrong-password block
â”‚       â”œâ”€â”€ GrantPipeServer.cs           # Named pipe that receives extra-time requests
â”‚       â”œâ”€â”€ UpdateWorker.cs              # Downloads + verifies updates, notifies admins, installs on request
â”‚       â”œâ”€â”€ LocalAdmins.cs               # Which users are in the Administrators group
â”‚       â”œâ”€â”€ UpdateVerifier.cs            # Only runs updates signed with the AFPDevs certificate
â”‚       â””â”€â”€ UserSessionLauncher.cs       # Starts the popup in the user's session
â”‚
â”œâ”€â”€ installer/
â”‚   â”œâ”€â”€ ParentalControl.iss              # Inno Setup installer script
â”‚   â”œâ”€â”€ license.txt                      # License agreement shown by the installer
â”‚   â”œâ”€â”€ AFPDevs-codesign.cer             # Public code-signing certificate
â”‚   â””â”€â”€ Output/                          # Generated installer output
â”‚
â”œâ”€â”€ .github/workflows/release.yml        # Builds and publishes a release on v* tags
â”œâ”€â”€ build.ps1                            # Build, sign & package script
â”œâ”€â”€ icon.ico                             # Application icon
â”œâ”€â”€ ParentalControl.slnx                 # Solution file
â””â”€â”€ .gitignore
```

---

## Getting Started

### Prerequisites

- **Windows 10/11** (to build; the installer runs on 64-bit, 32-bit and ARM64 Windows)
- **.NET 8 SDK** (only to build; the installer doesn't need it): [Download](https://dotnet.microsoft.com/download/dotnet/8.0)
- **Inno Setup 6** (for building the installer): [Download](https://jrsoftware.org/isdownload.php)

### Clone the Repository

```bash
git clone https://github.com/anonymousfliphones/WindowsParentalControl.git
cd WindowsParentalControl
```

### Master Code (optional)

To build with a master recovery code, put the code (just the code, nothing else) in `installer\master-code.local`:

```powershell
Set-Content -NoNewline installer\master-code.local "your-long-code-here"
```

The file is in `.gitignore`, so the code never ends up on GitHub, and `build.ps1` compiles in only a hash of it. Builds without the file simply have no master code.

### Running in Development

To run the Admin UI directly during development:

```bash
dotnet run --project src/ParentalControl.Admin
```

To run the Service in console mode during development:

```bash
dotnet run --project src/ParentalControl.Service
```

> **Note:** The service needs to run with administrator privileges to track and lock sessions. Right-click your terminal and "Run as Administrator" before starting the service.

### Building the Installer

The `build.ps1` script publishes the Service, Admin UI and Prompt as self-contained **win-x64 and win-x86** binaries and then invokes Inno Setup to create one universal installer:

```powershell
.\build.ps1
```

If Inno Setup is installed somewhere other than the default folder, pass its path:

```powershell
.\build.ps1 -InnoSetupPath "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
```

If the script fails with this error:

```
.\build.ps1 : File C:\Users\Robert\Desktop\ParentalControl\build.ps1 cannot be loaded because running scripts is
disabled on this system. For more information, see about_Execution_Policies at
https:/go.microsoft.com/fwlink/?LinkID=135170.
```

Run it with the execution policy bypassed:

```powershell
powershell.exe -ExecutionPolicy Bypass -File .\build.ps1
```

The build produces:
- `publish/x64/` and `publish/x86/`: self-contained 64-bit and 32-bit builds (`service/` and `admin/`, the admin folder also holding the extra-time popup)
- `installer/Output/ParentalControlSetup.exe`: the universal installer

### Code Signing (optional)

`build.ps1` signs the installer as **AFPDevs** when all of these are present:

- `installer/AFPDevs-codesign.pfx`: the signing certificate with its private key (gitignored)
- `installer/AFPDevs-codesign.password.local`: the PFX password (gitignored)
- `signtool.exe` from the Windows SDK

If any are missing, the build still works but is unsigned (pass `-RequireSigning` to make that an error). `signtool.exe` is found automatically in any installed Windows SDK.

The certificate is self-signed, RSA 4096, valid until **December 10, 2126**. A PC shows AFPDevs as the publisher only after `installer/AFPDevs-codesign.cer` is imported into its **Trusted Root Certification Authorities** and **Trusted Publishers** stores. The updater doesn't need that: it checks the certificate's thumbprint itself.

> If the certificate is ever replaced, installed PCs will reject updates signed with the new one. Ship a release signed with the **old** certificate that pins the new thumbprint first.

### Releasing

GitHub Actions builds, signs and publishes a release. Start it either way:

- **On GitHub:** **Actions** tab → **Build and Release** → **Run workflow** → enter a version (e.g. `1.5.5`) → **Run workflow**. It builds `main`, then creates the `v1.5.5` tag and the release
- **From a terminal:** push a tag such as `v1.5.5`

The version must be higher than the one installed on the PCs, or they won't offer the update. The build stops if that release or tag already exists. It needs two repository secrets (**Settings â†’ Secrets and variables â†’ Actions**):

| Secret | Contents |
|---|---|
| `SIGNING_PFX_BASE64` | `installer/AFPDevs-codesign.pfx`, base64-encoded |
| `SIGNING_PFX_PASSWORD` | The PFX password |

The version comes from the tag (`v1.5.0` â†’ 1.5.0). Local builds use the latest tag unless `-Version` is given.

### Installing

Run `ParentalControlSetup.exe` as administrator. The installer will:

1. Show the license agreement, which must be accepted
2. Install files to `C:\Program Files\ParentalControl\`
3. Register and start the `ParentalControl.Service` Windows Service (auto-start, runs as LocalSystem)
4. Configure automatic service restart on failure (10s, 30s, 60s intervals)
5. Create Start Menu and Desktop shortcuts for the Admin UI **for the admin running the installer only**, so kids' accounts don't show the app (shortcuts from older versions on the all-users desktop/Start menu are removed)
6. Open the Admin UI, which asks you to create the admin password

### Uninstalling

Uninstall **Parental Control** from **Settings â†’ Apps â†’ Installed apps** (or run `unins000.exe` in `C:\Program Files\ParentalControl\`). The uninstaller will:

- Stop and remove the `ParentalControl.Service` Windows Service
- Remove all program files from `C:\Program Files\ParentalControl\`
- Remove the database, password hash and logs from `C:\ProgramData\ParentalControl\`
- Remove Start Menu and Desktop shortcuts

---

## How It Works

### Service Lifecycle

1. **Startup**: the service initializes the SQLite database, recovers any existing active sessions, and starts the monitoring loop.
2. **Sign-in / Unlock**: the session is tracked and checked right away. If the user is restricted, the extra-time popup appears without delay.
3. **Monitoring Loop**: every 5 seconds, the service checks the clock and time zone (see [Clock Protection](#clock-protection)), adds the time used by each unlocked session and checks the user's daily limit and lockout windows. If the user is restricted and has no extra time left, the popup is shown. When its countdown ends, the session is locked.
4. **Extra Time**: the popup sends the minutes and password over the named pipe. If the password (or master code) is right, the user gets that many minutes before the popup comes back.
5. **Lock / Sign-out**: when a session is locked, disconnected or signed out, its time is saved and counting stops until it's unlocked.
6. **Sleep/Wake**: on system sleep, all session times are flushed and tracking pauses. On wake, tracking resumes without counting sleep time.

### Data Flow

The Admin UI and the Service both read/write the same SQLite database at `C:\ProgramData\ParentalControl\data.db`; the database is the shared state between them. SQLite's WAL (Write-Ahead Logging) mode ensures safe concurrent access. The only IPC is the `ParentalControl.Grant` named pipe between the popup and the Service.

### Database Schema

| Table | Purpose |
|---|---|
| `users` | Local Windows users (SID, username, restricted flag) |
| `limits` | Per-user daily limit in minutes |
| `lockout_windows` | Per-user lockout windows (start, end, label) |
| `usage` | Minutes used today (older days are deleted) |

---

## File Locations (After Installation)

| Path | Contents |
|---|---|
| `C:\Program Files\ParentalControl\admin\` | Admin UI and extra-time popup binaries |
| `C:\Program Files\ParentalControl\service\` | Service binaries |
| `C:\ProgramData\ParentalControl\data.db` | SQLite database |
| `C:\ProgramData\ParentalControl\admin.hash` | Admin password hash |
| `C:\ProgramData\ParentalControl\master.hash` | Master code hash (only on PCs installed with a master code build) |
| `C:\ProgramData\ParentalControl\clock.json` | Saved time zone, the service's date, last trusted time, and today's clock-change locks |
| `C:\ProgramData\ParentalControl\countdowns.json` | Today's popup countdown per user (so signing out doesn't reset it) |
| `C:\ProgramData\ParentalControl\logs\` | Rolling log files (30-day retention) |

---

## License

This project is licensed under the [MIT License](LICENSE).
