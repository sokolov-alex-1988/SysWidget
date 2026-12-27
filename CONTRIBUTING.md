# Contributing / Как помочь проекту

Спасибо, что хотите помочь SysWidget! Проект открыт под **GNU GPL v3 (GPL-3.0-or-later)**, и любой вклад возвращается сообществу на тех же условиях.

Thank you for wanting to help SysWidget! The project is open under **GNU GPL v3 (GPL-3.0-or-later)**, and every contribution goes back to the community under the same terms.

---

## Русский

### Лицензия для вкладов

- Отправляя pull request, вы соглашаетесь лицензировать свой вклад на условиях **GPL-3.0-or-later** (inbound = outbound).
- Добавлять свои ограничения, запреты на коммерческое использование или закрытые компоненты нельзя.
- Заимствованный код допустим только под GPL-совместимой лицензией; укажите источник и лицензию в описании PR.
- Новые файлы исходного кода начинайте с заголовка:
  ```csharp
  // SPDX-License-Identifier: GPL-3.0-or-later
  // Copyright (c) 2026 Aleksey Sokolov
  ```
  (или с именем автора вклада после строки SPDX).

### Сборка и тесты

Нужны только Windows 10/11 с .NET Framework 4.8 — ни Visual Studio, ни .NET SDK, ни NuGet не требуются:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Проект компилируется встроенным `csc.exe` в режиме **C# 5**: не используйте синтаксис новее C# 5 (интерполяция строк, `nameof`, expression-bodied members, `out var`, кортежи и т. п.).

Перед PR запустите самотесты (отчёт пишется в указанный файл):

```powershell
.\SysWidget.exe --core-test  report-core.txt
.\SysWidget.exe --privacy-test report-privacy.txt
.\SysWidget.exe --box-test   report-box.txt
.\SysWidget.exe --care-test  report-care.txt
```

### Правила кода и продукта

- **Локализация:** все строки интерфейса — только через `Lang.S(ru, en)`; подсказки, диалоги и сообщения об ошибках тоже. Русский и английский тексты должны совпадать по смыслу.
- **Никакой телеметрии и облака:** программа работает локально; сеть — только по явному действию пользователя и без отправки личных данных.
- **Без драйверов.** Всё, что требует прав администратора, — отдельная необязательная функция с явным подтверждением и записью в журнал обратимых изменений, где это применимо.
- **Обратимость:** изменения системы (службы, автозагрузка, задачи, реестр, правила) должны записываться в `ChangeLog`/`ActionLog` с понятным откатом, если это возможно.
- **Осторожность с данными пользователя:** очистка, шредер и удаление чего-либо — только после подтверждения; необратимые категории выключены по умолчанию и явно помечены.
- **Тесты не трогают реальные данные:** для проверок используйте временные папки и временные ветки реестра, а не реальные `Recent`, UserAssist, буфер обмена и т. п.
- **Интерфейс:** придерживайтесь существующего стиля (темы «Терминал», «Консоль», «Консоль светлая»), не расширяйте карточку без необходимости; любую метрику пользователь должен иметь возможность отключить.
- **Формат:** UTF-8, переводы строк LF, отступ 4 пробела; существующие файлы с BOM не ломайте при правке.

### Документация

- `README.md` и `CHANGELOG.md` ведутся на двух языках (RU + EN).
- При изменении поведения обновите `CHANGELOG.md` (секции **RU** и **EN**) и, если затронут интерфейс, `КАК ЗАПУСТИТЬ.txt` и `docs/USER_GUIDE.en.md`.

### Pull request

1. Форк → ветка от `main` с понятным именем.
2. Небольшие, сфокусированные изменения; один PR — одна тема.
3. Сборка проходит, самотесты проходят, новые проверки добавлены при необходимости.
4. В описании — что изменено, зачем и как проверялось (скриншот или текст отчёта).

---

## English

### Licensing of contributions

- By submitting a pull request you agree to license your contribution under **GPL-3.0-or-later** (inbound = outbound).
- You may not add extra restrictions, commercial-use bans or closed-source components.
- Borrowed code is allowed only under a GPL-compatible license; state its source and license in the PR description.
- Start new source files with the header:
  ```csharp
  // SPDX-License-Identifier: GPL-3.0-or-later
  // Copyright (c) 2026 Aleksey Sokolov
  ```
  (or the contributor's name after the SPDX line).

### Build and tests

All you need is Windows 10/11 with .NET Framework 4.8 — no Visual Studio, .NET SDK or NuGet:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

The project is compiled by the built-in `csc.exe` in **C# 5** mode: do not use newer syntax (string interpolation, `nameof`, expression-bodied members, `out var`, tuples, etc.).

Before opening a PR, run the self-tests (each writes a report to the given file):

```powershell
.\SysWidget.exe --core-test  report-core.txt
.\SysWidget.exe --privacy-test report-privacy.txt
.\SysWidget.exe --box-test   report-box.txt
.\SysWidget.exe --care-test  report-care.txt
```

### Code and product rules

- **Localization:** every UI string goes through `Lang.S(ru, en)` — tooltips, dialogs and error messages included. Russian and English texts must carry the same meaning.
- **No telemetry, no cloud:** the program runs locally; the network is used only on an explicit user action and never sends personal data.
- **No drivers.** Anything requiring administrator rights is a separate optional feature with explicit confirmation and an entry in the reversible change log where applicable.
- **Reversibility:** system changes (services, startup, tasks, registry, rules) must be recorded in `ChangeLog`/`ActionLog` with a clear undo where possible.
- **Care with user data:** cleanup, shredding and deletion happen only after confirmation; irreversible categories are off by default and clearly marked.
- **Tests never touch real data:** use temporary folders and temporary registry keys instead of the real `Recent`, UserAssist, clipboard, etc.
- **UI:** follow the existing look (Terminal, Console, Console light themes) and do not widen the card without need; any metric must be possible for the user to disable.
- **Formatting:** UTF-8, LF line endings, 4-space indentation; preserve the BOM of existing files that have one.

### Documentation

- `README.md` and `CHANGELOG.md` are bilingual (RU + EN).
- When behavior changes, update `CHANGELOG.md` (**RU** and **EN** sections) and, for UI changes, `КАК ЗАПУСТИТЬ.txt` and `docs/USER_GUIDE.en.md`.

### Pull request

1. Fork → branch from `main` with a clear name.
2. Keep changes small and focused; one PR — one topic.
3. The build passes, self-tests pass, new checks are added when needed.
4. Describe what changed, why, and how it was tested (screenshot or report text).
