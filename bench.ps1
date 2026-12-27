# A/B-замеры производительности SysWidget.
#
#   powershell -ExecutionPolicy Bypass -File bench.ps1                 — снять текущие замеры
#   powershell -ExecutionPolicy Bypass -File bench.ps1 -SaveBaseline   — сохранить как эталон A
#   powershell -ExecutionPolicy Bypass -File bench.ps1 -Compare        — сравнить с сохранённым эталоном
#   powershell -ExecutionPolicy Bypass -File bench.ps1 -Exe путь.exe   — замерить другую сборку
#
# Замеры делает ключ --perf-test: среднее время снимка процессов (FastProcSampler),
# сборки JSON веб-панели, описания правила автопилота и проверки JSON; рабочий набор
# процесса. Временные файлы — в bench-work рядом со скриптом.

param([string]$Exe, [switch]$SaveBaseline, [switch]$Compare)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $Exe) { $Exe = Join-Path $root 'SysWidget.exe' }
if (-not (Test-Path $Exe)) { throw "Не найден файл: $Exe" }

$work = Join-Path $root 'bench-work'
if (-not (Test-Path $work)) { New-Item -ItemType Directory -Path $work | Out-Null }
$out = Join-Path $work 'bench-out.txt'
$base = Join-Path $work 'bench-baseline.txt'
if (Test-Path $out) { Remove-Item $out -Force }

$p = Start-Process -FilePath $Exe -ArgumentList @('--perf-test', $out) -Wait -PassThru
if (-not (Test-Path $out)) { throw "Нет отчёта --perf-test (код выхода $($p.ExitCode))" }
$lines = Get-Content -Path $out -Encoding UTF8
$now = @{}
Write-Host "Замеры ($Exe):"
foreach ($l in $lines) {
    if ($l -match '^([a-z_]+)=(.+)$') {
        $k = $Matches[1]; $v = $Matches[2]
        $now[$k] = $v
        Write-Host ("  {0,-22} {1}" -f $k, $v)
    }
}

if ($SaveBaseline) {
    Copy-Item -Path $out -Destination $base -Force
    Write-Host "Эталон сохранён: $base"
}
elseif ($Compare) {
    if (-not (Test-Path $base)) { throw "Эталона нет — сначала запустите с -SaveBaseline" }
    $old = @{}
    foreach ($l in (Get-Content -Path $base -Encoding UTF8)) {
        if ($l -match '^([a-z_]+)=(.+)$') { $old[$Matches[1]] = $Matches[2] }
    }
    Write-Host "Сравнение с эталоном (Δ = сейчас − эталон):"
    foreach ($k in $now.Keys) {
        if (-not $old.ContainsKey($k)) { continue }
        $a = 0.0; $b = 0.0
        if ([double]::TryParse(($old[$k] -replace ',', '.'), [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$a) -and
            [double]::TryParse(($now[$k] -replace ',', '.'), [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$b)) {
            $d = $b - $a
            $pct = if ($a -ne 0) { ($d / $a * 100.0).ToString('+0.0;-0.0;0') + '%' } else { '—' }
            Write-Host ("  {0,-22} {1} → {2}   Δ {3:0.####} ({4})" -f $k, $old[$k], $now[$k], $d, $pct)
        }
    }
}
