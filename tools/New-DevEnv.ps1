<#
.SYNOPSIS
開発用の .env を、.env.example から作る。パスワードはランダムな値にする。

.DESCRIPTION
リポジトリのルートの .env.example を写して .env を作る。値が空で、名前が _PASSWORD で終わる項目には、
ランダムな値（48 桁の 16 進数）を入れる。それ以外の空の項目は、空のまま残して知らせる。

作った値は画面に出さない。パスワードは秘密の情報として扱うため（AGENTS.md を見る）。
.env がすでにあれば、上書きせずに止まる。PostgreSQL のパスワードは最初に起動したときにデータベースに
保存されるので、.env だけを作り直しても、データベースのパスワードは変わらないため。

.EXAMPLE
powershell -ExecutionPolicy Bypass -File tools\New-DevEnv.ps1
#>

$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$example = Join-Path $root '.env.example'
$envFile = Join-Path $root '.env'

if (Test-Path -LiteralPath $envFile) {
    Write-Host '.env はすでにあります。上書きしません。'
    Write-Host '作り直すときは、.env を消し、データベースのデータも消してから（docker compose down -v）実行してください。'
    exit 1
}

function New-RandomHex([int]$bytes) {
    $buffer = New-Object byte[] $bytes
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($buffer) } finally { $rng.Dispose() }
    -join ($buffer | ForEach-Object { $_.ToString('x2') })
}

$generated = @()
$empty = @()
$lines = foreach ($line in [System.IO.File]::ReadAllLines($example)) {
    if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_]*)=\s*$') {
        $name = $Matches[1]
        if ($name -like '*_PASSWORD') {
            $generated += $name
            "$name=$(New-RandomHex 24)"
            continue
        }
        $empty += $name
    }
    $line
}

# compose と Frost.Web.Bff が読むので、BOM なしの UTF-8、改行は LF で書く
$utf8 = New-Object System.Text.UTF8Encoding $false
[System.IO.File]::WriteAllText($envFile, (($lines -join "`n") + "`n"), $utf8)

Write-Host ".env を作りました: $envFile"
foreach ($name in $generated) { Write-Host "  $name : ランダムな値を入れました（画面には出しません）" }
foreach ($name in $empty) { Write-Warning "$name は空のままです。必要なら .env に書いてください。" }
