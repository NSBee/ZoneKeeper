# Builds ZoneKeeper with the C# compiler that ships with Windows. Usage: .\build.ps1 [-Release]
param([switch]$Release)   # Release: also makes the zip file for GitHub. A release has ZoneKeeper.exe, ZoneKeeper.zip and install.ps1
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$refs = '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Web.Extensions.dll', '/r:System.Core.dll', '/r:System.Xml.dll', '/r:System.Xml.Linq.dll', '/r:Microsoft.CSharp.dll', '/r:System.Runtime.dll', '/r:System.Runtime.InteropServices.WindowsRuntime.dll', "/r:$env:WINDIR\System32\WinMetadata\Windows.ApplicationModel.winmd", "/r:$env:WINDIR\System32\WinMetadata\Windows.Foundation.winmd", '/win32icon:src\app.ico'
New-Item -ItemType Directory -Force bin | Out-Null
$lib = Get-ChildItem src\*.cs | Where-Object Name -ne 'Program.cs' | ForEach-Object FullName
if (Test-Path src\Program.cs) {
    & $csc /nologo /warn:4 /optimize+ /target:winexe /out:bin\ZoneKeeper.exe /win32manifest:src\app.manifest $refs $lib src\Program.cs
    if ($LASTEXITCODE) { exit 1 }
}
if ($Release) { Copy-Item LICENSE bin\LICENSE.txt; Compress-Archive bin\ZoneKeeper.exe, bin\LICENSE.txt bin\ZoneKeeper.zip -Force }
