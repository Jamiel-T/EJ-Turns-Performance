$ErrorActionPreference = 'Stop'

$installDir = if ($env:DOTNET_INSTALL_DIR) {
    $env:DOTNET_INSTALL_DIR
} else {
    Join-Path $HOME '.dotnet'
}
$installerPath = Join-Path ([System.IO.Path]::GetTempPath()) "dotnet-install-$([guid]::NewGuid()).ps1"

try {
    [Net.ServicePointManager]::SecurityProtocol = (
        [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    )
    Invoke-WebRequest -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installerPath
    & $installerPath -Channel '10.0' -InstallDir $installDir -NoPath

    $dotnetPath = Join-Path $installDir 'dotnet.exe'
    if (-not (Test-Path -LiteralPath $dotnetPath)) {
        throw "The .NET SDK installer did not create '$dotnetPath'."
    }

    $sdk = & $dotnetPath --list-sdks | Where-Object { $_ -match '^10\.0\.' } | Select-Object -First 1
    if (-not $sdk) {
        throw 'The .NET 10 SDK was not found after installation.'
    }

    Write-Output "Installed $sdk"
    Write-Output "Add '$installDir' to PATH to use dotnet from a new terminal."
} finally {
    if (Test-Path -LiteralPath $installerPath) {
        Remove-Item -LiteralPath $installerPath -Force
    }
}
