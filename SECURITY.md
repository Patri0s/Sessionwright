# Security

## Reporting a vulnerability

Report it privately: **Security → Report a vulnerability** on this repository
([direct link](https://github.com/Patri0s/Sessionwright/security/advisories/new)). Please do not open a public issue.

Include what an attacker needs (access to the PC, to the data file, to the network), what they gain, and steps to reproduce. You can expect a first answer within a week.

## Supported versions

Fixes go into the latest release. Sessionwright updates itself, so there are no maintained older branches.

## What Sessionwright stores and how

- **Passwords** are encrypted with Windows DPAPI for the current Windows account and kept in `%APPDATA%\Sessionwright\data.json`. They cannot be read on another account or PC. Anything running as you on the same PC can decrypt them: that is the limit of DPAPI, and Sessionwright does not claim more.
- **Azure tokens** are in the encrypted MSAL token cache, not in the data file.
- **Passwords in a password manager** (Azure Key Vault, Bitwarden, KeePass) are read at each use and not written to the data file; it keeps only where they are. A Key Vault token is sent only to an https `*.vault.azure.net` secret address. Bitwarden's and KeePass's own passwords are asked for once per run; Bitwarden's session key and the KeePass password (under DPAPI) are kept in memory only, and the passwords are handed to their CLI through an environment variable or standard input, never on a command line. Those CLIs are taken from the absolute folders on the PATH (and KeePassXC's install folder), never from the current folder. Imports never take a password manager link from a file.
- **Exports** carry passwords only when you ask, encrypted with a password of your choice (PBKDF2-SHA256, AES-GCM).
- **Scripts and notes** are stored as plain text. Do not put passwords in them.
- **Problem reports** leave out passwords, notes, script text and the secret parts of link addresses, but keep host and account names.

## What Sessionwright connects to

Your servers (RDP, and port 445 for the signed-in users list and sign-out when it answers), Azure Resource Manager when you sign in to Azure (and Azure Key Vault for a credential linked to it), and the update feed. A credential linked to Bitwarden runs the Bitwarden CLI, which talks to your Bitwarden server. There is no telemetry.

## Known boundaries

- The installer is not code-signed yet. Verify that you downloaded it from this repository's Releases page.
- Updates are taken over https from this repository's releases. The source is built into a release and cannot be changed in the app.
- When the server's Remote Desktop Services API is not reachable, sign-out and opening a link type into the session's Run box. Only web addresses are ever typed.
