<#
.SYNOPSIS
    Drives Sessionwright's SSH terminal against a throwaway server on 127.0.0.1 (tests/ssh/server.py) through UI
    Automation: the host key question, signing in with a saved password and with a key file, the shell's title, sending
    and downloading a file with scp, the file panel (SFTP), clearing, a connection through another one with forwarded ports, a forward that
    cannot be opened, reconnecting by itself after the server went away, a remote desktop through an SSH connection (to a
    listener of the test's own that stands for the RDP server) and the history the connects left.
    Fails when a step does not show what it should, or the app's log has an error.
.DESCRIPTION
    Needs Python 3 with network access once (asyncssh is installed into a virtual environment under -OutDir) and
    Windows' OpenSSH client (ssh.exe, scp.exe, ssh-keygen.exe). Uses the clipboard to type into the terminal (put back
    at the end) and adds "[127.0.0.1]:<port>" to the user's known_hosts for its duration (removed at the end unless it
    was there before). Not run by the build workflow: it wants a desktop.
.EXAMPLE
    ./tests/ssh.ps1 -Exe src/Sessionwright/bin/Release/net10.0-windows10.0.26100.0/Sessionwright.exe
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Exe,
    # The server's folder, the virtual environment, the data file, the app's log and pictures of each step.
    [string] $OutDir = (Join-Path ([IO.Path]::GetTempPath()) 'sessionwright-ssh'),
    [int] $Port = 2222,
    [string] $Python = 'python'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class SshTestNative {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, string l);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
    // Shift with an arrow as a keyboard sends it: SendKeys sends the numpad's, and Windows lets go of Shift for those.
    public static void ShiftWith(byte vk) {
        keybd_event(0x10, (byte)MapVirtualKey(0x10, 0), 0, UIntPtr.Zero);
        keybd_event(vk, (byte)MapVirtualKey(vk, 0), 1, UIntPtr.Zero);
        keybd_event(vk, (byte)MapVirtualKey(vk, 0), 3, UIntPtr.Zero);
        keybd_event(0x10, (byte)MapVirtualKey(0x10, 0), 2, UIntPtr.Zero);
    }
}
'@
$Ae = [System.Windows.Automation.AutomationElement]
$Scope = [System.Windows.Automation.TreeScope]
$CT = [System.Windows.Automation.ControlType]
$Exe = (Resolve-Path $Exe).Path

# ---------- Helpers ----------

function Get-AppWindows { $Ae::RootElement.FindAll($Scope::Children, (New-Object System.Windows.Automation.PropertyCondition($Ae::ProcessIdProperty, $script:app.Id))) }

function Wait-For([scriptblock] $Check, [string] $What, [int] $Seconds = 30) {
    $end = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $end) {
        if ($script:app.HasExited) { throw "The app exited while waiting for: $What" }
        $r = & $Check
        if ($r) { return $r }
        Start-Sleep -Milliseconds 300
    }
    throw "Timed out after $Seconds s waiting for: $What"
}

function Inside($Element, $Type, [string] $Name) {
    $Element.FindAll($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($Ae::ControlTypeProperty, $Type))) |
        Where-Object { $_.Current.Name -like $Name } | Select-Object -First 1
}

# A window by its title: at the top, or owned by one (UI Automation lists an owned window under its owner).
function Win([string] $Name) {
    foreach ($x in Get-AppWindows) {
        if ($x.Current.Name -like $Name) { return $x }
        $in = Inside $x $CT::Window $Name
        if ($in) { return $in }
    }
}

function AnyOf($Type, [string] $Name) { foreach ($x in Get-AppWindows) { $e = Inside $x $Type $Name; if ($e) { return $e } } }

function Texts($Element) {
    $Element.FindAll($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($Ae::ControlTypeProperty, $CT::Text))) |
        ForEach-Object { $_.Current.Name } | Where-Object { $_ }
}

function Shot($Window, [string] $Name) {
    $r = $Window.Current.BoundingRectangle
    if ($r.Width -lt 10 -or $r.Height -lt 10) { return }
    $b = New-Object Drawing.Bitmap ([int]$r.Width), ([int]$r.Height)
    $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $b.Size); $g.Dispose()
    $b.Save((Join-Path $OutDir "$Name.png")); $b.Dispose()
}

function Invoke($Element) { $Element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
# A click (or two) with the mouse in the middle of an element: it also brings its window in front, so keys reach it.
function Click-On($Element, [int] $Times = 1) {
    $r = $Element.Current.BoundingRectangle
    [void][SshTestNative]::SetCursorPos([int]($r.Left + $r.Width / 2), [int]($r.Top + $r.Height / 2))
    foreach ($i in 1..$Times) { [SshTestNative]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [SshTestNative]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60 }
}
function Close($Window) { $Window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); Start-Sleep -Seconds 1 }
function Check([bool] $Condition, [string] $What) { if (-not $Condition) { throw "Failed: $What" }; Write-Host "  ok  $What" }

# Drags an element with the mouse to a point of the screen, in steps as a hand does.
function Drag-To($Element, [int] $X, [int] $Y) {
    $r = $Element.Current.BoundingRectangle
    $fromX, $fromY = [int]($r.Left + 40), [int]($r.Top + $r.Height / 2)
    [void][SshTestNative]::SetCursorPos($fromX, $fromY); Start-Sleep -Milliseconds 150
    [SshTestNative]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
    try {
        foreach ($i in 1..20) {
            Start-Sleep -Milliseconds 40
            [void][SshTestNative]::SetCursorPos([int]($fromX + ($X - $fromX) * $i / 20), [int]($fromY + ($Y - $fromY) * $i / 20))
            [SshTestNative]::mouse_event(1, 0, 0, 0, [UIntPtr]::Zero)
        }
        Start-Sleep -Milliseconds 500
    }
    finally { [SshTestNative]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero) }
}

# An item of the terminal's menu, opened from the More button of its title bar.
function Menu($Terminal, [string] $Item) {
    Invoke (Inside $Terminal $CT::Button 'More')
    Start-Sleep -Milliseconds 800
    Wait-For { AnyOf $CT::MenuItem $Item } "the menu item '$Item'" 8
}

# Text into the terminal: pasted from the clipboard (one line, so it is not asked about), run by its line break.
function Type-Line($Terminal, [string] $Line) {
    [Windows.Forms.Clipboard]::SetText("$Line`r`n")
    Invoke (Menu $Terminal 'Paste')
    Start-Sleep -Milliseconds 800
}

# How often the terminal holds a text, by its own search (the count next to the box).
# The server's answers in the terminal, each a whole line (its text through select all and copy; the clipboard is put back at the end).
function Said($Terminal) {
    Invoke (Menu $Terminal 'Select all'); Start-Sleep -Milliseconds 500
    Invoke (Menu $Terminal 'Copy'); Start-Sleep -Milliseconds 700
    @([Windows.Forms.Clipboard]::GetText() -split "`n" | ForEach-Object { $_.TrimEnd() } | Where-Object { $_ -like 'you said: *' })
}
function Count-In($Terminal, [string] $What) {
    Invoke (Menu $Terminal 'Find'); Start-Sleep -Milliseconds 800
    $box = Wait-For { Inside $Terminal $CT::Edit 'Find' } 'the search box' 8
    $value = $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $value.SetValue(''); Start-Sleep -Milliseconds 300
    $value.SetValue($What); Start-Sleep -Milliseconds 900
    $count = Texts $Terminal | Where-Object { $_ -match '^\d+( / \d+)?$' } | Select-Object -First 1
    if ("$count" -match '(\d+)$') { [int]$Matches[1] } else { 0 }
}

# Windows' own file and folder dialogs take no value through UI Automation: the text of the box is set as a window's,
# and the default button pressed.
function Answer-FileDialog($Terminal, [string] $Title, [string] $BoxId, [string] $Value) {
    $dialog = Wait-For { Inside $Terminal $CT::Window $Title } "the dialog '$Title'" 10
    Start-Sleep -Seconds 2
    $byId = { param($id) @($dialog.FindAll($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($Ae::AutomationIdProperty, $id)))) }
    $box = & $byId $BoxId | Where-Object { $_.Current.ClassName -eq 'Edit' -and $_.Current.NativeWindowHandle -ne 0 } | Select-Object -First 1
    $ok = & $byId '1' | Where-Object { $_.Current.ClassName -eq 'Button' -and $_.Current.NativeWindowHandle -ne 0 } | Select-Object -First 1
    if (-not $box -or -not $ok) { throw "The dialog '$Title' has no box $BoxId or no default button" }
    [void][SshTestNative]::SendMessage([IntPtr]$box.Current.NativeWindowHandle, 0x000C <# WM_SETTEXT #>, [IntPtr]::Zero, $Value)
    Start-Sleep -Milliseconds 500
    [void][SshTestNative]::SendMessage([IntPtr]$ok.Current.NativeWindowHandle, 0x00F5 <# BM_CLICK #>, [IntPtr]::Zero, [IntPtr]::Zero)
}

# Opens a connection's terminal and waits until it is signed in (a new server's key is trusted on the way).
function Connect([string] $Id, [string] $Name, [switch] $ExpectKeyQuestion) {
    Start-Process $Exe -ArgumentList '--connect', $Id | Out-Null
    $w = Wait-For { Win "$Name*" } "the terminal '$Name'"
    $script:asked = $false
    Wait-For {
        $trust = AnyOf $CT::Button 'Trust and connect'
        if ($trust) { $script:asked = [bool](AnyOf $CT::Edit 'Fingerprint'); Invoke $trust }
        (Inside $w $CT::Text 'Connected since*') -and -not ((Texts $w) -match 'Signing in|Connecting to|Checking')
    } "'$Name' to sign in" 40 | Out-Null
    if ($ExpectKeyQuestion) { Check $script:asked "a server not seen before is asked about, with its fingerprint" }
    Start-Sleep -Seconds 2
    $w
}

function Tcp-Banner([int] $OnPort) {
    $client = New-Object Net.Sockets.TcpClient
    try {
        $client.Connect('127.0.0.1', $OnPort)
        $stream = $client.GetStream(); $stream.ReadTimeout = 4000
        $buffer = New-Object byte[] 64
        [Text.Encoding]::ASCII.GetString($buffer, 0, $stream.Read($buffer, 0, 64)).Trim()
    }
    catch { "no answer: $($_.Exception.Message)" }
    finally { $client.Close() }
}

function Start-Server {
    $script:server = Start-Process (Join-Path $venv 'Scripts\python.exe') -ArgumentList "`"$PSScriptRoot\ssh\server.py`"", $Port, "`"$srv`"" -PassThru -WindowStyle Hidden
    $log = Join-Path $srv 'server.log'
    $before = if (Test-Path $log) { @(Get-Content $log | Select-String '^listening').Count } else { 0 }
    $end = (Get-Date).AddSeconds(20)
    while ((Get-Date) -lt $end) {
        if ($script:server.HasExited) { throw 'The test server did not start (is asyncssh installed, is the port free?)' }
        if ((Test-Path $log) -and @(Get-Content $log | Select-String '^listening').Count -gt $before) { return }
        Start-Sleep -Milliseconds 300
    }
    throw 'The test server did not start listening'
}

function Server-Log { @(Get-Content (Join-Path $srv 'server.log')) }

# ---------- The server, its keys, the app's data ----------

New-Item -ItemType Directory $OutDir -Force | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
$srv = Join-Path $OutDir 'server'
$venv = Join-Path $OutDir 'venv'
$run = Join-Path $OutDir ("run-" + (Get-Date -Format 'HHmmss'))
New-Item -ItemType Directory $srv, $run -Force | Out-Null
Remove-Item (Join-Path $OutDir '*.png') -ErrorAction SilentlyContinue
if (-not (Test-Path (Join-Path $venv 'Scripts\python.exe'))) {
    Write-Host 'Setting up the test server (asyncssh into a virtual environment)'
    & $Python -m venv $venv
    & (Join-Path $venv 'Scripts\python.exe') -m pip install --quiet --disable-pip-version-check asyncssh
    if ($LASTEXITCODE -ne 0) { throw 'asyncssh could not be installed' }
}
foreach ($key in 'host_key', 'client_key') {
    # As one argument string: an empty passphrase is an empty argument, which PowerShell passes differently by version.
    if (-not (Test-Path (Join-Path $srv $key))) {
        Start-Process ssh-keygen -ArgumentList "-q -t ed25519 -N `"`" -C sessionwright-test-$key -f `"$(Join-Path $srv $key)`"" -Wait -NoNewWindow
    }
}
Remove-Item (Join-Path $srv 'server.log') -ErrorAction SilentlyContinue
Remove-Item (Join-Path $srv 'home') -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory (Join-Path $srv 'home') | Out-Null
# The key as a user keeps one: readable by them alone (ssh ignores a key that others can read).
$keyFile = Join-Path $run 'id_test'
Copy-Item (Join-Path $srv 'client_key') $keyFile
icacls $keyFile /inheritance:r /grant:r "${env:USERNAME}:(R)" | Out-Null

$upload = Join-Path $run 'upload test.bin'
$bytes = New-Object byte[] (20MB); (New-Object Random).NextBytes($bytes); [IO.File]::WriteAllBytes($upload, $bytes)
[IO.File]::WriteAllBytes((Join-Path $srv 'home\report.bin'), (New-Object byte[] (2MB)))
$downloads = Join-Path $run 'downloaded'
New-Item -ItemType Directory $downloads | Out-Null

Add-Type -Path (Join-Path (Split-Path $Exe) 'Sessionwright.dll')
$secret = [Convert]::ToBase64String([Sessionwright.Store]::Protect('password'))
$json = { param($s) $s -replace '\\', '\\' }
$data = Join-Path $run 'data.json'
$ids = @{ Pass = 'e0000000-0000-0000-0000-000000000001'; Key = 'e0000000-0000-0000-0000-000000000002'; Via = 'e0000000-0000-0000-0000-000000000003'; Busy = 'e0000000-0000-0000-0000-000000000004'
    Rdp = 'e0000000-0000-0000-0000-000000000005'; Down = 'e0000000-0000-0000-0000-000000000006'; RdpDown = 'e0000000-0000-0000-0000-000000000007' }
$rdpPort, $downPort = 13389, ($Port + 77) # what stands for the RDP server; an SSH port nothing listens on
$group = 'a0000000-0000-0000-0000-00000000000a'
$credential = 'c0000000-0000-0000-0000-000000000009'
@"
{
  "Groups": [ { "Id": "$group", "Name": "Local", "Color": "#1D9E75" } ],
  "Connections": [
    { "Id": "$($ids.Pass)", "Name": "local-pass", "Host": "127.0.0.1", "Port": $Port, "Protocol": "Ssh", "ParentId": "$group", "CredentialId": "$credential" },
    { "Id": "$($ids.Key)", "Name": "local-key", "Host": "127.0.0.1", "Port": $Port, "Protocol": "Ssh", "ParentId": "$group", "SshUser": "keyuser", "SshKeyFile": "$(& $json $keyFile)" },
    { "Id": "$($ids.Via)", "Name": "local-via", "Host": "127.0.0.1", "Port": $Port, "Protocol": "Ssh", "ParentId": "$group", "CredentialId": "$credential",
      "SshJumpId": "$($ids.Key)", "SshForwards": "L 15432:127.0.0.1:$Port\nR 18080:127.0.0.1:$Port\nD 11080" },
    { "Id": "$($ids.Busy)", "Name": "local-busy", "Host": "127.0.0.1", "Port": $Port, "Protocol": "Ssh", "ParentId": "$group", "CredentialId": "$credential",
      "SshForwards": "L 15999:127.0.0.1:$Port" },
    { "Id": "$($ids.Rdp)", "Name": "local-rdp", "Host": "127.0.0.1", "Port": $rdpPort, "ParentId": "$group", "CredentialId": "$credential", "SshJumpId": "$($ids.Pass)" },
    { "Id": "$($ids.Down)", "Name": "local-down", "Host": "127.0.0.1", "Port": $downPort, "Protocol": "Ssh", "ParentId": "$group", "CredentialId": "$credential" },
    { "Id": "$($ids.RdpDown)", "Name": "local-rdp-down", "Host": "127.0.0.1", "Port": $rdpPort, "ParentId": "$group", "CredentialId": "$credential", "SshJumpId": "$($ids.Down)" }
  ],
  "Credentials": [ { "Id": "$credential", "Name": "Demo", "User": "demo", "Secret": "$secret" } ],
  "Settings": { "ProbeHosts": false, "Language": "en", "Theme": "Dark", "NewsSeen": "9999-12-31", "QuickConnectKey": "", "TerminalHintSeen": true }
}
"@ | Set-Content $data -Encoding UTF8
$env:SESSIONWRIGHT_DATA = $data

$knownHosts = Join-Path $env:USERPROFILE '.ssh\known_hosts'
$ours = "^\[127\.0\.0\.1\]:$Port[ ,]"
$known = (Test-Path $knownHosts) -and [bool](Get-Content $knownHosts | Where-Object { $_ -match $ours })
$clipboard = if ([Windows.Forms.Clipboard]::ContainsText()) { [Windows.Forms.Clipboard]::GetText() } else { $null }

# ---------- The steps ----------

try {
    Start-Server
    $script:app = Start-Process $Exe -PassThru
    Wait-For { Win 'Sessionwright*' } 'the main window' | Out-Null
    Start-Sleep -Seconds 2

    Write-Host 'A saved password, the shell''s title'
    $w = if ($known) { Connect $ids.Pass 'local-pass' } else { Connect $ids.Pass 'local-pass' -ExpectKeyQuestion }
    Check ($w.Current.Name -like '*demo@local*') "the window's title takes the shell's own ($($w.Current.Name))"
    Check (-not (AnyOf $CT::Text 'Password of*')) 'the saved password is used without asking'
    Check (@(Server-Log | Select-String '^size ').Count -eq 0) 'ssh started at the terminal''s size (no resize followed)'
    Shot $w '1-connected'

    Write-Host 'A file to the server, with its progress'
    Invoke (Menu $w 'Send files*')
    Answer-FileDialog $w 'Send files*' '1148' $upload
    $seen = @(); $done = $null
    for ($i = 0; $i -lt 150 -and -not $done; $i++) {
        Start-Sleep -Milliseconds 200
        $percent = Texts $w | Where-Object { $_ -match '^\d{1,3}%$' } | Select-Object -First 1
        if ($percent -and $seen -notcontains $percent) { $seen += $percent; if ($seen.Count -eq 3) { Shot $w '2-sending' } }
        $done = foreach ($x in Get-AppWindows) { Texts $x | Where-Object { $_ -match 'copied to|not copied' } }
    }
    Check ("$done" -match 'item\(s\) copied to') "the copy is said to be done ($(@($done)[0]))"
    Check ($seen.Count -ge 2) "its progress showed on the way ($($seen -join ' '))"
    $sent = Join-Path $srv 'home\upload test.bin'
    Check ((Test-Path $sent) -and (Get-Item $sent).Length -eq 20MB) 'the file is on the server, whole'

    Write-Host 'A file from the server'
    Invoke (Menu $w 'Download from the server*')
    $path = Wait-For { AnyOf $CT::Edit 'Path on the server' } 'the path prompt' 10
    $path.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('report.bin'); Start-Sleep -Milliseconds 400
    Invoke (AnyOf $CT::Button 'Download')
    Answer-FileDialog $w 'Where to save*' '1152' $downloads
    $done = Wait-For { foreach ($x in Get-AppWindows) { Texts $x | Where-Object { $_ -match '^Downloaded from|^Not downloaded' } } } 'the download to end' 40
    Check ("$done" -match '^Downloaded from') 'the download is said to be done'
    $got = Join-Path $downloads 'report.bin'
    Check ((Test-Path $got) -and (Get-Item $got).Length -eq 2MB) 'the file is here, whole'

    Write-Host 'The server''s files beside the terminal'
    New-Item -ItemType Directory (Join-Path $srv 'home\panel dir') | Out-Null
    [IO.File]::WriteAllText((Join-Path $srv 'home\panel dir\inner.txt'), 'inside')
    $sftps = { @(Get-CimInstance Win32_Process -Filter "Name='ssh.exe'" | Where-Object { $_.CommandLine -match ' -s ' -and $_.CommandLine -match 'sftp$' }) }
    Invoke (Inside $w $CT::Button 'Files on the server')
    $list = Wait-For { Inside $w $CT::List 'Files on the server' } 'the file panel'
    Wait-For { Inside $list $CT::ListItem 'report.bin' } 'the home folder in the panel' 30 | Out-Null
    Check ([bool](Inside $list $CT::ListItem 'panel dir') -and [bool](Inside $list $CT::ListItem 'upload test.bin')) 'the home folder is listed, its folder and its files'
    Check (-not (AnyOf $CT::Text 'Password of*')) 'the saved password signs it in'
    Check ((& $sftps).Count -eq 1) 'one ssh serves it'
    $pathBox = Inside $w $CT::Edit 'Folder on the server'
    Click-On (Inside $list $CT::ListItem 'panel dir') 2
    Wait-For { Inside $list $CT::ListItem 'inner.txt' } 'the folder opened' 20 | Out-Null
    Check ($pathBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -like '*/panel dir') 'a double-click opens a folder, its path above'
    $small = Join-Path $run 'panel up.txt'; Set-Content $small 'sent from the panel'
    Invoke (Inside $w $CT::Button 'Send files to this folder*')
    Answer-FileDialog $w 'Send files to this folder*' '1148' $small
    Wait-For { Inside $list $CT::ListItem 'panel up.txt' } 'the sent file in the panel' 40 | Out-Null
    Check ((Get-Content (Join-Path $srv 'home\panel dir\panel up.txt') -Raw) -match 'sent from the panel') 'a file sent from the panel is in the folder it shows'
    Shot $w '9-files'
    Invoke (Inside $w $CT::Button 'Up one folder')
    Wait-For { Inside $list $CT::ListItem 'report.bin' } 'the folder above' 20 | Out-Null

    # Out of the panel: an Explorer window on an empty folder, beside the terminal.
    $drop = Join-Path $run 'dragged out'; New-Item -ItemType Directory $drop | Out-Null
    [IO.File]::WriteAllText("$drop\saw.cmd", "@if exist %1 (echo there>`"%~dp0saw.txt`") else (echo missing>`"%~dp0saw.txt`")`r`n")
    $waiting = { @(Get-ChildItem ([IO.Path]::GetTempPath()) -Directory -Filter 'Sessionwright-drag-*') }
    $before = (& $waiting).Count
    Start-Process explorer.exe "`"$drop`""
    $shell = New-Object -ComObject Shell.Application
    $folder = Wait-For { $shell.Windows() | Where-Object { try { $_.Document.Folder.Self.Path -eq $drop } catch { $false } } | Select-Object -First 1 } 'the Explorer window' 15
    try {
        $area = [Windows.Forms.Screen]::FromPoint((New-Object Drawing.Point ([int]$w.Current.BoundingRectangle.Left + 50), ([int]$w.Current.BoundingRectangle.Top + 50))).WorkingArea
        $w.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern).Move($area.Left, $area.Top)
        $w.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern).Resize([int]($area.Width * 0.55), [int]($area.Height * 0.8))
        $explorer = $Ae::FromHandle([IntPtr]$folder.HWND)
        $explorer.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern).Move($area.Left + [int]($area.Width * 0.56), $area.Top)
        $explorer.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern).Resize([int]($area.Width * 0.43), [int]($area.Height * 0.8))
        Start-Sleep -Seconds 1
        $to = $explorer.Current.BoundingRectangle
        $x, $y = [int]($to.Left + $to.Width * 0.7), [int]($to.Top + $to.Height * 0.7)
        Drag-To (Inside $list $CT::ListItem 'report.bin') $x $y
        Wait-For { (Test-Path "$drop\report.bin") -and (Get-Item "$drop\report.bin").Length -eq 2MB } 'the file dragged to Explorer' 40 | Out-Null
        Check $true 'a file dragged to an Explorer window is there, whole'
        Wait-For { (& $waiting).Count -eq $before } 'the dragged file''s copy in Temp to go' 15 | Out-Null
        Drag-To (Inside $list $CT::ListItem 'panel dir') $x $y
        Wait-For { Test-Path "$drop\panel dir\panel up.txt" } 'the folder dragged to Explorer' 40 | Out-Null
        Check ((Get-Content "$drop\panel dir\inner.txt" -Raw) -eq 'inside') 'a folder dragged there comes with its files'
        Wait-For { (& $waiting).Count -eq $before } 'the dragged folder''s copy in Temp to go' 15 | Out-Null
        Check $true 'nothing of them stays in Temp'
        Shot $explorer '10-dragged-out'
        # On a program in that window, which is started with the file: it has to be there by then. It keeps its copy in Temp.
        $cmd = Wait-For { $explorer.FindAll($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($Ae::ControlTypeProperty, $CT::ListItem))) |
            Where-Object { $_.Current.Name -like 'saw*' -and $_.Current.BoundingRectangle.Width -gt 50 } | Select-Object -First 1 } 'the program in the Explorer window' 10
        $at = $cmd.Current.BoundingRectangle
        $kept = (& $waiting).FullName
        Drag-To (Inside $list $CT::ListItem 'report.bin') ([int]($at.Left + 60)) ([int]($at.Top + $at.Height / 2))
        Wait-For { Test-Path "$drop\saw.txt" } 'the program to start' 20 | Out-Null
        Start-Sleep -Milliseconds 500
        Check ((Get-Content "$drop\saw.txt") -eq 'there') 'a program it is dropped on finds the file'
        & $waiting | Where-Object { $kept -notcontains $_.FullName } | Remove-Item -Recurse
        # Back on the window it came from.
        $copies = @(Get-Content (Join-Path $run 'sessionwright.log') | Select-String 'with scp').Count
        $r = $list.Current.BoundingRectangle
        Drag-To (Inside $list $CT::ListItem 'report.bin') ([int]($r.Left + $r.Width / 2)) ([int]($r.Bottom - 20))
        Drag-To (Inside $list $CT::ListItem 'report.bin') ([int]($r.Left - 150)) ([int]($r.Top + $r.Height / 2))
        Start-Sleep -Seconds 2
        Check (@(Get-Content (Join-Path $run 'sessionwright.log') | Select-String 'with scp').Count -eq $copies) 'dropped back on the panel or on the terminal, nothing is copied'
    }
    finally { $folder.Quit() }

    Click-On $pathBox; Start-Sleep -Milliseconds 300
    $pathBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('/no such folder'); Start-Sleep -Milliseconds 300
    [Windows.Forms.SendKeys]::SendWait('{ENTER}')
    $why = Wait-For { Inside $w $CT::Text 'There is no such folder or file.' } 'the reason in words' 20
    Check ([bool]$why -and [bool](Inside $list $CT::ListItem 'report.bin')) 'a folder that is not there is said so, the one shown stays'
    Invoke (Inside $w $CT::Button 'Files on the server')
    Start-Sleep -Seconds 1
    Check ((& $sftps).Count -eq 0) 'its ssh ends with the panel'

    Write-Host 'Clearing, and the text''s size after it'
    foreach ($n in 1..3) { Type-Line $w "marker$n" }
    Check ((Count-In $w 'marker') -ge 6) 'what was typed and answered is in the terminal'
    Invoke (Menu $w 'Select all'); Start-Sleep -Milliseconds 500
    Invoke (Menu $w 'Copy'); Start-Sleep -Milliseconds 700
    $lines = @([Windows.Forms.Clipboard]::GetText() -split "`n")
    Check ($lines[-1].Trim() -like 'demo@local*') "select all ends at the last line with text ($($lines.Count) lines)"
    Invoke (Menu $w 'Clear the terminal'); Start-Sleep -Seconds 2
    Check ((Count-In $w 'marker') -eq 0) 'cleared'
    Invoke (Menu $w 'Larger text'); Start-Sleep -Seconds 2
    Check ((Count-In $w 'marker') -eq 0) 'the cleared text does not come back with another size of the text'
    Invoke (Menu $w 'Usual text size*'); Start-Sleep -Seconds 2
    Type-Line $w 'after'
    Check ((Count-In $w 'you said: after') -ge 1) 'the terminal goes on working'
    Shot $w '3-cleared'

    Write-Host 'Editing what is typed, as in Windows'
    # Real keys: a click in the terminal brings its window in front, where they go.
    Click-On $w; Start-Sleep -Milliseconds 500
    $keys = { param($k)
        switch ($k) { '+{LEFT}' { [SshTestNative]::ShiftWith(0x25) } '+{HOME}' { [SshTestNative]::ShiftWith(0x24) } default { [Windows.Forms.SendKeys]::SendWait($k) } }
        Start-Sleep -Milliseconds 500 }
    foreach ($k in 'wrong words', '^a', '{BACKSPACE}', 'kept', '{ENTER}') { & $keys $k }
    Check ((Said $w) -contains 'you said: kept') 'Ctrl+A selects what was typed, Backspace takes it away'
    Click-On $w; Start-Sleep -Milliseconds 500
    foreach ($k in 'abc def', '+{LEFT}', '+{LEFT}', '+{LEFT}', 'Z', '{ENTER}') { & $keys $k }
    Check ((Said $w) -contains 'you said: abc Z') 'Shift with the arrows selects, a letter typed replaces it'
    Click-On $w; Start-Sleep -Milliseconds 500
    foreach ($k in 'left right', '+{HOME}', 'new', '{ENTER}') { & $keys $k }
    Check ((Said $w) -contains 'you said: new') 'Shift+Home selects to the start'
    Click-On $w; Start-Sleep -Milliseconds 500
    foreach ($k in 'cut me', '^a', '^x') { & $keys $k }
    $cut = [Windows.Forms.Clipboard]::GetText(); Check ($cut -eq 'cut me') "Ctrl+X cuts what is selected ($cut)"
    foreach ($k in 'pasted ', '^v', '{ENTER}') { & $keys $k }
    Check ((Said $w) -contains 'you said: pasted cut me') 'what was cut is gone from the line, and pastes back'
    Click-On $w; Start-Sleep -Milliseconds 500
    [Windows.Forms.Clipboard]::SetText('new words') # Said copied the whole terminal there
    foreach ($k in 'old text', '^a', '^v', '{ENTER}') { & $keys $k }
    Check ((Said $w) -contains 'you said: new words') 'Ctrl+V over a selection replaces it'
    Shot $w '10-editing'

    Write-Host 'Connecting again by itself after the server went away'
    $wait = 23 - [int]((Get-Date) - $script:app.StartTime).TotalSeconds
    if ($wait -gt 0) { Start-Sleep -Seconds $wait } # a session counts as one that was there after a while
    Start-Sleep -Seconds 12
    Stop-Process -Id $script:server.Id -Force
    $retry = Wait-For { Inside $w $CT::Text 'Trying again in*' } 'the countdown to trying again' 30
    Check $true "a lost connection is tried again by itself ($($retry.Current.Name.Split('.')[0]))"
    Shot $w '4-trying-again'
    Start-Server
    Wait-For { (Inside $w $CT::Text 'Connected since*') -and $w.Current.Name -like '*demo@local*' } 'the terminal to be connected again' 90 | Out-Null
    Check $true 'connected again without a click once the server was back'
    Close $w
    $yes = AnyOf $CT::Button 'Close*'; if ($yes -and (Win 'local-pass*')) { Invoke $yes; Start-Sleep -Seconds 1 }

    Write-Host 'A key file'
    $mark = (Server-Log).Count
    $k = Connect $ids.Key 'local-key'
    Check ($k.Current.Name -like '*keyuser@local*') 'signed in as the connection''s own user'
    Check (-not (AnyOf $CT::Text 'Password of*')) 'no password is asked for'
    Check ([bool](Server-Log | Select-Object -Skip $mark | Select-String 'key auth for keyuser: True')) 'the server took the key'
    Close $k

    Write-Host 'Through another connection (its key), with forwarded ports'
    $mark = (Server-Log).Count
    $v = Connect $ids.Via 'local-via'
    $saw = @(Server-Log | Select-Object -Skip $mark)
    Check ($v.Current.Name -like '*demo@local*') 'signed in at the far end'
    Check ([bool]($saw | Select-String 'key auth for keyuser: True') -and [bool]($saw | Select-String "forward to 127.0.0.1:$Port")) 'the way led through the other connection, signed in with its key file'
    Check (-not (AnyOf $CT::Text 'Password of*')) 'neither server asked for a password'
    Check ([bool]((Texts $v) -match '3 forwarded port')) 'the line under the terminal counts the forwards'
    Check ((Tcp-Banner 15432) -like 'SSH-2.0-*') 'L: a port here leads to the server''s side'
    Check ((Tcp-Banner 18080) -like 'SSH-2.0-*') 'R: a port on the server leads back here'
    $socks = New-Object Net.Sockets.TcpClient
    try { $socks.Connect('127.0.0.1', 11080); Check $socks.Connected 'D: the SOCKS port is open' } finally { $socks.Close() }
    Shot $v '5-through-another'
    Close $v
    $yes = AnyOf $CT::Button 'Close*'; if ($yes -and (Win 'local-via*')) { Invoke $yes; Start-Sleep -Seconds 1 }

    Write-Host 'A forward that cannot be opened'
    # The port taken on both of localhost's addresses, and for this listener alone: ssh goes on when it can open it on
    # either, and Windows lets a second program share an address the first did not ask to keep to itself.
    $taken = [Net.Sockets.TcpListener]::new([Net.IPAddress]::IPv6Any, 15999)
    $taken.Server.DualMode = $true
    $taken.ExclusiveAddressUse = $true
    $taken.Start()
    Start-Process $Exe -ArgumentList '--connect', $ids.Busy | Out-Null
    $b = Wait-For { Win 'local-busy*' } 'the terminal'
    $why = Wait-For { Inside $b $CT::Text 'A forwarded port could not be opened' } 'the reason in words' 40
    Check ([bool]$why) 'said in words, with ssh''s own above'
    Shot $b '6-forward-failed'
    $taken.Stop()
    Close $b

    Write-Host 'A remote desktop through an SSH connection'
    # A listener stands for the RDP server: what reaches it came through the tunnel (the RDP client's first bytes).
    $rdpServer = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, $rdpPort)
    $rdpServer.Start()
    try {
        $mark = (Server-Log).Count
        Start-Process $Exe -ArgumentList '--connect', $ids.Rdp | Out-Null
        $r = Wait-For { Win 'local-rdp —*' } 'the session window'
        Wait-For { $rdpServer.Pending() } 'the remote desktop to reach its server through the tunnel' 40 | Out-Null
        $client = $rdpServer.AcceptTcpClient()
        $stream = $client.GetStream(); $stream.ReadTimeout = 5000
        $first = $stream.ReadByte()
        Check ($first -eq 3) "what arrived is the RDP client's (a TPKT header, byte $first)"
        Check ([bool](Server-Log | Select-Object -Skip $mark | Select-String "forward to 127.0.0.1:$rdpPort")) 'it came through the SSH connection'
        $tunnel = @(Get-CimInstance Win32_Process -Filter "Name='ssh.exe'" | Where-Object { $_.CommandLine -match " -N " -and $_.CommandLine -match ":$rdpPort" })
        Check ($tunnel.Count -eq 1) "the tunnel's ssh runs ($($tunnel.Count))"
        Shot $r '7-rdp-through-ssh'
        # The stand-in server goes away: the session says the connection was lost, and its own Close ends it.
        $client.Close()
        $done = Wait-For { Inside $r $CT::Button 'Close' } 'the lost connection''s Close button' 30
        Invoke $done
        Wait-For { -not (Win 'local-rdp —*') } 'the session window to close' 15 | Out-Null
        Start-Sleep -Seconds 1
        Check (-not (Get-Process -Id $tunnel[0].ProcessId -ErrorAction SilentlyContinue)) 'the tunnel ends with its session'
    }
    finally { $rdpServer.Stop() }

    Write-Host 'An SSH connection that does not answer'
    Start-Process $Exe -ArgumentList '--connect', $ids.RdpDown | Out-Null
    $d = Wait-For { Win 'local-rdp-down —*' } 'the session window'
    $why = Wait-For { (Texts $d) -like 'The way through local-down did not open*' } 'the reason in words' 40
    Check ("$why" -match 'refused|does not answer') "said in words ($why)"
    Shot $d '8-tunnel-failed'
    Close $d

    Write-Host 'The history'
    $history = Get-Content (Join-Path $run 'history.json') -Raw | ConvertFrom-Json
    Check (@($history | Where-Object { $_.Name -eq 'local-pass' -and $_.Account -eq 'demo' -and $_.End }).Count -ge 1) 'the terminals are in it, with the account and their end'
    Check (@($history | Where-Object { $_.Name -eq 'local-rdp' -and $_.How -eq 4 }).Count -eq 1) 'the remote desktop that did not sign in is in it as failed'
    Check (-not ((Get-Content (Join-Path $run 'history.json') -Raw) -match 'password|127\.0\.0\.1')) 'no password and no address in it'

    $errors = @(Get-Content (Join-Path $run 'sessionwright.log') | Select-String ' ERR ')
    Check ($errors.Count -eq 0) "no errors in the app's log"
    Write-Host 'SSH test passed'
}
catch {
    if ($script:app) { foreach ($x in Get-AppWindows) { try { Shot $x ("failed-" + ($x.Current.Name -replace '[^\w-]', '_')) } catch { } } }
    Write-Host "Pictures and logs are in $OutDir (this run: $run)"
    throw
}
finally {
    if ($clipboard) { [Windows.Forms.Clipboard]::SetText($clipboard) } else { [Windows.Forms.Clipboard]::Clear() }
    if ($script:app -and -not $script:app.HasExited) { Stop-Process -Id $script:app.Id -Force }
    if ($script:server -and -not $script:server.HasExited) { Stop-Process -Id $script:server.Id -Force }
    Get-CimInstance Win32_Process -Filter "Name='ssh.exe' OR Name='scp.exe'" | Where-Object { $_.CommandLine -match "127\.0\.0\.1" -and $_.CommandLine -match "\b$Port\b" } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    # The test server's key leaves the user's known_hosts again, unless it was there before.
    if (-not $known -and (Test-Path $knownHosts)) {
        $all = @(Get-Content $knownHosts)
        $rest = @($all | Where-Object { $_ -notmatch $ours })
        if ($rest.Count -eq 0) { Remove-Item $knownHosts }
        elseif ($rest.Count -ne $all.Count) { [IO.File]::WriteAllLines($knownHosts, $rest, (New-Object Text.UTF8Encoding $false)) }
    }
    icacls $keyFile /grant "${env:USERNAME}:(F)" 2>$null | Out-Null # so that the run's folder can be removed
}
