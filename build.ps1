param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'))

$ErrorActionPreference = 'Stop'
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
Set-Location -LiteralPath $PSScriptRoot
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$sdk = Get-ChildItem 'C:\Program Files\dotnet\sdk' -Directory | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$visualStudio = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$visualStudio) {
    $visualStudio = Get-ChildItem "$env:ProgramFiles\Microsoft Visual Studio\*\*" -Directory |
        Where-Object { Test-Path (Join-Path $_.FullName 'VC\Auxiliary\Build\vcvars64.bat') } |
        Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (!$visualStudio -or !$sdk) { throw 'Install Visual Studio C++ Build Tools and the .NET SDK to rebuild.' }
$toolset = Get-ChildItem (Join-Path $visualStudio 'VC\Tools\MSVC') -Directory |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$compiler = Join-Path $toolset.FullName 'bin\Hostx64\x64\cl.exe'
New-Item -ItemType Directory -Force 'obj' | Out-Null
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$decoder = Join-Path $OutputDirectory 'PdxDds.dll'
& $compiler /nologo /O2 /GS- /Zl /LD /Foobj/dds.obj "/Fe$decoder" dds.c /link /NOENTRY /NODEFAULTLIB /IMPLIB:obj/PdxDds.lib
if ($LASTEXITCODE -ne 0) { throw 'DDS build failed' }
$references = @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Web.Extensions.dll', 'System.Windows.Forms.dll', 'System.Numerics.dll', 'System.Drawing.dll',
    'WPF\WindowsBase.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll', 'System.Xaml.dll', 'System.Xml.dll')
$refs = $references | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$uiHash = (Get-FileHash -LiteralPath 'Main.xaml' -Algorithm SHA256).Hash
$decoderHash = (Get-FileHash -LiteralPath $decoder -Algorithm SHA256).Hash
Set-Content -LiteralPath 'obj\ReleaseHashes.cs' -Encoding ascii -Value @"
namespace CK3Browser {
    internal static class ReleaseHashes {
        internal const string Interface = "$uiHash";
        internal const string Decoder = "$decoderHash";
    }
}
"@
$sources = @(Get-ChildItem -Filter '*.cs' | ForEach-Object FullName) + 'obj\ReleaseHashes.cs'
$exe = Join-Path $OutputDirectory 'CK3MB.exe'
dotnet (Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll') /nologo /optimize+ /langversion:latest /target:winexe /platform:x64 "/out:$exe" /win32icon:AppIcon.ico @refs @sources
if ($LASTEXITCODE -ne 0) { throw 'Application build failed' }
Copy-Item -LiteralPath 'Main.xaml','AppIcon.ico','LICENSE','bcdec.h' -Destination $OutputDirectory
