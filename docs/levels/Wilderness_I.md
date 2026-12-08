# Wilderness_I

## Источник и роль

- Мир: `Sbz1/Worlds/Wilderness_I.XW` (выгрузка: [Wilderness_I.json](../../analysis/work/muse-levels/worlds/Wilderness_I.json), компакт: [Wilderness_I-scenario.txt](../../analysis/work/muse-levels/worlds/Wilderness_I-scenario.txt)). Индексы ниже — ноль-базовые OBJECTATTRIBS, не runtime-ID.
- WORLDSPAWN #0: NAME `Wilderness - Bosslevel`, AUTHOR `Tha Truth`, PLAYERS `1`, RESOURCES `Wilderness_I.xrs`. Ключа SERVERFLAGS у мира нет — ворота по сложности/режиму на карте отсутствуют (данные).
- Роль — **миссия тёмной кампании, подтверждено**: [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) (`*d_m7`): location Wilderness, type mission, музыка `light_02_a`/`light_02_b`, все 8 тёмных персонажей, `*map Wilderness_I`, награда `challenge:d_m8,gold:400`.
- Старт: один #61 `INFO_PLAYER_START` (-28988,77,8), углы 0,0,180. Чекпоинтов, телепортов между мирами и выходов-порталов на карте нет (данные). Победа — цепочка `endmap` → спавн #162 `Endmaptr` → #163 `Winpath` → `0x128;$game;1` (миссия выполнена, [game.md](../../analysis/gameplay/game.md)). Поражение: гибель игрока и простой 6 с в #305 `fleezone` (провал «сбежал», результат 3).
- Цель игрока (вывод из цепочек): пройти ущелье, пережить засады и обвалы, убить друида #264, активировать оба рычага `laban` (#317, #319), дойти до зоны #162.

## Перепись

Всего 341, удержано 339. Исключены из разбора 2 корневых объекта: 1 `light`, 1 `prefab` (только счётчики, индексы в выгрузке не отражены). Свет, флора (`model`/`ext_model` с `Flora/...`) и префабы не разбираются; выводы — в границах разбора.

| Класс | N | Участие |
|---|---|---|
| trigger_ext | 73 | весь каталог ниже |
| trigger_aidie | 1 | #304 |
| character | 15 | все WaitSpawn, спавнятся сценарием |
| engine_path | 80 | таймлайны, патрули, FX |
| mergedsolid | 26 | группы обломков/всплесков |
| dynamic | 68 | доски, обломки, статика |
| item | 14 | монеты/камни без MSG-ключей |
| sound | 7 | ambient, без имён |
| static | 3 | декор #269, #336, #337 |
| fleezone | 1 | #305 |
| info_player_start | 1 | #61 |
| worldspawn/worldsky | 1/1 | #0, служебный |
| model | 40 | вне разбора (флора/декор) |

Ретрансляторов `messagepipe`/`messagebranch`/`system`/`teleportcontroller` на карте нет (данные). Все 15 NPC — команда 0 (`*team 0` в [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg)), т.е. враги тёмного игрока.

## Коды сообщений карты

Формат `КОД;ЦЕЛЬ;P0;СТРОКА`, у путей префикс `t;` ([objects.md](../../analysis/gameplay/objects.md)).

| Код | Смысл здесь |
|---|---|
| 0x110 | IMPULSE: пуск пути/группы, P0=1 |
| 0x111 | приказ ИИ (22 — защёлка приседа, 1 — следование) |
| 0x100B | спавн; P0≥0 спавнит, 0 и 1 равнозначны |
| 0x100C | реплика диалога №146 друиду |
| 0x30 | DESTROY (снос группы KillTriggers, гашение FX) |
| 0x31 | звук в точке (пустая цель = сам триггер) |
| 0x128 | конец миссии, P0=1 победа |
| 0x1008/09 | режим ролика AI_SCRIPTONLY вкл/выкл |
| 0x1 | пауза пути до импульса №P0 (только таймлайны) |

У всех `TRIGGER_EXT` TemplateChain одноэлементный — наследуемых из `.xrg` значений нет, умолчания из класса: INTERSECTIONFLAGS `CHARACTER`, TRIGGERFLAGS 0, DELAY 0, HITPOINTS 5, MINDAMAGE 0, MAXDAMAGE −1. Ни один триггер карты не задаёт INTERSECTOBJECTS, LINKEDTRIGGERS, ACTIVE, MODE/TARGET(S), IMPULSE, WAIT, Random, USE_RPGOBJECT, MESSAGE_DELAYED/DAMAGED (данные).

## Каталог trigger\* (74)

### A. Спавн NPC — Once + Player, DELAY 0 (8)

Срабатывают касанием игрока, шлют записи в порядке ключей, самоудаляются. Все адресаты WaitSpawn.

- **#58** (`-31166 566 1010`, BSP 8): `0x100b;Knight008;1;` → #131; `0x100b;Arch01;1;` → #59; `0x100b;Arch02;0;` → #161. Безымянный.
- **#62** (`-30556 1096 760`, BSP 9): только `MESSAGE_INSTANT1 = 0x100b;Knight001;1;` (INSTANT0 нет, данные) → #154.
- **#150** (`-31062 462 120`, BSP 70): `MESSAGE = 0x100b;Paladin01;1;` → #127; INSTANT0 `Paladin02;0` → #124; INSTANT1 `Paladin03;0` → #125.
- **#153** (`-30738 705 872`, BSP 71): INSTANT1 `0x100b;Knight002;1;` → #155; INSTANT0 `0x100b;Knight003;0;` → #158 (порядок файла: INSTANT1 раньше INSTANT0).
- **#261** (`-29186 60 46`, BSP 142, PARENT KillTriggers): `MESSAGE = 0x100b;Archer001;1;` → #145.
- **#262** (`-29762 -80 78`, BSP 143, PARENT KillTriggers): `MESSAGE = 0x100b;Archer002;1;` → #147.
- **#263** (`-30264 -258 54`, BSP 144, PARENT KillTriggers): `MESSAGE = 0x100b;Archer003;1;` → #149.
- **#329** (`-31252 1596 620`, BSP 153): `0x100b;huntz;1;` → #328.

### B. Обвалы и доски — Once + Player (16)

Импульс `0x110;ЦЕЛЬ;1;` запускает группу (`mergedsolid` прячется, дети-`dynamic` играют пути) или доску напрямую.

- **#63** (`-31080 1544 1176`, BSP 10): `ras003` → #181 (дети #182–#186).
- **#74** (`-30952 1064 1160`, BSP 20): `ras004` → #73, #109, #110 (дети #111–#123, 13 шт).
- **#75** (`-31352 1264 1124`, BSP 21): `Planka003` → #3. **#76** (BSP 22): `Planka004` → #4. **#77** (BSP 23): `Planka005` → #5. **#78** (BSP 24) и **#79** (BSP 25): оба `Planka006` → #6 (дубль, данные). **#80** (BSP 26): `Planka002` → #2. **#81** (BSP 27): `Planka001` → #1. Все до-DYNAMIC с TIMEDSOUND `wd_brk*;1.3;*water*`.
- **#91** (`-31432 768 1104`, BSP 37): `ras005` → #82, #243 (дети #83–#90 и #244–#255, 8+12); `PsplashEP` → #274.
- **#108** (`-32060 1549 448`, BSP 54): `EPras007` → #168.
- **#159** (`-30872 1528 1176`, BSP 72) и **#160** (`-30568 1528 1176`, BSP 73): `ras001` → #67, #70 (дети #68, #69, #71, #72).
- **#162** `Endmaptr` (`-30244 1338 1242`, BSP 74, Once+WaitSpawn): `Winpath` → #163. До спавна от `endmap` (t=3) бездействует; одноразовый финиш.
- **#188** (`-30592 1528 1176`, BSP 81) и **#189** (`-30896 1528 1176`, BSP 82): `ras002` → #64 (дети #65, #66).

### C. Шаговые звуки — Player+Character, DELAY 2.5, без Once (43)

`0x31;;0;ЗВУК` себе; перезарядка 2.5 с, повторяемые. Все безымянные.

- Вода `ft_water01a`, z=−124 (26): #190–#215 (BSP 83–108). #197 и #199 имеют одинаковый ORIGIN `-30176 -576 -124` при разных BSP 90/92 (данные).
- Кусты `ft_bush01a` (16): #217–#222 (BSP 109–114), #225–#232 (BSP 115–122), #242 (BSP 124), #258 (BSP 140).
- Вода одиночный: **#234** (`-31356 1066 1034`, BSP 123).

Подробная сверка группы с первичной выгрузкой (добавлено при проверке результата; общие условия и повторяемость описаны выше):

| Индекс | BSPMODELINDEX | ORIGIN | Звук |
| --- | ---: | --- | --- |
| #190 | 83 | `-28736, 128, -124` | `ft_water01a` |
| #191 | 84 | `-29024, 416, -124` | `ft_water01a` |
| #192 | 85 | `-29024, -128, -124` | `ft_water01a` |
| #193 | 86 | `-29376, 128, -124` | `ft_water01a` |
| #194 | 87 | `-29632, 320, -124` | `ft_water01a` |
| #195 | 88 | `-29888, -64, -124` | `ft_water01a` |
| #196 | 89 | `-29152, -416, -124` | `ft_water01a` |
| #197 | 90 | `-30176, -576, -124` | `ft_water01a` |
| #198 | 91 | `-30240, 160, -124` | `ft_water01a` |
| #199 | 92 | `-30176, -576, -124` | `ft_water01a` |
| #200 | 93 | `-30528, -416, -124` | `ft_water01a` |
| #201 | 94 | `-30656, 320, -124` | `ft_water01a` |
| #202 | 95 | `-31232, -32, -124` | `ft_water01a` |
| #203 | 96 | `-31232, -416, -124` | `ft_water01a` |
| #204 | 97 | `-28224, -64, -124` | `ft_water01a` |
| #205 | 98 | `-31904, 544, -124` | `ft_water01a` |
| #206 | 99 | `-31904, -256, -124` | `ft_water01a` |
| #207 | 100 | `-31904, 1216, -124` | `ft_water01a` |
| #208 | 101 | `-31680, 1664, -124` | `ft_water01a` |
| #209 | 102 | `-30912, 1664, -124` | `ft_water01a` |
| #210 | 103 | `-30656, 1280, -124` | `ft_water01a` |
| #211 | 104 | `-30656, 800, -124` | `ft_water01a` |
| #212 | 105 | `-30240, -928, -124` | `ft_water01a` |
| #213 | 106 | `-28832, -928, -124` | `ft_water01a` |
| #214 | 107 | `-32448, -32, -124` | `ft_water01a` |
| #215 | 108 | `-32448, 1216, -124` | `ft_water01a` |
| #217 | 109 | `-31056, 560, 104` | `ft_bush01a` |
| #218 | 110 | `-31088, 648, 120` | `ft_bush01a` |
| #219 | 111 | `-31008, 416, 56` | `ft_bush01a` |
| #220 | 112 | `-31232, 208, 40` | `ft_bush01a` |
| #221 | 113 | `-31552, 296, 24` | `ft_bush01a` |
| #222 | 114 | `-31696, 560, 104` | `ft_bush01a` |
| #225 | 115 | `-31404, 720, 1104` | `ft_bush01a` |
| #226 | 116 | `-31024, 1068, 1112` | `ft_bush01a` |
| #227 | 117 | `-30722, 1186, 1116` | `ft_bush01a` |
| #228 | 118 | `-30490, 856, 1100` | `ft_bush01a` |
| #229 | 119 | `-30336, 1220, 1136` | `ft_bush01a` |
| #230 | 120 | `-30412, 1344, 1132` | `ft_bush01a` |
| #231 | 121 | `-31608, 1152, 1112` | `ft_bush01a` |
| #232 | 122 | `-31646, 1330, 1072` | `ft_bush01a` |
| #234 | 123 | `-31356, 1066, 1034` | `ft_water01a` |
| #242 | 124 | `-30968, 1648, 1112` | `ft_bush01a` |
| #258 | 140 | `-31012, 1372, 132` | `ft_bush01a` |

### D. Особые (7)

- **#259** (`-30840 158 54`, BSP 141, Once+Player): `0x30;KillTriggers;0;` → сносит #260 и детей #261–#263 (рекурсивно). Избыточен, т.к. Once и так самоудаляются (вывод).
- **#267** (`-30472 1264 1238`, BSP 145, Once+Player): `0x110;JS_lckin_p;1;ft_bush01a` → #321–#324 (все четыре; таймлайн только у #322). Строка звука в данных импульса ни на что не влияет (данные).
- **#304** `TRIGGER_AIDIE` (`-30720 1792 -802`, BSP 147, VELOCITY `0,0,-2`): ловушка ИИ; без TARGETNAME/флагов; ACTIVATIONDELAY и урон по классу (40 тиков, 10000/тик Suffocate).
- **#312** (`-31105 1602 1362`, BSP 149, Destroyable, INTERSECTIONFLAGS `0`, HITPOINTS 120, MINDAMAGE 10): касаний нет; урон >10 снижает прочность; на нуле срабатывает `0x110;secrcam1;1;` → #313 и самоудаляется. MAXDAMAGE/MESSAGE_DAMAGED нет (умолчания −1/нет).
- **#317** `laban` (`-30276 1144 1136`, BSP 151, Once+WaitSpawn, Use): `tala2` → #318; `laban2` → #325.
- **#319** `laban` (`-30408 1448 1136`, BSP 152, Once+WaitSpawn, Use): `tala1` → #320; `laban2` → #325. Оба спавнятся смертью друида; Use даёт подсказку 0x101F, использование шлёт себе 0x110.
- **#334** (`-32170 1106 360`, BSP 155, Once+Player): `0x110;runzer_ep;1;` → #332.

## NPC и их появление (15)

| NPC | Класс/поведение | Спавн |
|---|---|---|
| #59 Arch01 | Huntress_L2, Patrol Arch01EP(#60) | #58 |
| #161 Arch02 | Archer_L2, Hold (+путь Arch01EP) | #58 |
| #131 Knight008 | Knight_L2, Patrol #132, DROPITEM potion | #58 |
| #154 Knight001 | Engineer_L0, Hold, IMPULSE0=22 | #62 |
| #127/#124/#125 Paladin01/02/03 | Knight/Paladin_L2–3, Patrol | #150 |
| #155/#158 Knight002/003 | Paladin/Knight_L2, Patrol | #153 |
| #145/#147/#149 Archer001–003 | Archer/Huntress_L2, Patrol | #261–#263 |
| #328 huntz | Huntress_L3, Hold, ON_SPAWN/ON_INJURED `0x111;;22;` | #329 |
| #264 JS_lckin_ch | Druid_L3, Berserker, ON_DIE `0x100b;laban;0;` | путь #322 t=3.1 |
| #333 runzer_ch | Paladin_L3, ONENEMYSPOTTED_RELEASE | путь #332 t=0 |

Импульс 22 = защёлка приседа без сценарного приказа ([ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md)). Все NPC без WaitSpawn-спама появляются скрытыми до 0x100B ([character.md](../../analysis/gameplay/character.md)).

## Таймлайны engine_path

- **#163 Winpath** (RESOURCEDATA 74): t=0.5 `0x128;$game;1;` — победа.
- **#168 EPras007**: t=0 `Ras007`(→#102, регистр не важен); t=3.6/4.45/5.95/7.05/7.75 → WSplash01/03/04/02/05 (эффекты с `dem_expl*`/`imp_water01c`).
- **#274 PsplashEP**: t=2.35–5.5 → PSplash05/01/03/06/02/07/08/04. Каждая Splash-группа: mergedsolid + 3 пути-частицы, один с TIMEDSOUND.
- **#322 JS_lckin_p** (из 4 одноимённых #321–#324): t=2.9 → JS_lckin_p2 (#265 FX + #266: звук + t=1 `0x100c;JS_lckin_ch;146;`); t=3.1 → спавн друида.
- **#318 tala2 / #320 tala1**: t=0 пуск tala2_fx2/tala1_fx2 (звук `stave_mag205`); t=0.2 `0x30` гасят AutoStart-фонтаны tala2_fx1 (#306, #307) / tala1_fx1 (#309, #310).
- **#325 laban2** (AutoStart, без пути): t=0 два `0x1;;1;`, затем `0x110;endmap;1;`. Двойная пауза = затвор на два рычага: AutoStart сразу упирается в паузу №1, импульсы от #317/#319 открывают №1 и №2 (вывод из [world.md](../../analysis/gameplay/world.md); ремейк: `_pause` в [Attach.cs](../../src/Reclave.Game.Server/Attach.cs)).
- **#303 endmap**: t=0 tala1_fx3 (#326, #327); t=2 Teleport01–03 (#338–#340, FX+звук); t=3 `0x100b;Endmaptr;0;` → спавн #162.
- **#313 secrcam1** (камера, RESOURCEDATA 105): t=0 `0x1008;$player;0;` (ролик вкл); t=5 спавн `housesec` + пуск `housesecb`(#330); t=22 пуск `housesec`; t=29 `0x1009;$player;0;` (ролик выкл). 0x1008/09 = AI_SCRIPTONLY (ремейк [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs):845–846; оригинал: ветки 4104/4105 в `10152EE0`, GC-dll.c:269049).
- **#314 housesec** (WaitSpawn, BSP 150): t=0.06/3 → housesec1/2 (FX на ATTACH); t=29.7 → hsblazz (#331, большой огонь); t=30 → `0x30` себе и FX. Механизм привязки камеры к пути детально не установлен.
- **#332 runzer_ep**: t=0 спавн runzer_ch; t=0.01 `0x111;runzer_ch;1;` — следование-режим 0 за игроком (цель = P1 = активатор; вывод).
- Патрульные пути Loop/Type1 без сообщений: #60, #126, #132, #144, #146, #148, #151, #152, #156, #157.

## Цепочки

1. Старт #61 → #261–#263 спавнят лучников → #259 чистит группу. Предполагается проход через #259 после спавна; возможность обхода без анализа BSP и прохождения не установлена.
2. Мост: #75–#81 роняют Planka001–006 (#1–#6) со звуками треска и всплеска.
3. Обвалы: #63/#74/#91/#108/#159/#160/#188/#189 → ras-группы + каскады WSplash/PSplash.
4. Финал: #267 → дым #321–#324 → спавн друида + реплика 146 → смерть друида спавнит оба `laban` → два Use → затвор laban2 → endmap → телепорт-FX → спавн Endmaptr → игрок входит → Winpath → победа.
5. Секрет: стрельба по #312 → ролик secrcam1 (29 с) + взрыв housesec → возврат управления.
6. Боковые: #329 → huntress hunz (присед-импульсы себе); #334 → runzer_ch догоняет игрока.
7. Провал: #305 fleezone держит игрока → 0x103B → 6 с → `0x128` результат 3; #304 давит забредший ИИ.

## Проблемы и расхождения

- Данные: ras008 (#92 + дети #93–#101) не имеет входящих сообщений — мёртвая группа. wtrxplo04_fx (#268) — голый mergedsolid без отправителей и детей. #197/#199 дублируют ORIGIN. #78+#79 дублируют Planka006. P0 0/1 у 0x100B стилистический (оба спавнят; [objects.md](../../analysis/gameplay/objects.md), ремейк: `Param0 >= 0`).
- Проверено по оригиналу: Destroyable-триггер (#312) считает только урон >MINDAMAGE и на нуле срабатывает ([objects.md](../../analysis/gameplay/objects.md), `1006CF30`); aidie/fleezone/0x1-пауза/mergedsolid-форвард — там же и в [world.md](../../analysis/gameplay/world.md); камера/ролик 0x1008/09 — ветки 4104/4105.
- Ремейк покрывает все ключи карты: [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs) (Once/DELAY/WaitSpawn/Destroyable/Use/0x100B), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs) (Play/пауза), [Models.cs](../../src/Reclave.Game.Server/Models.cs) (mergedsolid), [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs) (fleezone/aidie), [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs) (спавн/ролик). Существенных расхождений для сценариев карты статическим разбором не выявлено; runtime-паритет не доказан.
- Не установлено: точный механизм следования камеры за secrcam1; назначение дубликатов ORIGIN (#197/#199) — замысел или ошибка данных.

## Проверки (предложены, не выполнены)

1. Старт → идти к #261: Archer001 появляется и патрулирует; повторный проход молчит (Once).
2. Пройти #259 после лучников: KillTriggers и #261–#263 удалены, игра стабильна.
3. Шагнуть на #75: Planka003 играет путь со звуками `wd_brk03a` → `ft_water01a`.
4. Шагнуть на #108: EPras007 → обвал ras007, затем 5 всплесков WSplash по таймингу 3.6–7.75 с.
5. Расстрелять #312 (урон >10, сумма ≥120): ролик secrcam1 29 с + взрыв housesec + возврат управления; касания #312 ни на что не влияют.
6. Дойти до #267: дым, через ~3 с спавн друида + реплика 146; убить друида → оба `laban` активны.
7. Использовать оба рычага: после второго — endmap → телепорт-FX → зона Endmaptr → Winpath → победа; один рычаг победы не даёт.
8. Простоять в #305 6 с: провал «сбежал»; увести ИИ под #304: гибель Suffocate после ~2 с.

## Ссылки

Выгрузка: [Wilderness_I.json](../../analysis/work/muse-levels/worlds/Wilderness_I.json), [Wilderness_I-scenario.txt](../../analysis/work/muse-levels/worlds/Wilderness_I-scenario.txt). Реестры: [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg), [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg). Теория: [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md), [game.md](../../analysis/gameplay/game.md), [character.md](../../analysis/gameplay/character.md), [ai.md](../../analysis/gameplay/ai.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), [paths.md](../../analysis/formats/paths.md), [level-objects.md](../../analysis/formats/level-objects.md). Код: GC `1006C8D0`/`1006CF30`/`10019150`/`100222C0`/`10152EE0`, [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs).
