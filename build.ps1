param([switch]$SkipTests, [switch]$SmokeTests)
$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$env:DOTNET_CLI_HOME = Join-Path $projectRoot '.tools/cli-home'
$env:NUGET_PACKAGES = Join-Path $projectRoot '.tools/packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:TEMP = Join-Path $projectRoot '.tools/temp'
$env:TMP = $env:TEMP
New-Item -ItemType Directory -Force -Path $env:DOTNET_CLI_HOME,$env:NUGET_PACKAGES,$env:TEMP | Out-Null
$dotnet = Join-Path $projectRoot '.tools/dotnet/dotnet.exe'
if (!(Test-Path -LiteralPath $dotnet)) {
    $installer = Join-Path $projectRoot '.tools/dotnet-install.ps1'
    Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile $installer
    & $installer -Version '10.0.401' -InstallDir (Join-Path $projectRoot '.tools/dotnet') -NoPath
}
$env:DOTNET_ROOT = Split-Path $dotnet
& $dotnet build "$projectRoot/src/MarkdownViewer.csproj" -c Release
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
if (!$SkipTests) {
    & $dotnet run --project "$projectRoot/tests/MarkdownViewer.Tests.csproj" -c Release -- "$projectRoot/artifacts"
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}
& $dotnet publish "$projectRoot/src/MarkdownViewer.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=false -p:DebugType=None -o "$projectRoot/dist"
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
Copy-Item "$projectRoot/samples" "$projectRoot/dist" -Recurse -Force
Copy-Item "$projectRoot/README.md","$projectRoot/THIRD-PARTY-NOTICES.txt" "$projectRoot/dist" -Force
Copy-Item "$projectRoot/licenses" "$projectRoot/dist" -Recurse -Force
if ($SmokeTests) {
    $samplePath = (Get-ChildItem -LiteralPath "$projectRoot/dist/samples" -Filter '*.md' -File | Select-Object -First 1).FullName
    & $dotnet run --project "$projectRoot/tests/MarkdownViewer.Tests.csproj" -c Release -- --smoke "$projectRoot/dist/MarkdownViewer.exe" $samplePath "$projectRoot/artifacts"
    if ($LASTEXITCODE -ne 0) { throw 'Packaged UI smoke tests failed.' }
}
Write-Host "Ready: $projectRoot/dist/MarkdownViewer.exe"
