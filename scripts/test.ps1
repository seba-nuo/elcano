param([switch]$Integration, [switch]$FolderProtocol, [switch]$PreviewProtocol, [switch]$SlowPreview, [switch]$Ui, [switch]$NoBuild)
. "$PSScriptRoot/common.ps1"
Push-Location $projectRoot
try {
    if (([int]$Integration.IsPresent + [int]$FolderProtocol.IsPresent + [int]$PreviewProtocol.IsPresent + [int]$Ui.IsPresent) -gt 1) { throw 'Elige un solo modo: -Integration, -FolderProtocol, -PreviewProtocol o -Ui.' }
    if ($SlowPreview -and -not $PreviewProtocol) { throw '-SlowPreview requiere -PreviewProtocol.' }
    $testDirectory = Join-Path $projectRoot ('.local\test-runs\' + [Guid]::NewGuid().ToString('N'))
    $testMode = '--local'
    if ($Integration) {
        if (-not $env:ELCANO_TEST_ACCESS_KEY -or -not $env:ELCANO_TEST_SECRET_KEY) {
            throw 'Define ELCANO_TEST_ACCESS_KEY y ELCANO_TEST_SECRET_KEY para tus dos servidores locales.'
        }
        $testMode = '--integration'
    }
    if ($FolderProtocol) { $testMode = '--folder-protocol' }
    if ($PreviewProtocol) { $testMode = if ($SlowPreview) { '--preview-protocol-slow' } else { '--preview-protocol' } }
    $testProject = 'Elcano.Smoke'
    if ($Ui) { $testProject = 'Elcano.UiTests'; $testDirectory = Join-Path $projectRoot 'TestResults\UI' }
    if (-not $NoBuild) { Invoke-Dotnet build "tests/$testProject" -c Release --nologo }
    $assemblyPath = Join-Path $projectRoot "tests/$testProject/bin/Release/net10.0-windows/win-x64/$testProject.dll"
    if ($Ui) { Invoke-Dotnet $assemblyPath $testDirectory }
    else { Invoke-Dotnet $assemblyPath $testMode $testDirectory }
} finally { Pop-Location }
