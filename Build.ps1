$ErrorActionPreference="Stop"
Set-Location $PSScriptRoot
$n=Join-Path (Split-Path (Get-Command dotnet).Source) ("sdk/"+(dotnet --version))
$fix=@()
if (!(Test-Path "$n/NuGet.targets")) {$fix=@("-p:NuGetRestoreTargets=$n/runtimes/any/native/NuGet.targets","-p:RestoreTaskAssemblyFile=$n/NuGet.Build.Tasks.dll")}
dotnet restore N8.csproj @fix
if ($LASTEXITCODE) {throw 'Restore failed'}
dotnet build N8.csproj --no-restore -c Release
if ($LASTEXITCODE) {throw 'Build failed'}
