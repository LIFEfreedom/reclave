# Csl01

Ролик светлой кампании: королева Эйлиндел обращается к Собранию, принцесса Джасиндра рядом. Один пусковой триггер, мастер-таймлайн, цепочка из четырёх камер и семь подчинённых таймлайнов реплик и звука. Боя, дверей, ключей и выходов нет.

## Источник и роль карты

- Источник: Sbz1/Worlds/Csl01.xw (поле Source выгрузки); WORLDSPAWN: RESOURCES=CSL01.xrs, BSPMODELINDEX=0. Первичная выгрузка: [Csl01.json](../../analysis/work/muse-levels/worlds/Csl01.json), компактное представление: [Csl01-scenario.txt](../../analysis/work/muse-levels/worlds/Csl01-scenario.txt).
- Роль — ролик (cutscene), подтверждено записью `l_cs01` в [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg): `*location Celenheim`, `*type cutscene`, `*hidefrommap 1`, `*map csl01`, `*cutscene_spawncharacter 1`, `*cutscene_length 88`, `*cutscene_fadeoutduration 2`, `*cutscene_cameratarget Cam01`, `*music_atmosphere theme_celenheim`. Не миссия: целей, врагов и условий победы/поражения на карте нет.
- Связь кампании (данные): испытание `l_m2` (Iellon_Outpost_L) имеет `*cutscene_win l_cs01` — ролик играется после победы во 2-й миссии света. Завершение ролика — по таймеру кампании (88 с), на карте завершающих сообщений нет.
- Точка старта одна: #29 INFO_PLAYER_START, ORIGIN `184,-160,-220`, ANGLES `0,0,180`. Выходов нет: нет trigger_changeworld, exit, телепортов, сообщений 0x128.
- SERVERFLAGS: ни у одного из 38 retained-объектов ключа нет (проверено по JSON) — умолчание 0xFF, все сложности одинаковы. Маска S0/S2 и цена чекпоинтов здесь ни на что не влияют; DIFFICULTY на ИИ не влияет вовсе ([ai.md](../../analysis/gameplay/ai.md)).

## Перепись

Raw=56, исключено 18 корневых light, retained=38: worldspawn 1, model 12, info_player_start 1, worldsky 1, character 10, engine_path 12, trigger_ext 1. Явных trigger\*=1 (#43). trigger/trigger_message/trigger_destroy/trigger_damage/trigger_teleport/messagepipe/messagebranch/objanim/teleportcontroller/emitter/порталов/дверей/ключей — нет в переписи классов.

Исключения разбора: 18 корневых light (вне выгрузки); 12 моделей LIGHT_STANDBOWL2 (#1–6, 12–14, 17, 27, 28; цепочка LIGHT_STANDBOWL2 > TEMPLATE_TORCHSMALL > MODEL) — декор факелов, их вложенные свет/урон не разворачиваются; #30 SKY_INDOOR (Sky_Elm3b, туман 0/1792) — служебный. Все выводы ниже — в границах разбора, без префабов.

## Каталог триггеров

### #43 TRIGGER_EXT (безымянный, единственный)

- CLASSNAME=TRIGGER_EXT → trigger_ext, цепочка ["TRIGGER_EXT"]: класс напрямую, без шаблона. TARGETNAME нет — по имени недостижим; входящих сообщений ему на карте нет.
- ORIGIN `192.000000 -156.000000 -180.500000`; BSPMODELINDEX=1 (объём — подмодель мира 1; ключа ANGLES нет — перенос без поворота). PHYSMODEL/MODEL нет.
- Условие: нахождение игрока в объёме (уведомления 0x03). INTERSECTIONFLAGS=Player (перекрывает умолчание CHARACTER) — только игроки. INTERSECTOBJECTS нет — имя встречного не проверяется. ACTIVE/TRIGGEROBJECTS — ключи семейства trigger, этот класс их не читает.
- TRIGGERFLAGS нет → 0: без Once/Random/Destroyable/Waitspawn/Impulse. DELAY нет → 0: перезарядки нет, срабатывает на каждое уведомление, пока игрок внутри; Once нет — не удаляется. USE_RPGOBJECT и флага USE нет — ветки use/подсказки 0x101F нет. HP-ключи отсутствуют (умолчания 5/0/−1), класс не Destroyable — урон игнорируется. WAIT/MODE/TARGET класс не читает.
- Исходящие: MESSAGE_INSTANT0=`0x110;Master;1;` (формат КОД;ЦЕЛЬ;PARAM0;СТРОКА): импульс 0x110 цели Master (#45), P0=1 (Play последовательность 0), строка пустая. TARGETS/IMPULSE/MESSAGE_DELAYED/MESSAGE_DAMAGED нет. Отправитель 0x110 — активатор (игрок), P1 — владелец записи (#43); разбор — GC:100261E0, отправка — GC:10026850 ([objects.md](../../analysis/gameplay/objects.md)).
- Срабатывание (слот 29, GC:1006C8D0) → получатель Master (#45, единственный объект с TARGETNAME Master). Повторяемость: многоразовый.
- Пуск на спавне (вывод): старт #29 (184,−160,−220) отстоит от ORIGIN триггера примерно на 9 ед. по XY и 40 по Z — игрок, видимо, появляется внутри объёма и сцена стартует сразу; точно не установлено без геометрии подмодели 1. Повторы безвредны: Play на ходу ничего не делает (GC:10017610, [world.md](../../analysis/gameplay/world.md)).

## Камеры: пути, JUMP, ScriptOnly

| # | TARGETNAME | RESOURCEDATA | TYPE | TIMEDMESSAGE | JUMP |
|---|---|---|---|---|
| 42 | Cam01 | 0 | 1 (сплайн Эрмита) | `0;0x1008;$activator;1;` | `4,Cam02` |
| 46 | Cam02 | 1 | — (0, линейная) | нет | `7.5,Cam03` |
| 48 | Cam03 | 2 | — (0, линейная) | нет | `10.7,Cam04` |
| 50 | Cam04 | 3 | 1 (сплайн Эрмита) | нет | нет (конец цепочки) |

- RESOURCEDATA — номер элемента в записи RESOURCES/RESOURCE файла .xw, не координата и не runtime-индекс ([paths.md](../../analysis/formats/paths.md)); наличие элементов 0–3 в этом разборе не проверялось (данные).
- JUMP `t,имя`: на тик round(t·20)−1 (79/149/213, т.е. на тик раньше t) шлёт цели импульс 1 с отправителем-$activator и дальше пересылает ей запросы матрицы (GC:10018D90, GC:1001CBA0). Все три цели разрешаются: Cam02 #46, Cam03 #48, Cam04 #50 — без учёта регистра, по одному совпадению.
- Cam01 в t=0 шлёт `0x1008;$activator;1`: цель $activator — выборка, не объект (здесь это игрок: Master запомнил отправителя-игрока, Cam01 — тоже). 0x1008 ставит персонажу режим ролика AI_SCRIPTONLY (слот 48, GC:1014B4E0, [ai.md](../../analysis/gameplay/ai.md)); P0=1. Обратного 0x1009 на карте нет — снимает объект игры/конец ролика.
- Камеры 879/4450: только путь, без BSP и MODEL ([world.md](../../analysis/gameplay/world.md)). После ~10.65 с вид определяет путь Cam04 до конца ролика (длительность пути — данные .xw, не разобрана).

## Мастер-таймлайн #45 (Master)

Чистый таймер: нет RESOURCEDATA/TYPE/FLAGS. Формат записей: t;КОД;ЦЕЛЬ;PARAM0;СТРОКА. У 0x110 отправитель — активатор (игрок), P1 — Master; у остальных кодов наоборот: отправитель — Master (#45), P1 — активатор.

| t | Исходная строка | Расшифровка |
|---|---|---|
| 0 | `0;0x110;Cam01;1;` | Импульс 1 → Cam01 #42: Play камеры, старт JUMP-цепочки и 0x1008 игроку |
| 0 | `0;0x1017;QueenAnim;7000;Cutscenes\CSL_1_queen:0` | Полнотелая анимация по имени, сдвиг старта на 7000 мс назад → QueenAnim #33 |
| 0 | `0;0x1017;JasAnim;8000;Cutscenes\CSL_01_princess:0` | То же → JasAnim #47, сдвиг 8000 мс |
| 0 | `0;0x1017;Ass01;6500;Cutscenes\CSL_01_Assembly:0` | То же → Ass01 #34, сдвиг 6500 мс |
| 0 | `0;0x1017;Ass02;6000;Cutscenes\CSL_01_Assembly:1` | То же → Ass02 #35, сдвиг 6000 мс |
| 0 | `0;0x1017;Ass03;0;Cutscenes\CSL_01_Assembly:2` | То же → Ass03 #37, без сдвига |
| 0 | `0;0x1017;Ass04;1000;Cutscenes\CSL_01_Assembly:2` | То же → Ass04 #39, сдвиг 1000 мс |
| 0 | `0;0x1017;Ass05;2400;Cutscenes\CSL_01_Assembly:2` | То же → Ass05 #36, сдвиг 2400 мс |
| 0 | `0;0x1017;Ass06;3300;Cutscenes\CSL_01_Assembly:2` | То же → Ass06 #38, сдвиг 3300 мс |
| 4.2 | `4.2;0x110;Queen;1;` | Play → Queen #44 |
| 10 | `10;0x110;Jasfoley;1;` | Play → Jasfoley #55 |
| 12 | `12;0x110;Jasindra;1;` | Play → Jasindra #49 |
| 24 | `24;0x110;Assem01;1;` | Play → Assem01 #51 |
| 27.9 | `27.9;0x110;Assem02;1;` | Play → Assem02 #52 |
| 34 | `34;0x110;Queen2;1;` | Play → Queen2 #53 |
| 55.200001 | `55.200001;0x110;Queen3;1;` | Play → Queen3 #54 |

0x1017: полнотелая анимация по имени со сдвигом старта на P0 мс назад ([character.md](../../analysis/gameplay/character.md)); все 8 адресатов разрешаются по одному совпадению. Суффикс `:N` — как данные; точный смысл (индекс варианта) не установлен. Ролики отдельного проигрывателя не имеют — это таймлайны с 0x1017/0x100C ([character.md](../../analysis/gameplay/character.md)).

## Таймлайны реплик и звука

Все — чистые таймеры (без RESOURCEDATA). 0x100C: P0 — номер реплики диалога персонажа (GC:10163A70 → GC:101630B0, [sound.md](../../analysis/engine/sound.md)); реплика звучит с канала 3 из точки рта, челюсть — по амплитуде. Строки `csl01_01…csl01_06` — данные сообщения; код читает P0, роль строки не установлена (вывод: редакционная метка реплики). Пропуски номеров (102 у Queen, 106/110/113 у Queen2 и т.д.) — данные, не разрывы.

Queen #44 (→ QueenAnim #33, Dlg_Aylindel): `0;0x100c;QueenAnim;100;csl01_01`, `3;…;101;`, `5.5;…;103;`.

Jasindra #49 (→ JasAnim #47, Dlg_Jasindra): `0;…;100;csl01_02`, `1.5;…;101;`, `3;…;102;`, `4.5;…;103;`, `5.5;…;104;`, `6;…;105;`, `7;…;106;`, `8.5;…;107;`.

Assem01 #51 (→ Ass02 #35, Dlg_Assembly): `0;0x100c;Ass02;100;csl01_03`.

Assem02 #52 (→ Ass02 #35): `0;0x100c;Ass02;101;csl01_04`, `1.7;…;102;`.

Queen2 #53 (→ QueenAnim #33): `0;…;105;csl01_05`, `4;…;107;`, `6;…;108;`, `8.5;…;109;`, `11.5;…;111;`, `16;…;112;`, `18;…;114;`.

Queen3 #54 (→ QueenAnim #33): `0;…;116;csl01_06`, `2;…;117;`, `6.5;…;119;`, `8.5;…;120;`, `12;…;122;`, `14.5;…;123;`, `18;…;125;`, `20;…;127;`, `22;…;128;`, `27;…;130;`.

Jasfoley #55 (звуки себе: пустая цель TIMEDMESSAGE — сам объект, позиция 674,−417,−221 рядом с Джасиндрой): `0;0x31;;0;fs_ground`, `1;0x31;;0;fw_ground`, `10;…;fs_ground`, `14;…;fs_ground`, `15;…;fw_ground`. 0x31 — PLAY_SOUND, данные — имя звука ([objects.md](../../analysis/gameplay/objects.md)); расшифровка имён как шагов/шуршания — вывод.

Номера реплик 100–130: файлы Dlg_Aylindel/Dlg_Jasindra/Dlg_Assembly вне копий registry — тексты/звуки не установлены. Входящих 0x111 (AI_IMPULSE) на карте нет.

## Персонажи

Все 10 — AI_ONSTART_PAUSE=1 (импульс 2: пауза — приказ хода с нулём, поведение не вызывается; восприятие и события работают; [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md)). Ключей ON_\*/SCRIPT_\*/AI_IMPULSE\* нет. Шаблоны — [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg), [TplCharacters.xrg](../../analysis/work/muse-levels/registry/TplCharacters.xrg).

| # | TARGETNAME | CLASSNAME (шаблон) | Персонаж / диалог | ORIGIN |
|---|---|---|---|---|
| 33 | QueenAnim | AI_SPECIAL_AYNDIREL_ACT | Queen Aylindel / Dlg_Aylindel | 714,−384,−256 |
| 34 | Ass01 | AI_ASSEMBLY_ACT | Assembly Guard / Dlg_Assembly | 678,−354,−256 |
| 35 | Ass02 | AI_ASSEMBLY_ACTNOCULL (+DIALOGUE=Dlg_Assembly) | Assembly Guard, linkinfinite | 741.6,−417.4,−256 |
| 36 | Ass05 | AI_ASSEMBLY_ACT | Assembly Guard | 666,−323,−256 |
| 37 | Ass03 | AI_ASSEMBLY_ACT | Assembly Guard | 677,−449,−256 |
| 38 | Ass06 | AI_ASSEMBLY_ACT | Assembly Guard | 644,−295,−256 |
| 39 | Ass04 | AI_ASSEMBLY_ACT | Assembly Guard | 655,−478,−256 |
| 40 | — (безымянный) | AI_KNIGHT_L0 | Squire / Dlg_Knight (наслед.) | 514.1,−368.7,−256 |
| 41 | — (безымянный) | AI_HUNTRESS | Huntress / Dlg_Huntress | 493.9,−415.3,−256 |
| 47 | JasAnim | AI_SPECIAL_JASINDRA | Princess Jasindra / Dlg_Jasindra | 663,−416,−256 |

#35 DIALOGUE дублирует значение шаблона Ai_Assembly_Act — безвредно. #40/#41 без TARGETNAME: по имени недостижимы, сообщений не получают, 0x1017 им не назначены — всю сцену стоят в паузе (вывод, не поломка).

## Цепочки

1. Спавн → #43 → Master. Игрок появляется (предположительно внутри объёма #43) → 0x03 → #43 шлёт `0x110;Master;1` (отправитель — игрок) → Master #45 запоминает $activator=игрок и играет последовательность 0. Запуск извне карты не нужен.
2. Master t=0 → камера и анимации. `0x110;Cam01;1` → Cam01 играет путь 0 и шлёт `0x1008;$activator` игроку (ScriptOnly); параллельно 8× 0x1017 запускают полнотелые анимации Cutscenes\CSL_* на QueenAnim/JasAnim/Ass01–06 со сдвигами 0–8000 мс.
3. Камера Cam01 →(4 с) Cam02 →(7.5 с) Cam03 →(10.7 с) Cam04; дальше — путь Cam04 до конца ролика.
4. Реплики по расписанию Master: 4.2 Queen (csl01_01, P0 100/101/103) → 10 Jasfoley (foley) → 12 Jasindra (csl01_02, 8 реплик) → 24 Assem01 (csl01_03) → 27.9 Assem02 (csl01_04) → 34 Queen2 (csl01_05, 7 реплик) → 55.2 Queen3 (csl01_06, 10 реплик, последняя +27 с ≈ 82.2 с).
5. Конец: на карте завершающих сообщений нет; ролик кончает кампания по cutscene_length=88 (+fadeout 2). Хвост 82.2→88 сходится с длиной (вывод). Циклов и разорванных цепей нет; все именованные адресаты разрешены, необнаруженных нет.

## Проблемы, особенности, ремейк

- Данные: #43 при DELAY=0 без Once шлёт импульс каждый тик, пока игрок внутри. Проверено по коду (GC:1006C8D0/GC:10017610): безвредно, Play на ходу — no-op.
- Данные: `Cutscenes\CSL_1_queen:0` против `CSL_01_*` у остальных — несоответствие шаблону имени. Не установлено: опечатка данных или намеренное имя; звуков CSL0x нет в .xwc, диалоги Cut_Csl* — мёртвые ([sound.md](../../analysis/engine/sound.md)).
- Данные: строки csl01_01…06 в 0x100C и суффиксы `:N` в 0x1017 сохранены как данные; их кодовая роль не установлена.
- Ремейк, проверено (существенно для карты): обработчик 0x1017 не найден — в [GameMessages.cs](../../src/Reclave.Game/GameMessages.cs) константы нет, в [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs) case нет, поиск `0x1017` по src пустой. Без него 8 анимаций Master (TIMEDMESSAGE1–8) нечем играть. Кандидат на расхождение; требует runtime-проверки — статический разбор parity не доказывает.
- Ремейк, проверено (поддержано): trigger_ext MESSAGE_INSTANT\*/INTERSECTIONFLAGS ([TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs)), TIMEDMESSAGE/JUMP/TYPE/Play ([Attach.cs](../../src/Reclave.Game.Server/Attach.cs)), 0x1008/0x1009 ScriptOnly и 0x100C Dialogue ([CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs), ICharacterSide.Dialogue), 0x110/0x31 — база ([Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs)). Пересмотр USE в 5.9.6 здесь нерелевантен (USE_RPGOBJECT нет).

## Предложенные проверки (здесь НЕ выполнены)

1. Исходно: свежий старт ролика. Действие: появиться на #29. Ожидается: #43 срабатывает, Master играет, Cam01 активна, игрок в ScriptOnly. Результат: идёт картинка ролика, управление сценарное.
2. Исходно: ролик идёт. Действие: ждать 0–11 с. Ожидается: склейки Cam01→Cam02 (~4 с) →Cam03 (~7.5 с) →Cam04 (~10.7 с). Результат: смена планов без рывков матрицы.
3. Исходно: t=0 Master. Действие: наблюдать 8 актёров. Ожидается: полнотелые Cutscenes\CSL_* анимации со сдвигами 0–8000 мс. Результат: синхронные позы Собрания/королевы/принцессы.
4. Исходно: t≈4.2 с. Действие: слушать QueenAnim. Ожидается: реплики P0 100/101/103 (csl01_01), субтитр у камеры. Результат: звук + челюсть по амплитуде.
5. Исходно: t≈10–27 с (Jasfoley). Действие: слушать. Ожидается: fs_ground/fw_ground в точке #55. Результат: шаги без привязки к персонажу.
6. Исходно: t≈55.2 с. Действие: ждать до ~88 с. Ожидается: Queen3 (10 реплик, последняя ≈82.2 с), затем конец по таймеру кампании + fadeout 2 с. Результат: выход из ролика без сообщений карты.

## Ссылки

- [Csl01.json](../../analysis/work/muse-levels/worlds/Csl01.json), [Csl01-scenario.txt](../../analysis/work/muse-levels/worlds/Csl01-scenario.txt)
- [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg), [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg), [TplCharacters.xrg](../../analysis/work/muse-levels/registry/TplCharacters.xrg)
- [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md), [character.md](../../analysis/gameplay/character.md), [ai.md](../../analysis/gameplay/ai.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), [game.md](../../analysis/gameplay/game.md), [sounds.md](../../analysis/gameplay/sounds.md)
- [sound.md](../../analysis/engine/sound.md), [server.md](../../analysis/engine/server.md), [physics.md](../../analysis/engine/physics.md)
- [level-objects.md](../../analysis/formats/level-objects.md), [paths.md](../../analysis/formats/paths.md)
- [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs), [GameMessages.cs](../../src/Reclave.Game/GameMessages.cs)
