# Paleidžia PhotoTo3mf .NET 9 API (http://localhost:5230) ir React Studio UI (http://localhost:5174)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

Write-Host "Starting PhotoTo3mf .NET 9 API on http://localhost:5230 ..." -ForegroundColor Cyan
$api = Start-Process -FilePath "dotnet" -ArgumentList "run --project `"$root\src\PhotoTo3mf.Api\PhotoTo3mf.Api.csproj`"" -PassThru -NoNewWindow

try {
    Write-Host "Starting PhotoTo3mf React Web UI on http://localhost:5174 ..." -ForegroundColor Green
    Set-Location "$root\src\PhotoTo3mf.Web"
    npm run dev
}
finally {
    if ($api -and !$api.HasExited) {
        Write-Host "Stopping PhotoTo3mf API..." -ForegroundColor Yellow
        Stop-Process -Id $api.Id -Force -ErrorAction SilentlyContinue
    }
}
