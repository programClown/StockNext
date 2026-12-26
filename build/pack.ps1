#requires -Version 5.1
<#
.SYNOPSIS
    StockNext 的 Windows 打包脚本：一键产出可直接分发的发行目录（可选 Native AOT）与 zip。

.EXAMPLE
    .\build\pack.ps1                       # 默认 AOT 发布，产物在 dist\
    .\build\pack.ps1 -Mode jit             # 框架依赖（体积小，目标机需装 .NET 10 运行时）
    .\build\pack.ps1 -SkipZip              # 只出目录，不打 zip
    .\build\pack.ps1 -Mode aot -Output dist\StockNext-nightly
#>
[CmdletBinding()]
param(
    [ValidateSet('aot', 'jit')]
    [string]$Mode = 'aot',

    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',

    [string]$Configuration = 'Release',

    [string]$Output,

    [switch]$Portable,

    [switch]$SkipZip,

    # 用于打包的 Python 虚拟环境根目录（默认优先 仓库根\data\python，其次 %AppData%\StockNext\python）
    [string]$PythonSource = '',

    # 不把 Python 运行时打进发布目录
    [switch]$NoPythonEmbed
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$started = Get-Date
if ([string]::IsNullOrWhiteSpace($PythonSource)) {
    $candidates = @((Join-Path $root 'data\python'), (Join-Path $env:APPDATA 'StockNext\python'))
    $PythonSource = ($candidates | Where-Object { Test-Path -LiteralPath (Join-Path $_ 'Lib\site-packages') } | Select-Object -First 1)
    if ([string]::IsNullOrWhiteSpace($PythonSource)) { $PythonSource = $candidates[-1] }
}

function Step($text) {
    Write-Host ""
    Write-Host "==> $text" -ForegroundColor Cyan
}

function Fail($text) {
    Write-Host "!!  $text" -ForegroundColor Red
    exit 1
}

# ---------- 内置 Python：把 CPython embeddable + 依赖一起放进发布目录 ----------
function Add-BundledPython {
    $target = Join-Path $publishDir 'python'
    if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }

    $sitePackages = Join-Path $PythonSource 'Lib\site-packages'
    if (-not (Test-Path -LiteralPath $sitePackages)) {
        Write-Host '!!  没找到 Python 依赖目录，跳过内置 Python。' -ForegroundColor Yellow
        Write-Host "   先运行一次：StockNext.exe --setup-python（或 -PythonSource 指向含 Lib\site-packages 的目录）" -ForegroundColor DarkGray
        return $false
    }

    $version = $null
    $cfg = Join-Path $PythonSource 'pyvenv.cfg'
    if (Test-Path -LiteralPath $cfg) {
        $line = Get-Content -LiteralPath $cfg | Where-Object { $_ -match '^version\s*=\s*(.+)$' } | Select-Object -First 1
        if ($line -and $line -match '^version\s*=\s*(.+)$') { $version = $Matches[1].Trim() }
    }
    if (-not $version) {
        $version = (& python -c "import sys; print(f'{sys.version_info.major}.{sys.version_info.minor}.{sys.version_info.micro}')").Trim()
    }
    $version = $version.Trim()

    $parts = $version.Split('.')
    $tag = "$($parts[0])$($parts[1])"

    $cache = Join-Path $root 'build/cache'
    New-Item -ItemType Directory -Path $cache -Force | Out-Null
    $zip = Join-Path $cache "python-$version-embed-amd64.zip"
    if (-not (Test-Path -LiteralPath $zip)) {
        $url = "https://www.python.org/ftp/python/$version/python-$version-embed-amd64.zip"
        Write-Host "   下载 CPython $version embeddable：$url" -ForegroundColor DarkGray
        try {
            Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing -TimeoutSec 300
        }
        catch {
            Write-Host "!!  下载内置 Python 失败：$($_.Exception.Message)" -ForegroundColor Yellow
            return $false
        }
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::ExtractToDirectory($zip, $target)
    $targetSite = Join-Path $target 'Lib\site-packages'
    New-Item -ItemType Directory -Path $targetSite -Force | Out-Null

    Write-Host "   复制依赖（$version）：$sitePackages" -ForegroundColor DarkGray
    & robocopy $sitePackages $targetSite /E /XD __pycache__ /NFL /NDL /NJH /NJS /NP /R:1 /W:1 | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy 复制 Python 依赖失败（exit $LASTEXITCODE）。" }

    # embeddable 默认不带 site-packages；用 ._pth 打开，并启用 import site
    $pth = Join-Path $target "python$tag._pth"
    $lines = @("python$tag.zip", '.', 'Lib\site-packages', 'import site')
    [IO.File]::WriteAllLines($pth, $lines, (New-Object Text.UTF8Encoding $false))

    # 去掉字节码缓存，缩小体积（注意：PowerShell 5.1 的 -Include 在 LiteralPath 下不可靠，改用 Where-Object）
    Get-ChildItem -LiteralPath $target -Recurse -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -eq '__pycache__' } |
        Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    Get-ChildItem -LiteralPath $target -Recurse -File -ErrorAction SilentlyContinue |
        Where-Object { $_.Extension -in '.pyc', '.pyo' } |
        Remove-Item -Force -ErrorAction SilentlyContinue

    $fileItems = @(Get-ChildItem -LiteralPath $target -Recurse -File -ErrorAction SilentlyContinue)
    $size = if ($fileItems.Count -gt 0) {
        [Math]::Round((($fileItems | Measure-Object Length -Sum).Sum) / 1MB, 1)
    } else { 0 }
    Write-Host "   内置 Python：$target（$size MB，免安装）" -ForegroundColor Green
    return $true
}



# ---------- 原生工具链：AOT 需要 MSVC 链接器与 Windows SDK ----------
function Enable-NativeToolchain {
    $studioRoots = @(
        'C:\Program Files\Microsoft Visual Studio',
        'C:\Program Files (x86)\Microsoft Visual Studio',
        'D:\Program Files\Microsoft Visual Studio',
        'D:\Program Files (x86)\Microsoft Visual Studio'
    )

    $msvc = $null
    foreach ($rootDir in $studioRoots) {
        if (-not (Test-Path -LiteralPath $rootDir)) { continue }
        $tools = Get-ChildItem -LiteralPath $rootDir -Directory -Recurse -Depth 4 -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -eq 'MSVC' -and $_.Parent -and $_.Parent.Name -eq 'Tools' }
        $candidates = $tools | ForEach-Object { Get-ChildItem -LiteralPath $_.FullName -Directory -ErrorAction SilentlyContinue }
        if ($candidates) {
            $msvc = $candidates |
                Sort-Object -Property @{ Expression = { Test-Path -LiteralPath (Join-Path $_.FullName 'lib\x64\libcmt.lib') }; Descending = $true }, @{ Expression = { $_.Name }; Descending = $true } |
                Select-Object -First 1
            break
        }
    }
    if (-not $msvc) { return $false }

    $bin = Join-Path $msvc.FullName 'bin\Hostx64\x64'
    if (-not (Test-Path -LiteralPath (Join-Path $bin 'link.exe'))) { return $false }

    $libDirs = @()
    foreach ($sub in @('lib\x64', 'lib\onecore\x64')) {
        $candidate = Join-Path $msvc.FullName $sub
        if (Test-Path -LiteralPath (Join-Path $candidate 'libcmt.lib')) { $libDirs += $candidate }
    }
    if ($libDirs.Count -eq 0) { return $false }

    $sdkLib = $null
    foreach ($sdkRoot in @('C:\Program Files (x86)\Windows Kits\10\Lib', 'D:\Windows Kits\10\Lib', 'C:\Program Files\Windows Kits\10\Lib', 'D:\Program Files (x86)\Windows Kits\10\Lib')) {
        if (-not (Test-Path -LiteralPath $sdkRoot)) { continue }
        $ver = Get-ChildItem -LiteralPath $sdkRoot -Directory -ErrorAction SilentlyContinue |
            Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'um\x64\kernel32.lib') } |
            Sort-Object -Property Name -Descending | Select-Object -First 1
        if ($ver) { $sdkLib = $ver.FullName; break }
    }
    if (-not $sdkLib) { return $false }

    $sdkVer = Split-Path -Leaf $sdkLib
    $sdkRootPath = Split-Path -Parent (Split-Path -Parent $sdkLib)
    $sdkInclude = Join-Path $sdkRootPath "Include\$sdkVer"

    $env:PATH = "$bin;$env:PATH"
    $lib = (@($libDirs) + @("$sdkLib\ucrt\x64", "$sdkLib\um\x64")) -join ';'
    $oldLib = $env:LIB
    $env:LIB = if ($oldLib) { "$lib;$oldLib" } else { $lib }
    $env:INCLUDE = (@(
            (Join-Path $msvc.FullName 'include'),
            (Join-Path $sdkInclude 'ucrt'),
            (Join-Path $sdkInclude 'um'),
            (Join-Path $sdkInclude 'shared')
        ) | Where-Object { Test-Path -LiteralPath $_ }) -join ';'

    Write-Host "   MSVC $($msvc.Name) · SDK $sdkVer" -ForegroundColor DarkGray
    return $true
}

# ---------- 版本号以 Directory.Build.props 为唯一来源 ----------
try {
    [xml]$props = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw -Encoding UTF8
    $node = $props.SelectSingleNode('/Project/PropertyGroup[Version]/Version')
    if (-not $node) { throw 'Directory.Build.props 里没有 Version' }
    $version = $node.InnerText.Trim()
}
catch {
    Fail "读取版本号失败：$($_.Exception.Message)"
}

$name = "StockNext-$version-$Runtime-$Mode"
if ($Portable) { $name = "$name-portable" }
$outputRoot = if ($Output) { $Output } else { Join-Path $root 'dist' }
$publishDir = if ([IO.Path]::IsPathRooted($outputRoot)) { Join-Path $outputRoot $name } else { Join-Path $root (Join-Path $outputRoot $name) }

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { Fail '找不到 dotnet，请先安装 .NET 10 SDK。' }

Write-Host "StockNext $version · $Runtime · $Mode$(if ($Portable) { ' · portable' })" -ForegroundColor Green
Write-Host "输出目录：$publishDir"

# ---------- 先关掉正在跑的程序，否则 exe / dll 会被占用 ----------
Get-Process -Name 'StockNext' -ErrorAction SilentlyContinue | ForEach-Object {
    Step "关闭运行中的 StockNext (PID $($_.Id))"
    Stop-Process -Id $_.Id -Force
    Start-Sleep -Milliseconds 500
}

$oldDistData = Join-Path $publishDir 'data'
$legacyConfig = @{}
foreach ($cfgName in 'config.json', 'tushare.json') {
    $oldCfg = Join-Path $oldDistData $cfgName
    if (Test-Path -LiteralPath $oldCfg) {
        $legacyConfig[$cfgName] = Get-Content -LiteralPath $oldCfg -Raw -Encoding UTF8
    }
}

Step '清理上一次的产物'
if (Test-Path -LiteralPath $publishDir) { Remove-Item -LiteralPath $publishDir -Recurse -Force }
New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

# ---------- 发布 ----------
if ($Mode -eq 'aot') {
    Step '检查原生编译工具链'
    if (-not (Enable-NativeToolchain)) {
        Fail '没找到 MSVC 链接器或 Windows SDK。请在 Visual Studio 安装器里勾选「使用 C++ 的桌面开发」。'
    }
}

Step "dotnet publish（$Mode）"
$publishArgs = @(
    'publish', (Join-Path $root 'src/StockNext/StockNext.csproj'),
    '-c', $Configuration,
    '-r', $Runtime,
    '--self-contained',
    '-o', $publishDir,
    '-p:DebugType=none',
    '-p:PublishSingleFile=false'
)
if ($Mode -eq 'aot') {
    # 用 BuildAot 而不是直接 -p:PublishAot=true，避免全局属性传给所有引用项目。
    $publishArgs += '-p:BuildAot=true'
    $publishArgs += '-p:IlcUseEnvironmentalTools=true'
}
else {
    $publishArgs += '-p:PublishAot=false'
}

$restoreArgs = @('restore', (Join-Path $root 'src/StockNext/StockNext.csproj'), '-r', $Runtime)
if ($Mode -eq 'aot') { $restoreArgs += '-p:BuildAot=true' }

& $dotnet @restoreArgs
if ($LASTEXITCODE -ne 0) { Fail "dotnet restore 失败（exit $LASTEXITCODE）。" }

& $dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { Fail "dotnet publish 失败（exit $LASTEXITCODE）。AOT 需要 Visual Studio 的 C++ 桌面工具链（MSVC 链接器 + Windows SDK）。" }

# ---------- 整理产物 ----------
Step '整理产物'
$exe = Join-Path $publishDir 'StockNext.exe'
if (-not (Test-Path -LiteralPath $exe)) { Fail '没有生成 StockNext.exe。' }

Get-ChildItem -LiteralPath $publishDir -Filter '*.pdb' -File -Recurse | Remove-Item -Force

if (-not $NoPythonEmbed) {
    Step '打包内置 Python'
    [void](Add-BundledPython)
}

foreach ($doc in 'README.md', 'LICENSE') {
    $src = Join-Path $root $doc
    if (Test-Path -LiteralPath $src) { Copy-Item -LiteralPath $src -Destination $publishDir -Force }
}

# 便携标记：exe 旁边有这个文件，数据就落到 exe\data，整个目录拷走即可迁移
if ($Portable) {
    $marker = Join-Path $publishDir 'portable.txt'
    $lines = @(
        'StockNext 便携版',
        '',
        '数据（config.json / stocknext.db / reports / filings）默认就保存在本目录的 data\ 下（便携版同样如此）。',
        '把这个文件夹整体拷到别处（或 U 盘）就能继续用，策略与报告跟着走。',
        '删掉本文件后，发布版仍使用本目录 data\；仅在程序目录不可写时才回退 %AppData%\StockNext。'
    )
    [IO.File]::WriteAllText($marker, ($lines -join "`r`n"), (New-Object Text.UTF8Encoding $false))
    Write-Host '便携模式：portable.txt + data\' -ForegroundColor Green
}

# ---------- 数据目录：把本机配置 / Tushare Token 带入发布目录的 data\（每次重打包都保留）
Step '初始化发布目录 data（带入本地配置与 Tushare Token）'
$distData = Join-Path $publishDir 'data'
New-Item -ItemType Directory -Path $distData -Force | Out-Null
$sourceData = Join-Path $root 'data'
foreach ($cfgName in 'config.json', 'tushare.json') {
    $rootCfg = Join-Path $sourceData $cfgName
    $distCfg = Join-Path $distData $cfgName
    if (Test-Path -LiteralPath $rootCfg) {
        Copy-Item -LiteralPath $rootCfg -Destination $distCfg -Force
        Write-Host "已带入本地配置：data\$cfgName（来自仓库 data\）"
    }
    elseif ($legacyConfig.ContainsKey($cfgName)) {
        [IO.File]::WriteAllText($distCfg, [string]$legacyConfig[$cfgName], (New-Object Text.UTF8Encoding $false))
        Write-Host "已保留本地配置：data\$cfgName（来自上一次发布目录）"
    }
}
Write-Host '注意：dist 的 data\ 含本地 Tushare Token，分发给别人前请删除其中的 config.json / tushare.json。' -ForegroundColor Yellow


# ---------- 体积与文件数 ----------
$files = Get-ChildItem -LiteralPath $publishDir -File -Recurse
$bytes = ($files | Measure-Object Length -Sum).Sum
$mb = [Math]::Round($bytes / 1MB, 1)
Write-Host ("产物：{0} 个文件，{1} MB" -f $files.Count, $mb)

# ---------- 压缩 ----------
if (-not $SkipZip) {
    Step '打包 zip'
    $zip = Join-Path (Split-Path -Parent $publishDir) "$name.zip"
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
    Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zip -CompressionLevel Optimal
    $zipMb = [Math]::Round((Get-Item -LiteralPath $zip).Length / 1MB, 1)
    Write-Host "zip：$zip（$zipMb MB）" -ForegroundColor Green
}

$elapsed = [Math]::Round(((Get-Date) - $started).TotalSeconds, 1)
Write-Host ""
Write-Host "完成，用时 $elapsed 秒。" -ForegroundColor Green
Write-Host "运行：$exe"
