[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Destination,[switch]$Test,[switch]$TestWindowCapture)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$visualStudio=& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if(!$visualStudio){throw 'Install the Visual Studio C++ desktop build tools to build the OpenXR overlay layer.'}
$vcvars=Join-Path $visualStudio 'VC\Auxiliary\Build\vcvars64.bat'
$destinationPath=[IO.Path]::GetFullPath($Destination)
New-Item -ItemType Directory -Force -Path $destinationPath | Out-Null
$work=Join-Path $root ('artifacts\overlay-native-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$source=Join-Path $root 'src\Overlays'
$output=Join-Path $destinationPath 'VDUnlock.Overlays.dll'
$commands=@('@echo off',('call "'+$vcvars+'" > nul'),'if errorlevel 1 exit /b 1',
    ('cl.exe /nologo /std:c++17 /EHsc /O2 /MT /W4 /LD /I"'+$source+'\include" /Fo"'+$work+'\OverlayLayer.obj" "'+$source+'\OverlayLayer.cpp" /link /OUT:"'+$output+'" /IMPLIB:"'+$work+'\OverlayLayer.lib" D3D11.lib D3D12.lib DXGI.lib Shell32.lib Ole32.lib'),
    'if errorlevel 1 exit /b 1')
$commands+=('cl.exe /nologo /std:c++20 /EHsc /O2 /MT /W4 /LD /Fo"'+$work+'\WindowCapture.obj" "'+$source+'\WindowCapture.cpp" /link /OUT:"'+$destinationPath+'\VDUnlock.Capture.dll" /IMPLIB:"'+$work+'\WindowCapture.lib" D3D11.lib DXGI.lib WindowsApp.lib User32.lib')
$commands+='if errorlevel 1 exit /b 1'
if($Test){
    $commands+=('cl.exe /nologo /std:c++17 /EHsc /O2 /MT /W4 /I"'+$source+'\include" /Fo"'+$work+'\OverlayTests.obj" /Fe"'+$work+'\OverlayTests.exe" "'+$source+'\OverlayTests.cpp" /link D3D11.lib D3D12.lib DXGI.lib Shell32.lib Ole32.lib')
    $commands+='if errorlevel 1 exit /b 1'
    $commands+=('"'+$work+'\OverlayTests.exe"')
    $commands+='if errorlevel 1 exit /b 1'
}
if($TestWindowCapture){
    $commands+=('cl.exe /nologo /std:c++17 /EHsc /O2 /MT /W4 /Fo"'+$work+'\WindowCaptureTests.obj" /Fe"'+$destinationPath+'\WindowCaptureTests.exe" "'+$source+'\WindowCaptureTests.cpp" /link "'+$work+'\WindowCapture.lib" D3D11.lib DXGI.lib User32.lib Gdi32.lib')
    $commands+='if errorlevel 1 exit /b 1'
    $commands+=('"'+$destinationPath+'\WindowCaptureTests.exe"')
    $commands+='if errorlevel 1 exit /b 1'
}
$commands+='exit /b 0'
$commands=$commands | ForEach-Object {$_ -replace 'if errorlevel 1 exit /b 1','if %errorlevel% neq 0 exit /b 1'}
$batch=Join-Path $work 'build.cmd'
[IO.File]::WriteAllLines($batch,$commands,[Text.Encoding]::Default)
& $env:ComSpec /d /c $batch
if($LASTEXITCODE -ne 0){throw 'OpenXR overlay build or tests failed.'}
if($TestWindowCapture){Remove-Item -LiteralPath (Join-Path $destinationPath 'WindowCaptureTests.exe') -ErrorAction SilentlyContinue}
Copy-Item -LiteralPath (Join-Path $source 'include\LICENSE.OpenXR') -Destination $destinationPath
