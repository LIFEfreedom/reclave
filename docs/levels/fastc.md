# fastc

Источник: `Sbz1/Worlds/fastc.XW` ([fastc.json](../../analysis/work/muse-levels/worlds/fastc.json), [fastc-scenario.txt](../../analysis/work/muse-levels/worlds/fastc-scenario.txt)). Ресурсы мира: `RESOURCES=fastc.xrs` (#0 `WORLDSPAWN`, `BSPMODELINDEX=0`).

Роль карты — **тестовая (вывод)**. Подтверждено: записи `*map fastc` в [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) нет (проверен полный список `*map`); целей (`0x128`), выходов (`trigger_exit`), чекпоинтов, врагов и предметов в retained-наборе нет. Карта крошечная (21 объект), рядом лежит такой же минимальный `Fast.XW` без триггеров ([Fast-scenario.txt](../../analysis/work/muse-levels/worlds/Fast-scenario.txt)). Содержимое — касание-зона спавна, отстреливаемая мишень и таймлайн с именем `cutscene`: вероятнее всего, проверка связки «разрушаемая цель → катсцена» (вывод). Расшифровка имени `fastc` не установлена.

Старт/выходы/цели (данные): одна точка старта #1 `INFO_PLAYER_START` (`ORIGIN 384,0,0`, `ANGLES 0,0,180`, ключа `TEAM` нет → −1, см. [world.md](../../analysis/gameplay/world.md)); одна камера #4 `INFO_INTERMISSION`; выходов и целей нет.

Режим/сложность: ни у одного объекта нет `SERVERFLAGS` → значение 255, все объекты создаются во всех режимах; бит `S2`/сложность ни на что не влияют ([level-objects.md](../../analysis/formats/level-objects.md)).

## Перепись

Всего 21 объект, retained 8: `worldspawn` 1 (#0), `info_player_start` 1 (#1), `worldsky` 1 (#3 `SKY_INDOOR`), `info_intermission` 1 (#4), `trigger_ext` 2 (#14, #16), `dynamic` 1 (#15), `engine_path` 1 (#18). Явных `trigger*`: 2, оба `trigger_ext`, оба без `Once`/`Random`/`DELAY`/`WAIT`.

Исключено из выгрузки (вне границ разбора): корневые `light` 1 и `prefab` 12. Ссылки сценариев внутрь префабов ниже помечены как внешние, а не сломанные. В retained-наборе нет `trigger_message`, `trigger_destroy`, реле/`messagepipe`, телепортов, NPC, эмиттеров и порталов.

Общая семантика кодов/ключей — [objects.md](../../analysis/gameplay/objects.md), пути — [world.md](../../analysis/gameplay/world.md), старт — [world.md](../../analysis/gameplay/world.md), кампания — [game.md](../../analysis/gameplay/game.md).

## Каталог триггеров

### #14 `TRIGGER_EXT` (безымянный) — зона спавна

- Данные: `BSPMODELINDEX=1`, `ORIGIN 156.000000 -188.000000 36.000000`; `TARGETNAME`, `TRIGGERFLAGS`, `INTERSECTIONFLAGS`, `DELAY`, `TARGETS`/`IMPULSE`, `PHYSMODEL` отсутствуют.
- Наследованные умолчания (класс `CWObject_Trigger_Ext`, `GC:1006C3E0`, разбор `GC:1006D2F0`): `INTERSECTIONFLAGS=CHARACTER`, флаги 0, `DELAY=0`.
- Активация (проверено по [objects.md](../../analysis/gameplay/objects.md)): касание — любой персонаж (включая игрока) в объёме подмодели 1; бита `USE` нет → ветка использования не проверяется; `INTERSECTOBJECTS` нет → имён не фильтрует. Безымянный — внешний `0x110` по имени невозможен.
- Исходящие (текст-скрипт, формат `КОД;ЦЕЛЬ;PARAM0;СТРОКА`, разбор `GC:100261E0`):
  - `MESSAGE_INSTANT0 = "0x100b;ballista;0;"` → `SPAWN` (0x100B) всем объектам с именем `ballista` (без учёта регистра), `P0=0` (≥0 — появиться/снять `waitspawn`); отправитель — владелец (#14), `P1` — активатор (инверсия не-`0x110`, `GC:10026850`).
  - `MESSAGE_INSTANT1 = "0x100b;c3;0;"` → то же для `c3`. Порядок — порядок ключей (`Random` нет).
- Адресаты: `ballista`, `c3` **не найдены в retained-наборе — внешние к разбору** (вероятно, внутри 12 исключённых префабов; ср. шаблон `PREFAB_BALLISTA` в [level-objects.md](../../analysis/formats/level-objects.md)). Не объявляются отсутствующими.
- Повторяемость: `DELAY=0` без `Once` — срабатывание на **каждое** уведомление о пересечении, т.е. каждый физшаг, пока персонаж внутри. Повторный `SPAWN` идемпотентен.

### #16 `TRIGGER_EXT` (безымянный) — разрушаемая мишень-реле

- Данные: `TRIGGERFLAGS=Destroyable`, `INTERSECTIONFLAGS=0`, `AUTOTARGETNAME=§Ltarget_d_iellon_3`, `BSPMODELINDEX=3`, `ORIGIN -1084.000000 0.000000 100.000000`; `TARGETNAME`, `HITPOINTS`, `MINDAMAGE`/`MAXDAMAGE`, `MESSAGE_DAMAGED`, `LINKEDTRIGGERS` отсутствуют.
- Умолчания класса: `HITPOINTS=5`, `MINDAMAGE=0`, `MAXDAMAGE=−1` (без колпачка), `SPECIALDAMAGE=0` (любой тип), `DELAY=0`.
- Активация (проверено): касаний не замечает (`INTERSECTIONFLAGS=0` — чистое реле по касанию), но как `Destroyable` поражается снарядами и получает урон `0x101`/`0x102` (`GC:1006CF30`); засчитывается любой урон > 0. Безымянный — внешний `0x110`/`0x5003` по имени невозможен; в границах разбора активация **только уроном** (запуск извне — огонь игрока).
- При нулевой прочности: срабатывание → мгновенные сообщения → `0x5003` связанным (нет) → самоудаление. Несмертельный урон: `MESSAGE_DAMAGED` нет — видимого эффекта нет.
- Исходящие:
  - `MESSAGE_INSTANT0 = "0x110;destroy;1;"` → `IMPULSE p=1` объекту #15 (`TARGETNAME=destroy`); отправитель — активатор (при разрушении — атакующий, вывод), `P1` — #16.
  - `MESSAGE_INSTANT1 = "0x110;cutscene;1;"` → `IMPULSE p=1` объекту #18 (`TARGETNAME=cutscene`).
- `AUTOTARGETNAME` (проверено): непустое + `Destroyable` → цель автоприцела (ответ на `0x134`); `§L` — ключ строковой таблицы ([gui.md](../../analysis/engine/gui.md)); хранится в верхнем регистре, ≤31 символа (тут 19). Та же метка стоит на однотипных `Destroyable`+маска 0 триггерах `autotargetkill` в The_Guardian ([The_Guardian-scenario.txt](../../analysis/work/muse-levels/worlds/The_Guardian-scenario.txt)) — **вывод: #16 скопирован из тех наработок**.
- Повторяемость: одноразовый — срабатывание здесь всегда через разрушение, а разрушение удаляет объект.

## Связанные объекты

- #15 `DYNAMIC` (`TARGETNAME=destroy`, `RESOURCEDATA=0`, `BSPMODELINDEX=2`, `FLAGS=GamePhysics`, `UNSTABLE=1`, `ORIGIN -1120.000000 0.000000 96.000000`, рядом с #16). Принимает `0x110 p=1` → `Play` последовательность `p−1=0` (`GC:1001CA10`; dynamic играет последовательность как семейство путей, [world.md](../../analysis/gameplay/world.md)). `RESOURCEDATA=0` — элемент пути 0, не координата. Родителя `mergedsolid` нет и `waitspawn` нет — твёрдый и видимый с появления; `UNSTABLE` — параметр офлайн-симуляции обломков, на рантайм не влияет (гипотеза в [world.md](../../analysis/gameplay/world.md)).
- #18 `ENGINE_PATH` (`TARGETNAME=cutscene`, `RESOURCEDATA=1`, `ORIGIN -937.326252,397.676075,218.829241`, `ANGLES -0.00001,-29.387482,129.86823`, без `BSPMODELINDEX`). Принимает `0x110 p=1` → `Play(0)`; таймлайн (`GC:10019150`, серверный тик идёт и без `gamephysics`):
  - `TIMEDMESSAGE0 = "0;0x1008;$player;0;"` → в `t=0`: код `0x1008`, `P0=0`, цель `$player` — **ближайший** к #18 игрок (не отсутствующий объект).
  - `TIMEDMESSAGE1 = "3;0x1009;$player;0;"` → в `t=3` с: код `0x1009` тому же игроку.
  - `0x1008`/`0x1009`: ветки персонажа в `GC:10152EE0` (`CWObject_Character__v19`, см. [GameClasses.dll.funcs.tsv](../../analysis/work/ida/GameClasses.dll.funcs.tsv)) → слоты `+192`/`+196` = `GC:1014B4E0`/`GC:1014C930` (проверено по [GameClasses.dll.vtables.tsv](../../analysis/work/ida/GameClasses.dll.vtables.tsv) и [GameClasses.dll.c](../../analysis/ida/GameClasses.dll.c)); `1014C930` также выполняется в конце ролика ([game.md](../../analysis/gameplay/game.md), `timeleap 0`). Ремейк трактует пару как вкл/выкл режима катсцены (`ScriptOnly`, [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs):844-845). **Вывод: «старт/конец катсцены» (заморозка ИИ на 3 с); точная побайтовая семантика оригинала не установлена.** Без `loop`/`autoreset` — однократный прогон до конца.

## Цепочки

1. Касание → спавн (внешний): персонаж входит в объём #14 → `SPAWN` → `ballista`, `c3` (адресаты вне границ разбора, исход — по их данным). Повтор каждый шаг внутри зоны.
2. Расстрел → разрушение → катсцена (полная, одноразовая): суммарные 5 ед. урона по #16 → `IMPULSE p=1` → #15 играет sequence 0 (анимация/разлёт обломка) **и** #18 играет sequence 0 → `t=0`: `0x1008` ближайшему игроку (режим катсцены вкл) → `t=3`: `0x1009` (выкл); #16 удалён. Циклов и разрывов в границах разбора нет; внешних запусков кроме огня игрока не требуется.

Прекэш (данные, [objects.md](../../analysis/gameplay/objects.md)): при появлении мира оба триггера рассылают свои записи внутри `0x32` адресатам (`GC:10026490`).

## Особенности оригинала и ремейк

- Данные: #14 без `Once` шлёт `SPAWN` каждый шаг внутри зоны — особенность семантики `DELAY=0`, не ошибка; здесь безопасно (идемпотентность).
- Данные: #15 — одиночный `dynamic` без `mergedsolid`: виден и твёрд с начала, цепочка его анимирует, а не «проявляет обломки».
- Вывод: метка `§Ltarget_d_iellon_3` указывает на копирование #16 из наработок The_Guardian.
- Ремейк покрывает всё существенное для карты: контейнер `MESSAGE_INSTANT`, флаги, `INTERSECTIONFLAGS`, `HITPOINTS=5` по умолчанию, верхний регистр `AUTOTARGETNAME` ([TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs)); hex-коды, `$player`-ближайший, инверсия отправителя ([SimpleMessage.cs](../../src/Reclave.Engine.Server/SimpleMessage.cs)); `dynamic` как путь, `TIMEDMESSAGE`, `Play(p−1)` ([GameServerClasses.cs](../../src/Reclave.Game.Server/GameServerClasses.cs):99, [Attach.cs](../../src/Reclave.Game.Server/Attach.cs)); `0x1008`/`0x1009` → `ScriptOnly` ([CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs):844-845). Материальных расхождений для сценариев этой карты не найдено. Статический разбор runtime-паритет не доказывает.

## Проверки (предложены, НЕ выполнены)

1. Исходно: игрок на старте. Действие: подойти к (156,−188,36). Ожидается: #14 шлёт `0x100B` → `ballista`/`c3` появляются или активируются (смотреть по префабам).
2. Исходно: игрок стоит внутри объёма #14. Действие: ждать. Ожидается: повторные `SPAWN` без ошибок/двойных спавнов.
3. Исходно: #16 цел (HUD-метка `target_d_iellon_3` в прицеле — локализованная). Действие: нанести суммарно ≥5 урона. Ожидается: #15 анимируется, у ближайшего игрока 3 с режима катсцены, #16 исчезает.
4. Исходно: #16 цел. Действие: нанести 1–4 урона суммарно. Ожидается: сообщений нет, мир не меняется.
5. Исходно: #16 разрушен. Действие: досмотреть 3 с. Ожидается: `0x1008` в `t=0`, `0x1009` в `t=3`, повторного прогона без нового импульса нет.
6. Исходно: любая сложность/режим. Действие: загрузить карту. Ожидается: все 8 объектов на месте (`SERVERFLAGS` нигде нет).
