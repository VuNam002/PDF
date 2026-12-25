# Xuất bản rồi đóng gói thành artifacts\installer\PDF-Tricc-<phiên bản>.msi
# Cần một lần: dotnet tool install --global wix --version 5.0.2; wix extension add -g WixToolset.UI.wixext/5.0.2
param(
    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$app = Join-Path $root 'artifacts\publish\win-x64'
$folder = Join-Path $root 'artifacts\installer'

if (-not $SkipPublish) {
    & (Join-Path $PSScriptRoot 'publish.ps1')
}

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props') -Raw
$version = "$($props.Project.PropertyGroup.Version)".Trim()
$msi = Join-Path $folder "PDF-Tricc-$version.msi"

wix build (Join-Path $root 'installer\PdfTricc.wxs') -loc (Join-Path $root 'installer\vi-VN.wxl') `
    -culture vi-VN -culture en-US -arch x64 -ext WixToolset.UI.wixext -d "Version=$version" `
    -bindpath "art=$(Join-Path $root 'installer')" -bindpath "app=$app" -bindpath "licenses=$(Join-Path $root 'licenses')" `
    -bindpath "icon=$(Join-Path $root 'src\Presentation\UI\App\PdfTricc\Resources\AppIcon')" `
    -pdbtype none -o $msi
if ($LASTEXITCODE -ne 0) {
    throw "wix build failed ($LASTEXITCODE)"
}

Write-Host "Installer: $msi"
