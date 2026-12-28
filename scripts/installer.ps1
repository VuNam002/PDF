# Xuất bản rồi đóng gói thành artifacts\installer\PDF-<phiên bản>.exe và file nén PDF-<phiên bản>.zip để gửi cho người dùng
# Cần một lần: dotnet tool install --global wix --version 5.0.2; wix extension add -g WixToolset.UI.wixext/5.0.2 WixToolset.Bal.wixext/5.0.2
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
$msi = Join-Path $folder "PDF-$version.msi"

wix build (Join-Path $root 'installer\PdfTricc.wxs') -loc (Join-Path $root 'installer\vi-VN.wxl') `
    -culture vi-VN -culture en-US -arch x64 -ext WixToolset.UI.wixext -d "Version=$version" `
    -bindpath "art=$(Join-Path $root 'installer')" -bindpath "app=$app" -bindpath "licenses=$(Join-Path $root 'licenses')" `
    -bindpath "icon=$(Join-Path $root 'src\Presentation\UI\App\PdfTricc\Resources\AppIcon')" `
    -pdbtype none -o $msi
if ($LASTEXITCODE -ne 0) {
    throw "wix build failed ($LASTEXITCODE)"
}

# Bọc .msi thành .exe. Gọi phần mở rộng bằng đường dẫn vì WiX 5.0.2 đổi tên file của nó nên không tìm ra theo tên.
$exe = Join-Path $folder "PDF-$version.exe"
$bal = Join-Path $env:USERPROFILE '.wix\extensions\WixToolset.Bal.wixext\5.0.2\wixext5\WixToolset.BootstrapperApplications.wixext.dll'
wix build (Join-Path $root 'installer\CaiDat.wxs') -arch x64 -ext $bal -d "Version=$version" -d "Msi=$msi" `
    -bindpath "icon=$(Join-Path $root 'src\Presentation\UI\App\PdfTricc\Resources\AppIcon')" -pdbtype none -o $exe
if ($LASTEXITCODE -ne 0) {
    throw "wix bundle failed ($LASTEXITCODE)"
}

# File gửi đi: bộ cài kèm hướng dẫn. Tên file không dấu để máy nào giải nén cũng đọc được.
$send = Join-Path $folder 'gui-di'
$zip = Join-Path $folder "PDF-$version.zip"
New-Item -ItemType Directory -Force $send | Out-Null
Copy-Item $exe (Join-Path $send 'Cai dat PDF.exe') -Force
Copy-Item (Join-Path $root 'installer\Huong dan cai dat.txt') $send -Force
Compress-Archive -Path (Join-Path $send '*') -DestinationPath $zip -Force
Remove-Item $send -Recurse -Force

Write-Host "Installer: $exe"
Write-Host "Zip: $zip"
