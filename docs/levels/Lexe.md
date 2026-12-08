# Lexe

## Источник и роль

- Источник: Sbz1/Worlds/Lexe.XW, OBJECTATTRIBS, ресурсы Lexe.xrs (WORLDSPAWN #0, BSPMODELINDEX 0).
- Роль: арена выживания тёмной кампании, подтверждено реестром.
- Записи [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg):
  - d_c3_1, строки 1019-1032: location Lexe, type Survival, map lexe, награда challenge:d_c3_2,gold:300.
  - d_c3_2, строки 1034-1047: location Lexe, type Survival, map lexe, награда challenge:d_c3_3,gold:500.
  - d_c3_3, строки 1049-1062: location Lexe, type Survival, map lexe, награда gold:800.
  - Локация Lexe, строки 133-137: position 580,390, иконка GUI_Ic2_Challenge.
  - Музыка всех трёх: dark_03_a / dark_03_b; персонажи: assassin+berserker+sorceress+wolfrider+bombardier+lich+feticia+stonegnome.
- Это не миссия с выходом, не ролик и не frontend. В статике нет game_trigger_exit, trigger_changeworld, fleezone, checkpoint, сообщений 0x128/0x129/0x12A.
- Цель задаёт код выживания: перебить все волны, см. [game.md](../../analysis/gameplay/game.md).
- Точки старта, все 8: #74, #131, #132, #133, #134, #135, #136, #137. Выходов нет.
- SERVERFLAGS: ни у одного из 47 объектов ключа нет. Данные. Значит маска 0xFF, объекты создаются при любой сложности и любом SPAWNTYPE. Проверено по [objects.md](../../analysis/gameplay/objects.md) и [level-objects.md](../../analysis/formats/level-objects.md).
- Небо #2: SKY_INDOOR, SKY_EDM6, туман 0..5000, цвет 0xff0c0c18.

## Перепись

- Всего 138, удержано 47, исключён 91 корневой light. Данные выгрузки.
- Классы удержания: worldspawn 1, worldsky 1, model 20, trigger_ext 11, engine_path 5, info_player_start 8, func_userportal 1.
- Явных trigger*: 11, все trigger_ext. Других триггеров, реле, messagepipe, teleportcontroller, objanim в удержании нет.
- Свет, флора и префабы не входят в разбор. 20 model — факелы LIGHT_RAGTORCH и чаши LIGHT_STANDBOWL1 — далее не детализируются. Вложенные триггеры факелов не разворачивались.
- TARGETNAME в границах разбора, без учёта регистра: door_1 #42, door_2 #41, door_3 #75, door_4 #87, door_5 #102, door_5_up #103.

## Каталог trigger_ext

Общее для всех 11 индексов 31, 32, 43, 44, 77, 78, 88, 89, 104, 105, 130. Данные.

- CLASSNAME TRIGGER_EXT, цепочка TRIGGER_EXT, класс trigger_ext. Шаблона TRIGGER_EXT в реестре нет, наследования нет.
- TARGETNAME отсутствует у всех 11, все безымянные. Прямой адресации к ним нет.
- PHYSMODEL, MODEL, TARGET, TARGETS, IMPULSE, MODE, ACTIVE, WAIT, DELAY, INTERSECTIONFLAGS, INTERSECTOBJECTS, HITPOINTS, MINDAMAGE, MAXDAMAGE, USE_RPGOBJECT отсутствуют.
- Умолчания из класса, см. [objects.md](../../analysis/gameplay/objects.md):
  - объём из BSPMODELINDEX, маска CHARACTER, без USE и без Waitspawn;
  - условие: касание объектом CHARACTER, включая героя и ИИ-персонажей;
  - TRIGGERFLAGS 0, DELAY 0, без Random, без Destroyable;
  - срабатывание: слот 29 GC:0x1006C8D0, сообщения MESSAGE_INSTANT в порядке ключей;
  - повтор: каждое уведомление, пока объект внутри. Уведомления идут каждый шаг, см. [physics.md](../../analysis/engine/physics.md).
  - вход 0x110 тоже вызвал бы срабатывание, но безымянные триггеры никто не адресует.
- Формат MESSAGE_INSTANT: КОД;ЦЕЛЬ;PARAM0;СТРОКА. Разбор GC:0x100261E0, отправка GC:0x10026850.
- У 0x110 отправитель — активатор, Param1 — владелец записи. Цель-имя ищется без учёта регистра.

### Объёмы и сообщения

| # | Дверь | P0 | BSP |
|---:|---|---|---:|
| 31 | door_1 | 1 | 1 |
| 32 | door_1 | 2 | 2 |
| 43 | door_2 | 2 | 5 |
| 44 | door_2 | 1 | 6 |
| 77 | door_3 | 1 | 8 |
| 78 | door_3 | 2 | 9 |
| 88 | door_4 | 1 | 11 |
| 89 | door_4 | 2 | 12 |
| 104 | door_5 | 2 | 14 |
| 105 | door_5 | 1 | 15 |
| 130 | bt+bt_part | 1 | 16 |

| # | ORIGIN | Флаги | Повтор |
|---:|---|---|---|
| 31 | 400 344 108 | нет | всегда |
| 32 | 356 344 108 | нет | всегда |
| 43 | 220 -376 102 | нет | всегда |
| 44 | 180 -376 102 | нет | всегда |
| 77 | -212 152 46 | нет | всегда |
| 78 | -252 152 46 | нет | всегда |
| 88 | -140 -540 116 | нет | всегда |
| 89 | -100 -540 116 | нет | всегда |
| 104 | 30 180 46 | нет | всегда |
| 105 | 30 220 46 | нет | всегда |
| 130 | -273 -80 7 | Once | один раз |

Исходные строки и расшифровка:

- #31: 0x110;door_1;1; — импульс 1 двери door_1, играть последовательность 0.
- #32: 0x110;door_1;2; — импульс 2 двери door_1, играть последовательность 1.
- #43: 0x110;door_2;2; — импульс 2 двери door_2, последовательность 1.
- #44: 0x110;door_2;1; — импульс 1 двери door_2, последовательность 0.
- #77: 0x110;door_3;1; — импульс 1 двери door_3, последовательность 0.
- #78: 0x110;door_3;2; — импульс 2 двери door_3, последовательность 1.
- #88: 0x110;door_4;1; — импульс 1 двери door_4, последовательность 0.
- #89: 0x110;door_4;2; — импульс 2 двери door_4, последовательность 1.
- #104: 0x110;door_5;2; — импульс 2 двери door_5, последовательность 1.
- #105: 0x110;door_5;1; — импульс 1 двери door_5, последовательность 0.
- #130, Once: 0x110;bt;1; и 0x110;bt_part;1; — импульс 1 двум целям, затем самоудаление. Адресаты в удержании не найдены, см. ниже.

Значение P0 для пути: 0 стоп, 1 и больше играть P0-1, -1 сброс, -2 назад, -3 в конец. GC:0x1001CA10, см. [world.md](../../analysis/gameplay/world.md).

## Двери, портал, старты

Пять engine_path, все с FLAGS GamePhysics+AutoReset+AutoReverse+BlockNav, LIGHTINGMODE 1, ATTACH равен ORIGIN. Без autostart, loop, pushing, waitspawn.

- #42 door_1: BSP 4, путь 1, ORIGIN 378 368 110.
- #41 door_2: BSP 3, путь 0, ORIGIN 202 -400 102.
- #75 door_3: BSP 7, путь 2, ORIGIN -234 176 46.
- #87 door_4: BSP 10, путь 3, ORIGIN -118 -564 116.
- #102 door_5: BSP 13, путь 4, ORIGIN 6 202 46, плюс USERPORTAL door_5_up.

RESOURCEDATA 0..4 — номер элемента запечённого пути, не координата и не runtime индекс. Формат в [paths.md](../../analysis/formats/paths.md).

TIMEDMESSAGE: t;КОД;ЦЕЛЬ;PARAM0;СТРОКА. Здесь код всегда 0x31 PLAY_SOUND себе, звук в точке двери. Сортировка GC:0x100177A0, доставка GC:0x10019150.

- door_2 #41: 0;0x31;;0;door_mt02op / 0;0x31;;0;door_mt03mv1 / 2.3;0x31;;0;door_mt03mv1 / 0.3;0x31;;0;door_mt02opcl / 2.6;0x31;;0;door_mt02cl.
- door_1 #42: 0;0x31;;0;door_mt02opcl / 0;0x31;;0;door_mt02mv1 / 2.3;0x31;;0;door_mt02mv1 / 0.3;0x31;;0;door_mt02opcl / 2.6;0x31;;0;door_mt03cl.
- door_3 #75: 0;0x31;;0;door_mt02op / 0;0x31;;0;door_mt01mv2 / 2.3;0x31;;0;door_mt01mv2 / 0.3;0x31;;0;door_mt02opcl / 2.6;0x31;;0;door_mt02cl.
- door_4 #87: 0;0x31;;0;door_mt02op / 0;0x31;;0;door_mt02mv2 / 2.3;0x31;;0;door_mt02mv2 / 0.3;0x31;;0;door_mt02opcl / 2.6;0x31;;0;door_mt02cl.
- door_5 #102: 0;0x31;;0;door_wd02op / 0;0x31;;0;door_wd01mv2 / 2.3;0x31;;0;door_wd01mv2 / 0.3;0x31;;0;door_wd02opcl / 2.6;0x31;;0;door_wd02cl.

Порядок по времени: 0, 0, 0.3, 2.3, 2.6. Метки mt — металл, wd — дерево у door_5. Вывод по именам звуков.

Портал:

- #103 FUNC_USERPORTAL: TARGETNAME door_5_up, USERPORTAL 1, ORIGIN 30,202,54.
- Каждый Play стоящей door_5 открывает портал, конец с AutoReset закрывает. Влияет только на отсечение у клиента, см. [world.md](../../analysis/gameplay/world.md).

Старты info_player_start:

- #74 INFO_START_LIGHT: -496,-68,-8, без ANGLES, TEAM 0 по шаблону.
- #131 INFO_START_LIGHT: 568,288,56, ANGLES 0,0,180, TEAM 0.
- #132 INFO_START_LIGHT: 200,152,0, ANGLES 0,0,135, TEAM 0.
- #133 INFO_START_LIGHT: -24,264,-4, без ANGLES, TEAM 0.
- #134 INFO_START_LIGHT: 636,40,32, ANGLES 0,0,180, TEAM 0.
- #135 INFO_PLAYER_START: 456,-364,16, ANGLES 0,0,270, TEAM по умолчанию -1.
- #136 INFO_START_LIGHT: -368,-520,32, ANGLES 0,0,315, TEAM 0.
- #137 INFO_START_LIGHT: -352,176,-8, ANGLES 0,0,90, TEAM 0.
- Шаблон info_start_light в [Templates.xrg](../../analysis/work/muse-levels/registry/Templates.xrg) задаёт TEAM 0. У INFO_PLAYER_START шаблона нет.

## Цепочки

- Касание #31 → 0x110 P0 1 → door_1 #42 → Play 0 → звуки door_1 → AutoReset в конце. Рядом #32 даёт Play 1 той же двери.
- Касание #44 → 0x110 P0 1 → door_2 #41 → Play 0. Рядом #43 даёт Play 1.
- Касание #77 → door_3 Play 0; #78 → door_3 Play 1.
- Касание #88 → door_4 Play 0; #89 → door_4 Play 1.
- Касание #105 → door_5 Play 0 + открыть door_5_up; #104 → door_5 Play 1 + открыть door_5_up; конец закрывает портал.
- Play на ходу ничего не меняет, даже для другой последовательности. GC:0x10017610.
- Блокировка без pushing: с AutoReverse дверь разворачивается; большой заблокированный шаг без урона делает её проницаемой до освобождения места. Проверено по [world.md](../../analysis/gameplay/world.md).
- Касание #130 → 0x110 к bt и bt_part → самоудаление. Продолжение цепи не установлено: адресатов нет в удержании.
- Циклов, реле и ветвлений в статике нет. Внешнего запуска дверей, кроме касаний, нет.

## Survival: волны и победа

Статика выше — только двери и старты. Волны создаёт код кампании, не trigger*. Тик GC:0x10044025, появление GC:0x100437E5, выбор точки GC:0x10040455.

Состав из Campaign.xrg, строки 1030, 1045, 1060. survival_timelimit 60 кодом не используется.

- d_c3_1: волна 1 (3): Ai_boarrider_L1 x2 + Ai_engineer_L1 x1. Волна 2 (3): Ai_huntress_L2 x2 + Ai_boarrider_L2 x1. Волна 3 (4): Ai_huntress_L2 x2 + Ai_engineer_L2 x1 + Ai_boarrider_L2 x1. Волна 4 (4): Ai_boarrider_L3 x1 + Ai_druid_L3 x1 + Ch_engineer_L3 x2.
- d_c3_2: волна 1 (3): Ch_engineer_L3 x1 + Ai_huntress_L2 x1 + Ai_druid_L2 x1. Волна 2 (4): Ch_engineer_L3 x1 + Ai_boarrider_L2 x2 + Ai_huntress_L2 x1. Волна 3 (4): Ch_engineer_L3 x1 + Ai_druid_L2 x1 + Ai_huntress_L2 x2. Волна 4 (4): Ch_engineer_L3 x2 + Ch_boarrider_L3 x2.
- d_c3_3: волна 1 (4): Ch_engineer_L3 x1 + Ch_boarrider_L3 x2 + Ai_druid_L3 x1. Волна 2 (4): Ch_boarrider_L3 x2 + Ch_engineer_L3 x1 + Ch_Knight_L3 x1. Волна 3 (4): Ch_boarrider_L3 x1 + Ch_Knight_L3 x2 + Ai_huntress_L3 x1. Волна 4 (5): Ch_Knight_L3 x2 + Ch_boarrider_L3 x1 + Ai_wizard_L3 x2.
- Шаблоны Ai_* найдены в Tpl_AICharacters.xrg, Ch_* в TplChallenge.xrg. Данные.
- Победа — перебиты все волны; поражение — гибель героя. Табло считает волны. Подробно в [game.md](../../analysis/gameplay/game.md).

## Проблемы и ремейк

- Данные: цели bt и bt_part из #130 отсутствуют в индексе TARGETNAME. Исключён только свет, поэтому в границах разбора адресаты необнаружены. Не объявлять сломанными.
- Данные: стартов с TEAM 1 нет. Код выживания сначала ищет свободные точки с TEAM 1. Fallback при их отсутствии не установлен.
- Данные: имена звуков дверей смешивают семейства mt01/mt02/mt03 и wd. Оставлено как дизайн, не ошибка.
- Проверено по коду: trigger_ext без DELAY срабатывает на каждое уведомление; Once с DELAY 0 удаляется после первого огня. GC:0x1006C8D0, GC:0x1006C750.
- Проверено по коду: импульс 1/2 у пути — Play последовательности 0/1. GC:0x1001CA10.
- Ремейк: [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs) покрывает MESSAGE_INSTANT, Once, маску CHARACTER по умолчанию, объём BSP и прекэш. [Attach.cs](../../src/Reclave.Game.Server/Attach.cs) покрывает импульсы Play, AutoReset/AutoReverse/BlockNav/GamePhysics, таймлайн TIMEDMESSAGE и USERPORTAL. Существенных расхождений для этой карты не видно.
- Статический разбор не доказывает runtime parity. По Р15 чинить здесь нечего, кроме пометки необнаруженных целей.

## Проверки

Предложенные проверки, здесь не выполнены.

1. Исходно door_1 стоит. Войти в объём #31. Ожидается 0x110 P0 1, Play 0, звуки начала door_1.
2. Исходно door_1 стоит. Войти в объём #32. Ожидается Play 1 той же двери.
3. Исходно door_5 стоит, портал door_5_up закрыт. Войти в #105, затем дождаться конца. Ожидается открытие на Play и закрытие в конце.
4. Поставить персонажа в створ door_3, войти в #77. Ожидается AutoReverse при блокировке.
5. Войти в #130 один раз. Ожидается два импульса к bt/bt_part и исчезновение триггера. Повторный вход ничего не даёт.
6. Запустить d_c3_1. Перебить волну 1. Ожидается появление волны 2 из 3 противников, победа только после волны 4.

## Источники

- Выгрузка: [Lexe.json](../../analysis/work/muse-levels/worlds/Lexe.json), компакт: [Lexe-scenario.txt](../../analysis/work/muse-levels/worlds/Lexe-scenario.txt), волны: [Lexe-survival.json](../../analysis/work/muse-levels/worlds/Lexe-survival.json).
- Реестр: [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg), [Templates.xrg](../../analysis/work/muse-levels/registry/Templates.xrg).
- Механика: [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md), [game.md](../../analysis/gameplay/game.md), [paths.md](../../analysis/formats/paths.md), [level-objects.md](../../analysis/formats/level-objects.md), [physics.md](../../analysis/engine/physics.md), [server.md](../../analysis/engine/server.md).
- Ремейк: [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs).
- Адреса: GC:0x100261E0, GC:0x10026850, GC:0x1006C8D0, GC:0x1006C750, GC:0x1006CC10, GC:0x1001CA10, GC:0x10017610, GC:0x100177A0, GC:0x10019150, GC:0x100437E5, GC:0x10044025, GW:0x100B68E0.

## Уточнение: настройки противников Survival

Проверенное вызывающей стороной условие создания волн: `GC:0x100437E5` после создания каждого противника отправляет `0x111` с импульсом `98` (personality=Berserker) и импульсом `42` (`AI_AWARENESS=16000`). Эти значения переопределяют настройки шаблона; враг учитывается контроллером волны до смерти (`0x1002`, опрос `GC:0x10044025`). Переход к следующей волне и итоговая победа задаются кодом кампании, не дополнительным объёмом `trigger*`. Источники: [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg), [game.md](../../analysis/gameplay/game.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md). Второй запуск Muse не выполнялся; игровые проверки здесь не проводились.
