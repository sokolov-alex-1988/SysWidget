# Необязательная цифровая подпись SysWidget.exe (Authenticode).
#
#   powershell -ExecutionPolicy Bypass -File sign.ps1 -Pfx C:\path\cert.pfx -Password пароль
#   powershell -ExecutionPolicy Bypass -File sign.ps1 -Pfx C:\path\cert.pfx -Password пароль -Exe "C:\Program Files (x86)\SysWidget\SysWidget.exe"
#
# Либо задайте переменные окружения SIGN_PFX и SIGN_PASSWORD — тогда build.ps1 подпишет
# собранный exe автоматически.
#
# Пароль PFX не передаётся в командную строку signtool (его видно в списке процессов):
# сертификат импортируется во временное хранилище текущего пользователя, подпись идёт по
# отпечатку (/sha1), после подписи сертификат из хранилища удаляется.
#
# Свой сертификат для личной машины (нужен только signtool из Windows SDK; без него
# подпись сделать нечем — программа работает и без подписи, но Windows показывает
# предупреждение «Windows защитила ваш компьютер»):
#   1) создайте самоподписанный сертификат кода (PowerShell от администратора):
#        $c = New-SelfSignedCertificate -Type CodeSigningCert -Subject "CN=SysWidget" `
#             -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddYears(3)
#        $c.Thumbprint
#   2) подпишите по отпечатку (signtool из Windows SDK):
#        signtool sign /sha1 <отпечаток> /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 SysWidget.exe
#   3) экспортируйте сертификат в .cer и добавьте в «Доверенные корневые центры»
#      (certmgr.msc) и «Доверенные издатели» — тогда предупреждение исчезнет на этом ПК.
# Для распространения нужен сертификат от центра сертификации (EV/OV Code Signing);
# отметка времени (timestamp, /tr) сохраняет подпись действительной после окончания срока сертификата.

param([string]$Pfx, [string]$Password, [string]$Exe)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $Pfx) { $Pfx = $env:SIGN_PFX }
if (-not $Password) { $Password = $env:SIGN_PASSWORD }
if (-not $Exe) { $Exe = Join-Path $root 'SysWidget.exe' }

if (-not $Pfx) { Write-Host 'Укажите сертификат: sign.ps1 -Pfx файл.pfx -Password пароль (или переменные SIGN_PFX/SIGN_PASSWORD).'; exit 2 }
if (-not (Test-Path $Pfx)) { throw "Не найден сертификат: $Pfx" }
if (-not (Test-Path $Exe)) { throw "Не найден файл: $Exe" }

$signtool = $null
$cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
if ($cmd) { $signtool = $cmd.Source }
if (-not $signtool) {
    $kits = @("${env:ProgramFiles(x86)}\Windows Kits\10\bin", "${env:ProgramFiles}\Windows Kits\10\bin")
    foreach ($k in $kits) {
        if (-not (Test-Path $k)) { continue }
        $found = Get-ChildItem -Path $k -Filter signtool.exe -Recurse -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1
        if ($found) { $signtool = $found.FullName; break }
    }
}
if (-not $signtool) { throw 'signtool.exe не найден — установите Windows SDK (Signing Tools) или Visual Studio Build Tools.' }

$imported = @()
try {
    # Импорт PFX во временное хранилище пользователя: пароль остаётся в памяти скрипта,
    # а signtool получает только отпечаток сертификата.
    $importArgs = @{ FilePath = $Pfx; CertStoreLocation = 'Cert:\CurrentUser\My' }
    if ($Password) {
        $sec = ConvertTo-SecureString -String $Password -AsPlainText -Force
        $importArgs['Password'] = $sec
    }
    $imported = @(Import-PfxCertificate @importArgs)
    if ($imported.Count -eq 0) { throw 'Сертификат не импортирован.' }
    foreach ($cert in $imported) {
        $sa = @('sign', '/fd', 'SHA256', '/sha1', $cert.Thumbprint, '/tr', 'http://timestamp.digicert.com', '/td', 'SHA256', $Exe)
        & $signtool @sa
        if ($LASTEXITCODE -ne 0) { throw "signtool завершился с кодом $LASTEXITCODE" }
    }
    Write-Host "Подписано: $Exe"
}
finally {
    foreach ($cert in $imported) {
        try { Remove-Item -LiteralPath ('Cert:\CurrentUser\My\' + $cert.Thumbprint) -Force -ErrorAction SilentlyContinue } catch { }
    }
}
