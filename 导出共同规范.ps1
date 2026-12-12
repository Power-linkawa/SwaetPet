# ============================================================
#  导出「所有人共用的说话规范」
#
#  在游戏里跟她把说话方式讲清楚（「以后说话短一点」「以后别用比喻」
#  「以后叫我姐姐」…），这些话会存进 config.json 的 Rules；
#  这个脚本把其中**style 类**的条目挑出来，写进 SwaetPet/Defaults/voice.md，
#  下次编译就会编进 DLL，随发布包发给所有人。
#
#  用法：  .\导出共同规范.ps1
# ============================================================

param(
    [string]$ConfigPath = 'F:\osu-lazer\swaet\config.json',
    [string]$OutFile = (Join-Path $PSScriptRoot 'SwaetPet\Defaults\voice.md')
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $ConfigPath)) {
    throw "找不到 config.json：$ConfigPath（游戏设置里填过 Key、跟她说过话才会生成）"
}

$cfg = Get-Content -LiteralPath $ConfigPath -Raw -Encoding UTF8 | ConvertFrom-Json

# 只挑「怎么说」：语气 / 长短 / 称呼 / 口癖 / 别用哪类说法
$styleWords = @(
    '说话', '语气', '句子', '字数', '称呼', '口癖', '叫我', '别叫',
    '简短', '短一点', '长一点', '比喻', '成语', '括号', '网络词', '术语'
)

# 这些是个人记忆 / 私事，绝不写进发布包
$personalWords = @('记住', '我喜欢', '我不吃', '我住', '我的名字', '我对象', '我女朋友', '我男朋友', '我家')

$lines = New-Object System.Collections.Generic.List[string]
$skipped = 0

foreach ($r in @($cfg.Rules)) {
    if ($null -eq $r -or -not $r.Active) { continue }
    if ($r.Kind -ne 'behavior') { continue }

    $text = [string]$r.Text
    if ([string]::IsNullOrWhiteSpace($text)) { continue }

    if ($personalWords | Where-Object { $text.Contains($_) }) { $skipped++; continue }
    if (-not ($styleWords | Where-Object { $text.Contains($_) })) { $skipped++; continue }

    # 去掉「以后 / 今后」这类时间词，读起来像一条规范
    $clean = $text -replace '^(以后|今后|从现在开始|从现在起)[，,]?\s*', ''
    $lines.Add("- $clean")
}

$header = @(
    '# 所有人共用的「说话规范」',
    '#',
    '# 由 导出共同规范.ps1 从本机 config.json 的规矩里挑出「说话方式」类条目生成；',
    '# 编进 DLL，随发布包给所有人。个人记忆 / 喜好不会写进来。',
    '#',
    '# 写法：每条一行，"- " 开头；"#" 开头的行会被忽略。',
    ''
) -join "`n"

$body = if ($lines.Count -gt 0) { $lines -join "`n" } else { '' }
[IO.File]::WriteAllText($OutFile, $header + "`n" + $body + "`n", (New-Object System.Text.UTF8Encoding($false)))

Write-Host ("导出 {0} 条（跳过 {1} 条）→ {2}" -f $lines.Count, $skipped, $OutFile)

foreach ($line in $lines) {
    Write-Host "  $line"
}

if ($lines.Count -eq 0) {
    Write-Host '（没挑到 style 类规矩：先在游戏里说「以后说话短一点」「以后别用比喻」这种）'
}
