# Окружение и сборка

## Что установлено

| Компонент | Где | Версия |
|---|---|---|
| rustup + cargo + rustc | `<проект>\.tools\cargo`, `<проект>\.tools\rustup` | 1.100.0 |
| GNU-цепочка Rust | toolchain `stable-x86_64-pc-windows-gnu` (по умолчанию) | 1.100.0 |
| MinGW-w64 (gcc, ld) | `E:\dev\mingw64` | gcc 16.2.0, UCRT, posix-seh |

Три вынужденных отступления от обычной установки:

1. Rust и кэши — в проекте, а не в `C:\Users\<user>\.cargo`: запись в профиль запрещена.
2. MinGW — в `E:\dev\mingw64`, а не в проекте: GNU-линкер ломается на пробелах в пути
   («WRoutes Provider»).
3. `TMP`/`TEMP` — в проекте: системный `Temp` недоступен.

## Сборка

В системе отключено выполнение `.ps1`, поэтому обёртка сделана на `.cmd`:

```cmd
build.cmd build
build.cmd test
build.cmd clippy
build.cmd fmt
```

Обёртка выставляет `RUSTUP_HOME`, `CARGO_HOME`, `TMP`/`TEMP` и `PATH` только на время
команды. Если запускаете `cargo` напрямую, эти переменные нужно выставить самому —
см. содержимое `build.cmd`.

## Git

Песочница DSH не даёт писать в `.git`: `git add` и `git commit` падают с
`Unable to create '.git/index.lock': Permission denied`, даже когда сама папка
доступна на запись. Поэтому коммиты делает либо пользователь в своём терминале,
либо агент с разовым разрешением на полный доступ. Чтение (`git log`, `git status`,
`git diff`) работает обычно.

## Ограничение: MSVC для Tauri

Tauri на Windows официально требует MSVC и Windows SDK. Их в системе нет: VS 2019
Community установлена на `T:\Microsoft Visual Studio\Community` без C++ workload,
`link.exe` и `Windows Kits` отсутствуют.

Сейчас ядро и CLI собираются на GNU — для алгоритмов этого достаточно. Для оконного
приложения нужно один раз выполнить в PowerShell **от имени администратора**:

```powershell
winget install --id Microsoft.VisualStudio.2022.BuildTools -e --accept-package-agreements --accept-source-agreements --override "--quiet --wait --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended"
```

После установки переключить цепочку на MSVC:

```cmd
.tools\cargo\bin\rustup.exe toolchain install stable-x86_64-pc-windows-msvc
.tools\cargo\bin\rustup.exe default stable-x86_64-pc-windows-msvc
build.cmd build
```

Альтернатива без установки: интерфейс на `egui` (план B) — ему хватает GNU-цепочки.
