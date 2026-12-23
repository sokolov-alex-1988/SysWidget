# Установка собранной программы в защищённую папку Program Files.
# Запускается с правами администратора (из deploy.ps1): копирует программу и закрывает доступ на запись обычным
# пользователям и программам, чтобы exe, который запускается с правами администратора, нельзя было подменить.

$ErrorActionPreference = 'Stop'
$dev  = Split-Path -Parent $MyInvocation.MyCommand.Path
$inst = 'C:\Program Files (x86)\SysWidget'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) { throw 'Нужны права администратора (запускайте через deploy.ps1)' }

$files = @('SysWidget.exe', 'SysWidget.exe.config', 'icon.ico', 'LICENSE', 'README.md', 'CHANGELOG.md', 'КАК ЗАПУСТИТЬ.txt')
foreach ($n in $files) {
    if (-not (Test-Path -LiteralPath (Join-Path $dev $n))) { throw "Нет файла для установки: $n (сначала build.ps1)" }
}

# остановить работающий экземпляр, в том числе запущенный с правами администратора
try { schtasks /End /TN 'SysWidget Elevation' 2>$null | Out-Null; schtasks /End /TN 'SysWidget Elevated' 2>$null | Out-Null; schtasks /End /TN 'SysWidget Admin' 2>$null | Out-Null } catch { }
Start-Sleep -Milliseconds 700
Get-Process SysWidget -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch { } }
Start-Sleep -Milliseconds 500

function Lock-Install {
    & icacls $inst /setowner '*S-1-5-32-544' /C | Out-Null
    & icacls $inst /inheritance:r /C | Out-Null
    & icacls $inst /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' /C | Out-Null
    & icacls ($inst + '\*') /reset /T /C | Out-Null
    & icacls ($inst + '\*') /setowner '*S-1-5-32-544' /T /C | Out-Null
}

New-Item -ItemType Directory -Force -Path $inst | Out-Null
# сначала приводим права в порядок: после прошлой установки файл мог остаться без прав доступа, и его нельзя было бы перезаписать
Lock-Install

# остатки разработки в установочной папке (исходники и сборка живут в папке разработки)
foreach ($n in @('src', 'backup', 'build.ps1', 'deploy.ps1', 'install.ps1', 'sign.ps1', 'bench.ps1', '.gitignore', '.gitattributes', '.git')) {
    $p = Join-Path $inst $n
    if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force }
}

foreach ($n in $files) {
    Copy-Item -LiteralPath (Join-Path $dev $n) -Destination (Join-Path $inst $n) -Force
}

# права: владелец — Администраторы; SYSTEM и Администраторы — полный доступ; Пользователи — только чтение и запуск.
# Идентификаторы SID, а не имена: не зависят от языка Windows. Права ставятся на саму папку (с наследованием), а все
# вложенные файлы сбрасываются на наследуемые от неё: так новый или перезаписанный файл всегда доступен на чтение и запуск.
Lock-Install
"Установлено в $inst"
