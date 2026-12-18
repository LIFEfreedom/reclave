# Разработка

Устройство решения, все ключи запуска, сетевая игра и проверки на ресурсах оригинала. Короткое
описание для игроков — в [README](../README.md), правила участия — в [CONTRIBUTING](../CONTRIBUTING.md).

## Устройство решения

- `src/Reclave.Formats` — чтение форматов оригинала: контейнер
  `MOS DATAFILE2.0`, текстуры `.xtc`, реестры `.xrg` и шаблоны объектов, уровни `.xw` (грани BSP,
  лайтмапы, кривые браши с тесселяцией движка, пути), поверхности (материалы), модели `.xmd`, небо,
  скелетные анимации `.xsa`, скелеты и веса вершин, списки анимаций, звуки `.xwc` и описания SFX.
- Рантайм ремейка по [плану архитектуры](architecture.md), этапы 1–5 — сквозной путь, физика и
  объекты уровня, персонаж игрока, сеть: сервер создаёт объекты уровня и тикает 20 раз в секунду — с
  физикой, сценариями и триггерами, дверями и платформами на путях, звуками объектов; игра даёт
  каждому клиенту персонажа у точки старта, и клиент ведёт его записями управления и предсказывает тем
  же кодом шага, что у сервера. Клиенты получают копии объектов, которые видит глаз их персонажа
  (PVS), звуки и реплики — свой клиент хоста через очередь в памяти, другие игроки по UDP, одним и тем
  же протоколом; клиент рисует копии с анимацией и скиннингом и звучит.
  - `Transport` — соединения, очередь в памяти `LoopbackTransport` и `LinkConditioner` — линия с
    задержкой, дрожанием, заморозками и узкой полосой для проверок;
  - `Transport.LiteNetLib` — UDP на LiteNetLib: слушатель, подключение, поиск игр в локальной сети;
  - `Protocol` — запись и чтение, сообщения от `Hello` до `Update`, записей управления, чата и rcon;
  - `Generators` — генератор кодеков разницы для структур `[Replicated]` и хэша схемы протокола;
  - `Engine`, `Engine.Server`, `Engine.Client` — ядро объекта, ресурсы мира, физика (столкновения с
    BSP, шаг физики оригинала), видимость по порталам и PVS, записи управления, таблица объектов
    сервера, места игроков, текстовые сообщения, сессии, правила ввода от клиентов, область интереса и
    репликация, копии объектов клиента, интерполяция, предсказание и сетевые часы;
  - `Game`, `Game.Server`, `Game.Client` — классы `worldspawn`, `worldsky`, модели, `light`, `sound`,
    триггеры и реле, семейство путей и креплений (`engine_path`, `dynamic`, крючки, `prefab`), объект
    игры и персонажи — шаг, анимация, камера, реплики и звуки шагов;
  - `Rendering` — отрисовка на MonoGame (поверхности, лайтмапы, модели, скиннинг персонажей, небо,
    туман);
  - `Desktop` — хост `reclave`: сервер и клиент в одном процессе — или только клиент чужой игры,
    — игрок — персонаж с биндами оригинала и камерой по его предсказанной копии, свободная камера,
    звук.
  - `Server` — выделенный сервер `reclave-server`: мир, сессии и UDP-слушатель без своего клиента,
    окна, графики и звука; консоль из stdin;
  - `Audio` — звук клиента: `SoundSystem` поверх форматов и клиента движка;
  - `Diagnostics` — измерения без MonoGame: наблюдают обе стороны, как хост;
  - `Media` — видео (Bink): оболочки декодирования поверх FFmpeg; минимальную LGPL-сборку
    FFmpeg только для Bink делает `tools/ffmpeg/build-minimal.sh` (Ubuntu или Docker; win-x64
    кросс-сборкой или linux-x64), её же собирает и кладёт в архивы workflow выпуска;
- `tools/Reclave.LevelViewer` — просмотрщик уровней: читает файлы напрямую и
  показывает то же, что клиент, а персонажей — с анимацией и скиннингом игры, с оружием в руках.
- `tools/Reclave.XdfDump` — консольные проверки и выгрузки форматов;
  `chain-check` поднимает каждый мир на сервере, проводит зонд игрока через триггеры и сверяет
  копии объектов и звуки клиента с сервером (с `--character` клиент ведёт своего персонажа и
  сверяет предсказание — мир падает, если промахов больше `--allow-misses`, по умолчанию 2, — с
  `--link` — через испорченную линию, с `--clients N` — N клиентов у одной точки старта, с `--no-pvs`
  — без области интереса); `net-check` — то же между процессами по UDP: клиенты-копии программы
  сверяют сводки своих копий со сводками сервера после каждого обновления; `net-measure` — замеры
  сети в реальном времени; `collision-check` проверяет столкновения с BSP, `dialogue-check` —
  диалоги, `pvs-check` — порталы и PVS; `navgrid-check` — сетки и графы всех миров,
  `nav-check` — узлы, пути, фазы запросов и следование против исправленного эталона.
- `analysis/` — разбор оригинала: архитектура движка и спецификации форматов
  ([analysis/README.md](../analysis/README.md)).
- `docs/` — решения по ремейку: [план архитектуры](architecture.md) — слои сервера, клиента,
  протокола и транспорта, очередь в памяти, физика, персонажи, ИИ и звук;
  результаты этапов — в [журнале работ](history.md). Меню, кампании Light и Dark, сохранения, видео и
  музыка работают; вся кампания пройдена от начала до конца в сетевом кооперативе.

## Запуск

Нужны .NET 11 SDK и установленная Enclave. Установка ищется сама: переменная `RECLAVE_GAME`, папка,
найденная в прошлый раз (`game-path.txt` рядом с настройками), текущая папка, папка программы, реестр
Steam со всеми библиотеками, реестр GOG и дисковой версии, обычные папки GOG. В Linux и macOS
проверяются папки Steam, GOG и Heroic. В macOS поиск Steam начинается с
`~/Library/Application Support/Steam` и находит данные игры внутри `Enclave.app`. Если установка не
нашлась, укажи `--game <папка>`.
Дисковую версию (издание «Акеллы» 2007 года) находят по трём ключам, которые пишет её установщик в
`HKLM\SOFTWARE\WOW6432Node` (в 32-битной Windows — в `HKLM\SOFTWARE`): `Starbreeze\Enclave`, значение
`InstallPath`; `Akella Games\Enclave`, значение `Path`; `Microsoft\Windows\CurrentVersion\App
Paths\enclave.exe`, значение `Path`.
Шейдер собирается конвейером MonoGame в сборке `Rendering`; инструмент `dotnet-mgcb` подтягивается
сам (`.config/dotnet-tools.json`). В Linux и macOS компилятору шейдера нужен Wine или готовый `Layer.xnb` —
см. [«Сборка под Linux»](#сборка-под-linux).

```bash
dotnet run --project src/Reclave.Desktop -- --world Wilderness_II
```

Без флагов открывается главное меню (`--menu`); один мир напрямую — `--world`, кампания — `--campaign Light|Dark` (`--difficulty 0|1|2`), продолжение — `--load-campaign <файл>`, запись — `--save-campaign <файл>`. Все ключи — `reclave --help`, полный разбор — в [DesktopOptions](../src/Reclave.Desktop/DesktopOptions.cs).

В `reclave` — бинды оригинала: WASD — ход, мышь — взгляд, пробел — прыжок, C — присед, кнопки
мыши — атака, G — режим камеры, F12 — снимок в папку `Reclave` среди изображений пользователя
(`%UserProfile%\Pictures`, в Linux `~/Pictures`; `--screenshots <папка>` — в другую). Отладочные
клавиши: F2 — свободная камера (WASD, правая кнопка мыши, Shift — быстрее), F3 — предсказание,
F5/F6/F7 — лайтмапы, небо и туман, P — пауза сервера, PageUp/PageDown — соседний уровень. Они
действуют, когда мир запущен через `--world`; в кампании, сетевом режиме и чужой игре — только с
`--debug-keys`. Ещё о запуске: `--no-sound` — без звука, `--link 0.1,0.05` — клиент через линию с задержкой
0,1 с и дрожанием 0,05 с. Остальные ключи — `reclave --help`.

Для записываемой ручной проверки отдельной миссии есть
[запускатель 5.9.8](../tools/stage59-play.ps1). Он берёт Release-сборку этого репозитория
(`dotnet build src/Reclave.Desktop -c Release`) или программу из `-Desktop <exe>`; без `-World`
печатает список миров.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/stage59-play.ps1 -World Celadia_Village_L
```

Окно фатальной ошибки не показывается, когда stdout или stderr перенаправлены; принудительно — `RECLAVE_NO_MESSAGEBOX=1` (выставлен в `tools/stage59-play.ps1`).

Запускается один мир со стартовым снаряжением, без кампании вокруг него;
ролик отдельно показывает `--cutscene` (подробности — `reclave --help`).

## Сетевая игра

Игру открывает хост, остальные подключаются по адресу. Нужна одна и та же сборка ремейка (иначе
сервер отвечает «Another version of the game») и одинаковые файлы оригинала: клиент сверяет хэши
файлов мира и его ресурсов и уходит, назвав файл, который отличается.

```bash
dotnet run --project src/Reclave.Desktop -- --world Csd01 --host
```

```bash
dotnet run --project src/Reclave.Desktop -- --connect 192.168.1.10 --name Bob
```

```bash
dotnet run --project src/Reclave.Desktop -- --find
```

`--host [[адрес:]порт]` слушает UDP-порт 28000 на всех адресах (при первом запуске Windows спросит
разрешение брандмауэра; `--host 127.0.0.1:28000` — только на этой машине, без вопроса);
`--connect адрес[:порт]` играет в чужой игре — своего сервера нет; `--find [секунды]` ищет игры в
локальной сети и выходит. `--cheats` разрешает читы игроку хоста, `--cheats-remote` — остальным;
`--rcon-password` открывает игрокам `map` и `pause`.

**Режимы DM и TeamDM** (№27):
`--mode DM|TeamDM` ставит объект игры по `Sv<режим>.xrg` с умолчаниями ремейка
([решение 29](decisions.md#выбрано-пользователем)), `--mode-key ключ=значение` меняет ключ режима
(например `timelimit=120`, `roundtimelimit=60`), `--team Light|Dark` — команда игрока TeamDM.
Карты: `Eam2` (2+2 командных старта), `Eam4` (один старт, дуэль), арены выживания. CTF ремейк не
переносит: в оригинале это пустая заготовка ([решение 29](decisions.md#выбрано-пользователем)).

```bash
dotnet run --project src/Reclave.Desktop -- --world Eam2 --mode TeamDM --host --team Light
dotnet run --project src/Reclave.Desktop -- --connect 127.0.0.1 --name Bob --team Dark
```

Выделенный сервер `reclave-server` держит игру без своего игрока; все подключаются к нему по
`--connect` ([решение](decisions.md#выбрано-пользователем), п. 30):

```bash
dotnet run --project src/Reclave.Server -- --game "<папка Enclave>" --world Csd01 --host 28000 --name "LAN party" --rcon-password secret
```

Ключи — `reclave-server --help`: `--game` (иначе `RECLAVE_GAME`, путь, найденный игрой, текущая
папка, папка сервера; Steam и GOG сервер не ищет), `--world`, `--host [адрес:]порт`, `--name` — имя в поиске `--find`, `--rcon-password`,
`--cheats-remote`. Текстуры и волны серверу не нужны. Консоль: `map <мир>`, `pause [0|1]`, `status`,
`quit`; Ctrl+C тоже выходит, и все игроки слышат «The host quit.». Пока никто не загрузил мир, сервер
стоит на паузе и процессор не занимает.

**Только LAN среди своих.** Сетевая игра рассчитана на локальную сеть, где игроки доверяют хосту и
друг другу (решение владельца 2026-11-12,
#103). Трафик не шифруется: чат и
пароль rcon идут открытым текстом. Клиент нарочно получает больше, чем видит игрок: невидимые
объекты (петли звуков, ждущие появления), объекты «везде» и объекты, ушедшие из поля зрения, ещё
секунду. Изменённый клиент может это показать. Порт 28000 можно пробросить и играть через интернет
по прямому адресу, но на это модель не рассчитана; игра через интернет ждёт
№20. Подробно —
[модель доверия](../analysis/engine/network.md#модель-доверия-lan-среди-своих-решение-владельца-2026-11-12).

Для локальной проверки шага 5.9.9 [запускатель](../tools/stage59-udp.ps1) открывает две копии
одной сборки: хост и UDP-клиент. Сборку он выбирает так же, как запускатель одной миссии.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/stage59-udp.ps1 -World Deserted_Temple
```

`-Clients 2 -Link city` открывает три копии и добавляет задержки удалённым клиентам.
`--show-misses` у Desktop пишет промахи предсказания и их роды в журнал.

## Проверки

Проверка настоящих анимаций и попаданий меча (стоя и в приседе), топора, молота и кинжала по NPC
из `Celadia_Village_L`. Требует оригинальных ресурсов; атака проходит через управление игроком,
без прямых `Damage`/`Die`:

```powershell
dotnet run --project tools/Reclave.XdfDump -- melee-check "C:\Program Files (x86)\Steam\steamapps\common\Enclave\Sbz1"
```

Перепись ИИ всех миров с наследованием шаблонов, флагами появления, именами ведущих и путей:

```powershell
dotnet run --project tools/Reclave.XdfDump -- ai-check "C:\Program Files (x86)\Steam\steamapps\common\Enclave\Sbz1" --census --output "analysis\work\ai\census.json"
```

Ядро ИИ подключено к персонажам: активация/LOD, знания и восприятие,
навигация, мирные и боевые поведения, личности, RPG-оружие и сценарные приказы.
События, следование 0/1/2/5/8, захват игрока, реплики и BattleIntensity
работают на сервере. Wraith/Flyer, Dragon, Durzu/DurzuSpawn, Vatar и Zurana
со вселением реализованы в 5.8; по сети проверены в 5.9.3.
HUD, реплики/челюсть, камеры роликов и эффекты, кампания, магазин, сохранения и музыка работают.
`--vectors DIR` сверяет 38 наборов / 4 371 запись локального оригинального эталона;
`--motion` повторяет по 800 тактов на четырёх уровнях с 1/2/4 игроками,
обычным и массовым поиском, сравнивая байты состояния каждого такта.
`--combat` добавляет пять карт × 1/2/4 игрока × 400 тактов × два повтора.
`--scripts` отдельно переписывает команды и потенциальных получателей:
эта перепись не подтверждает исполнение всех веток кампании.

~~~powershell
dotnet run --project tools/Reclave.XdfDump -- ai-check "C:\Program Files (x86)\Steam\steamapps\common\Enclave\Sbz1" --vectors analysis/work/ai/golden-stage55 --motion --combat --scripts
~~~

Что сверено с оригиналом и с какими ограничениями — в
[разборе ИИ](../analysis/gameplay/ai.md#сверка-полного-такта).
Исследовательский корпус, ресурсы и логи остаются локальными: без них работают те проверки, которым
хватает установленной игры.

Проверка навигационных таблиц всех миров и сверка с локальным исследовательским корпусом
(`grid.jsonl`, `graph.jsonl`, `requests.jsonl`; ресурсы оригинала и корпус не включены в Git):

```powershell
dotnet run --project tools/Reclave.XdfDump -- navgrid-check "C:\Program Files (x86)\Steam\steamapps\common\Enclave\Sbz1"
dotnet run --project tools/Reclave.XdfDump -- nav-check "C:\Program Files (x86)\Steam\steamapps\common\Enclave\Sbz1" "analysis\work\nav\golden-stage53"
```

Для отдельной части сверки есть `--grid`, `--graph`, `--requests`.
`ServerWorld.Navigation` владеет кэшем и двумя поисками каждого вида;
один `PathfindingWorld` на уровень выдаёт общие места запросам `PathRequest`.
Запрос обновляется один раз за такт, `PathFollow.Next` выдаёт следующую точку и флаги;
при удалении владельца запрос и следование освобождаются через `Dispose`.
У запроса одно активное следование: `New` и повторный `Follow` очищают прежнее.
Отзыв места отменяет ленивый поиск; следование может возобновить его после выдачи места.
Сетки `0x100` распознаются, но поиск по ним не исполняется.
Результаты — в [итоге части 5.3](history.md#итог-этапа-5-часть-3).

Проверка цепочки сервер → очередь → клиент на всех мирах установки:

```bash
dotnet run --project tools/Reclave.XdfDump -- chain-check "C:\Program Files (x86)\Steam\steamapps\common\Enclave\Sbz1"
```

То же, но клиент ведёт своего персонажа через испорченную линию и сверяет предсказание с сервером:

```bash
dotnet run --project tools/Reclave.XdfDump -- chain-check "C:\Program Files (x86)\Steam\steamapps\common\Enclave\Sbz1" --character --link
```

Между процессами: сервер с клиентом хоста и три клиента-копии по UDP, все миры одной сессией:

```bash
dotnet run --project tools/Reclave.XdfDump -- net-check "C:\Program Files (x86)\Steam\steamapps\common\Enclave\Sbz1" --clients 3 --character
```

Покрытие Engine.Tests и Formats.Tests (coverlet) с таблицей по сборкам в `TestResults/coverage/summary.md`;
CI делает то же отдельным шагом. Ниже числа занижены там, где код исполняет только живой запуск:
ролики, переключение видеорежима, звук на настоящем устройстве:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests/coverage.ps1 -NoBuild
```

## Выпуск версии

1. Поднимите `<Version>` в [Directory.Build.props](../Directory.Build.props) и закоммитьте.
2. Поставьте на этот коммит тег `v<версия>` (например, `v0.9.5`) и отправьте его: `git push origin v0.9.5`.
3. Workflow [Release](../.github/workflows/release.yml) проверит, что тег совпадает с `<Version>`,
   соберёт решение, прогонит тесты, опубликует `Reclave.Desktop` через NativeAOT и
   создаст черновик релиза с архивами `reclave-v<версия>-win-x64.zip`,
   `reclave-v<версия>-linux-x64.tar.gz` и `reclave-v<версия>-osx-arm64.zip`. В каждом архиве лежат
   клиент NativeAOT, библиотеки SDL2 и OpenAL, минимальный FFmpeg, `Content/Layer.xnb`, README и
   лицензии. Выделенный сервер `reclave-server` собирается из исходников, а CI проверяет его отдельно.
4. Проверьте черновик на GitHub и опубликуйте его.

Тот же workflow можно запустить вручную (Actions → Release → Run workflow): архивы тогда остаются
артефактами запуска на 7 дней, релиз не создаётся.

### Сборка под Linux

NativeAOT собирает программу только под ту систему, на которой запущен, поэтому архив для Linux делает
своя задача на Ubuntu 22.04: программа требует glibc не старше той, с которой собрана. Нужны .NET SDK,
`clang` и `zlib1g-dev`:

```bash
dotnet publish src/Reclave.Desktop -c Release -r linux-x64
```

Шейдер `Layer.fx` компилирует DirectX-компилятор MonoGame: в Linux ему нужен Wine (его ставит workflow
[Linux](../.github/workflows/linux.yml)). Готовый `Layer.xnb` для всех систем один, поэтому выпуск берёт
его из сборки Windows, а сборка в Linux идёт с `-p:EnableMGCBItems=false`; файл кладётся в `Content`
рядом с программой. Без Wine из исходников собирают так же:

```bash
dotnet build src/Reclave.Desktop -p:EnableMGCBItems=false -p:AutoRestoreMGCBTool=false
```

`Layer.xnb` для неё берут из `Content` любого архива выпуска той же версии или из сборки Windows.
Выделенному серверу и тестам шейдер не нужен. [CI](../.github/workflows/ci.yml) гоняет тесты в Linux
и macOS с этими же ключами при каждой отправке.

Чем Linux отличается для кода:

- имена файлов оригинала различаются регистром (`Csd01.xw`, `Vatar.XW`): пути внутри установки ищут
  `DataPath` и `ResourceManager.FindFile`, а не `Path.Combine` и маски `Directory.EnumerateFiles`;
- SDL2 называется иначе, чем в Windows: свои импорты `SDL2` работают после `SdlLibrary.Register`,
  функции OpenGL берутся через `SdlLibrary.GetProcAddress`;
- настройки, сохранения и журналы лежат в `~/.local/share/Reclave` (`UserDirectory`);
- окна с текстом ошибки нет: он остаётся в терминале и в журнале.

### Сборка под macOS

CI и выпуск используют Apple Silicon на раннере `macos-15`. Для локальной публикации нужны .NET SDK
и Xcode. Готовый `Layer.xnb` выпуск берёт из задания Windows и кладёт в `Content` рядом с программой.

```bash
dotnet publish src/Reclave.Desktop -c Release -r osx-arm64 -p:EnableMGCBItems=false -p:AutoRestoreMGCBTool=false
```

Минимальный FFmpeg собирается командой `bash tools/ffmpeg/build-minimal.sh ffmpeg-out osx-arm64`
с минимальной версией системы macOS 15. Упаковка проверяет архитектуру и минимальную версию macOS
у программы, FFmpeg и библиотек в распакованном ZIP. Клиент запускается из терминала командой
`./reclave`. Для тестов CI задаёт `SDL_VIDEODRIVER=dummy` и `ALSOFT_DRIVERS=null`, чтобы SDL не
открывал окна AppKit из фонового потока, а OpenAL обходился без звукового устройства.
