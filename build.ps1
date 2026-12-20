param([switch]$Test,[switch]$UiTest)
$ErrorActionPreference = "Stop"
Set-Location -LiteralPath $PSScriptRoot
$fx = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$meta = "$env:windir\System32\WinMetadata"
$flags = @('/nologo','/platform:x64','/codepage:65001','/optimize+','/warn:4','/resource:src\Convert.hlsl,Convert.hlsl',
    '/r:System.Drawing.dll','/r:System.Windows.Forms.dll',"/r:$fx\System.Runtime.dll",
    "/r:$fx\System.Runtime.InteropServices.WindowsRuntime.dll","/r:$fx\System.Runtime.WindowsRuntime.dll",
    "/r:$meta\Windows.Foundation.winmd","/r:$meta\Windows.Graphics.winmd")
$files = @('src\Native.cs','src\Gpu.cs','src\Mp4.cs','src\Timeline.cs','src\Recorder.cs')
if ($Test) {
    [void][IO.Directory]::CreateDirectory("$PSScriptRoot\build")
    $flags += '/out:build\Check.exe'
    $files += 'tests\Check.cs'
} else {
    [void][IO.Directory]::CreateDirectory("$PSScriptRoot\portable")
    $flags += @('/target:winexe','/out:portable\QingLu.exe','/win32manifest:src\app.manifest','/win32icon:src\QingLu.ico',
        '/resource:src\Main.xaml,Main.xaml',"/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationCore.dll",
        "/r:$fx\WPF\PresentationFramework.dll",'/r:System.Xaml.dll')
    $files += @('src\App.cs','src\Selection.cs')
    if ($UiTest) {
        [void][IO.Directory]::CreateDirectory("$PSScriptRoot\build")
        $flags = @($flags | Where-Object { $_ -notlike '/out:*' -and $_ -ne '/target:winexe' })
        $flags += @('/main:QingLu.UiCheck','/out:build\UiCheck.exe','/define:UI_CHECK')
        $files += 'tests\UiCheck.cs'
    }
}
& "$fx\csc.exe" @flags @files
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }
