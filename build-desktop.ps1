# Sukompiliuoja React UI ir supakuoja paruoštą Windows Desktop programą į publish\PhotoTo3mf.exe
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

Write-Host "1/2 Building React + Three.js production bundle..." -ForegroundColor Cyan
Push-Location "$root\src\PhotoTo3mf.Web"
try {
    npm run build
    if ($LASTEXITCODE -ne 0) { throw "npm run build failed with exit code $LASTEXITCODE" }
}
finally {
    Pop-Location
}

Write-Host "2/2 Publishing PhotoTo3mf Windows Desktop (.NET 9 WPF + WebView2)..." -ForegroundColor Green
if (Test-Path "$root\publish") { Remove-Item -Recurse -Force "$root\publish" }
dotnet publish "$root\src\PhotoTo3mf.Desktop\PhotoTo3mf.Desktop.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o "$root\publish"
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

# Strip optional XML docs and huge native PDBs to keep publish folder ultra-light (~16 MB)
Get-ChildItem "$root\publish" -Include *.pdb,*.xml -Recurse -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue

Write-Host ""
Write-Host "Done! Launch: $root\publish\PhotoTo3mf.exe" -ForegroundColor Yellow
