# Security Policy / Политика безопасности

## Русский

SysWidget работает локально, не имеет телеметрии и не принимает входящих подключений из интернета. Но программа управляет процессами, службами, брандмауэром и файлами, а её локальная веб-панель доступна в локальной сети, поэтому сообщения об уязвимостях важны.

- **Поддерживаемая версия:** 1.0.0 и новее (последний релиз).
- **Как сообщить:** пожалуйста, не открывайте публичный issue. Используйте GitHub → вкладка **Security** → **Report a vulnerability** (private vulnerability reporting) в этом репозитории.
- **Что приложить:** версия SysWidget, версия Windows, шаги воспроизведения, ожидаемое и фактическое поведение; по возможности — минимальный пример или фрагмент кода.
- **Что входит в область:** повышение привилегий, обход подтверждений, проблемы веб-панели и токена, небезопасная работа с файлами и реестром, утечка данных из локальных файлов.
- **Что не входит:** предупреждения SmartScreen для неподписанного exe, особенности самого Windows, действия пользователя с правами администратора, выполненные осознанно и с подтверждением.

## English

SysWidget runs locally, has no telemetry and accepts no inbound connections from the internet. Still, it manages processes, services, the firewall and files, and its local web panel is reachable on the local network, so vulnerability reports matter.

- **Supported version:** 1.0.0 and newer (latest release).
- **How to report:** please do not open a public issue. Use GitHub → **Security** tab → **Report a vulnerability** (private vulnerability reporting) in this repository.
- **What to include:** SysWidget version, Windows version, reproduction steps, expected and actual behavior; a minimal example or code snippet if possible.
- **In scope:** privilege escalation, bypassing confirmations, web panel and token issues, unsafe file and registry handling, local data leaks.
- **Out of scope:** SmartScreen warnings for the unsigned exe, Windows itself, actions an administrator explicitly confirmed.
