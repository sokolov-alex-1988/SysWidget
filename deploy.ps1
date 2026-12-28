# Сборка и установка: build.ps1 собирает SysWidget.exe в папке разработки, затем install.ps1 (с правами
# администратора — один запрос UAC) копирует программу в C:\Program Files (x86)\SysWidget и запрещает запись туда
# обычным программам. После этого программа запускается из установленной папки.
#
#   powershell -ExecutionPolicy Bypass -File deploy.ps1            — собрать, установить, запустить
#   powershell -ExecutionPolicy Bypass -File deploy.ps1 -NoBuild   — только установить уже собранное
#   ... -NoStart                                                    — не запускать после установки
#
# Запускать SysWidget.exe из папки разработки не нужно: настоящий экземпляр работает из Program Files.

param([switch]$NoBuild, [switch]$NoStart)

$ErrorActionPreference = 'Stop'
$dev  = Split-Path -Parent $MyInvocation.MyCommand.Path
$inst = 'C:\Program Files (x86)\SysWidget'

if (-not $NoBuild) { & (Join-Path $dev 'build.ps1') -Release }

$install = Join-Path $dev 'install.ps1'
$p = Start-Process powershell -Verb RunAs -Wait -PassThru -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"{0}"' -f $install))
if ($p.ExitCode -ne 0) { throw "install.ps1 завершился с кодом $($p.ExitCode)" }

if (-not $NoStart) {
    # через проводник: запуск с обычными правами; при включённом режиме администратора программа сама перейдёт на задачу
    Start-Process explorer.exe ('"{0}"' -f (Join-Path $inst 'SysWidget.exe'))
}
"Готово: $inst"
