param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('host','server')]
    [string]$Mode,
    [switch]$Containers,
    [switch]$Ground,
    [switch]$Hider,
    # Explorer models in play: both peers render, the client films the host's model (moving, then searching and
    # picking up), the host films its first person.
    [switch]$Look,
    # Death and spectating: two explorers are taken one after the other at the Genkan shoe cabinet (a ghost only in
    # the rules); the first must watch the second, hear what the second hears and see the second taken.
    [switch]$Spectate,
    # Explorer map and crouch, on top of the plain movement check: the client opens the map, walks, crouches, jumps
    # and runs with it open, then closes it with Esc and Tab; both peers must see the crouch, the stand and the
    # quiet crouch footstep, and the host must not show the map.
    [switch]$Map,
    # Rejoin after a lost connection (LocalSession.Rejoin.cs), in a room instead of a quick launch: two explorers and
    # her player; B and her player are killed hard and come back with the same install id, another install is kept out
    # meanwhile, and after a second kill B's seat is given up when the hold runs out and a late knock is refused.
    [switch]$Rejoin,
    # With -Rejoin: freeze B and her player (the process suspended, as when the network goes away) until the server
    # has given up on their connections, and only then kill them. A plain kill on this PC makes Windows answer the
    # server's next packets with "port unreachable", which Unity Transport 2.7.4 turns into lost receive buffers
    # (UDPNetworkInterface.ReceiveJob): the server then stops hearing anyone.
    [switch]$RejoinFreeze,
    # Back to the room after the match (LocalSession.Again.cs) and a watch seat: explorer A (seat 0, the owner) and a
    # watcher (LobbyRules.FirstWatchSeat) in a room; the watcher watches A without a pawn, A ends the match, both ask
    # 返回房间, the room opens again, both are back on their seats and A starts the next match, which the watcher
    # watches too. -Mode server: a dedicated room; -Mode host: A hosts.
    [switch]$Again,
    # The dead and her (2026-12-05): a dedicated room with explorers A and B and her player. B stands at her container
    # (her energy weighed standing and crouched), opens it and is taken; B's last words reach A and B but not her, a
    # second too soon and a line too long are held back and cut; B and she talk (a tone) and hear each other, A hears
    # neither; A picks the pliers up with the aim beside them. -Mode server only.
    [switch]$Dead,
    # With -Dead: A and B run in windows of their own, and this script types B's last words with the Windows keyboard
    # (SendInput), as a player's keyboard gives them: B's window brought to the front, a click, Enter, the line a
    # character at a time, Enter. Pictures of the box (typed-b-box.png), of B's screen after sending, with no line on it (typed-b-sent.png) and of the
    # line on A's screen (typed-a-words.png) go to the run's folder. It takes the mouse and the keyboard for about ten
    # seconds, and types nothing once B's window is no longer in front.
    [switch]$Typed,
    # A full room (2026-12-08: 8 people, the two watch seats no longer take a player's place): a dedicated room with
    # five explorers, her player and both watchers, eight connections; a ninth install sees the room full in the room
    # list and is refused on joining; the match starts with all eight, every explorer walks, the watchers watch and may
    # not write last words. Ten games at once: needs memory (about 10 GB free). -Mode server only.
    [switch]$Full
)
$ErrorActionPreference = 'Stop'
if ($Dead -and ($Again -or $Rejoin -or $Containers -or $Ground -or $Hider -or $Look -or $Spectate -or $Map)) { throw '-Dead runs on its own.' }
if ($Dead -and $Mode -ne 'server') { throw '-Dead needs -Mode server.' }
if ($Typed -and !$Dead) { throw '-Typed goes with -Dead.' }
if ($Full -and ($Dead -or $Again -or $Rejoin -or $Containers -or $Ground -or $Hider -or $Look -or $Spectate -or $Map)) { throw '-Full runs on its own.' }
if ($Full -and $Mode -ne 'server') { throw '-Full needs -Mode server.' }
if ($Again -and ($Rejoin -or $Containers -or $Ground -or $Hider -or $Look -or $Spectate -or $Map)) { throw '-Again runs on its own.' }
if ($Rejoin -and ($Containers -or $Ground -or $Hider -or $Look -or $Spectate -or $Map)) { throw '-Rejoin runs on its own.' }
if ($RejoinFreeze -and !$Rejoin) { throw '-RejoinFreeze goes with -Rejoin.' }
if ($Look -and $Mode -ne 'host') { throw '-Look needs -Mode host (a dedicated server draws no models).' }
if ($Map -and $Mode -ne 'host') {
    throw '-Map needs -Mode host (footsteps go to clients and the host only, so a dedicated server never hears the quiet crouch step).'
}
if ($Map -and ($Containers -or $Ground -or $Hider -or $Look -or $Spectate)) { throw '-Map runs on its own.' }
$project = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).ProviderPath
$executable = Join-Path $project 'Builds/PhaseOne/HakoOnna.exe'
$runDirectory = Join-Path (Join-Path $project 'Logs') ('network-' + $Mode + '-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Path $runDirectory | Out-Null
$processes = @()
$reports = @()
function Start-Peer([string]$Role, [int]$Index) {
    $report = Join-Path $runDirectory ($Role + $Index + '.json')
    $log = Join-Path $runDirectory ($Role + $Index + '.log')
    $arguments = @('-batchmode', '-hakoMode', $Role,
        '-hakoSmoke', ('"{0}"' -f $report), '-hakoSmokePlayers', '2',
        '-logFile', ('"{0}"' -f $log))
    if ($Look) { $arguments += '-hakoLookSmoke' } else { $arguments += '-nographics' }
    if ($Hider) {
        $arguments += '-hakoHiderSmoke'
        if ($Role -eq 'host' -or ($Mode -eq 'server' -and $Index -eq 1)) {
            $arguments += @('-hakoRole','hider')
        }
    }
    if ($Ground) { $arguments += '-hakoGroundSmoke' }
    if ($Containers) { $arguments += '-hakoContainerSmoke' }
    if ($Spectate) { $arguments += '-hakoSpectateSmoke' }
    if ($Map) { $arguments += '-hakoMapSmoke' }
    $process = Start-Process -FilePath $executable -ArgumentList $arguments -WindowStyle Hidden -PassThru
    return [pscustomobject]@{ Process = $process; Report = $report; Role = $Role }
}
# -Typed: the Windows keyboard and mouse (SendInput) into one window, and only while that window is in front.
# Compiled before the game starts, so nothing waits on the compiler while B's box is up.
if ($Typed) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
public static class HakoTyping
{
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] struct EITHER { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public EITHER u; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int show);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr process);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out RECT rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref POINT point);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint map);

    public static List<string> Log = new List<string>();
    static IntPtr target, before;
    static bool stopped;
    static System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();

    public static void Note(string what) { Log.Add(clock.ElapsedMilliseconds.ToString("000000") + " ms  " + what); }

    public static bool Front(IntPtr window)
    {
        target = window;
        before = GetForegroundWindow();
        for (int tries = 0; tries < 6 && GetForegroundWindow() != window; tries++)
        {
            IntPtr front = GetForegroundWindow();
            uint them = GetWindowThreadProcessId(front, IntPtr.Zero), me = GetCurrentThreadId();
            bool joined = them != 0 && them != me && AttachThreadInput(me, them, true);
            ShowWindow(window, 9);
            BringWindowToTop(window);
            if (tries >= 2) keybd_event(0x12, 0, 0, UIntPtr.Zero);   // a tap of Alt lets this process move the focus
            SetForegroundWindow(window);
            if (tries >= 2) keybd_event(0x12, 0, 2, UIntPtr.Zero);
            if (joined) AttachThreadInput(me, them, false);
            Thread.Sleep(300);
        }
        bool ok = GetForegroundWindow() == window;
        Note("B's window in front: " + ok);
        return ok;
    }

    public static void Back()
    {
        if (before != IntPtr.Zero && before != target) SetForegroundWindow(before);
    }

    // Nothing goes anywhere once B's window is not in front any more (someone clicked elsewhere).
    static bool Send(INPUT input)
    {
        if (stopped || GetForegroundWindow() != target)
        {
            if (!stopped) Note("B's window is not in front any more: stopped");
            stopped = true;
            return false;
        }
        if (SendInput(1, new INPUT[] { input }, Marshal.SizeOf(typeof(INPUT))) != 1)
            Note("SendInput refused, error " + Marshal.GetLastWin32Error());
        return true;
    }

    public static void Click()
    {
        RECT r;
        GetClientRect(target, out r);
        var p = new POINT { x = (r.right - r.left) / 2, y = (r.bottom - r.top) / 2 };
        ClientToScreen(target, ref p);
        if (stopped || GetForegroundWindow() != target) { Send(new INPUT()); return; }
        SetCursorPos(p.x, p.y);
        var input = new INPUT { type = 0 };
        input.u.mi.flags = 2;   // left down
        Send(input);
        Thread.Sleep(60);
        input.u.mi.flags = 4;   // left up
        if (Send(input)) Note("clicked in the window at " + p.x + ", " + p.y);
    }

    public static void Key(ushort vk)
    {
        var input = new INPUT { type = 1 };
        input.u.ki.vk = vk;
        input.u.ki.scan = (ushort)MapVirtualKey(vk, 0);
        Send(input);
        Thread.Sleep(60);
        input.u.ki.flags = 2;   // up
        if (Send(input)) Note("key " + vk);
    }

    // Each character as the keyboard's own text (KEYEVENTF_UNICODE), as an input method hands a chosen word over.
    public static void Type(string text)
    {
        int sent = 0;
        foreach (char c in text)
        {
            var input = new INPUT { type = 1 };
            input.u.ki.scan = c;
            input.u.ki.flags = 4;
            if (!Send(input)) break;
            input.u.ki.flags = 4 | 2;
            Send(input);
            sent++;
            Thread.Sleep(120);
        }
        Note("typed " + sent + " of " + text.Length + " characters");
    }
}
'@
}

function Send-LastWords($Process, [string]$Line, [string]$BoxFlag) {
    $Process.Refresh()
    $window = $Process.MainWindowHandle
    if ($window -eq [IntPtr]::Zero) { return 'B has no window' }
    if ([HakoTyping]::Front($window)) {
        Start-Sleep -Milliseconds 500
        [HakoTyping]::Click(); Start-Sleep -Milliseconds 800      # the first click only takes the mouse (SpectatorView)
        [HakoTyping]::Key(0x0D)                                   # Enter: the box
        # Typed only once B has seen its box open (b.boxOpen), and a moment more for the field to take the keys.
        $deadline = (Get-Date).AddSeconds(4)
        while (!(Test-Path -LiteralPath $BoxFlag) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 50 }
        if (Test-Path -LiteralPath $BoxFlag) {
            [HakoTyping]::Note('B says its box is open')
            Start-Sleep -Milliseconds 700
            [HakoTyping]::Type($Line); Start-Sleep -Milliseconds 2000
            [HakoTyping]::Key(0x0D); Start-Sleep -Milliseconds 1500   # Enter: sent
        }
        else { [HakoTyping]::Note('B never said its box opened: nothing typed') }
    }
    [HakoTyping]::Back()
    return [HakoTyping]::Log.ToArray()
}

try {
    if ($Dead) {
        function Start-DeadPeer([string]$Role, [string]$Install, [string[]]$Extra = @(), [switch]$Windowed) {
            $report = Join-Path $runDirectory ($Role + '.json')
            $log = Join-Path $runDirectory ($Role + '.log')
            # -Typed: a window of its own (a box to type in, the line drawn), not a batch process.
            $how = @('-batchmode', '-nographics')
            if ($Windowed) { $how = @('-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '720', '-hakoDeadTyped') }
            $arguments = $how + @('-hakoSmoke', ('"{0}"' -f $report), '-hakoSmokePlayers', '3',
                '-hakoRejoinSmoke', $Role, '-hakoRejoinDir', ('"{0}"' -f $runDirectory), '-hakoRejoinPlayers', '3',
                '-hakoInstall', $Install, '-logFile', ('"{0}"' -f $log)) + $Extra
            $style = if ($Windowed) { 'Normal' } else { 'Hidden' }
            $process = Start-Process -FilePath $executable -ArgumentList $arguments -WindowStyle $style -PassThru
            $script:processes += $process
            return [pscustomobject]@{ Process = $process; Report = $report; Role = $Role }
        }
        function Wait-DeadFlags([string[]]$Names, [int]$Seconds, [string]$What) {
            $deadline = (Get-Date).AddSeconds($Seconds)
            do {
                $missing = @($Names | Where-Object { !(Test-Path -LiteralPath (Join-Path $runDirectory $_)) })
                if ($missing.Count -eq 0) { return $true }
                Start-Sleep -Milliseconds 500
            } until ((Get-Date) -gt $deadline)
            Write-Host "Timed out after $Seconds s waiting for $What (missing $($missing -join ', '))."
            return $false
        }
        $peers = @()
        $peers += Start-DeadPeer 'dead-server' 'ddtest-server' @('-hakoMode', 'dedicated', '-hakoPort', '7777', '-hakoListen', '127.0.0.1')
        $ok = Wait-DeadFlags @('server.up') 90 'the dedicated room'
        if ($ok -eq $true) {
            $peers += Start-DeadPeer 'dead-a' 'ddtest-a' -Windowed:$Typed
            $ok = Wait-DeadFlags @('a.joined') 90 'A in the room'
        }
        if ($ok -eq $true) {
            $peers += Start-DeadPeer 'dead-b' 'ddtest-b' -Windowed:$Typed
            $peers += Start-DeadPeer 'dead-g' 'ddtest-g'
            $ok = Wait-DeadFlags @('s.placed') 240 'the match with A, B and her'
        }
        if ($ok -eq $true) { $ok = Wait-DeadFlags @('s.taken') 200 'B taken at her box' }
        if ($ok -eq $true -and $Typed) {
            $ok = Wait-DeadFlags @('b.typeNow') 200 'B ready to type its last words'
            if ($ok -eq $true) {
                # The line comes from the game (UTF-8 in the flag file): this script stays ASCII for Windows PowerShell.
                $line = (Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $runDirectory 'b.typeNow')).Trim()
                $typing = @(Send-LastWords (($peers | Where-Object Role -eq 'dead-b').Process) $line (Join-Path $runDirectory 'b.boxOpen'))
                foreach ($step in $typing) { "typing: $step" }
                Set-Content -LiteralPath (Join-Path $runDirectory 'typing.txt') -Value $typing
                $ok = Wait-DeadFlags @('b.typed') 120 'B to send the typed line'
            }
        }
        if ($ok -eq $true) { $ok = Wait-DeadFlags @('a.done', 'b.done', 'g.done', 's.done') 240 'the last words and the voices' }
        $deadline = (Get-Date).AddSeconds(40)
        do {
            $missing = @($peers | Where-Object { !(Test-Path -LiteralPath $_.Report) })
            if ($missing.Count -ne 0) { Start-Sleep -Seconds 1 }
        } until ($missing.Count -eq 0 -or (Get-Date) -gt $deadline)
        foreach ($process in @($peers | ForEach-Object Process)) {
            if (!$process.HasExited) { $null = $process.WaitForExit(15000) }
        }
        $failures = @()
        foreach ($peer in $peers) {
            if (!(Test-Path -LiteralPath $peer.Report)) { $failures += "$($peer.Role): no report"; continue }
            $report = Get-Content -Raw -Encoding UTF8 -LiteralPath $peer.Report | ConvertFrom-Json
            foreach ($check in @($report.checks)) {
                '{0} {1,-4} {2,-26} {3}' -f $peer.Role.PadRight(12), $(if ($check.pass) { 'PASS' } else { 'FAIL' }), $check.id, $check.detail
                if (!$check.pass) { $failures += "$($peer.Role) $($check.id)" }
            }
            foreach ($problem in @($report.errors)) {
                "{0} ERROR {1}" -f $peer.Role.PadRight(12), (($problem -split "`n")[0])
                $failures += "$($peer.Role) logged an error"
            }
        }
        if ($ok -ne $true) { $failures += 'the run stopped early' }
        if ($failures.Count -ne 0) { throw ("Dead check failed: " + (($failures | Select-Object -Unique) -join '; ') + ". Logs: $runDirectory") }
        "PASS server dead: B taken at her box, its last words on A's screen only (not its own, not hers), held back and cut as they should be; B and she heard each other and A neither; crouching halved her proximity energy; picking up near the aim."
        if ($Typed) { "PASS typed: Enter in B's window opened the box, the line typed with the keyboard went in, the second Enter sent it to A's screen and not back to B's. Pictures: typed-b-box.png, typed-b-sent.png, typed-a-words.png" }
        "Reports: $runDirectory"
        return
    }
    if ($Full) {
        function Start-FullPeer([string]$Role, [string]$Label, [string]$Install, [string[]]$Extra = @()) {
            $report = Join-Path $runDirectory ($Label + '.json')
            $log = Join-Path $runDirectory ($Label + '.log')
            $arguments = @('-batchmode', '-nographics', '-hakoSmoke', ('"{0}"' -f $report), '-hakoSmokePlayers', '8',
                '-hakoRejoinSmoke', $Role, '-hakoRejoinDir', ('"{0}"' -f $runDirectory), '-hakoRejoinPlayers', '8',
                '-hakoInstall', $Install, '-logFile', ('"{0}"' -f $log)) + $Extra
            $process = Start-Process -FilePath $executable -ArgumentList $arguments -WindowStyle Hidden -PassThru
            $script:processes += $process
            return [pscustomobject]@{ Process = $process; Report = $report; Role = $Label }
        }
        function Wait-FullFlags([string[]]$Names, [int]$Seconds, [string]$What) {
            $deadline = (Get-Date).AddSeconds($Seconds)
            do {
                $missing = @($Names | Where-Object { !(Test-Path -LiteralPath (Join-Path $runDirectory $_)) })
                if ($missing.Count -eq 0) { return $true }
                Start-Sleep -Milliseconds 500
            } until ((Get-Date) -gt $deadline)
            Write-Host "Timed out after $Seconds s waiting for $What (missing $($missing -join ', '))."
            return $false
        }
        $peers = @()
        $peers += Start-FullPeer 'full-server' 'full-server' 'futest-server' @('-hakoMode', 'dedicated', '-hakoPort', '7777', '-hakoListen', '127.0.0.1')
        $ok = Wait-FullFlags @('server.up') 120 'the dedicated room'
        if ($ok -eq $true) {
            $peers += Start-FullPeer 'full-a' 'full-p0' 'futest-0'
            $ok = Wait-FullFlags @('a.joined') 300 'A in the room'
        }
        if ($ok -eq $true) {
            foreach ($seat in 1..7) { $peers += Start-FullPeer 'full-p' ('full-p' + $seat) ('futest-' + $seat) @('-hakoFullSeat', "$seat") }
            $peers += Start-FullPeer 'full-x' 'full-x' 'futest-x'
            $ok = Wait-FullFlags @('s.eight') 480 'all eight seated'
        }
        if ($ok -eq $true) { $ok = Wait-FullFlags @('x.done') 240 'the ninth turned away' }
        if ($ok -eq $true) { $ok = Wait-FullFlags @('s.done') 480 'the match with all eight' }
        $deadline = (Get-Date).AddSeconds(60)
        do {
            $missing = @($peers | Where-Object { !(Test-Path -LiteralPath $_.Report) })
            if ($missing.Count -ne 0) { Start-Sleep -Seconds 1 }
        } until ($missing.Count -eq 0 -or (Get-Date) -gt $deadline)
        foreach ($process in @($peers | ForEach-Object Process)) {
            if (!$process.HasExited) { $null = $process.WaitForExit(20000) }
        }
        $failures = @()
        foreach ($peer in $peers) {
            if (!(Test-Path -LiteralPath $peer.Report)) { $failures += "$($peer.Role): no report"; continue }
            $report = Get-Content -Raw -Encoding UTF8 -LiteralPath $peer.Report | ConvertFrom-Json
            foreach ($check in @($report.checks)) {
                '{0} {1,-4} {2,-22} {3}' -f $peer.Role.PadRight(12), $(if ($check.pass) { 'PASS' } else { 'FAIL' }), $check.id, $check.detail
                if (!$check.pass) { $failures += "$($peer.Role) $($check.id)" }
            }
            foreach ($problem in @($report.errors)) {
                "{0} ERROR {1}" -f $peer.Role.PadRight(12), (($problem -split "`n")[0])
                $failures += "$($peer.Role) logged an error"
            }
        }
        if ($ok -ne $true) { $failures += 'the run stopped early' }
        if ($failures.Count -ne 0) { throw ("Full check failed: " + (($failures | Select-Object -Unique) -join '; ') + ". Logs: $runDirectory") }
        "PASS server full: eight in the room (five explorers, her, two watchers), the ninth seen full in the room list and refused, the match ran with all eight, the watchers watched and could not write last words."
        "Reports: $runDirectory"
        return
    }
    if ($Again) {
        function Start-AgainPeer([string]$Role, [string]$Install, [string[]]$Extra = @()) {
            $report = Join-Path $runDirectory ($Role + '.json')
            $log = Join-Path $runDirectory ($Role + '.log')
            $arguments = @('-batchmode', '-nographics', '-hakoSmoke', ('"{0}"' -f $report), '-hakoSmokePlayers', '2',
                '-hakoRejoinSmoke', $Role, '-hakoRejoinDir', ('"{0}"' -f $runDirectory), '-hakoRejoinPlayers', '2',
                '-hakoInstall', $Install, '-logFile', ('"{0}"' -f $log)) + $Extra
            $process = Start-Process -FilePath $executable -ArgumentList $arguments -WindowStyle Hidden -PassThru
            $script:processes += $process
            return [pscustomobject]@{ Process = $process; Report = $report; Role = $Role }
        }
        function Wait-AgainFlags([string[]]$Names, [int]$Seconds, [string]$What) {
            $deadline = (Get-Date).AddSeconds($Seconds)
            do {
                $missing = @($Names | Where-Object { !(Test-Path -LiteralPath (Join-Path $runDirectory $_)) })
                if ($missing.Count -eq 0) { return $true }
                Start-Sleep -Milliseconds 500
            } until ((Get-Date) -gt $deadline)
            Write-Host "Timed out after $Seconds s waiting for $What (missing $($missing -join ', '))."
            return $false
        }
        $peers = @()
        $ok = $true
        $last = @('a.done', 'w.done')
        if ($Mode -eq 'server') {
            $peers += Start-AgainPeer 'again-server' 'agtest-server' @('-hakoMode', 'dedicated', '-hakoPort', '7777', '-hakoListen', '127.0.0.1')
            $ok = Wait-AgainFlags @('server.up') 90 'the dedicated room'
            if ($ok -eq $true) { $peers += Start-AgainPeer 'again-a' 'agtest-a' }
            $last += 's.done'
        } else {
            $peers += Start-AgainPeer 'again-host' 'agtest-a' @('-hakoListen', '127.0.0.1')
        }
        if ($ok -eq $true) { $ok = Wait-AgainFlags @('a.joined') 90 'A in the room' }
        if ($ok -eq $true) {
            $peers += Start-AgainPeer 'again-w' 'agtest-w'
            $ok = Wait-AgainFlags @('w.watching') 240 'the watcher watching the match'
        }
        if ($ok -eq $true) { $ok = Wait-AgainFlags @('a.asked', 'w.asked') 120 'both to ask to go back' }
        if ($ok -eq $true) { $ok = Wait-AgainFlags $last 360 'both back in the room and the next match' }
        $deadline = (Get-Date).AddSeconds(40)
        do {
            $missing = @($peers | Where-Object { !(Test-Path -LiteralPath $_.Report) })
            if ($missing.Count -ne 0) { Start-Sleep -Seconds 1 }
        } until ($missing.Count -eq 0 -or (Get-Date) -gt $deadline)
        foreach ($process in @($peers | ForEach-Object Process)) {
            if (!$process.HasExited) { $null = $process.WaitForExit(15000) }
        }
        $failures = @()
        foreach ($peer in $peers) {
            if (!(Test-Path -LiteralPath $peer.Report)) { $failures += "$($peer.Role): no report"; continue }
            $report = Get-Content -Raw -Encoding UTF8 -LiteralPath $peer.Report | ConvertFrom-Json
            foreach ($check in @($report.checks)) {
                '{0} {1,-4} {2,-24} {3}' -f $peer.Role.PadRight(12), $(if ($check.pass) { 'PASS' } else { 'FAIL' }), $check.id, $check.detail
                if (!$check.pass) { $failures += "$($peer.Role) $($check.id)" }
            }
            foreach ($problem in @($report.errors)) {
                "{0} ERROR {1}" -f $peer.Role.PadRight(12), (($problem -split "`n")[0])
                $failures += "$($peer.Role) logged an error"
            }
        }
        if ($ok -ne $true) { $failures += 'the run stopped early' }
        if ($failures.Count -ne 0) { throw ("Again check failed: " + (($failures | Select-Object -Unique) -join '; ') + ". Logs: $runDirectory") }
        "PASS $Mode again: the watcher watched without a pawn, both asked to go back, the room opened again with both on their seats, and the next match began."
        "Reports: $runDirectory"
        return
    }
    if ($Rejoin) {
        # Rooms, not the quick launches: -Mode server is a dedicated room (-hakoMode dedicated) and two explorers plus
        # her player as its clients; -Mode host is a room explorer A hosts. B and her player are killed hard and started
        # again with the same install id; another install knocks meanwhile; then B is killed again and the hold
        # (shortened to 15 s for that step on the server only) runs out. Each part writes CHECK lines to its log.
        function Start-RejoinPeer([string]$Role, [string]$Install, [string[]]$Extra = @()) {
            $report = Join-Path $runDirectory ($Role + '.json')
            $log = Join-Path $runDirectory ($Role + '.log')
            $arguments = @('-batchmode', '-nographics', '-hakoSmoke', ('"{0}"' -f $report), '-hakoSmokePlayers', '2',
                '-hakoRejoinSmoke', $Role, '-hakoRejoinDir', ('"{0}"' -f $runDirectory), '-hakoRejoinPlayers', '3',
                '-hakoInstall', $Install, '-logFile', ('"{0}"' -f $log)) + $Extra
            $process = Start-Process -FilePath $executable -ArgumentList $arguments -WindowStyle Hidden -PassThru
            $script:processes += $process
            return [pscustomobject]@{ Process = $process; Report = $report; Role = $Role }
        }
        function Wait-Flags([string[]]$Names, [int]$Seconds, [string]$What) {
            $deadline = (Get-Date).AddSeconds($Seconds)
            do {
                $missing = @($Names | Where-Object { !(Test-Path -LiteralPath (Join-Path $runDirectory $_)) })
                if ($missing.Count -eq 0) { return $true }
                Start-Sleep -Milliseconds 500
            } until ((Get-Date) -gt $deadline)
            Write-Host "Timed out after $Seconds s waiting for $What (missing $($missing -join ', '))."
            return $false
        }
        function Set-Flag([string]$Name) { Set-Content -LiteralPath (Join-Path $runDirectory $Name) -Value (Get-Date -Format o) }
        # The lost connection: a hard kill, or with -RejoinFreeze the process suspended (killed later by Stop-Lost).
        function Lose-Peer($Peer) {
            if ($RejoinFreeze) {
                if (!('RejoinTest.Native' -as [type])) {
                    Add-Type -Namespace RejoinTest -Name Native -MemberDefinition '[System.Runtime.InteropServices.DllImport("ntdll.dll")] public static extern int NtSuspendProcess(System.IntPtr process);'
                }
                $null = [RejoinTest.Native]::NtSuspendProcess($Peer.Process.Handle)
            } else { Stop-Process -Id $Peer.Process.Id -Force }
        }
        function Stop-Lost([object[]]$Lost) {
            foreach ($peer in $Lost) { if (!$peer.Process.HasExited) { Stop-Process -Id $peer.Process.Id -Force } }
        }
        $peers = @()
        $ok = $true
        if ($Mode -eq 'server') {
            $peers += Start-RejoinPeer 'server' 'rjtest-server' @('-hakoMode', 'dedicated', '-hakoPort', '7777',
                '-hakoListen', '127.0.0.1', '-hakoRejoinHold', '15')
            $ok = Wait-Flags @('server.up') 90 'the dedicated room'
            if ($ok -eq $true) { $peers += Start-RejoinPeer 'a' 'rjtest-a' }
        } else {
            $peers += Start-RejoinPeer 'host' 'rjtest-a' @('-hakoListen', '127.0.0.1', '-hakoRejoinHold', '15')
        }
        if ($ok -eq $true) { $ok = Wait-Flags @('a.joined') 90 'A in the room' }
        if ($ok -eq $true) {
            $b = Start-RejoinPeer 'b' 'rjtest-b'
            $g = Start-RejoinPeer 'g' 'rjtest-g'
            $peers += $b, $g
            $ok = Wait-Flags @('b.ready', 'g.ready') 180 'B and her player in the match'
        }
        if ($ok -eq $true) {
            # (b) A hard kill (or a freeze) is a real lost connection: the server only notices when the transport times out.
            Lose-Peer $b
            Lose-Peer $g
            Set-Flag 'killed'
            $ok = Wait-Flags @('s.away', 'a.away') 150 'the seats to be held'
            Stop-Lost @($b, $g)
        }
        if ($ok -eq $true) {
            $peers += Start-RejoinPeer 'c' 'rjtest-c'
            $ok = Wait-Flags @('c.done') 120 'the other install'
        }
        if ($ok -eq $true) {
            $b2 = Start-RejoinPeer 'b2' 'rjtest-b'
            $peers += $b2, (Start-RejoinPeer 'g2' 'rjtest-g')
            $ok = Wait-Flags @('b2.done', 'g2.done', 's.back', 'a.back') 180 'B and her player back'
        }
        if ($ok -eq $true) { $ok = Wait-Flags @('s.short') 60 'the short hold' }
        if ($ok -eq $true) {
            Lose-Peer $b2
            Set-Flag 'killed2'
            $ok = Wait-Flags @('s.expired', 'a.expired') 180 'the hold to run out'
            Stop-Lost @($b2)
        }
        if ($ok -eq $true) {
            $peers += Start-RejoinPeer 'b3' 'rjtest-b'
            $ok = Wait-Flags @('b3.done') 120 'the late knock'
        }
        Set-Flag 'done.flag'
        $deadline = (Get-Date).AddSeconds(40)
        do {
            $missing = @($peers | Where-Object { !(Test-Path -LiteralPath $_.Report) })
            if ($missing.Count -ne 0) { Start-Sleep -Seconds 1 }
        } until ($missing.Count -eq 0 -or (Get-Date) -gt $deadline)
        # The parts that run to the end write their report once more as they finish.
        foreach ($process in @($peers | Where-Object { $_.Role -in 'server', 'host', 'a', 'g2' } | ForEach-Object Process)) {
            if (!$process.HasExited) { $null = $process.WaitForExit(15000) }
        }
        $failures = @()
        foreach ($peer in $peers) {
            if (!(Test-Path -LiteralPath $peer.Report)) { $failures += "$($peer.Role): no report"; continue }
            $report = Get-Content -Raw -Encoding UTF8 -LiteralPath $peer.Report | ConvertFrom-Json
            foreach ($check in @($report.checks)) {
                '{0} {1,-4} {2,-20} {3}' -f $peer.Role.PadRight(6), $(if ($check.pass) { 'PASS' } else { 'FAIL' }), $check.id, $check.detail
                if (!$check.pass) { $failures += "$($peer.Role) $($check.id)" }
            }
            foreach ($problem in @($report.errors)) {
                "{0} ERROR {1}" -f $peer.Role.PadRight(6), (($problem -split "`n")[0])
                $failures += "$($peer.Role) logged an error"
            }
        }
        if ($ok -ne $true) { $failures += 'the run stopped early' }
        if ($failures.Count -ne 0) { throw ("Rejoin check failed: " + (($failures | Select-Object -Unique) -join '; ') + ". Logs: $runDirectory") }
        "PASS $Mode rejoin$(if ($RejoinFreeze) { ' (frozen, not killed)' }): seats held for a lost explorer and her player, kept from another install, handed back with explorer, place, bag and match, given up when the hold runs out, and a late knock refused."
        "Reports: $runDirectory"
        return
    }
    $peers = @(Start-Peer $Mode 0)
    Start-Sleep -Seconds 3
    $peers += Start-Peer 'client' 1
    if ($Mode -eq 'server') { $peers += Start-Peer 'client' 2 }
    $processes = @($peers | ForEach-Object Process)
    $deadline = (Get-Date).AddSeconds($(if ($Look) { 140 } else { 70 }))
    do {
        $complete = @($peers | Where-Object { Test-Path -LiteralPath $_.Report }).Count -eq $peers.Count
        if (!$complete) { Start-Sleep -Seconds 1 }
    } until ($complete -or (Get-Date) -gt $deadline)
    if (!$complete) { throw "Peers did not produce all reports. Logs: $runDirectory" }
    foreach ($peer in $peers) {
        $report = Get-Content -Raw -Encoding UTF8 -LiteralPath $peer.Report | ConvertFrom-Json
        if ($report.errors.Count -ne 0) { throw ($report.errors -join [Environment]::NewLine) }
        if ($Hider) {
            if ($report.peakPlayers -ne 1) { throw "Expected one explorer. See $($peer.Report)" }
            $reports += $report
            continue
        }
        if ($Spectate) {
            if ($report.peakPlayers -ne 2) { throw "$($peer.Role): expected two explorers. See $($peer.Report)" }
            $reports += $report
            continue
        }
        if ($report.peakPlayers -ne 2) { throw "$($peer.Role): expected two players." }
        if ($Ground) {
            if ($report.groundCount -ne 1 -or ($report.client -and
                (!$report.keptFull -or !$report.swapped -or !$report.contested))) {
                throw "Ground exchange failed on $($peer.Role). See $($peer.Report)"
            }
        } elseif ($Containers) {
            if (!$report.sawOpen -or !$report.sawClose -or !$report.doorClosed -or ($report.actor -and !$report.exchanged)) {
                throw "Container interaction failed on $($peer.Role). See $($peer.Report)"
            }
        } elseif ($Look) {
            $expected = if ($report.server) { 5 } else { 10 }
            if (@($report.shots).Count -ne $expected) {
                throw "Look check took $(@($report.shots).Count) of $expected shots on $($peer.Role). See $($peer.Report)"
            }
        } elseif ($report.client -and ($report.localDistance -lt 0.5 -or !$report.jumped -or !$report.tired -or !$report.recovered)) {
            throw "$($peer.Role): jump, movement or stamina check failed. See $($peer.Report)"
        }
        if ($Map -and (!$report.sawCrouch -or !$report.sawStand -or !$report.heardCrouchStep -or
            ($report.client -and !$report.server -and (!$report.mapOpened -or !$report.mapClosed)))) {
            throw "$($peer.Role): explorer map or crouch check failed. See $($peer.Report)"
        }
        foreach ($player in $report.players) {
            if ($player.serverController -ne $report.server) { throw 'CharacterController authority mismatch.' }
            if (!$Containers -and !$Look -and ($player.position.x -lt 0 -or $player.position.x -gt 10.92 -or
                $player.position.z -lt 0 -or $player.position.z -gt 10.01 -or
                [math]::Abs($player.position.y) -gt 0.2)) {
                throw "Player left the expected room or crossed a floor/wall: $($player | ConvertTo-Json -Compress)"
            }
        }
        $reports += $report
    }
    if ($Hider) {
        $hako = @($reports | Where-Object hiderOwner)
        $listener = @($reports | Where-Object { $_.client -and !$_.hiderOwner })
        $server = @($reports | Where-Object server)[0]
        if ($hako.Count -ne 1 -or !$hako[0].transferChecks -or $listener.Count -ne 1 -or
            $listener[0].hiderObjects -ne 0 -or $listener[0].rolls -ne 2 -or
            $listener[0].sector -ne $server.sector) { throw "Hider transfer, privacy or audio failed. See $runDirectory" }
        "PASS $Mode private hider, occupied destination, cooldown and two directional roll sounds."
        return
    }
    if ($Spectate) {
        $server = @($reports | Where-Object server)[0]
        $first = @($reports | Where-Object firstTaken)
        $second = @($reports | Where-Object { $_.client -and !$_.firstTaken })
        if (!$server.watchSeen -or $first.Count -ne 1 -or $second.Count -ne 1) {
            throw "The server never saw the first taken explorer watch the other one. See $runDirectory"
        }
        $f = $first[0]
        $s = $second[0]
        if (!$f.spectating -or !$f.pawnGone -or $f.watched -ne $s.localClient -or $f.spectatorRolls -lt 1 -or !$f.spectatorSawGrab -or !$f.sawDrag) {
            throw "First taken explorer: spectating, watched teammate, forwarded roll, the teammate's grab or its drag-in failed. See $runDirectory"
        }
        if (!$s.sawVanish -or !$s.sawDrag -or !$s.spectating -or !$s.pawnGone) {
            throw "Second explorer: the first one was not dragged in or did not vanish, or it did not become a spectator itself. See $runDirectory"
        }
        "PASS $Mode spectating: taken pawn dragged in and removed, the dead watch the living, hear their rolls and see them taken."
        "Reports: $runDirectory"
        return
    }
    $authority = @($reports | Where-Object server)[0]
    # The look check's peers report at different moments (the client right after its shots), so positions differ.
    foreach ($observer in @($reports | Where-Object { !$_.server -and !$Look })) {
        foreach ($player in $observer.players) {
            $expected = @($authority.players | Where-Object owner -eq $player.owner)[0]
            $dx = $expected.position.x - $player.position.x
            $dy = $expected.position.y - $player.position.y
            $dz = $expected.position.z - $player.position.z
            $distance = [math]::Sqrt($dx*$dx + $dy*$dy + $dz*$dz)
            if ($distance -gt 0.15) { throw "Player $($player.owner) observer differs by $distance metres." }
        }
    }
    if ($Ground) {
        $owners = @($reports | Where-Object client)
        if (($owners.occupied | Measure-Object -Sum).Sum -ne 10 -or
            @($owners | Where-Object { $_.held -eq 3 }).Count -ne 1) { throw 'Contested diary lost or duplicated.' }
        "PASS $Mode ground exchange, full inventory and competing pickups."
    } elseif ($Containers) { "PASS $Mode with 2 players: container opened, exchanged item, closed on all peers." }
    elseif ($Look) { "PASS $Mode look check: models, crouch, walk, flashlight hand, first-person arms and reach, teammates searching and picking up. Judge the *.png images." }
    elseif ($Map) { "PASS $Mode with 2 players: movement as usual with the explorer map open, Esc and Tab close it, crouch, stand and quiet crouch steps seen on every peer." }
    else { "PASS $Mode with 2 players: owner input, server movement, room collision, replicated positions." }
    "Reports: $runDirectory"
} finally {
    foreach ($process in $processes) {
        if (!$process.HasExited) {
            $null = $process.WaitForExit(10000)
        }
        if (!$process.HasExited) { Stop-Process -Id $process.Id }
    }
}
