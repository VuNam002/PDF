param(
    [string]$Runtime = 'win-x64',
    [string]$Output
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\Presentation\UI\App\PdfTricc\PdfTricc.csproj'

if (-not $Output) {
    $Output = Join-Path $root "artifacts\publish\$Runtime"

    # Xoá bản cũ để file đã bỏ không lọt vào bộ cài. Chỉ xoá thư mục mặc định, không đụng thư mục người chạy tự chỉ định.
    if (Test-Path $Output) {
        Remove-Item $Output -Recurse -Force
    }
}

dotnet publish $project -c Release -r $Runtime --self-contained true -o $Output
if ($LASTEXITCODE -ne 0) {
    throw "Publish failed ($LASTEXITCODE)"
}

Write-Host "Published to $Output"
