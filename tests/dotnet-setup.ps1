# The setup, where Microsoft's .NET Desktop Runtime is there, isn't, or can't be had. Nothing real is installed: .NET is a made-up
# folder, Microsoft's setup a stand-in on this PC, and what's set up a stand-in too, with its own AppId, folder and Start With Windows
# entry. The windows open on a desktop of their own, which is never shown.
#   pwsh tests\dotnet-setup.ps1 -Work <a new, empty folder> [-Pictures] [-Part Look|Windows|Fails|Fails2]
# About two minutes; the four parts can be run at the same time, each with a folder of its own.
# -Part Real is apart from those: it downloads Microsoft's own (60 MB) and runs it, without installing it.
param([Parameter(Mandatory)][string]$Work, [switch]$Pictures, [ValidateSet('', 'Look', 'Windows', 'Fails', 'Fails2', 'Real')][string]$Part = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if ((Test-Path $Work) -and (Get-ChildItem $Work -Force)) { throw 'Give a new, empty folder' }
$Work = (New-Item -ItemType Directory -Force $Work).FullName
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
$guid = [guid]::NewGuid().ToString().ToUpper()
$run = "StormKeeper DotNet Test $guid"
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$app = "$Work\app"; $net = "$Work\dotnet"; $stock = "$Work\build"; $pics = "$Work\pictures"
$script:bad = 0
$n = '10.0.16'
function Check($what, $ok, $more = '') { Write-Host "$(if ($ok) { '  ok  ' } else { ' FAIL ' }) $what$(if (-not $ok) { "  -> $more" })"; if (-not $ok) { $script:bad++ } }

Add-Type -ReferencedAssemblies System.Drawing.Common, System.Drawing.Primitives, System.Collections, System.Threading, System.Threading.Thread, System.Linq, System.Text.RegularExpressions, System.Runtime.InteropServices, System.ComponentModel.Primitives, Microsoft.Win32.Primitives, System.Private.Windows.GdiPlus, System.Private.Windows.Core -TypeDefinition @'
using System; using System.Collections.Generic; using System.Drawing; using System.Runtime.InteropServices; using System.Text; using System.Text.RegularExpressions; using System.Threading;
public static class Hidden
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct SI { public int cb; public string r, desktop, title; public int x, y, w, h, cx, cy, fill, flags; public short show, r2; public IntPtr r3, i, o, e; }
    [StructLayout(LayoutKind.Sequential)] struct PI { public IntPtr p, t; public int pid, tid; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int l, t, r, b; }
    delegate bool Each(IntPtr h, IntPtr l);
    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string n, IntPtr d, IntPtr m, int f, uint a, IntPtr s);
    [DllImport("user32", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr d);
    [DllImport("user32")] static extern bool EnumDesktopWindows(IntPtr d, Each e, IntPtr l);
    [DllImport("user32")] static extern bool EnumChildWindows(IntPtr h, Each e, IntPtr l);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32")] static extern bool PrintWindow(IntPtr h, IntPtr dc, int f);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h, int m, IntPtr w, StringBuilder l, int f, int t, out IntPtr r);
    [DllImport("user32")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcess(string a, StringBuilder c, IntPtr p, IntPtr t, bool i, int f, IntPtr e, string d, ref SI s, out PI o);
    static readonly string Name = "StormKeeperTest" + Environment.ProcessId;
    static readonly IntPtr desk = CreateDesktop(Name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
    static T On<T>(Func<T> f)
    {
        T r = default; Exception x = null;
        var t = new Thread(() => { try { if (desk == IntPtr.Zero || !SetThreadDesktop(desk)) throw new Exception("no hidden desktop"); SetThreadDpiAwarenessContext((IntPtr)(-4)); r = f(); } catch (Exception e) { x = e; } });
        t.Start(); t.Join(); if (x != null) throw x; return r;
    }
    static string Text(IntPtr h) { var b = new StringBuilder(4000); SendMessageTimeout(h, 13, (IntPtr)4000, b, 2, 2000, out _); return b.ToString(); }
    static List<IntPtr> Tops() { var l = new List<IntPtr>(); EnumDesktopWindows(desk, (h, _) => { if (IsWindowVisible(h)) l.Add(h); return true; }, IntPtr.Zero); return l; }
    static List<IntPtr> Kids(IntPtr h) { var l = new List<IntPtr>(); EnumChildWindows(h, (k, _) => { if (IsWindowVisible(k)) l.Add(k); return true; }, IntPtr.Zero); return l; }
    public static int Start(string cmd)
    {
        var s = new SI { desktop = "WinSta0\\" + Name }; s.cb = Marshal.SizeOf<SI>();
        if (!CreateProcess(null, new StringBuilder(cmd), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref s, out var o)) throw new System.ComponentModel.Win32Exception();
        return o.pid;
    }
    public static string All() => On(() => { var b = new StringBuilder(); foreach (var t in Tops()) { b.AppendLine("[" + Text(t) + "]"); foreach (var k in Kids(t)) { var x = Text(k); if (x != "") b.AppendLine(x); } } return b.ToString(); });
    public static bool Click(string like) => On(() => { foreach (var t in Tops()) if (IsWindowEnabled(t)) foreach (var k in Kids(t)) if (IsWindowEnabled(k) && Regex.IsMatch(Text(k), like)) { PostMessage(k, 0xF5, IntPtr.Zero, IntPtr.Zero); return true; } return false; });
    public static int Picture(string to) => On(() => { int n = 0; foreach (var t in Tops()) { GetWindowRect(t, out var r); if (r.r - r.l < 100 || r.b - r.t < 100) continue; using var b = new Bitmap(r.r - r.l, r.b - r.t); using (var g = Graphics.FromImage(b)) { var dc = g.GetHdc(); PrintWindow(t, dc, 0); g.ReleaseHdc(dc); } b.Save(to + (n == 0 ? "" : "-" + n) + ".png"); n++; } return n; });
}
'@

# ---- what Microsoft's setup and StormKeeper are here: the first does what mode.txt says ("yes" puts .NET there), and gives its exit code
New-Item -ItemType Directory "$stock\dist\matching", "$stock\dist\ffmpeg", "$stock\src", "$stock\tools", $net, $pics | Out-Null
Set-Content "$Work\standin.cs" @'
using System; using System.IO;
class P { static int Main() {
    string net = Environment.GetEnvironmentVariable("DOTNET_ROOT_X64"); string[] m = File.ReadAllText(Path.Combine(net, "..", "mode.txt")).Trim().Split(' ');
    File.AppendAllText(Path.Combine(net, "..", "ran.txt"), Environment.CommandLine + "\r\n");
    if (m[0] == "yes") foreach (string f in new[] { @"shared\Microsoft.WindowsDesktop.App\10.0.16\System.Windows.Forms.dll", @"shared\Microsoft.NETCore.App\10.0.16\coreclr.dll", @"host\fxr\10.0.16\hostfxr.dll" }) { string p = Path.Combine(net, f); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, ""); }
    System.Threading.Thread.Sleep(1500); return int.Parse(m[1]); } }
'@
& "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe "/out:$Work\standin.exe" "$Work\standin.cs"
if ($LASTEXITCODE) { throw 'The stand-in failed' }
Copy-Item "$env:SystemRoot\System32\where.exe" "$stock\dist\StormKeeper.exe"
'x' | Set-Content "$stock\dist\matching\x.txt"; 'x' | Set-Content "$stock\dist\ffmpeg\x.txt"
Copy-Item "$root\setup.iss" $stock; Copy-Item "$root\src\app.ico" "$stock\src"
$port = Get-Random -Minimum 20000 -Maximum 40000
$real = Get-Content "$root\tools\dotnet.iss"
function Build($name, $url, $sha, $arg = '/DDotNetArgs=/install /quiet /norestart') {
    ($real -replace '(#define DotNetUrl ).*', "`$1`"$url`"" -replace '(#define DotNetSha256 ).*', "`$1`"$sha`"") | Set-Content "$stock\tools\dotnet.iss"
    & $iscc /Q '/DAppVersion=90.0.1' "/DId={{$guid}" "/DIdKey={$guid}" "/DRunValue=$run" "/DOldRunValue=$run Old" "/DOlderRunValue=$run Older" '/DRunningMutex=PlexBackupDotNetTestRunning' '/DDotNetVerb=' $arg "/DOutName=$name" "/O$Work" "$stock\setup.iss"
    if ($LASTEXITCODE) { throw 'The installer failed' }
}
$sha = (Get-FileHash "$Work\standin.exe").Hash.ToLower()
Build 'good' "http://127.0.0.1:$port/good" $sha
Build 'wrong' "http://127.0.0.1:$port/wrong" $sha
Build 'blocked' "http://127.0.0.1:$port/blocked" $sha
Build 'offline' 'https://stormkeeper.invalid/x.exe' $sha
Build 'refused' "http://127.0.0.1:1/x" $sha

if ($Part -eq 'Real') { $is = $real -join "`n"; Build 'real' ([regex]::Match($is, 'DotNetUrl "(.*)"').Groups[1].Value) ([regex]::Match($is, 'DotNetSha256 "(.*)"').Groups[1].Value) "/DDotNetArgs=/layout $Work\layout /quiet /norestart" }

$feed = Start-Job -ArgumentList $Work, $port {
    param($dir, $port)
    $l = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, $port); $l.Start()
    while ($true) {
        while (-not $l.Pending()) { Start-Sleep -Milliseconds 50 }
        $c = $l.AcceptTcpClient()
        try {
            $s = $c.GetStream(); $q = [IO.StreamReader]::new($s); $path = $q.ReadLine().Split(' ')[1]; while ($q.ReadLine()) { }
            $b = [IO.File]::ReadAllBytes("$dir\standin.exe"); $code = '200 OK'
            if ($path -eq '/wrong') { $b = [Text.Encoding]::ASCII.GetBytes('<html>Please sign in to this network</html>') }
            if ($path -eq '/blocked') { $code = '403 Forbidden'; $b = [byte[]]@() }
            $h = [Text.Encoding]::ASCII.GetBytes("HTTP/1.1 $code`r`nContent-Length: $($b.Length)`r`nConnection: close`r`n`r`n")
            $s.Write($h, 0, $h.Length); $s.Write($b, 0, $b.Length); $s.Flush()
        } catch { } finally { $c.Dispose() }
    }
}

function Net($desktop, $base, $fxr) {      # (versions to be there)
    Remove-Item "$net\*" -Recurse -Force
    foreach ($x in @{ d = 'shared\Microsoft.WindowsDesktop.App'; f = 'System.Windows.Forms.dll'; v = $desktop }, @{ d = 'shared\Microsoft.NETCore.App'; f = 'coreclr.dll'; v = $base }, @{ d = 'host\fxr'; f = 'hostfxr.dll'; v = $fxr }) {
        foreach ($v in $x.v) { New-Item -ItemType Directory "$net\$($x.d)\$v" -Force | Out-Null; '' | Set-Content "$net\$($x.d)\$v\$($x.f)" }
    }
}
$cmd = "/DIR=`"$app`" /LOG=`"$Work\setup.log`" /NORESTART /MERGETASKS=`"!startmenu,!startup`""
function Silent { $p = Start-Process "$Work\good.exe" "/VERYSILENT /SUPPRESSMSGBOXES $cmd" -PassThru; if (-not $p.WaitForExit(60000)) { throw 'The setup is still going' }; $p.ExitCode }
function Gone { if (Test-Path "$app\unins000.exe") { $p = Start-Process "$app\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru; [void]$p.WaitForExit(60000); Start-Sleep -Milliseconds 700 } }
function Mine { @(Get-Process | Where-Object { $_.Path -like "$Work\*" -or $_.Path -like "$([IO.Path]::GetTempPath())is-*.tmp\*" -and $_.Id -in $script:started }) }
function See($like, $seconds = 20) { $t = (Get-Date).AddSeconds($seconds); do { $script:seen = [Hidden]::All(); if ($script:seen -match $like) { return $true }; Start-Sleep -Milliseconds 150 } while ((Get-Date) -lt $t); $false }
function Press($like, $seconds = 15) { $t = (Get-Date).AddSeconds($seconds); do { if ([Hidden]::Click($like)) { return }; Start-Sleep -Milliseconds 150 } while ((Get-Date) -lt $t); throw "Nothing to press like $like in:`n$([Hidden]::All())" }
function Picture($name) { if ($Pictures) { Start-Sleep -Milliseconds 400; [void][Hidden]::Picture("$pics\$name") } }
function Open($which, $more = '') { $script:started = @([Hidden]::Start("`"$Work\$which.exe`" $cmd $more")); if (-not (See 'Select Destination')) { throw "The setup didn't open: $script:seen" } }
function Shut { foreach ($id in $script:started) { Get-CimInstance Win32_Process -Filter "ParentProcessId=$id" | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }; Stop-Process -Id $id -Force -ErrorAction SilentlyContinue }; Start-Sleep -Milliseconds 400 }
function Installed { Test-Path "$app\StormKeeper.exe" }
$needs = 'NET 10 Desktop Runtime, which StormKeeper needs'

$env:DOTNET_ROOT_X64 = $net
try {
    if ($Part -in '', 'Look') {
    Write-Host 'Is it there? (silent: installs if it is, else stops, changes nothing and says why)'
    foreach ($t in
        @('nothing at all', @(), @(), @(), $false),
        @('only the base runtime', @(), @($n), @($n), $false),
        @('only older ones', @('7.0.20', '8.0.3', '9.0.4'), @('7.0.20', '8.0.3', '9.0.4'), @('9.0.4'), $false),
        @('an older desktop one with a new base', @('8.0.3'), @('8.0.3', $n), @($n), $false),
        @('only a preview', @('10.0.0-rc.1.25451.107'), @('10.0.0-rc.1.25451.107'), @('10.0.0-rc.1.25451.107'), $false),
        @('only a newer kind, which doesn''t run it', @('11.0.0'), @('11.0.0'), @('11.0.0'), $false),
        @('a desktop one newer than its base', @('10.0.17'), @($n), @('10.0.17'), $false),
        @('the first of them', @('10.0.0'), @('10.0.0'), @('10.0.0'), $true),
        @('a later one, beside others', @('8.0.3', '10.0.9', '10.0.31'), @('8.0.3', '10.0.9', '10.0.31'), @('9.0.1', '10.0.31'), $true)) {
        Net $t[1] $t[2] $t[3]
        $code = Silent
        $says = (Get-Content "$Work\setup.log" -Raw) -match 'Needs: Microsoft''s \.NET 10 Desktop Runtime \(x64\)'
        Check $t[0] ($(if ($t[4]) { $code -eq 0 -and (Installed) -and -not $says } else { $code -eq 1 -and -not (Test-Path $app) -and $says })) "exit $code, installed $(Installed), says $says"
        Gone
    }
    Check 'a silent one never downloads it' (-not (Test-Path "$Work\ran.txt"))

    }
    if ($Part -in '', 'Windows') {
    Write-Host 'With windows'
    Net @($n) @($n) @($n)
    Open good; Press '^&Next$'; [void](See 'Additional Tasks'); Press '^&Next$'
    Check 'already there: it isn''t mentioned' ((See 'Ready to Install') -and $seen -notmatch 'NET 10') $seen
    Picture 'there'; Shut

    Net
    'yes 0' | Set-Content "$Work\mode.txt"
    Open good; Press '^&Next$'; [void](See 'Additional Tasks'); Picture 'tasks'; Press '^&Next$'
    Check 'missing: it''s ticked, with its size' ((See 'Ready to Install') -and $seen -match "$needs[^\n]*60 MB") $seen
    Picture 'ready'; Press '^&Install$'
    Check 'it''s installed, saying Windows asks first' (See 'asks for permission first') $seen
    Picture 'installing'
    Check '...then StormKeeper is' ((See 'Finish') -and (Installed)) $seen
    Check '...quietly, with no restart of its own' ((Get-Content "$Work\ran.txt" -Raw) -match '/install /quiet /norestart') (Get-Content "$Work\ran.txt" -Raw)
    Shut; Gone

    Net
    Open good '/MERGETASKS="!dotnet,!startmenu,!startup"'; Press '^&Next$'; [void](See 'Additional Tasks'); Press '^&Next$'
    Check 'not ticked: it says StormKeeper can''t start without it, with the page to do it by hand' ((See 'ticked to be installed') -and $seen -match 'can''t start without it' -and $seen -match 'Open Microsoft''s page') $seen
    Picture 'unticked'; Press '^&No$'
    Check '...and stays where it is' ((See 'Additional Tasks') -and $seen -notmatch 'ticked to be installed')
    Net @($n) @($n) @($n); Press '^&Next$'
    Check '...and goes on once it''s been put on by hand' (See 'Ready to Install') $seen
    Shut

    }
    $all = @(
        @('offline', 'offline', 'yes 0', 'connected to the internet'),
        @('nothing answers', 'refused', 'yes 0', 'firewall'),
        @('the download''s blocked', 'blocked', 'yes 0', '403'),
        @('something else comes instead', 'wrong', 'yes 0', 'isn''t the file Microsoft'),
        @('permission isn''t given', 'good', 'no 1602', 'wasn''t given permission'),
        @('its setup fails', 'good', 'no 1603', 'error 1603'),
        @('Windows is busy installing something', 'good', 'no 1618', 'busy installing'),
        @('it finishes but isn''t there', 'good', 'no 0', 'still isn''t in'),
        @('it needs a restart first', 'good', 'no 3010', 'has to be restarted before'))
    if ($Part -notin 'Look', 'Windows', 'Real') { Write-Host 'When it can''t be had' }
    foreach ($t in $(switch ($Part) { '' { $all } 'Fails' { $all[0..4] } 'Fails2' { $all[5..8] } })) {
        Net; $t[2] | Set-Content "$Work\mode.txt"; Remove-Item "$Work\ran.txt" -ErrorAction SilentlyContinue
        Open $t[1]; Press '^&Next$'; [void](See 'Additional Tasks'); Press '^&Next$'; [void](See 'Ready to Install'); Press '^&Install$'
        $said = See 'Open Microsoft''s page' 40; $words = $seen
        Picture ($t[0] -replace '\W+', '-')
        Check $t[0] ($said -and $words -match $t[3]) $words
        if ($said) { Write-Host "       $((($words -split '\r?\n') | Where-Object { $_ -match 'NET 10 Desktop Runtime' -and $_ -notmatch 'which StormKeeper needs|Getting|Installing' } | Select-Object -First 1))"; Press '^&No$' }
        Check '...nothing of StormKeeper''s is there, and Install can be pressed again' ((See 'Ready to Install') -and -not (Test-Path $app) -and ($t[1] -eq 'good') -eq (Test-Path "$Work\ran.txt")) $seen
        if ($t[1] -eq 'good' -and $t[2] -eq 'no 1602') { 'yes 0' | Set-Content "$Work\mode.txt"; Press '^&Install$'; Check '...which works, once it''s allowed' ((See 'Finish') -and (Installed)) $seen }
        Shut; Gone
    }

    if ($Part -in '', 'Fails2') {
    Net; 'yes 3010' | Set-Content "$Work\mode.txt"
    # (only looked at: Finish is never pressed here, and no /NORESTART, as then it doesn't ask)
    $cmd = $cmd -replace ' /NORESTART'
    Open good; Press '^&Next$'; [void](See 'Additional Tasks'); Press '^&Next$'; [void](See 'Ready to Install'); Press '^&Install$'
    Check 'there, but Windows wants a restart: StormKeeper''s installed, and it asks when' ((See 'restart') -and (See 'Yes, restart|No, I will') -and (Installed)) $seen
    Picture 'restart'; Shut; Gone

    }
    if ($Part -in '', 'Look') {
    # an update: what was ticked last time says nothing of .NET, and it's ticked all the same
    Net @($n) @($n) @($n); [void](Silent); Net; 'yes 0' | Set-Content "$Work\mode.txt"
    $script:started = @([Hidden]::Start("`"$Work\good.exe`" /LOG=`"$Work\setup.log`" /NORESTART"))
    [void](See 'Additional Tasks|Select Destination'); if ($seen -match 'Select Destination') { Press '^&Next$' }; [void](See 'Additional Tasks'); Press '^&Next$'
    Check 'an update by hand, with .NET gone: ticked' ((See 'Ready to Install') -and $seen -match $needs) $seen
    Shut
    [void](Remove-Item "$Work\ran.txt" -ErrorAction SilentlyContinue)
    Check 'a silent update, with .NET gone: stops, and the old one is still there' ((Silent) -eq 1 -and (Installed) -and -not (Test-Path "$Work\ran.txt"))
    }
    if ($Part -eq 'Real') {
    # Microsoft's own file, from its own site, checked and run by the setup: only told to copy itself to a folder (/layout), so nothing's installed
    Net
    Open real; Press '^&Next$'; [void](See 'Additional Tasks'); Press '^&Next$'; [void](See 'Ready to Install'); Press '^&Install$'
    [void](See 'Getting Microsoft'); Picture 'downloading'
    Check 'Microsoft''s own is downloaded, is the one expected, and runs' ((See 'Open Microsoft''s page' 150) -and $seen -match 'finished, but' -and (Get-ChildItem "$Work\layout" -Recurse -File)) $seen
    Shut
    }
}
finally {
    if ($script:started) { Shut }
    Gone
    Remove-Item Env:DOTNET_ROOT_X64
    Remove-ItemProperty $runKey $run -ErrorAction SilentlyContinue
    Remove-Item "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{$guid}_is1" -Recurse -ErrorAction SilentlyContinue
    $feed | Stop-Job -PassThru | Remove-Job
}
Write-Host $(if ($script:bad) { "$($script:bad) FAILED" } else { 'All passed' })
exit [int][bool]$script:bad
