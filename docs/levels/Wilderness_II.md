# Wilderness_II

Источник: `Sbz1/Worlds/Wilderness_II.XW` (worldspawn: `RESOURCES Wilderness_II.xrs`, `AUTHOR "Mr. Tambourine Man"`, `NAME Wilderness`, `PLAYERS 1`). Первичная выгрузка: [Wilderness_II.json](../../analysis/work/muse-levels/worlds/Wilderness_II.json), компактный вид: [Wilderness_II-scenario.txt](../../analysis/work/muse-levels/worlds/Wilderness_II-scenario.txt). Индексы ниже — нуль-основанные позиции в ORIGINAL OBJECTATTRIBS, не runtime ID. Всего объектов 592, после исключений 490, явных `trigger*` 113.

## Роль карты

**Миссия тёмной кампании, подтверждено.** Запись `*d_m8` в [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg): `*location Wilderness`, `*type mission`, `*map Wilderness_II`, `*award challenge:d_m9,gold:450`, `*specialaward_0 challenge:d_c2`, `*cutscene_win d_sb3`, музыка `light_01_a/light_01_b`. Доступна всем 8 персонажам.

Старт: один `INFO_PLAYER_START` #214 `(-16912,880,-244)` — дальний (юго-западный) край подземельной части карты. Карта состоит из двух регионов, связанных парой телепортов: «подземелье» (координаты ≈ −12000…−17000, двери ELM14, ловушки гномов) и «дикая местность» (≈ −1800…+1300, Жасиндра, взрыв двери, финал).

Выходы/цели: в retained-данных **нет** `trigger_exit`, `game_trigger_exit` и сообщений `0x128` (конец испытания) — проверено поиском по выгрузке. Наблюдаемый финал (вывод): цепочка Жасиндры #581 → #583 → #582 → #507 `tele_endep` с диалогом `cha_tele` (`DIALOGUE Teleporter`). Цели брифинга в OBJECTATTRIBS отсутствуют; файлы брифингов/диалогов вне границ разбора.

`SERVERFLAGS`: ни у одного из 490 объектов ключа нет (проверено по выгрузке). Значит, переключение сложности S0/S2 из [level-objects.md](../../analysis/formats/level-objects.md#serverflags) на состав объектов этой карты не влияет: всё создаётся всегда.

## Перепись

Исключения из разбора (по заданию): корневые `light` — 99, `prefab` — 3, `template_flora` — 0 (на карте нет). Ссылки сценариев на свет/флору/префабы ниже отмечаются как внешние и не объявляются сломанными.

Классы retained-объектов (490): `worldspawn` 1, `model` 131, `engine_path` 68, `trigger_ext` 109, `worldsky` 1, `trigger_teleport` 2, `info_teleport_destination` 2, `func_userportal` 4, `ext_model` 23, `fleezone` 3, `mergedsolid` 5, `dynamic` 26, `item` 28, `info_player_start` 1, `character` 27, `model_butterfly` 4, `emitter` 5, `wallmark` 5, `sound` 36, `rpg` 3, `static` 4, `trigger_aidie` 2. На карте нет `messagepipe`, `messagebranch`, `teleportcontroller`, `objanim`, `system`, `trigger_message`, `trigger_destroy`, `trigger_damage` (данные).

Триггеры (113): `trigger_ext` 109 + `trigger_teleport` 2 (#36, #48) + `trigger_aidie` 2 (#585, #586). У всех 113 есть `BSPMODELINDEX` и `ORIGIN`. Ни у одного триггера нет ключей `MODE`, `ACTIVE`, `WAIT`, `IMPULSE`, `TARGETS`, `HITPOINTS`, `MINDAMAGE`, `MAXDAMAGE`, `RANDOM`-флагов, `Destroyable`: разрушаемых/уронных триггеров нет (данные). `TRIGGERFLAGS` только `Once` (19 шт.) и `WaitSpawn` (3 шт.: #5, #79, #80).

Напоминание о кодах (подробности — [objects.md](../../analysis/gameplay/objects.md#каталог-кодов), [world.md](../../analysis/gameplay/world.md#путь-и-его-время), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md#импульсы)): `0x110` — импульс (пути: 0 стоп, ≥1 играть последовательность p−1, −1 сброс, −2 назад, −3 в конец; отправитель — активатор); `0x111` — команда ИИ (0 отпустить, 1/3/8/9/16/18 следование, 2 пауза, 5/6 анимация, 7 урон себе, 15 призрак, 22 защёлка приседа, 33 применить оружие, 64–74 поведение, 96–100 личность); `0x100B` — появление (P0≥0 снять waitspawn); `0x100C` — реплика диалога; `0x100D` — неуязвимость; `0x1` — пауза пути до импульса; `0x30` — удалить; `0x31` — звук в точке получателя (пустая цель — сам отправитель); `0x35` — сменить модель; `0x129` — особая награда кампании; `0x1012` — маска скрытых частей модели. Формат текстовых записей `КОД;ЦЕЛЬ;PARAM0;СТРОКА`, цели без `$` ищутся как TARGETNAME без учёта регистра.

## Каталог триггеров

### A. Дверные пары (21): #5–#8, #53, #54, #66, #67, #75–#81, #84, #85, #104, #105, #111, #112

Все — `TRIGGER_EXT`, безымянные, кроме оговорённых. Условие по умолчанию: касание любым `Character` (ключа `INTERSECTIONFLAGS` нет), срабатывание на каждое уведомление о движении внутри (без `Once`/`DELAY`); повторные импульсы безвредны, т.к. `Play` на ходу ничего не делает. Двери — `engine_path` с `FLAGS GamePhysics+AutoReset+AutoReverse+BlockNav` (кроме Door07) и циклом звуков open/move/opcl/close в `TIMEDMESSAGE`; `;1` = играть последовательность 0, `;2` = последовательность 1 (вывод: открытие в сторону каждой пары триггеров; геометрия последовательностей — в ресурсных данных пути, не в OBJECTATTRIBS).

| Триггер | Дверь (путь) | Сообщение | ORIGIN | Особенности |
|---|---|---|---|---|
| #6 | ELM14_Door01 (#4, res 0) | `0x110;ELM14_Door01;1;` | 224,110,64 (BSP 3) | — |
| #5 `keydoor_01` | ELM14_Door01 (#4) | `MESSAGE_INSTANT1 = 0x110;ELM14_Door01;2;` (INSTANT0 нет) | 272,110,64 (BSP 2) | `WaitSpawn`: спит до `0x100b` от #438 |
| #7 | ELM14_Door02 (#9, res 1) | `0x110;ELM14_Door02;1;` | 356,134,64 (BSP 4) | — |
| #8 | ELM14_Door02 (#9) | `0x110;ELM14_Door02;2;` | 404,134,64 (BSP 5) | — |
| #54 | ELM14_Door04 (#52, res 2) | `…Door04;1;` | −14526,−988,32 (BSP 11) | — |
| #53 | ELM14_Door04 | `…Door04;2;` | −14526,−940,32 (BSP 10) | — |
| #66 | ELM14_Door05 (#65, res 3, USERPORTAL Portal_02) | `…Door05;1;` | −14870,16,−208 (BSP 13) | +портал BSP|
| #67 | ELM14_Door05 | `…Door05;2;` | −14822,16,−208 (BSP 14) | +портал BSP |
| #76 | ELM14_Door06 (#71, res 4) | `…Door06;1;` | −14392,−272,64 (BSP 20) | звуки mv1 |
| #75 | ELM14_Door06 | `…Door06;2;` | −14392,−232,64 (BSP 19) | звуки mv1 |
| #77 | ELM14_Door07 (#72, res 5) | `…Door07;1;` | −14498,−76,64 (BSP 21) | `Player`, `Once`, `DELAY −1`: одноразовый; путь только `GamePhysics` (звуки op + `wd_fall07a`): падающая дверь; объект после срабатывания остаётся, но молчит |
| #78 | ELM14_Door08 (#73, res 6) | `…Door08;1;` | −14498,108,64 (BSP 22) | звуки mv1 |
| #79 `14_Door09b` | ELM14_Door08 | `…Door08;2;` | −14498,60,64 (BSP 23) | `WaitSpawn`: спит до `0x100b` от #436/#437 |
| #81 | ELM14_Door09 (#74, res 7) | `…Door09;1;` | −14544,194,64 (BSP 25) | — |
| #80 `14_Door09` | ELM14_Door09 | `…Door09;2;` | −14592,194,64 (BSP 24) | `WaitSpawn` + `USE_RPGOBJECT pickup_key_rusty` **без флага USE** → в оригинале касание, ключ не проверяется (см. особенности) |
| #84 | ELM14_Door10 (#83, res 8, USERPORTAL Portal_03) | `0x100b;Arch01;0;` + `0x110;ELM14_Door10;1;` | −14546,16,−208 (BSP 27) | +спавн лучника Arch01 (#303) |
| #85 | ELM14_Door10 | `…Door10;2;` | −14590,16,−208 (BSP 28) | — |
| #104 | ELM14_Door11 (#103, res 9, USERPORTAL Portal_04) | `…Door11;1;` | −15250,240,−201 (BSP 30) | короткий цикл (звук close на 3 c) |
| #105 | ELM14_Door11 | `…Door11;2;` + `0x110;EngiInformaEP;1;`, `Player` | −15250,284,−201 (BSP 31) | +запуск EP инженера-вестника |
| #111 | ELM14_Door12 (#129, res 10, USERPORTAL Portal_05) | `…Door12;1;` | −15632,488,−204 (BSP 32) | close-звук `door_wd03cl` |
| #112 | ELM14_Door12 | `…Door12;2;` | −15588,488,−204 (BSP 33) | — |

Двери 01/02/04/06/08/09 без `USERPORTAL`; двери 05/10/11/12 при каждом `Play` открывают BSP-порталы 1–4 (`func_userportal` #64/#82/#97/#110), `AutoReset` в конце закрывает. Дверь 03 на карте отсутствует (нумерация 01,02,04–12 — данные).

### B. Телепорты (2): #36, #48

Оба — `TRIGGER_TELEPORT`, безымянные, только `TARGET`, без сообщений. Срабатывают на касание (маска класса `TRIGGEROBJECTS` по умолчанию; в данных не переопределена), переносят с сохранением позиции и поворота относительно триггера; без `TELEPORT_SILENT` (эффект `Explosion2` + звуки, но SFX `TELEPORT1/2/3` отсутствуют в `.xwc` — в оригинале беззвучны).

| Триггер | Цель | ORIGIN | Назначение |
|---|---|---|---|
| #36 (BSP 7) | `TARGET Tele_01` → #47 `(-12212,32,-8)` | −1544,461,10 | дикая местность → подземелье |
| #48 (BSP 8) | `TARGET Tele_02` → #37 `(-1544,508,-12)` | −12158,32,10 | подземелье → дикая местность |

Рядом лежат совмещённые `trigger_ext` #322 (BSP 83, −1544,461,10.5) → `0x110;Tel1Ctrl_2;1;` и #327 (BSP 84, −12158,32,10) → `0x110;Tel2Ctrl_2;1;` (оба без флагов, маска по умолчанию Character, повторяемые): включают дымку телепорта (`0x1012` + `forc_wind204`, автовыключение через 2 c).

### C. Сценарные триггеры касания (27)

| Триггер | Условие/флаги | Сообщения (все `MESSAGE_INSTANT*`, если не сказано) | ORIGIN |
|---|---|---|---|
| #213 | `Player`, `Once`, `DELAY 2` | `0x110;BombEmmy;1;`, `0x110;BarL1;1;` (INSTANT2), `0x110;BarL2;1;` (INSTANT3; INSTANT1 нет) — выстрел эмиттера + скат двух бочек | −14768,16,−210 (BSP 40) |
| #223 | Character, повтор. | `0x110;Group1CTRL;1;` — запуск засады 1 | −16476,640,−172 (BSP 41) |
| #230 | `Player`, повтор. | `0x100b;Pal2;0;` — спавн рыцаря Pal2 | −15504,486,−210 (BSP 42) |
| #233 | маска Character + `INTERSECTOBJECTS BombGnome1`, повтор. | `0x110;ExploCtrl;1;` — взрыв, когда гном-подрывник входит в зону | −15312,488,−230 (BSP 43) |
| #237 | `Player`, повтор. | `0x110;BombGnome1EP;1;` — запуск EP гнома | −15476,486,−210 (BSP 44) |
| #269 | `Player`, `Once` | `0x100b;Bombamannen;0;` — спавн бомбардира-союзника | −752,1472,104 (BSP 65) |
| #270 | `Player`, `Once` | `0x110;BombamanCtrl;1;` — запуск сцены взрыва двери | 656,170,−216 (BSP 66) |
| #274 | `Player`, повтор., `DELAY 2` | `0x110;Pal3EP;2;` сразу + `MESSAGE_DELAYED0 0x110;Pal4EP;2;` через 2 c — снятие пауз `0x1;;2;` у EP паладинов | 168,156,−204 (BSP 67) |
| #283 | Character, `Once` | `0x110;Arch3EP;1;` + `0x110;Arch4EP;1;` — патрули лучников | −32,1472,44 (BSP 68) |
| #284 | Character, `Once` | те же два EP | −280,792,40 (BSP 69) |
| #287 | `Player`, `Once` | `0x110;Arch4EP;1;` | 312,172,32 (BSP 70) |
| #291 | `Player`, `Once` | `0x110;Engi01EP;1;` — старт EP (далее пауза `0x1;;2;`) | −15250,102,−201 (BSP 71) |
| #298 | `Player`, `Once` | `0x110;Engi01EP;2;` — снятие паузы | −15208,6,−194 (BSP 77) |
| #299 | `Player`, `Once` | `0x110;Engi01EP;2;` — снятие паузы (вторая точка) | −15406,−60,−204 (BSP 78) |
| #308 | `Player`, `Once` | `0x110;Pal5EP;1;` | −14779,−92,−76 (BSP 81) |
| #315 | `Player`, `Once` | `0x110;Knit1EP;1;` + `0x110;Arch02EP;1;` + `0x100b;Arch03;0;` + `0x110;gnome_ncep;1;` — патрули + спован Arch03 и гнома с ключом | −14724,−212,4 (BSP 82) |
| #322 | Character, повтор. | `0x110;Tel1Ctrl_2;1;` (см. B) | −1544,461,10.5 (BSP 83) |
| #327 | Character, повтор. | `0x110;Tel2Ctrl_2;1;` (см. B) | −12158,32,10 (BSP 84) |
| #331 | `Player`, повтор. | `0x110;TelleKnit1Ctrl;1;` — телепорт-подкрепление 1 | −12776,−96,72 (BSP 85) |
| #337 | Character, `Once` | `0x110;StartPuffCtrl;1;` — дымка на старте игрока | −16910,880,−252 (BSP 86) |
| #339 | `Player`, повтор. | `0x110;TelleKnit2Ctrl;1;` + `0x100b;BridgeArch;0;` + `0x100b;TrapSetter;0;` — подкрепление 2 + засадники у моста | −12456,28,68 (BSP 87) |
| #350 | `Player`, повтор. | `0x110;BridgeBackupEP;1;` — рыцарь-подкрепление у моста | −1492,880,116 (BSP 88) |
| #419 | `Player`, повтор., без DELAY | `0x35;tiles;0;Flora\TreeTile02` + `0x35;tiles_2;0;` — смена моделей у детей-тайлов `tiles`/`tiles_2` | −14944,16,−160 (BSP 89) |
| #420 | `Player`, повтор., без DELAY | `0x35;tiles;0;` | −15400,486,−158 (BSP 90) |
| #421 | `Player`, `Once` | `0x35;tiles;0;` | −16912,880,−232 (BSP 91) |
| #491 | Character, `Once` | `0x110;Jassytalk1;1;` — реплика Жасиндры 127 | 346,160,−184 (BSP 98) |
| #502 | `Player`, повтор. | только `MESSAGE_INSTANT1 = 0x35;tiles_2;0;Flora\TreeTile02` (INSTANT0 нет) | −14992,16,−160 (BSP 99) |

`tiles` (#412) и `tiles_2` (#155) — `mergedsolid`-группы без моделей; дети: #413–#418 (`TREETILE02`, PARENT `tiles`) и #156–#163 (PARENT `tiles_2`). `0x35`/`0x1012` `mergedsolid` не применяет к себе, а пересылает детям. Это смена колец леса по месту героя: `tiles_2` — лес вокруг старта (−16000…−17400), `tiles` — кольцо за дверью 05 (−15360…−14336). В ремейке смена, которую принёс игрок, видна только ему ([decisions.md](../decisions.md) п. 54): в кооперативе напарник у старта больше не теряет лес, когда хост прошёл дверь 05.

### D. USE-триггеры (4): #436, #437, #438, #581

Цепочка USE: касание → подсказка `0x101F` с именем предмета → использование предмета из инвентаря шлёт триггеру `0x110` → срабатывание. Все четыре `Once` (+#581 без `USE_RPGOBJECT` — любой `use_generic`).

- #436 `door9_key1` (BSP 92, −14591,194,64), `Use` + `pickup_key_wood`: `0x100b;14_Door09;0;` (вкл. #80) + `0x30;door9_key2;0;` (удалить парный #437) + `0x100b;Pal6;0;` (засада!) + `0x100b;14_Door09b;0;` (вкл. #79) + `0x30;rattle_02;0;` + `0x30;rattle_01;0;`.
- #437 `door9_key2` (BSP 93, −14498,61,64), зеркально: вкл. #79/#80, удалить #436 (`door9_key1`), спван Pal6, удалить оба rattle. Ключ расходуется (без `DONTDESTROY` — по коду).
- #438 (безымянный, BSP 94, 271,110,64), `Use` + `pickup_key_rusty`: `0x100b;keydoor_01;0;` (вкл. #5) + `0x110;Arch3EP;1;` (патруль-засада) + `0x30;rattle_03;0;`.
- #581 `triggetjas` (BSP 155, 56,152,−240): `0x110;pickjasep;1;` — играть путь #583 (res 67), везущий `PICKUP_JASINDRA` #582. Активен с появления (без `WaitSpawn`).

### E. Rattle — звук запертой двери (3): #463, #464, #465

Все: `Player`, именованные, `DELAY 2`, `0x31;;0;rattledoor` (звук в собственной точке), повторяемые. #463 `rattle_01` (−14498,62,66, BSP 95), #464 `rattle_02` (−14590,194,64, BSP 96) — у двери 09 с обеих сторон; #465 `rattle_03` (270,110,64, BSP 97) — у двери 01. Удаляются при отпирании (#436/#437/#438).

### F. Футстепы (54): #523–#526, #530–#579

Все: `TRIGGER_EXT`, `Player+Character`, `DELAY 3`, `0x31;;0;<звук>`, без `Once` — звук каждые 3 c, пока кто-то внутри. Звуки поверхностей: `ft_water01a` (#523, #524, #530, #552, #553, #566), `ft_uwater01a` (#525, #526 — глубже, z −496), `ft_bush01a` (остальные 46). Индексы и ORIGIN: #523 (608,−288,−400), #524 (864,368,−400), #525 (608,−288,−496), #526 (864,368,−496), #530 (80,566,−120), #531 (466,528,−52), #532 (690,1498,16), #533 (154,1710,16), #534 (340,1458,16), #535 (−426,1706,16), #536 (−1050,1706,16), #537 (−1682,1702,16), #538 (−1858,1208,16), #539 (−1842,586,16), #540 (−1206,542,16), #541 (−1496,148,16), #542 (−1118,978,16), #543 (−888,1204,16), #544 (−582,1030,16), #545 (−322,882,16), #546 (−378,508,16), #547 (−370,−80,16), #548 (−50,52,0), #549 (−44,302,0), #550 (216,−295,−40), #551 (228,−42,0), #552 (67,550,−76), #553 (−1472,1294,−48), #554 (−11970,−322,10), #555 (−11742,−4,10), #556 (−12098,356,10), #557 (−12422,−342,10), #558 (−12475,−130,−8), #559 (−12694,−980,6), #560 (−13055,97,14), #561 (−13452,−324,10), #562 (−13376,−8,10), #563 (−13802,−492,10), #564 (−14210,−636,−18), #565 (−14428,−1182,−50), #566 (−14075,−168,−66), #567 (−14290,−336,12), #568 (−14688,−348,−18), #569 (−14789,482,10), #570 (−17173,736,−248), #571 (−16456,1216,−248), #572 (−16736,384,−248), #573 (−16678,672,−262), #574 (−16340,512,−262), #575 (−16286,860,−262), #576 (−16212,128,−248), #577 (−15964,356,−262), #578 (−15957,728,−262), #579 (−14812,−658,−18). BSPMODELINDEX 101–104, 105–154 соответственно.

### G. Ловушки ИИ (2): #585, #586

Оба — `TRIGGER_AIDIE`, безымянные, только `VELOCITY 0,0,-2` (классовый `ACTIVATIONDELAY` 40 тиков в данных не переопределён): не-игрокам внутри задают скорость −0.1/тик вниз, продержавшимся дольше 40 тиков — урон 10000/тик (Suffocate). #585 (1024,0,−578, BSP 156) — под дикой местностью; #586 (−13312,−4096,−850, BSP 157) — под южной дырой подземелья, в паре с `fleezone` #113. Страховочные сетки от упавшего ИИ.

## Связанные объекты

Реле/труб в данных нет; вся логика — `engine_path`-таймлайны (68 шт.), NPC-события, предметы с `MSG_ONPICKUP`, эмиттеры, `mergedsolid`/`dynamic`, порталы.

Ключевые пути (все `ENGINE_PATH`; `RESOURCEDATA n` — номер ресурсного элемента пути, не координата):

- Двери ELM14_Door01/02/04/05/06/08/09/10/11/12 — циклы open/move/opcl/close (см. A). Door07 (#72) — одноразовый завал.
- #222 `Group1CTRL`: `0;0x110;Pal1EP;1;` → `0.2;Arch1EP;1;` → `0.4;Arch2EP;1;`.
- #218 `Pal1EP`: спван Pal1 → следование (1) → `2.5;0x111;Pal1;65;PalHolding` (Patrol по пути #221) + крик `co_paladin014` → отпустить (0). #219/#220 `Arch1EP`/`Arch2EP`: спван → следование → 22 (защёлка приседа) → 98 (Berserker, подтверждено по коду GC:100AD750 case 98 → ctor `1009D350`) → 0.
- #226 `Pal2EP`: спван Pal2 → следование → `4;65;PalHolding` (без отпускания — остаётся на патруле).
- #232 `BombGnome1EP`: спван → следование (3, режим 1) + `dem_fuse02sa` → `0x100c;142` (реплика).
- #236 `ExploCtrl`: `ExploEm1;1` + `0x111;BombGnome1;7;500` (суицид) + `Dbox1;1` + `Dbox2;1` + `GolvFlis;1` + `ExploEm2;1` (+0.2).
- #259 `DoorBomb`: спван DeadPal1/DeadKnit1 → старт Pal3EP/Pal4EP → взрывы `DoorEpxEM1/2` → спван Jassy → `0x30;BombBarrel` → `Doorshards`/`FloorShards` (разлёт) → Jassy `0x111;5;Gameplay\DM8JassindraLoop:0` → добивание `0x111;7;500` обоих «трупов».
- #271 `BombamanCtrl`: `Bombamannen` 1 (следование) + 22 → `DoorBomb;1` → реплики 102/103 → `8;33` (применить оружие).
- #273/#276 `Pal3EP`/`Pal4EP`: спван → анимации `diverse_animation:10/11` → `0.4;0x1;;2;` (пауза!) → `3.4;0x100d;…;0;` (снять неуязвимость) → отпустить; Pal3EP дополнительно снимает иммунитет с Bombamannen.
- #282/#286 `Arch3EP`/`Arch4EP`, #311 `Arch02EP` (Loop), #314 `Knit1EP` (Loop), #305 `Pal5EP`, #352 `BridgeBackupEP`, #297 `Engi01EP` (с паузой `0.2;0x1;;2;` и отпусканием на 2 c), #289 `EngiInformaEP` (с паузой `0.1;0x1;;2;` перед репликой 121).
- #320/#321 `Tel1Ctrl_1` (AutoStart) / `Tel1Ctrl_2` (AutoReset), #325/#326 `Tel2Ctrl_*`: маски `0x1012` дымок `TellPuff1/2` (#323/#324, частицы `fireballsmoke`, AutoStart+Loop) + `forc_wind204`. #338 `StartPuffCtrl` → `TellPuff3` (#336) на старте.
- #332/#340 `TelleKnit1/2Ctrl`: дымка + старт `TelleKnit1/2EP` (#333/#342) — патрули подкреплений.
- #344 `BridgeArchEP`: `0.5;0x31;BridgeArch;0;ge_archer123` → `1.5;TrapSetterEP;1;`. #346 `TrapSetterEP`: следование (1) → 64 (Survive) → 98 (Berserker) → `0x30;TrapSetterSnd;0;` (убить зацикленный звук!) → 22 → 0. #347 `TrapSetterSnd` (AutoStart+Loop): реплики 148/109/134.
- #435 `gnome_ncep`: спван gnome_nc → 2 (пауза) → 22 (присесть).
- #490 `Jassytalk1`: `0x100c;Jassy;127`. #501 `JasminCtrl`: Jassy анимация `DM8JassindraSmashed:0` + призрак (15;1) + `2.5;0x100b;triggetjas;0;`.
- #504 `chall_ep`: `ev_event08a` + `0x100c;cha_lexe;1` + `0x129;$game;0;` (особая награда бит 0 → `SPECIALAWARD_0 challenge:d_c2` из Campaign.xrg).
- #507 `tele_endep`: `0x30;Jassy;0;` + `0x100c;cha_jas;5` + `2;0x100b;tele_end;0;` + `5;0x100c;cha_tele;1` + `ev_event01`.
- #511 (безымянный, AutoStart): `2.6;0x110;wston2;1;` — запуск частиц #510. #583 `pickjasep` (GamePhysics, res 67): путь предмета Jassy; #221 `PalHolding` (Loop, res 16): путь патруля без сообщений.

NPC (27; все `FLAGS WaitSpawn`, т.е. появляются только по `0x100b`/EP): команды из [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg) — все `team 0`, кроме бомбардира (`team 1`, модель переопределена на `Players\Orc\OrcGhost`). События: Pal1 #215 `ON_DIE → 0x110;Pal2EP;1;` (дроп `item_potion_health`); Jassy #262 (`Coward`, `Hold`, `ONSTART_IMMUNE`, `ON_INJURED → JasminCtrl`); Bombamannen #268 `ON_SPAWN → self 22`; EngiInforma #288 `ON_ENEMY_SPOTTED → EngiInformaEP;2` (снятие паузы!); BridgeArch #343 `ON_INJURED/ON_ENEMY_SPOTTED → BridgeArchEP`; TrapSetter #345 `ON_SPAWN → self 22`, `ON_INJURED → TrapSetterEP`; gnome_nc #434 `ON_ENEMY_SPOTTED0 → self 22`, `ON_ENEMY_SPOTTED1 → self 0`, дроп `pickup_key_wood`. Патрули через `AI_PATH`: Arch3→Arch3EP, Arch4→Arch4EP, Arch02→Arch02EP, Knit1→Knit1EP, TelleKnit1→TelleKnit1EP, TelleKnit2→**TelleKnit1EP** (см. особенности). Пауза+Hold статисты: DeadPal1/DeadKnit1 (`ONSTART_PAUSE`). `AI_ONENEMYSPOTTED_RELEASE` (снять паузу при враге): Engi01, Pal5, Knit1, TrapSetter, BridgeBackup.

Предметы-связи: #316 `pickup_key_rusty`; #503 `pickup_mapscroll` (`MSG_ONPICKUP → chall_ep`); #582 `PICKUP_JASINDRA` (PARENT `pickjasep`, `MSG_ONPICKUP → tele_endep`); #248 `BombBarrel` (`MODEL World\Stuff\BoomBarrel1`, уничтожается DoorBomb). Остальные 24 предмета — монеты, камни, болты (в сценарии не участвуют).

Эмиттеры (все `0x110 → Emit`): #234/#235 `ExploEm2/Em1` (`test_explosion`, v1), #260/#261 `DoorEpxEM1/2` (`test_explosion`, v1/v3), #300 `BombEmmy` (`bomb_normal`, v30).

Разрушаемые: `Dbox1/2` (#171/#172, `DAMAGE 25`); бочки `BarL1/2` (#301/#302, `UNSTABLE`, `DAMAGE 25/35`, `Pushing`); `Doorshards` (#238 + дети #239–#247) и `FloorShards` (#249 + дети #250–#258) — осколки двери/пола; `GolvFlis` (#292 + дети #293–#296 с `DESTROYPHYSTIME/DESTROYTIME`).

Порталы BSP: `USERPORTAL` есть у путей дверей 05/10/11/12 (имена `Portal_02..05`) + 4 `func_userportal` (#64/#82/#97/#110, номера 1–4). Прямых сообщений им нет — управляются кодом пути (Play открывает, конец с AutoReset закрывает).

Страховки: `fleezone` #113 (−13312,−4096,−864), #153 (1344,384,−576), #154 (192,−832,−576) — под картой; игрок, простоявший 6 c, проваливает миссию «побегом».

Диалоги (`rpg`): #505 `cha_lexe` (`DM08`), #508 `cha_tele` (`Teleporter`), #584 `cha_jas` (`dm08`) — якоря реплик `0x100c`; данные диалогов вне разбора.

## Цепочки

1. **Двери/ключи.** Сторона `;2` дверей 01 и 08 и дверь 09 заперты (`WaitSpawn` #5/#79/#80 + rattle-звук при касании). Rusty key (#316) → USE #438 → #5 активна + засада Arch3. Wood key (дроп gnome_nc ← #315) → USE #436 или #437 → обе стороны двери 09 активны + засада Pal6 (#317) + удаление парного ключа и rattle. Одноразовая падающая дверь 07 (#77, `DELAY −1`).
2. **Засада Group1.** #223 → Group1CTRL → Pal1EP/Arch1EP/Arch2EP (спавн, следование, патруль PalHolding/присед/Berserker). Смерть Pal1 → Pal2EP (подкрепление); #230 спавнит Pal2 напрямую. #237 → BombGnome1EP (гном с фитилём идёт) → #233 (фильтр по имени) → ExploCtrl: взрывы, суицид гнома, разлёт Dbox1/2 и GolvFlis.
3. **Бочки.** #213 (`Once`, `DELAY 2`) → BombEmmy (бомба v30) + скат BarL1/BarL2.
4. **Взрыв двери (кульминация дикой части).** #269 спван Bombamannen → #270 → BombamanCtrl → DoorBomb: гибель DeadPal1/DeadKnit1, старт Pal3EP/Pal4EP (пауза `0x1;;2;` на 0.4 c), взрывы, разлёт осколков, появление и крик Jassy. #274 снимает паузы (Pal3EP сразу, Pal4EP с задержкой 2 c); затем EP снимают неуязвимость (`0x100d`) и отпускают паладинов в бой. #491 — реплика Jassy 127 при подходе.
5. **Инженеры.** #105 → EngiInformaEP (пауза; возобновление — когда EngiInforma заметит врага → реплика 121 `co_engineer011`). #291 → Engi01EP (пауза; #298/#299 снимают → на 2 c отпуск в ИИ).
6. **Мост/телепорт-подкрепления.** #331/#339 → Telle-пуфы + патрули TelleKnit1/2; #339 также спавнит BridgeArch и TrapSetter. BridgeArch (ранен/заметил) → BridgeArchEP → TrapSetterEP: TrapSetter в Berserker + гашение зацикленного звука TrapSetterSnd. #350 → BridgeBackup.
7. **Финал Jassy.** USE #581 (`triggetjas`, активен сразу) → путь `pickjasep` везёт предмет → подбор #582 → `tele_endep`: удалить Jassy, реплики `cha_jas:5` → `cha_tele:1`, звук `ev_event01`, спван адресата `tele_end` (не найден, см. ниже).
8. **Карта-сокровище.** Подбор `pickup_mapscroll` #503 → `chall_ep`: звук + реплика `cha_lexe:1` + `0x129;$game;0` → бит 0 → бонусное испытание `d_c2` (подтверждено связкой с Campaign.xrg).
9. **Фон.** #511 (AutoStart, безымянный) → частицы `wston2`; #337 → стартовая дымка; #419–#421/#502 — смена моделей древесных тайлов; 54 футстепа; aidie/fleezone-сетки.

Все адресаты, кроме одного, разрешены в TARGETNAME-индексе (поиск без учёта регистра; `$game` — объект игры; пустые цели `0x31` — сам отправитель). Единственный неразрешённый: `tele_end` (#507 `TIMEDMESSAGE2`).

## Проблемы, особенности, ремейк

Легенда: **[Д]** данные, **[К]** проверено по оригинальной функции, **[В]** вывод, **[?]** не установлено.

- **[Д]** #80 задаёт `USE_RPGOBJECT pickup_key_rusty`, но не флаг `USE`. **[К]** После взвода срабатывает от касания без проверки предмета в оригинале и ремейке. По решению пользователя 2026-10-09 в 5.9.6 автоматическое включение USE отменено: после деревянного ключа стороне #80 не нужен второй, ржавый ключ ([разбор](../plans/stage-5-9-remainders.md)). Полное прохождение этим не доказано.
- **[Д]** Адресат `tele_end` (#507) отсутствует среди 113 TARGETNAME retained-выгрузки; **[?]** находится ли он в исключённых корнях префабов (вне границ разбора). **[К]** Отправка по имени без совпадений уходит никому (`GW:100AEDC0`), падения нет — запись фактически no-op, остальной финал работает.
- **[Д]** #294 `DESTROYPHYSTIME "0,5"` — десятичная запятая вместо точки (у соседей `0.5`); **[В]** likely опечатка данных (целый разбор даст 0).
- **[Д]** #341 `TelleKnit2` имеет `AI_PATH TelleKnit1EP`, хотя существует `TelleKnit2EP` (#342). **[В]** Похоже на copy-paste: оба рыцаря патрулируют один путь.
- **[Д]** Jassy: `AI_ONSTART_IMMUNE 1`, и ни одна запись уровня не шлёт ей `0x100d`; #581 не имеет `WaitSpawn`, поэтому `0x100b;triggetjas` из JasminCtrl — no-op (ответ как на `0x134`). **[В]** Ветка `ON_INJURED → JasminCtrl`, вероятно, недостижима (иммунную нельзя ранить), а финал проходится через изначально активный #581 — похоже на остаток раннего дизайна. **[?]** Точное условие срабатывания `ON_INJURED` при иммунитете — runtime, здесь не проверялось.
- **[Д]** #77: `Once` + `DELAY −1`. **[К]** Срабатывает один раз и не удаляется (счётчик −1 не тикает).
- **[Д]** #274 без `Once` шлёт импульс 2 путям, которые игрок обычно ещё не запустил. **[К]** Импульс 2 по idle-пути = `Play(1)`; паузы `0x1;;2;` на 0.4 c ловят оба порядка, повторное касание досылает импульс — **[В]** цепочка самосогласована.
- **[Д]** Нумерация дверей без 03; #213 без `INSTANT1`, #502 только с `INSTANT1`, #5 только с `INSTANT1` — код шлёт имеющиеся записи по порядку ключей, это норма.
- **[К]** Импульс ИИ 98 = Berserker: подтверждено по `GameClasses.dll.asm`, `sub_100AD750`, `case 98 → sub_1009D350` (ctor Berserker; соседи 96/97/99/100 — Normal/Coward/Sneaker/Passive). В ремейке та же карта: [AiCombatRules.cs](../../src/Reclave.Game.Server/AI/AiCombatRules.cs), [AiCore.Impulses.cs](../../src/Reclave.Game.Server/AI/AiCore.Impulses.cs).
- **[Д/К]** Ремейк покрывает нужное карте: паузы `0x1` и `Play`/резерв ([Attach.cs](../../src/Reclave.Game.Server/Attach.cs), строки 560–632, 644–669), `mergedsolid` ([Relays.cs](../../src/Reclave.Game.Server/Relays.cs)), телепорт с относительной матрицей и telefrag ([Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), строки 386–501), aidie/зоны (там же), эмиттеры ([Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs)), `MSG_ONPICKUP` ([Items.cs](../../src/Reclave.Game.Server/Items.cs)), `Once`/`DELAY −1`/`MESSAGE_DELAYED`/`INTERSECTOBJECTS` ([TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs)). Других существенных расхождений статическим разбором не выявлено.

## Проверки (предложены, здесь НЕ выполнены)

1. **Дверь 05 с двух сторон.** Состояние: новая игра у Door05. Действие: коснуться #66, затем #67. Ожидается: `Play(0)`/`Play(1)`, звуки `door_wd02*`, BSP-портал 1 открывается при пуске и закрывается в конце (AutoReset).
2. **Запертая дверь 01.** Состояние: без ключа. Действие: подойти к #465 → должен играть `rattledoor`; подобрать #316, USE у #438. Ожидается: #5 активен, #465 удалён, Arch3 патрулирует (Arch3EP).
3. **Деревянный ключ и засада.** Состояние: #315 пройден, gnome_nc убит/ключ подобран. Действие: USE у #436. Ожидается: #79/#80 активны, Pal6 в мире, #437/#463/#464 удалены, ключ израсходован. В ремейке дополнительно проверить требование ржавого ключа у #80 (расхождение!).
4. **Телепорты и дымки.** Состояние: у #48. Действие: войти. Ожидается: перенос к #37 с сохранением относительного поворота, дымка TellPuff2 + `forc_wind204`, автовыключение через 2 c; обратно через #36.
5. **Взрыв двери.** Состояние: у #270 после #274. Действие: войти в #270. Ожидается: DoorBomb: взрывы, разлёт Doorshards/FloorShards, удаление BombBarrel, крик Jassy, Pal3/Pal4 после снятия пауз теряют иммунитет и атакуют.
6. **Карта и награда.** Состояние: у #503. Действие: подобрать свиток. Ожидается: `chall_ep` → звук, реплика `cha_lexe:1`, бит особой награды 0 → открыто испытание `d_c2`.
7. **Финал.** Состояние: у #581. Действие: USE → дождаться предмета → подобрать #582. Ожидается: `tele_endep`: Jassy удалена, реплики `cha_jas:5`/`cha_tele:1`, звук; проверить адресат `tele_end` (в выгрузке отсутствует).
8. **Футстепы/страховки.** Состояние: в зоне #523. Действие: стоять. Ожидается: `ft_water01a` каждые 3 c; падение за край над #585 → aidie толкает вниз; 6 c в fleezone → провал «побег».

## Ссылки

Первичка: [Wilderness_II.json](../../analysis/work/muse-levels/worlds/Wilderness_II.json), [Wilderness_II-scenario.txt](../../analysis/work/muse-levels/worlds/Wilderness_II-scenario.txt), [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg), [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg). Теория: [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md), [ai.md](../../analysis/gameplay/ai.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), [character.md](../../analysis/gameplay/character.md), [game.md](../../analysis/gameplay/game.md), [level-objects.md](../../analysis/formats/level-objects.md), [paths.md](../../analysis/formats/paths.md), [physics.md](../../analysis/engine/physics.md), [server.md](../../analysis/engine/server.md). Код оригинала: `GameClasses.dll.asm` `sub_100AD750` (GC:0x100AD817…0x100AD957, личности 96–100). Ремейк: [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Relays.cs](../../src/Reclave.Game.Server/Relays.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs), [Items.cs](../../src/Reclave.Game.Server/Items.cs), [AiCombatRules.cs](../../src/Reclave.Game.Server/AI/AiCombatRules.cs).
