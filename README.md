<div align="center">

<img src="docs/images/logo.png" alt="Sessionwright logo" width="96" height="96">

# Sessionwright

**The remote desktop manager for people who live on many servers.**

One window per session, a Fluent look, and everything around a session that usually takes a second tool:<br>
starting the machine, seeing who is signed in, running a script on it.

[![Build](https://github.com/Patri0s/Sessionwright/actions/workflows/build.yml/badge.svg)](https://github.com/Patri0s/Sessionwright/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/Patri0s/Sessionwright?display_name=tag&sort=semver&color=2f81f7)](https://github.com/Patri0s/Sessionwright/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/Patri0s/Sessionwright/total?color=2f81f7)](https://github.com/Patri0s/Sessionwright/releases)
![Platform](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)
[![License: MIT](https://img.shields.io/badge/license-MIT-2ea043)](LICENSE)

[**Download**](https://github.com/Patri0s/Sessionwright/releases/latest) ·
[Features](#features) ·
[Getting started](#getting-started) ·
[Azure](#azure) ·
[Your data](#your-data-and-privacy) ·
[Polski](docs/README.pl.md)

<br>

<a href="https://buymeacoffee.com/patri0s"><img src="https://cdn.buymeacoffee.com/buttons/v2/default-yellow.png" alt="Buy Me a Coffee" height="50"></a>

<br>

<img src="docs/images/main.png" alt="The main window: connections on the left, open sessions on the right" width="900">

</div>

## Why Sessionwright

- **Sessions are windows.** Each one has its own taskbar entry, remembers its monitor and size, and goes full screen on the monitors you pick.
- **No picture jumps.** Switching between window and full screen happens under a short cover that lifts once the server has repainted.
- **The machine is part of the connection.** Start an Azure VM that is off, postpone its auto-shutdown, see who is signed in, run a script — without leaving the app.
- **Nothing is left behind.** Sessions you disconnected without signing out are remembered and shown, so nothing keeps running on a server by accident.
- **Private by design.** Passwords are encrypted for your Windows account or stay in your password manager, there is no telemetry, and the app talks only to your servers, Azure and the update feed.

## Features

<table>
<tr>
<td width="33%" valign="top">

### Connections

- Nested groups with drag and drop
- Favorites on <kbd>Ctrl</kbd>+<kbd>1</kbd>…<kbd>9</kbd>
- Credential library, inherited from groups
- Passwords from Azure Key Vault, Bitwarden or KeePass
- RDP settings inherited the same way
- Environment colors, notes and links
- Shared team lists, without passwords
- Import from `.rdp`, RDCMan and mRemoteNG
- SSH servers next to the RDP ones

</td>
<td width="33%" valign="top">

### Sessions

- One window per session
- Remote resolution follows the window
- Full screen on any, all or chosen monitors
- Sign out, <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>Del</kbd>, reconnect
- Small always-on-top view
- Connection quality at a glance
- Through an SSH server, and a history of every connect

</td>
<td width="33%" valign="top">

### Machines

- Azure VM state next to the connection
- Groups synchronized with a subscription
- Start, shut down, restart
- Postpone or skip the auto-shutdown
- Start machines ahead of the working day
- Signed-in users: sign out or disconnect
- Script library with output in a window

</td>
</tr>
</table>

### Search that is also a command line

Press <kbd>Ctrl</kbd>+<kbd>F</kbd> and type. The same box finds a connection, connects to an address you type, and runs commands: `start vm-12`, `restart prod`, `who is on srv01`. A global key (set in Settings) brings it forward from anywhere in Windows.

<div align="center">
<img src="docs/images/search.png" alt="Typing “restart” lists the restart command for every machine it applies to" width="900">
</div>

### Scripts on the machine

Run PowerShell on the machine behind a connection and read the output in a window. On an Azure-linked connection no port has to be open: scripts go through Azure Run Command. On any other connection they go over PowerShell remoting (WinRM) with the connection's credential. Built in: free disk space, service status, uptime and the busiest processes, restart IIS, restart the batch service, pending reboot. Add your own under *More → Scripts*. Mark several connections, or open a group's menu, and the script runs on all of them at once, with one table of results.

<div align="center">
<img src="docs/images/scripts.png" alt="The script library" width="700">
</div>

### SSH in the same list

A connection can be an SSH one. It opens a terminal in a window of its own, with the same environment color, credential, VPN and Azure options as a remote desktop session. The connecting is done by the OpenSSH client that ships with Windows, so your keys, your agent, `~/.ssh/config` and `known_hosts` are the ones you already have; Sessionwright adds the window around it: a saved password handed over without ever being on a command line, a new server's fingerprint shown before it is trusted, search, files dragged onto the terminal, a jump host and forwarded ports chosen in the connection's settings.

<div align="center">
<img src="docs/images/terminal.png" alt="A terminal window with the search box open" width="800">
</div>

### More details

<details>
<summary><b>Connections</b></summary>

- A tree of connections in nested groups, with drag and drop, favorites and multiple selection. A compact view (*Settings → Appearance*) shows one line per connection with the address on hover, a filter shows only the reachable connections or those with a session open, and a folded group says how many connections it holds.
- A credential library. Passwords are encrypted for your Windows account (DPAPI), or with a master password of yours, and can be inherited from a group.
- Or a credential's password stays in your password manager and is read at each connection: an Azure Key Vault secret (with the Azure account you signed in with), a Bitwarden item (through the Bitwarden CLI, `bw`) or a KeePass entry (through KeePassXC's `keepassxc-cli`, which opens KeePass databases too). Bitwarden and KeePass ask for their own password once each time Sessionwright starts and keep it in memory only. *Check* next to it reads the password once to show that it works.
- RDP settings inherited the same way: connection → nearest group → defaults.
- Environment colors (red for production, say) shown on the row, the session window and the full-screen bar.
- Notes and web links on a connection or a group; a group's link can be a template (`https://{name}.example.com`).
- Host availability at a glance (a TCP check of the RDP port).
- Shared lists for a team: a file on OneDrive, a network share or behind an https address shows under a group of yours, read-only. It carries no passwords: you set your own credential, VPN and color on the group, and the list's connections inherit them. It is read again at every start and shows from a copy on your PC when the share is away.
- A remote desktop through an SSH connection: for a server whose RDP port is not reached from your PC, Sessionwright opens a tunnel through the SSH connection you pick (with its user, key file and saved password) and connects through it. Nothing else to install on the server, and the tunnel ends with the session.
- Before connecting, a VPN set up in Windows (signed in with the connection's own credential, the password handed to Windows directly) or any command: run only when the server does not answer, and the session connects once it does.
- Links to a connection: *Copy link to this connection*, paste it into a chat, a wiki or an e-mail, and a click opens the same server for whoever has Sessionwright, with their own credentials. The link is an https one to a small page that hands it to the app; the server address after `#` never leaves the browser. A server that is not in their list asks first.
- Import from `.rdp`, Remote Desktop Connection Manager (`.rdg`) and mRemoteNG (`confCons.xml`); export with passwords protected by a password of your choice.

</details>

<details>
<summary><b>SSH terminal</b></summary>

- Windows' own `ssh.exe` in a window: xterm.js draws it, with Cascadia Mono and the Nerd Font icons brought along, so a prompt such as Oh My Posh shows as meant.
- Signing in with the connection's credential (the saved password answers only its own account on its own host), or with a user and a key file of the connection's own; a key's passphrase is asked for in a window.
- A server not seen before is asked about with its fingerprint; a changed key is refused and said in words. The keys stay in OpenSSH's `known_hosts`.
- *Connect through* another SSH connection (a jump host, with its user, key file and saved password) and forward ports while connected: `L 5433:db.internal:5432`, `R 8080:localhost:3000`, `D 1080`.
- Files and folders dropped on the terminal are copied to your home folder on the server, with their progress; *Download from the server* brings one back.
- *Files on the server* opens a panel beside the terminal with the server's folders (over SFTP, signed in once while it is open): a double-click opens a folder or brings a file to Downloads, files dropped on the panel go to the folder it shows, and its menu downloads elsewhere or copies a path. A file or folder dragged out of the panel to Explorer is downloaded where it is dropped, one at a time.
- <kbd>Ctrl</kbd>+<kbd>C</kbd> copies a selection (and interrupts without one), <kbd>Ctrl</kbd>+<kbd>V</kbd> pastes and asks before pasting several lines, <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>F</kbd> searches, <kbd>Ctrl</kbd> with the wheel sets the text size.
- Editing what is typed as in Windows: <kbd>Ctrl</kbd>+<kbd>A</kbd> selects it, <kbd>Shift</kbd> with the arrows, <kbd>Home</kbd> and <kbd>End</kbd> selects a part, typing or <kbd>Backspace</kbd> replaces the selection and <kbd>Ctrl</kbd>+<kbd>X</kbd> cuts it; <kbd>Ctrl</kbd>+<kbd>Backspace</kbd> deletes a word and <kbd>Ctrl</kbd> with the arrows moves by one. Full-screen programs get the keys as they are, and a setting leaves them all to the shell.
- The window's title follows the shell's own; a terminal that printed something in the background gets a dot; why a session ended is said in words, and a lost connection is tried again by itself.
- Full screen with the same bar as a remote desktop session, the small always-on-top view, the buttons under the taskbar thumbnail, and a page of its own in Settings.

</details>

<details>
<summary><b>Sessions</b></summary>

- Every session in its own window with its own taskbar entry. The remote resolution follows the window.
- Full screen on any monitor, on all of them, or on the ones you pick; drag the bar to another monitor and the session follows.
- A status screen of its own while connecting and signing in, with a one-sentence message when a connection fails.
- Sign out, Ctrl+Alt+Del and reconnect from the title bar, the full-screen bar and the taskbar thumbnail.
- A small always-on-top view of a session, to keep an eye on a long build while you work elsewhere.
- Every connection opens where it was last time: monitor, position and size.
- Favorites and recent connections on the taskbar jump list.
- A history of every session and terminal: when, as whom, how long, and how it ended (signed out, left running, failed and why), searchable, for all connections or one. A double-click connects again. Kept on this PC only, without addresses or passwords.

</details>

<details>
<summary><b>Machines</b></summary>

- Link a connection to an Azure VM: its state shows next to the connection, and connecting starts a machine that is off (after asking).
- Synchronize a group with Azure: the VMs of a subscription (optionally one resource group or tag) become its connections, with their public or private address; new machines appear, addresses stay current, and nothing is removed without asking. A role that cannot read network resources is enough: running machines are then asked for their addresses through Run Command.
- Start, shut down (deallocate), restart; postpone or skip the auto-shutdown; start machines ahead of the working day.
- Wake a machine that is not in Azure (Wake-on-LAN): give the connection its MAC address, and connecting to it while it is off wakes it first. It has to be in the same local network as your PC.
- See who is signed in on a server and sign them out or disconnect them, without opening a session.
- A script library: run PowerShell on the machine and read the output and errors in a window.

</details>

<details>
<summary><b>The app itself</b></summary>

- English and Polish, light, dark and high-contrast themes, screen reader support.
- Updates itself in the background; "What's new" after an update.
- Lives in the notification area if you want it to, and can start with Windows.

</details>

## Getting started

### Install

Requires Windows 10 (1809 or later) or 11 (x64). No administrator rights needed.

1. Download **`Sessionwright-win-Setup.exe`** from the [latest release](https://github.com/Patri0s/Sessionwright/releases/latest).
2. Run it. Sessionwright installs for the current user into `%LocalAppData%\Sessionwright`.

Prefer no installer? **`Sessionwright-win-Portable.zip`** from the same page runs from any folder, and with a master password it can keep its data next to the program: a copy on a USB stick works on every PC. Deploying to many PCs? **`Sessionwright-win.msi`** is there too.

The installer adds a shortcut to the desktop and to the Start menu; *Settings → General* removes either. Uninstalling asks whether to keep your connections and settings or remove them.

> [!NOTE]
> The installer is not code-signed yet, so Windows SmartScreen may show "Windows protected your PC". Choose **More info → Run anyway**.

Sessionwright checks for updates in the background and installs a new version when you confirm, or at the next start.

### First steps

1. **Add a connection** — *New connection*, type the host, pick or create a credential.
2. **Connect** — double-click it, or press <kbd>Ctrl</kbd>+<kbd>F</kbd>, type part of its name and press <kbd>Enter</kbd>.
3. **Group and color** — drag connections into groups; give a group a color and a credential, and everything in it inherits both.

Coming from another tool? *More → Import* reads `.rdp`, `.rdg` and mRemoteNG files.

### Keyboard

| Keys | Action |
|---|---|
| <kbd>Ctrl</kbd>+<kbd>F</kbd> | Search, connect to an address, or run a command |
| <kbd>Ctrl</kbd>+<kbd>N</kbd> | New connection |
| <kbd>Ctrl</kbd>+<kbd>1</kbd>…<kbd>9</kbd> | Connect to that favorite |
| <kbd>Enter</kbd> / <kbd>F2</kbd> / <kbd>Del</kbd> | Connect / edit / delete the selected item |
| <kbd>Shift</kbd>+<kbd>↑</kbd>/<kbd>↓</kbd>, <kbd>Ctrl</kbd>+<kbd>A</kbd> | Select several connections |
| <kbd>Ctrl</kbd>+<kbd>Z</kbd> | Undo the delete just made |
| <kbd>Ctrl</kbd>+<kbd>M</kbd> | Azure machines |
| <kbd>Ctrl</kbd>+<kbd>,</kbd> | Settings |
| <kbd>F1</kbd> | All shortcuts |
| <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>Enter</kbd> (in a session) | Full screen on / off |
| <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>←</kbd> / <kbd>→</kbd> (in a session) | Previous / next open session |
| <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>↓</kbd> | Session switcher |

## Azure

Sign in under *Settings → Azure accounts*, then link a connection to a VM in its editor. Sessionwright talks to Azure Resource Manager as you; what works depends on your role on the machine:

| Feature | Needs |
|---|---|
| State, start, shut down, restart | `Microsoft.Compute/virtualMachines/*` actions (e.g. Virtual Machine Contributor) |
| Postpone or skip the auto-shutdown | `Microsoft.DevTestLab/schedules/write` on the resource group |
| Scripts, signed-in users through Azure | `Microsoft.Compute/virtualMachines/runCommand/action` |

Scripts run through Azure Run Command: the script runs as SYSTEM, takes up to a minute, and Azure allows one command at a time per machine.

## Your data and privacy

| | |
|---|---|
| **Where** | Everything is in `%APPDATA%\Sessionwright\data.json` (set `SESSIONWRIGHT_DATA` to use another path). It is written atomically with a backup copy, and a damaged file is kept and restored from the last good one. |
| **Passwords** | Encrypted with Windows DPAPI for your account: the file is useless on another account or PC. Or with a master password (PBKDF2-SHA256, 600,000 iterations, AES-GCM): the file then opens wherever you enter it, and a forgotten master password cannot be recovered. Notes can be encrypted with it too, and the passwords can lock together with Windows. On a PC with Windows Hello, a fingerprint, face or PIN can unlock it instead: the master key is then sealed with a key that only Hello's prompt gives out, kept on that PC only, and the master password stays the way in when Hello is cancelled or changed. Azure tokens live in the encrypted MSAL cache, never in the data file. A password kept in Azure Key Vault, Bitwarden or KeePass is not copied into the data file at all: only where it is (the secret's address, the item, the database file and entry), and an import never takes that from a file. |
| **One writer** | One Sessionwright uses a data file at a time; a second one says so instead of overwriting changes. |
| **Telemetry** | None. Sessionwright connects only to your servers, to Azure (when you sign in) and to the update feed. A credential linked to Bitwarden runs the Bitwarden CLI, which syncs with your Bitwarden server. |
| **Diagnostics** | A log is at `%APPDATA%\Sessionwright\sessionwright.log`. *Settings → Updates and data → Save a problem report* makes a zip with the log and the data file stripped of passwords, notes, script text and the secret parts of link addresses. |

More in [SECURITY.md](SECURITY.md).

## Known limits

- **Sign-out** uses the server's Remote Desktop Services API when port 445 answers. Otherwise it types `logoff` into the session's Run box under a cover, which depends on the keyboard and the session's state.
- **A remote desktop through SSH** connects to the tunnel's end on your PC (127.0.0.1), so the server's certificate does not carry that name: Remote Desktop warns about it unless *Connect without the server certificate warning* is on in Settings.
- **Opening a link in a session** is typed the same way; RDP has no channel for it.
- **Scripts** on a connection without an Azure link need PowerShell remoting on the machine: WinRM on, port 5985 reachable, an administrator's account, and for a machine outside your domain an entry in this PC's `TrustedHosts`. The service names in the built-in Dynamics 365 scripts fit a standard development VM and may need editing for yours.
- **SSH** needs the OpenSSH client of Windows (an optional feature, there by default on Windows 10 and 11) and the WebView2 runtime (part of Windows 11, installed with Edge on Windows 10). A terminal goes through one other connection, not a chain of them. The connection through another one and the forwarded ports were verified against a test server on the same PC, not across real networks.
- **Password managers** need their own tools: Bitwarden's `bw.exe` on the PATH and signed in once with `bw login` (the npm install's `bw.cmd` is not used), and KeePassXC 2.8 or newer for KeePass, whose database opens with its password only (no key file or hardware key yet). Azure Key Vault needs the *Key Vault Secrets User* role on the vault. The links to password managers are not part of an export.
- **The small view** shows the session window's own picture: a minimized session window has none.
- **Picking monitors** for full screen was verified with two monitors.
- **Updates** come from this repository's releases, and the installer is unsigned for now.

## Build from source

Requires the .NET 10 SDK.

```bash
dotnet build
dotnet test
dotnet run --project src/Sessionwright
```

| Path | What |
|---|---|
| `src/Sessionwright` | The application (WPF). `RdpSession` hosts the RDP ActiveX control, `SessionWindow` owns one session, `Store` reads and writes the data file, `AzureVms` talks to Azure. |
| `tests/Sessionwright.Tests` | Unit tests of the data layer, importers, Azure parsing and other logic without a window. |
| `tests/smoke.ps1`, `tests/ssh.ps1` | The built app driven through UI Automation: its windows on made-up data, and the SSH terminal against a throwaway server (`tests/ssh/server.py`). |
| `build/publish.ps1` | Packs a release (installer, portable zip, update packages). |
| `.github/workflows` | Build and test on every push; release on a `v*` tag. |

The source in `src/Sessionwright` is sorted by what it is about, all in one namespace:

| Folder | What is in it |
|---|---|
| `Windows` | The main window (one file per part of it), the editor, settings and the dialogs. |
| `Sessions` | A remote desktop session: the control, its window, what happens around connecting. And the SSH terminal (`SshWindow`): `ssh.exe` in a pseudoconsole, shown by the page in `Assets/terminal`. |
| `Azure` | Azure virtual machines: listing, starting and stopping, synchronizing a group. |
| `Data` | What is saved (connections, groups, credentials) and how it comes in and goes out. |
| `Remote` | What is done on the machine itself: scripts, power, who is signed in. |
| `Platform` | Windows itself: shortcuts, taskbar and tray, updates, links, the log. |
| `UI` | Small pieces the windows share. |

Texts are in `src/Sessionwright/Loc.cs` (English and Polish side by side); a test fails when a text is missing, entered twice or no longer used. User-visible changes go into `src/Sessionwright/WhatsNew.cs`, which the app shows after an update.

<details>
<summary><b>Releasing</b></summary>

<br>

Push a version tag and GitHub Actions tests, builds and publishes the release:

```powershell
git tag v1.1.0
git push origin v1.1.0
```

Locally, `build/publish.ps1 -Version 1.1.0 -UpdateFeed https://github.com/Patri0s/Sessionwright -Upload` does the same; `-SignParams` or `-AzureTrustedSignFile` signs the installer. Details are in the script's header.

</details>

## Support

Sessionwright is free and stays free. If it saves you time, you can [buy me a coffee](https://buymeacoffee.com/patri0s) — it keeps the evenings spent on it going.

<a href="https://buymeacoffee.com/patri0s"><img src="https://cdn.buymeacoffee.com/buttons/v2/default-yellow.png" alt="Buy Me a Coffee" height="50"></a>

## Contributing

Bug reports, ideas and pull requests are welcome — see [CONTRIBUTING.md](CONTRIBUTING.md). Found a vulnerability? Please report it privately, as described in [SECURITY.md](SECURITY.md).

## License

Sessionwright is released under the [MIT License](LICENSE). Licenses of the components it is built with are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Built with

[WPF-UI](https://github.com/lepoco/wpfui) · [Velopack](https://github.com/velopack/velopack) · [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) · [Azure.Identity](https://github.com/Azure/azure-sdk-for-net) · [xterm.js](https://github.com/xtermjs/xterm.js) · [WebView2](https://developer.microsoft.com/microsoft-edge/webview2/) · [Cascadia Code](https://github.com/microsoft/cascadia-code) · the Remote Desktop ActiveX control (`mstscax.dll`) and the OpenSSH client that ship with Windows
