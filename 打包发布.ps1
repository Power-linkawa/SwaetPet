# ============================================================
#  swaet 桌宠插件 · 打包发布
#
#  产出一个**可以直接复制粘贴进 osu!lazer 游戏根目录**的文件夹，
#  并且保证里面**不含任何本机路径 / 个人信息**。
#
#  用法：  pwsh -File 打包发布.ps1
# ============================================================

$ErrorActionPreference = 'Stop'
$script:root = $PSScriptRoot
$dllName = 'osu.Game.Rulesets.SwaetPet.dll'
$proj = Join-Path $script:root 'SwaetPet\SwaetPet.csproj'
$release = Join-Path $script:root '发布'

Write-Host '=== [1/5] 编译 Release ===' -ForegroundColor Cyan
& dotnet build $proj -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { throw '编译失败' }

$srcDll = Join-Path $script:root "SwaetPet\bin\Release\net10.0\$dllName"
if (-not (Test-Path $srcDll)) { throw "找不到编译产物：$srcDll" }
Write-Host ("  产物：{0} KB" -f [int]((Get-Item $srcDll).Length / 1KB))

# ------------------------------------------------------------
# 抹掉二进制里的本机路径
#
# 为什么必须做：Sentry 的构建目标会往程序集里写一条
#   [AssemblyMetadata("Sentry.ProjectDirectory", <本机项目路径>)]
# 它的 targets 是在项目文件**之后**导入的，用同名空目标覆盖不掉
# （MSBuild 取最后一次定义）。所以这里直接改二进制。
#
# 安全性：只做**等长**替换（UTF-8 与 UTF-16 都覆盖），
# 字符串字节数不变 → 不会破坏元数据堆里的长度前缀。
#
# ⚠️ 踩过的坑：变体列表必须**由调用方**给全。上一版在函数里引用
#    $root，函数作用域里拿不到值 → 退化成单个 "\" → 把 DLL 里
#    所有反斜杠都替换成 x（正则 "\n{3,}"、Replace("\n") 全废）。
#    所以现在：变体显式传入 + 要求含 ":\" + 用「改动字节数」兜底自检。
# ------------------------------------------------------------
Write-Host '=== [2/5] 抹掉 DLL 里的本机路径 ===' -ForegroundColor Cyan

function Remove-LocalPath {
    param([byte[]]$Bytes, [string[]]$Variants)

    $total = 0

    foreach ($variant in $Variants) {
        foreach ($enc in @([System.Text.Encoding]::UTF8, [System.Text.Encoding]::Unicode)) {
            $needle = $enc.GetBytes($variant)
            # ⚠️ 长度必须按**字节数**算。UTF-8 下一个中文占 3 字节，
            #    按字符数算会让替换串比原串短一截 → 原串尾巴残留在里面
            #    （实测：28 字节的路径只换了 20 字节，剩 5 字节垃圾）。
            $replacement = [byte[]]::new($needle.Length)
            for ($k = 0; $k -lt $replacement.Length; $k++) { $replacement[$k] = 0x78 }

            for ($i = 0; $i -le $Bytes.Length - $needle.Length; $i++) {
                $ok = $true
                for ($j = 0; $j -lt $needle.Length; $j++) {
                    if ($Bytes[$i + $j] -ne $needle[$j]) { $ok = $false; break }
                }
                if ($ok) {
                    [Array]::Copy($replacement, 0, $Bytes, $i, $replacement.Length)
                    $total++
                    $i += $needle.Length - 1
                }
            }
        }
    }

    return $total
}

$cleanDll = Join-Path $release "rulesets\$dllName"
New-Item -ItemType Directory -Force -Path (Split-Path $cleanDll) | Out-Null

# ⚠️ 每个表达式都要**单独加括号**：PowerShell 里逗号优先级高于 +，
#    写成 `@($root + '\', $x + '\', $y)` 会被解析成「字符串 + 数组」，
#    三个路径拼成一个字符串（实测踩到，替换直接全失效）。
$variants = @(
    ($script:root + '\'),
    ((Split-Path $srcDll -Parent) + '\'),
    ($srcDll)
) | Where-Object { $_ -and $_.Length -ge 6 -and $_.Contains(':\') }

if ($variants.Count -eq 0) { throw '没有生成任何要抹掉的路径，逻辑有问题' }

Write-Host '  要抹掉的路径：'
$variants | ForEach-Object { Write-Host "    - $_" }

$original = [System.IO.File]::ReadAllBytes($srcDll)
$bytes = [byte[]]::new($original.Length)
[Array]::Copy($original, $bytes, $original.Length)

$hits = Remove-LocalPath -Bytes $bytes -Variants $variants

$diff = 0
for ($i = 0; $i -lt $bytes.Length; $i++) { if ($bytes[$i] -ne $original[$i]) { $diff++ } }

Write-Host ("  替换 {0} 处，改动字节数 {1}" -f $hits, $diff)

# ★ 关键自检：等长替换只会动那几处路径，差异应该只有几十~几百字节。
#   如果差了几万字节 → 替换范围失控（上一版就栽在这里），宁可失败也别发出坏包。
if ($diff -gt 4096) { throw "改动字节数 $diff 太多，替换范围失控了" }

[System.IO.File]::WriteAllBytes($cleanDll, $bytes)

# ------------------------------------------------------------
Write-Host '=== [3/5] 生成安装说明 ===' -ForegroundColor Cyan
Copy-Item (Join-Path $script:root '发布说明模板.md') (Join-Path $release 'README.md') -Force
Write-Host '  README.md'

# ------------------------------------------------------------
Write-Host '=== [4/5] 自检：包内不许出现个人信息 ===' -ForegroundColor Cyan

function Test-Bytes {
    param([byte[]]$Bytes, [string]$Text)

    foreach ($enc in @([System.Text.Encoding]::UTF8, [System.Text.Encoding]::Unicode)) {
        $p = $enc.GetBytes($Text)
        for ($i = 0; $i -le $Bytes.Length - $p.Length; $i++) {
            $ok = $true
            for ($j = 0; $j -lt $p.Length; $j++) { if ($Bytes[$i + $j] -ne $p[$j]) { $ok = $false; break } }
            if ($ok) { return $true }
        }
    }

    return $false
}

$bad = 0
$dllBytes = [System.IO.File]::ReadAllBytes($cleanDll)

# 只查「会指向某个人的东西」；Sentry.ProjectDirectory 只是属性名，值已抹空，无害
foreach ($needle in @($script:root, 'pl桌宠', 'osu-lazer插件', 'Power-link', 'sk-ee')) {
    if (Test-Bytes -Bytes $dllBytes -Text $needle) {
        Write-Host "  x DLL 里还有：$needle" -ForegroundColor Red
        $bad++
    }
}
if ($bad -eq 0) { Write-Host '  ok DLL 不含任何本机路径 / 账号信息' }

foreach ($f in Get-ChildItem $release -Recurse -File) {
    $text = Get-Content $f.FullName -Raw -Encoding UTF8 -ErrorAction SilentlyContinue
    if (-not $text) { continue }

    foreach ($needle in @('D:\pl桌宠', 'Power-link', 'sk-ee', 'deepseek-harness')) {
        if ($text.Contains($needle)) {
            Write-Host "  x $($f.Name) 含 $needle" -ForegroundColor Red
            $bad++
        }
    }
}
if ($bad -eq 0) { Write-Host '  ok 文本文件不含个人信息' } else { throw "自检不通过（$bad 项）" }

# 再确认关键字符串没被替换坏（上一版把反斜杠全替了，正则就废了）
if (-not (Test-Bytes -Bytes $dllBytes -Text '\n{3,}')) { throw 'DLL 里的正则字符串被破坏了' }
if (-not (Test-Bytes -Bytes $dllBytes -Text 'swaet')) { throw 'DLL 里的关键字符串被破坏了' }
Write-Host '  ok 关键字符串完好（正则、插件名都在）'

# ------------------------------------------------------------
Write-Host '=== [5/5] 完成 ===' -ForegroundColor Cyan
Write-Host ''
Get-ChildItem $release -Recurse | ForEach-Object {
    $rel = $_.FullName.Substring($release.Length + 1)
    if ($_.PSIsContainer) { Write-Host "  [目录] $rel" }
    else { Write-Host ("  {0,-46} {1,6} KB" -f $rel, [int]($_.Length / 1KB)) }
}
Write-Host ''
Write-Host '把「发布」文件夹里的内容整个复制到 osu!lazer 的游戏根目录即可。' -ForegroundColor Green
Write-Host '（根目录 = 游戏里点 设置 → 一般 → 打开 osu! 文件夹 打开的那个位置）' -ForegroundColor Green
