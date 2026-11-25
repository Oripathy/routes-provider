# Окружение и сборка (C#)

## Что есть в системе

| Компонент | Где | Версия |
|---|---|---|
| .NET SDK | `C:\Program Files\dotnet` | 7.0.410 |
| .NET Runtime | там же | 7.0.20 |
| Windows Desktop Runtime (WPF) | там же | 7.0.20 |

**Важно:** .NET 7 вне поддержки (EOL с мая 2024). Проект собран на нём, потому что это то, что
установлено. Для .NET 8 LTS достаточно поставить SDK локально и поменять `TargetFramework`:

```powershell
Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile .\dotnet-install.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\dotnet-install.ps1 -Channel 8.0 -InstallDir <проект>\.dotnet
```

## Сборка и проверки

```powershell
$env:DOTNET_CLI_HOME = "$PWD\.dotnet-home"   # иначе dotnet пишет в профиль, а туда нельзя
$env:NUGET_PACKAGES  = "$PWD\.nuget\packages"
$env:TMP = "$PWD\.tools\tmp"; $env:TEMP = $env:TMP

dotnet build WRoutes.sln
dotnet run --project tests\WRoutes.Core.Checks
```

Проверки — консольный раннер без внешних пакетов: печатает `ok`/`FAIL` по каждой проверке
и возвращает 1, если хоть одна упала. Сейчас их 6, все зелёные.

## Почему проверки не на xUnit

`dotnet test` поднимает тестовый хост архитектуры **x86**, а в системе установлена только x64-среда.
Доустановить runtime-паки (`Microsoft.NETCore.App.Runtime.win-x64`) не удалось: `api.nuget.org`
в этой сети недоступен, а v2-фид отдаёт по этим идентификаторам ошибку.

Поэтому TDD-цикл идёт через консольный раннер, а xUnit вернём, когда появится полный SDK
(или после установки .NET 8 LTS). Проверки при этом переносятся почти дословно.

## NuGet

`api.nuget.org` (v3) в этой сети недоступен: TLS-соединение обрывается. Работает v2-фид
`https://www.nuget.org/api/v2`, он и прописан в `nuget.config`.

Что это значит на практике:

- restore с новыми пакетами запускается один раз **с полным доступом** (песочница не пропускает TLS),
  пакеты кэшируются в `.nuget\packages` внутри проекта;
- дальше `dotnet build --no-restore` работает офлайн;
- `dotnet restore -r win-x64` (или `--arch x64`) в этой сети не пройдёт: runtime-паки недоступны.

Сейчас в решении **нет ни одного внешнего пакета**, поэтому сборка и проверки идут полностью
офлайн. OsmSharp, Mapsui и BruTile появятся на итерациях 1 и 3.

## Публикация

```powershell
dotnet publish src/WRoutes.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

Требует runtime-паки из NuGet, то есть сначала нужно решить вопрос доступа к ним.

## Git

Песочница не даёт писать в `.git`: `git add` и `git commit` падают с
`Unable to create '.git/index.lock': Permission denied`. Коммиты делает либо пользователь в своём
терминале, либо агент с разовым полным доступом. Чтение (`git log`, `git diff`) работает обычно.

## Архив Rust-версии

`legacy/rust-spike/` — замороженный каркас на Rust 1.100 (GNU-цепочка, MinGW в `E:\dev\mingw64`).
Собирать его не нужно; внутри есть свой `README.md`, `build.cmd` и исходные документы.
Локальный toolchain Rust (около 1,5 ГБ) лежит в `legacy/rust-spike/.tools`, в git не входит
и может быть удалён, когда пропадёт необходимость возвращаться к Rust.
