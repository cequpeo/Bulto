# Compila Bulto.exe con el compilador que ya trae Windows (no hay que instalar nada).
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$out = Join-Path $root 'build'
New-Item -ItemType Directory -Force $out | Out-Null

$common = @('/nologo', '/optimize+', '/codepage:65001', '/platform:x64',
    "/r:$fw\WPF\PresentationCore.dll", "/r:$fw\WPF\PresentationFramework.dll", "/r:$fw\WPF\WindowsBase.dll", "/r:$fw\System.Xaml.dll",
    "/r:$fw\WPF\UIAutomationTypes.dll",
    "/resource:$root\src\MainWindow.xaml,MainWindow.xaml", "/resource:$root\src\Mark.xaml,Mark.xaml",
    "/win32manifest:$root\src\app.manifest")
$src = 'Scan', 'Kinds', 'Treemap', 'Guard', 'Trash', 'Store', 'Find', 'Preview', 'MapView', 'Ui', 'Lists' | ForEach-Object { "$root\src\$_.cs" }
$tests = 'Tests', 'EngineTests', 'UiTests', 'ListTests' | ForEach-Object { "$root\tests\$_.cs" }

& "$fw\csc.exe" @common /target:exe "/out:$out\Tests.exe" @src @tests
if ($LASTEXITCODE) { throw 'No compilaron las pruebas' }
& "$out\Tests.exe" --icon "$out\Bulto.ico"
if ($LASTEXITCODE) { throw 'No se pudo crear el icono' }
& "$fw\csc.exe" @common /target:winexe "/win32icon:$out\Bulto.ico" "/out:$root\Bulto.exe" @src "$root\src\Program.cs"
if ($LASTEXITCODE) { throw 'No compilo Bulto.exe' }
Get-Item "$root\Bulto.exe" | ForEach-Object { "$($_.Name) $($_.Length) bytes" }
