// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;

namespace SysWidget
{
    /// <summary>Одна позиция в чек-листе остатков удалённой программы.</summary>
    public sealed class LeftoverItem
    {
        public string Kind = "";          // folder, file, regkey, regval, shortcut, service, task, firewall
        public string KindText = "";      // «Папка», «Реестр», «Служба»…
        public string Name = "";          // короткое имя (папка, ключ, служба, программа)
        public string Path = "";          // где находится (полный путь, ключ реестра, путь задачи)
        public long Bytes;
        public bool Checked = true;
        public string Why = "";           // почему считаем «своим» (для подробностей)
        // для реестра:
        public string Hive = "";          // HKLM / HKCU
        public int View;                  // 1 — 32-битная ветка
        public string Key = "";           // подключ (для regkey) или имя службы
        public string ValueName = "";     // имя значения реестра / правила брандмауэра
        public string Extra = "";         // запасное поле (файл задачи и т.п.)
    }

    /// <summary>Итог очистки остатков.</summary>
    public sealed class CleanResult
    {
        public int Deleted, Failed;
        public long Freed;
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Done = new List<string>();
    }

    /// <summary>
    /// Удаление программы с остатками. Снимок делается ДО запуска штатного деинсталлятора:
    /// ключ Uninstall, папка установки, ярлыки, службы, задачи, правила брандмауэра.
    /// После выхода деинсталлятора всё, что осталось и принадлежит программе
    /// (папки установки и данных, кэши и логи в AppData/ProgramData, ключи реестра,
    /// ярлыки, службы, задачи, правила), попадает в чек-лист и удаляется только по команде.
    /// Части: AppCleanup.cs (модели и поля), AppCleanup.Snapshot.cs, AppCleanup.Scan.cs,
    /// AppCleanup.Delete.cs, AppCleanup.Clean.cs (
    /// </summary>
    public static partial class AppCleanup
    {
        /// <summary>Что запомнили о программе до запуска её деинсталлятора.</summary>
        public sealed class Snapshot
        {
            public PcRow Row;
            public string InstallDir = "";
            public string DisplayName = "", Publisher = "";
            public DateTime Installed;
            public readonly List<string> Keys = new List<string>();          // нормализованные ключи имени
            public readonly List<string> ExeStems = new List<string>();      // нормализованные имена exe
            public readonly List<string> Shortcuts = new List<string>();     // .lnk или папки меню «Пуск»
            public readonly List<string> Services = new List<string>();
            public readonly List<string> Tasks = new List<string>();         // путь задачи «\…»
            public readonly List<string> TaskFiles = new List<string>();
            public readonly List<string> Firewall = new List<string>();      // имена значений FirewallRules
        }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static readonly string[] Generic =
        {
            "desktop", "browser", "manager", "studio", "runtime", "runtimes", "update", "updater", "updates",
            "viewer", "player", "editor", "driver", "drivers", "service", "services", "tool", "tools", "app", "apps",
            "client", "server", "agent", "suite", "pro", "premium", "free", "setup", "installer", "install",
            "x64", "x86", "64", "32", "bit", "version", "for", "the", "and", "new", "standard", "edition",
            "community", "enterprise", "professional", "home", "office", "launcher", "helper", "support",
            "center", "control", "device", "platform", "framework", "package", "module", "component",
            "components", "library", "libraries", "windows", "microsoft", "system", "software", "program",
            "programs", "uninstall", "unins000", "setup", "redist", "redistributable", "x", "v"
        };

        // папки-лаунчеры и общие корни: их нельзя считать «папкой программы» (иначе при удалении
        // игры/клиента под нож попал бы весь Steam или Program Files)
        static readonly string[] SharedInstallLeaves =
        {
            "steam", "steamapps", "epic games", "gog galaxy", "gog games", "ubisoft", "ubisoft game launcher",
            "battle.net", "origin", "ea games", "ea desktop", "xboxgames", "riot games",
            "program files", "program files (x86)", "programdata", "windows", "users", "common files",
            "appdata", "local", "roaming", "documents", "desktop", "downloads", "python", "java", "jdk", "nodejs", "node.js"
        };



        // список родителей-кандидатов на удаление, если они опустеют после очистки (заполняет Scan, читает Clean)
        static readonly Dictionary<string, string> EmptyParents = new Dictionary<string, string>();
        static readonly object EmptyGate = new object();
    }
}
