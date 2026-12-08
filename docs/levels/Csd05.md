# Csd05

Ролик тёмной кампании (D_Ver Investment — нет: `d_cs5`, локация Mansion). Один пусковой триггер запускает главный таймлайн `Master`, который ведёт камеры, анимацию и реплики Мордессы, эффекты телепортации, перенос игрока и парящий фолиант.

## Источник и роль карты

- **Файл:** `Sbz1/Worlds/Csd05.xw`, `RESOURCES=CSD05.xrs` (объект #0 `WORLDSPAWN`: только `CLASSNAME`, `RESOURCES`, `BSPMODELINDEX=0`).
- **Роль — ролик, подтверждено:** запись `*d_cs5` в [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg): `*location Mansion`, `*type cutscene`, `*music_atmosphere theme_mordessa2`, `*hidefrommap 1`, `*map csd05`, `*cutscene_spawncharacter 1`, `*cutscene_length 57`, `*cutscene_fadeoutduration 2`, `*cutscene_cameratarget Cam01`.
- **Точка старта:** один #40 `INFO_PLAYER_START` (`-796.1875,-688,-50.769904`). Герой появляется по `cutscene_spawncharacter`; камера — `Cam01` (#42) через механику `StartCutscene`.
- **Выходы/цели:** отсутствуют как объекты (нет `trigger_changeworld`, `fleezone`, чекпоинтов, `0x128;$game`). Завершение — по `cutscene_length` 57 с + затемнение 2 с (см. [game.md](../../analysis/gameplay/game.md)).
- **SERVERFLAGS:** ни у одного объекта ключа нет (данные выгрузки) — все 42 объекта создаются при любой маске сервера; сложность (`DIFFICULTY` → маска `S0`/`S2`) ни на что не влияет. Правила масок — [level-objects.md](../../analysis/formats/level-objects.md).

## Перепись объектов

Всего 71, удержано 42. Исключены из разбора 29 корневых `light` (весь свет карты). Префабов, флоры и `template_flora` в карте нет — в `ExcludedObjects` их нет, ссылок сценария на них нет.

| Класс | Кол-во | Индексы |
|---|---|---|
| `worldspawn` | 1 | #0 |
| `worldsky` (`SKY_INDOOR`, чёрный туман) | 1 | #1 |
| `static` (BSP 1, декор) | 1 | #2 |
| `ext_model` (`fire`, декор без сообщений) | 8 | #24–27, #29, #31, #34, #36 |
| `trigger_ext` | 1 | #39 |
| `info_player_start` | 1 | #40 |
| `engine_path` (таймлайны, камеры, эффекты) | 19 | #41–43, #45–59, #62 |
| `character` (`MordAnim`) | 1 | #44 |
| `item` (фолиант душ) | 1 | #60 |
| `sound` (фоновые/случайные, вне сценария) | 8 | #63–70 |

Явных `trigger*` — 1 (#39). Реле (`messagepipe`), дверей (`dynamic`/`mergedsolid`), порталов и выходов на карте нет. Весь сценарий — один `trigger_ext` + сеть `engine_path`.

## Каталог триггеров

### #39 — `TRIGGER_EXT`, безымянный, пуск ролика

- **Шаблон/класс:** `CLASSNAME=TRIGGER_EXT`, `TemplateChain=["TRIGGER_EXT"]` — прямой класс движка, `.xrg`-шаблона нет (проверено по [Templates.xrg](../../analysis/work/muse-levels/registry/Templates.xrg): такого шаблона нет). Семантика — [objects.md](../../analysis/gameplay/objects.md).
- **Объём/позиция:** `BSPMODELINDEX=2`, `ORIGIN=-832 -696 -40`. Старт игрока (#40) — в ~36 единицах, вывод: игрок появляется внутри или вплотную к объёму, ролик стартует сразу (точная геометрия подмодели 2 не проверялась).
- **Условие:** касание игроком объёма. `INTERSECTIONFLAGS=Player` (умолчание класса — `CHARACTER`): уведомления `0x03` приходят от объектов с флагом `PLAYER`, т.е. только от игроков, каждый физшаг, пока игрок внутри.
- **Исходящее:** `MESSAGE_INSTANT0="0x110;Master;1;"` — формат `КОД;ЦЕЛЬ;PARAM0;СТРОКА`: импульс `0x110` (IMPULSE) всем объектам с именем `Master` (единственное совпадение — #41, без учёта регистра), `P0=1`, отправитель — активатор (игрок), `P1` — владелец записи (#39). Ключей `TARGETS`/`IMPULSE` нет — импульс идёт только через `MESSAGE_INSTANT`.
- **Повторяемость:** `DELAY=-1` — срабатывает один раз; счётчик `-1` не тикает, отложенная часть не уходит, объект остаётся навсегда. `TRIGGERFLAGS` нет (умолчание 0: без `Once`/`Random`/`Destroyable`/`Waitspawn`), `INTERSECTOBJECTS`/`USE_RPGOBJECT`/`HITPOINTS`/`ACTIVE` нет — урон игнорируется, USE-ветки нет, адресовать его по имени нельзя (безымянный).

## Связанные объекты и сообщения

Порядок полей: `MESSAGE*` — `КОД;ЦЕЛЬ;PARAM0;СТРОКА`; `TIMEDMESSAGE*` — `t;КОД;ЦЕЛЬ;PARAM0;СТРОКА`; `TIMEDSOUND*` — `t, звук` (= `0x31` себе). Пустая цель — сам владелец; `$player` — ближайший игрок; `$activator` — отправитель Play-импульса. `RESOURCEDATA n` — номер элемента пути в ресурсах, не координата.

### #41 `Master` — главный таймлайн (`FLAGS=GamePhysics`, пути нет — чистый таймер)

| t, с | Сообщение (исходная строка) | Адресат | Расшифровка |
|---|---|---|---|
| 0 | `0x110;Cam01;1;` | #42 `Cam01` | Play последовательности 0; `$activator` Cam01 = игрок |
| 0 | `0x1017;MordAnim;0;Cutscenes\CSD_05:0` | #44 `MordAnim` | анимация ролика по имени, сдвиг 0 мс |
| 0 | `0x110;Spiral;1;` | #48 `Spiral` | запуск дыма и голосов |
| 3 | `0x110;Tele;1;` | #49 `Tele` | эффект телепортации |
| 4.6 | `0x110;PlayerPort;1;` | #50 `PlayerPort` | перенос игрока (ввоз) |
| 9.5 | `0x110;Mordessa;1;` | #43 `Mordessa` | реплика 243 |
| 15.7 | `0x110;Mordessa2;1;` | #54 `Mordessa2` | реплики 244–250 |
| 30 | `0x110;Mordessa3;1;` | #58 `Mordessa3` | реплики 81–90 |
| 45 | `0x110;Mordessa4;1;` | #59 `Mordessa4` | реплика 91 + звук |
| 50 | `0x110;Spiral2;1;` | #51 `Spiral2` | дым и голоса, дубль |
| 52 | `0x110;Tele2;1;` | #52 `Tele2` | эффект телепортации |
| 54 | `0x110;PlayerPortOut;1;` | #53 `PlayerPortOut` | перенос игрока (вывоз) |

### #42 `Cam01` — камера 1 + служебные сообщения (`TYPE=1`, `RESOURCEDATA=0`, `JUMP=14,Cam02`)

- `-17;0x128;$player;0;` — отрицательное время = уходит сразу при Play. `0x128` — «конец испытания», результат 0, но адресат `$player` (персонаж), а обработчик — только объект игры ([objects.md](../../analysis/gameplay/objects.md), [game.md](../../analysis/gameplay/game.md)): фактически no-op, квирк оригинала (тот же вопрос открыт в game.md для `Csd01–05`).
- `0;0x1008;$activator;0;` — `$activator` здесь игрок (отправитель Play от Master). Ветка запросов персонажа; ремейк трактует как `AiWorld.ScriptOnly=true`.
- `0;0x110;Master;1;` — Master уже играет, повторный `Play` на ходу игнорируется ([world.md](../../analysis/gameplay/world.md)): no-op.
- `JUMP 14,Cam02` — в тике `round(14·20)−1=279` шлёт #56 `Cam02` импульс 1 и дальше отдаёт его матрицу. Так сцеплены все камеры ролика.

### Камерная цепь и сироты

`Cam01` (#42, R0, J14) → `Cam02` (#56, R9, J13.5) → `Cam03` (#45, R1, J14) → `Cam05` (#47, R3, J6) → `Cam06` (#55, R8, без `JUMP` — держит до конца ролика). Вывод по временам `JUMP`: переходы ≈ t 14 / 27.5 / 41.5 / 47.5, хвост ≈ 9.5 с на `Cam06` (57 с по `cutscene_length`). `Cam04` (#46, R2, `J4,Cam05`) и `Cam07` (#57, R10) — сироты: на них нет ни `0x110`, ни `JUMP`-ссылок, в цепь они не входят (данные).

### #44 `MordAnim` — Мордесса-статист

`AI_SPECIAL_MORDESSA_ACT2` → `Ai_Mordessa` → `template_char` → `character` ([Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg)). `TARGETNAME=MordAnim`, `AI_ONSTART_PAUSE=1` (ИИ стоит; снятия пауз за ролик нет — ей не нужно, она ведётся `0x1017`/`0x100C` мимо поведения), `AI_USEFLAGS=shockwave+magicshield` (сужает шаблонные `shockwave+magicshield+combo` — `combo` снят). Посох `weapon_Staff_Mordessa` + `item_staff_shield`, диалог `Dlg_Mordessa` — из шаблонов. Входящих `AI_IMPULSE` (`0x111`) ей нет.

### Реплики Мордессы (`0x100C`, P0 — номер пункта `Dlg_Mordessa`)

- #43 `Mordessa`: `0;0x100c;MordAnim;243;csd05_01`.
- #54 `Mordessa2`: 244 (`csd05_02`) t=0; 246 t=3.5; 247 t=6.5 (адресат `Mordanim` строчными — совпадение без учёта регистра); 248 t=9.5; 250 t=12.5.
- #58 `Mordessa3`: 81 (`csd05_03`) t=0; 83 t=2.5; 85 t=5.5; 88 t=9; 90 t=12.
- #59 `Mordessa4`: 91 (`csd05_04`) t=0; `3;0x31;;0;ls15_08g` — звук `ls15_08g` от самого объекта #59 (пустая цель = владелец), точка рядом с Мордессой.
- Строки `csd05_01…04` уходят в данные сообщений; их использование кодом `0x100C` в этом разборе не установлено. Про реплики/челюсть/субтитры — [sound.md](../../analysis/engine/sound.md).

### Перенос игрока: #50 `PlayerPort` и #53 `PlayerPortOut` (оба `GamePhysics`, R5/R7, наборы одинаковые)

`0;0x100e;$player;1;` (ИИ-контроль вкл) → `0.05;0x111;$player;15;1` (призрак, `PHYS_GHOST`) → `0.1;0x111;$player;16;` (следовать за владельцем пути, режим 8 — «везти» игрока) → `0.15;0x111;$player;15;0` → `0.2;0x100e;$player;0;` (вернуть управление). Нумерация с разрывом (`TIMEDMESSAGE3` отсутствует) безвредна — уход по времени. Строки `1`/`0` у типа 15 — вывод: аргумент вкл/выкл, точное чтение для типа 15 точечно не подтверждено. Типы `0x111` — [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md). Разные `ORIGIN` — две точки переноса.

### Эффекты и фолиант

- #48 `Spiral` / #51 `Spiral2` (`TYPE=1`, MODEL-дым, R4/R6): `TIMEDSOUND` 0/0/3/5 — `forc_mord04a`, `forc_mord12a`, `forc_mord10a`, `forc_mord11a` (наборы одинаковые).
- #49 `Tele` / #52 `Tele2` (MODEL-частицы `DU=3.8`, без пути и сообщений): запускаются импульсом Master; точный механизм старта эмиссии не устанавливался.
- #62 `tjoff` (`GamePhysics+AutoStart+Loop`, `TYPE=1`, R11): `0;0x33;;0;stave_mag104c` — себе `SET_SOUND`, слот 0, повтор каждый виток. Стартует сам в первом тике, от триггера не зависит.
- #60 `PICKUP` (`pickup_tomeofsouls`, `NoFall`, `PARENT=tjoff`, ORIGIN совпадает с #62): фолиант едет по зацикленному пути 11 (парение; вывод по семантике `PARENT`). Подобрать некому — игрок под катсценой, `MSG_ONPICKUP` нет.

## Цепочки событий

1. **Старт:** спавн #40 → касание #39 → `0x110;Master;1`. Параллельно с первого тика: `tjoff` (звук посоха, парение фолианта), камера `Cam01` по `cutscene_cameratarget`.
2. **t=0:** `Cam01` Play (служебные `0x128`/`0x1008` + петля на Master), анимация `Cutscenes\CSD_05:0` на Мордессе, дым и голоса `Spiral`.
3. **t=3–4.6:** эффект `Tele`, ввоз игрока (`PlayerPort`: призрак → следование → возврат управления).
4. **t=9.5–45:** четыре блока реплик Мордессы (243 / 244–250 / 81–90 / 91), на t=48 звук `ls15_08g`.
5. **Камеры:** `Cam01→Cam02→Cam03→Cam05→Cam06` (≈14/27.5/41.5/47.5 с); `Cam04`, `Cam07` не участвуют.
6. **t=50–54.2:** `Spiral2`, `Tele2`, вывоз игрока (`PlayerPortOut`); **t=57** — конец ролика по `cutscene_length` + затемнение 2 с. Отдельного сообщения завершения ролик не шлёт.

Все именные адресаты разрешаются единственным совпадением; `$player`/`$activator` — спеццели, не отсутствующие объекты. Неразрешённых адресатов нет.

## Проблемы оригинала и расхождения ремейка

- **Данные:** `0x128;$player;0` с отрицательным временем (#42) — мимо обработчика (он у объекта игры); завершение идёт по `cutscene_length`. Дизайн ролика это переживает.
- **Данные:** петля `Cam01 → Master` (#42 TIMEDMESSAGE2) — Master уже играет, `Play` игнорируется.
- **Данные:** `Cam04`/`Cam07` — orphan-пути; разрыв нумерации `TIMEDMESSAGE3` у #50/#53 и `Mordanim` строчными — безвредны.
- **Существенное для ремейка:** `0x1017` (полнотелая анимация ролика `Cutscenes\CSD_05:0` на #44) — обработки `0x1017` в `src` не найдено (поиск по `0x1017` пуст; в [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs) есть только `CharacterAnimation` = `0x1024` по номеру). Без неё Мордесса не сыграет анимацию. По Р15 — чинить в ремейке.
- **Паритет есть:** `DELAY=-1`, `MESSAGE_INSTANT*`, маска `Player` — [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs); `TIMEDMESSAGE`/`JUMP`/`AutoStart`/`Loop` — [Attach.cs](../../src/Reclave.Game.Server/Attach.cs); `0x1008`/`0x100E`/`0x100C`/`0x111` — [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs), коды — [GameMessages.cs](../../src/Reclave.Game/GameMessages.cs); камера/тайминг ролика — `StartCutscene` в [GameObject.cs](../../src/Reclave.Game.Server/GameObject.cs); `PARENT` фолианта — база [ServerObject.cs](../../src/Reclave.Engine.Server/ServerObject.cs). Статический разбор runtime-паритет не доказывает.
- **Не установлено:** использование строк `csd05_0x` кодом `0x100C`; механизм старта эмиссии `Tele`/`Tele2`; точное чтение аргумента типа 15 `0x111`.

## Сценарии проверки (предложены, не выполнялись)

1. **Автозапуск:** загрузить карту → в первом тике `tjoff` играет (звук `stave_mag104c`, фолиант движется по пути 11), `MordAnim` стоит на паузе, камера `Cam01`.
2. **Пуск:** появление на #40 → #39 однократно шлёт `Master` 1; повторные касания ничего не дают (`DELAY=-1`).
3. **t=0–5:** у `MordAnim` идёт `Cutscenes\CSD_05:0`; слышны `forc_mord*` от `Spiral`; на t=3 эффект `Tele`, на t=4.6 игрок переносится `PlayerPort` (призрак → следование → возврат).
4. **Реплики:** на t=9.5/15.7/30/45 стартуют блоки 243/244–250/81–90/91 с субтитрами `Dlg_Mordessa`; на t=48 звук `ls15_08g` из точки #59.
5. **Камеры:** переходы ≈14/27.5/41.5/47.5 с по цепи до `Cam06`; `Cam04`/`Cam07` в кадре не появляются.
6. **Финал:** t=50/52/54 — `Spiral2`, `Tele2`, `PlayerPortOut`; t=57 — конец ролика и затемнение 2 с; `0x128;$player;0` ни на что не влияет.

## Источники

Первичная выгрузка: [Csd05.json](../../analysis/work/muse-levels/worlds/Csd05.json), компактное представление [Csd05-scenario.txt](../../analysis/work/muse-levels/worlds/Csd05-scenario.txt). Шаблоны: [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg), [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg), [Templates.xrg](../../analysis/work/muse-levels/registry/Templates.xrg). Семантика: [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md), [character.md](../../analysis/gameplay/character.md), [game.md](../../analysis/gameplay/game.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), [sound.md](../../analysis/engine/sound.md), [level-objects.md](../../analysis/formats/level-objects.md).
