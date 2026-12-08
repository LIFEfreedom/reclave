# ancestors

Границы: выводы об отсутствии классов, адресатов или режимных ключей относятся к рассмотренным объектам; исключённые префабы могут создавать дополнительные объекты. Разбор статический, предлагаемые игровые проверки здесь не выполнялись.

Источник: `Sbz1/Worlds/ancestors.XW` (выгрузка `analysis/work/muse-levels/worlds/ancestors.json`, индексы ниже — ObjectIndex с нуля в ORIGINAL OBJECTATTRIBS). Worldspawn #0: `NAME=The Ancestors`, `AUTHOR=Mikael Wahlberg`, `RESOURCES=ancestors.xrs`, `PLAYERS=-` (ключ проглатывается, см. [world.md](../../analysis/gameplay/world.md)). Всего 580 объектов, после исключения 46 `light` и 1 `prefab` — 533; явных `trigger*` — 117 (изучены все).

## Роль карты

Подтверждено: миссия кампании светлой стороны `l_m8` ([Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg), строки 655–669): `*location Ancestors`, `*type mission`, `*map Ancestors`, музыка `light_02_a/b`, `*cutscene_win l_sb3` (сторибук `stl03`), награда `challenge:l_m9,gold:400`. Не тестовая, не ролик, не frontend.

Старт один: `INFO_PLAYER_START` #96 у лодки (`-1157,-2496,-1157`). Роликовая камера-аналог: `inter` #95 (loop) + `INFO_INTERMISSION` #94 (`PARENT=inter`). Отдельного выхода-портала нет; победа — сообщение `0x128;$game;1` из таймлайна `Wincam` #408 (t=29). Поражение: `fleezone` #97 (6 с внутри — побег, `GC:101505A0`) и гибель всех игроков; чекпоинтов на карте нет (класс отсутствует в переписи), возрождений нет.

Сложность/режим через `SERVERFLAGS`: только три монеты #361–363 `S0+...+S7` (= маска по умолчанию `0xFF`), то есть gating по сложности отсутствует; `DIFFICULTY`/`SPAWNTYPE` ни на что не влияют (семантика: [objects.md](../../analysis/gameplay/objects.md), раздел флагов).

Цель миссии (вывод из цепочек): пройти интро у Головы предка (разблокировка дверей), добыть канистру с газом у GasRunner, заправить шар, улететь (финал `FinishFilm` → `ShipBackCam` → `Wincam`). Арена гладиаторов с ржавым ключом — побочная ветка (необязательна для победы, см. цепочки).

## Перепись

Классы (из выгрузки): `worldspawn` 1, `engine_path` 137 (из них 124 именованных: 30 створок дверей + контроллеры/таймлайны/камеры; безымянных 13), `func_userportal` 14, `trigger` 9, `trigger_ext` 102, `model` 123, `worldsky` 1, `ext_model` 3, `sound` 13, `info_intermission` 1, `info_player_start` 1, `fleezone` 1, `trigger_damage` 1, `character` 60, `item` 25, `mergedsolid` 1 (`sandCloud`), `emitter` 13, `dynamic` 2 (физические обломки, в сценариях не участвуют), `wallmark` 9 (кровь), `hook_to_target` 5 (такелаж корабля), `engine_rotate` 1 (дым корабля), `static` 4, `trigger_waterjump` 2, `trigger_aidie` 3, `rpg` 1 (`narr`, `DIALOGUE=DM08`). `model`/`static`/`ext_model`/`sound`/`wallmark`/`hook_to_target` имен и сценарных ключей не несут (проверено проходом по выгрузке). `messagepipe`/`messagebranch`/реле-`system` на карте нет; роль реле выполняют `trigger_ext` и таймлайны `engine_path`.

Исключения из разбора (по заданию): 46 корневых `light`, 1 `prefab`, флора/префабы/факелы и их вложенные триггеры не разворачиваются. Ссылка `#111 PARENT=shark1` ведёт на объект вне оставшихся (возможно, исключённый префаб) — помечена как внешняя, не как сломанная.

Условные обозначения кодов (полный каталог: [objects.md](../../analysis/gameplay/objects.md)): `0x110` импульс (P0 — значение); `0x111` команда ИИ (P0 — тип, см. [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md)); `0x100B` появление (P0≥0 снять `WaitSpawn`, P0<0 поставить); `0x100C` реплика диалога (P0 — номер); `0x30` удалить; `0x31` звук в точке цели (пустая цель — сам отправитель); `0x1` пауза пути до импульса P0 (`GC:10019150`); `0x12A` затемнение (мс, >0 в чёрное); `0x128` конец испытания; `0x1008`/`0x1009` вкл/выкл режима ролика (`AI_SCRIPTONLY`); `0x100E` отдать под ИИ; `0x1011` тряска камеры; `0x1017` полнотелая анимация. Связывание по `TARGETNAME` — без учёта регистра; несколько совпадений перечислены. Формат записей: `КОД;ЦЕЛЬ;P0;СТРОКА`, у `TIMEDMESSAGE` спереди время `t;`.

Умолчания классов (проверено по [objects.md](../../analysis/gameplay/objects.md), наследование из `.xrg` не требуется — у всех `trigger*` карты `TemplateChain` из одного класса): `trigger`: `MODE=0`, `ACTIVE=0`, маска `CHARACTER`; `trigger_ext`: `INTERSECTIONFLAGS=CHARACTER` (ловит игрока и NPC — у игрока флаги `CHARACTER+PLAYER`, см. [physics.md](../../analysis/engine/physics.md)), `TRIGGERFLAGS=0`, `DELAY=0`. Ниже «(насл.)» = унаследовано/по умолчанию, поле не выдумывается.

## Каталог триггеров

Все 117: `trigger` 9 + `trigger_ext` 102 + `trigger_damage` 1 + `trigger_waterjump` 2 + `trigger_aidie` 3. Ни у одного нет `ACTIVE`, `TRIGGEROBJECTS`, `INTERSECTOBJECTS`, `PHYSMODEL`, `HP`/границ урона — объём у всех задан `BSPMODELINDEX` (индекс подмодели мира, не координата).

### `trigger` (9): касание → `0x110` с P0=`MODE` на `TARGET`

| # | Имя | BSP / ORIGIN | TARGET, MODE | Адресаты | Повтор |
|---|---|---|---|---|---|
| 6 | `NomoreEnter` | 3 / `0 2208 -240` | `tdoor`, 2 (закрыть) | #3,#4 `tdoor` | каждое уведомление (насл. flags) |
| 19 | — | 5 / `-576 2408 -236` | `tdoor3`, 1 (открыть) | #24,#25 `tdoor3` | каждое уведомление |
| 32 | — | 16 / `608 2576 -240` | `tdoor6`, 2 (закрыть) | #30,#31 `tdoor6` | каждое уведомление |
| 52 | — | 19 / `0 -48 -480` | `tdoor7`, 2 (закрыть) | #50,#51 `tdoor7` | каждое уведомление |
| 136 | — | 51 / `968 2496 -216` | `tdoor14`, 2 (закрыть) | #133,#134 `tdoor14` | каждое уведомление |
| 140 | — | 54 / `1392 1224 -192` | `tdoor15`, 1 (открыть) | #138,#139 `tdoor15` | каждое уведомление |
| 574 | — | 188 / `544 2576 -240` | `tdoor6`, 2 (закрыть) | #30,#31 | каждое уведомление |
| 575 | — | 189 / `544 2656 -240` | `tdoor6`, 1 (открыть) | #30,#31 | каждое уведомление |
| 576 | — | 190 / `608 2656 -240` | `tdoor6`, 1 (открыть) | #30,#31 | каждое уведомление |

Соглашение MODE (вывод из пар «открыть/закрыть» и имени `NomoreEnter`): 1 = играть seq 0 (открыть), 2 = seq 1 (закрыть).

### `trigger_ext` сценарные (63)

«Условие» — `INTERSECTIONFLAGS` или Character (насл.); `0x110` от другого объекта срабатывает всегда (кроме `WaitSpawn`). Отправитель записей `0x110` — активатор, `0x111` — владелец записи (P1 — активатор).

| # | Имя / BSP / ORIGIN | Условие, флаги, DELAY | Исходящие → адресаты |
|---|---|---|---|
| 7 | `TalkingDone` / 4 / `0 2304 -240` | Character (насл.), `WaitSpawn`, 0 | `0x110;tdoor;1` → #3,#4 (открыть главную дверь). Включается `AncaCtrl` t=29; повтор после включения |
| 20 | — / 6 / `-576 2656 -240` | Character (насл.), 0, 0 | `0x100b;orc3;0` → #292,#342 (оба!); `0x110;tdoor4;1` → #26,#27; `0x100b;orc3_2;0` → #467. Повтор |
| 22 | — / 7 / `-576 2568 -240` | `Player`, 0, 0 | `TARGET=tdoor4,MODE=2` — классом игнорируются (данные-мусор); `0x110;tdoor4;2` → #26,#27 (закрыть). Повтор |
| 54 | `oldexitdoor` / 20 / `0 48 -480` | Character (насл.), 0, 0 | `0x110;tdoor7;1` → #50,#51 (открыть). Уничтожается `AncaCtrl` t=29; повтор до этого |
| 62 | — / 23 / `-552 160 -496` | Character (насл.), 0, 0 | `0x110;tdoor8;1` → #60,#61; `0x110;Rushers1;1` → #279 (перезапуск: бомба). Повтор |
| 63 | `Key_Door01` / 24 / `-476 160 -496` | Character (насл.), `WaitSpawn`, 0 | `0x110;tdoor8;2` → #60,#61; `0x110;Roomspawn1;1` → #336 (спавн orc1,gobby1,gobby2,explorer). Включается `AncaCtrl` t=29; повтор |
| 67 | — / 27 / `-968 2496 -240` | Character (насл.), 0, 0 | `0x100b;orc3;0` → #292,#342; `0x110;tdoor9;1` → #65,#66; `0x100b;orc3_2;0` → #467. Повтор |
| 68 | — / 28 / `-888 2496 -240` | Character (насл.), 0, 0 | `0x110;Roomspawn2;1` → #337 (orc2,gobby3,gobby4,gobby5,Berz3×2); `0x110;tdoor9;2` → #65,#66. Повтор |
| 78 | — / 31 / `-1376 1308 -272` | Character (насл.), 0, 0 | `0x110;Roomspawn2;1` → #337; `0x110;tdoor10;1` → #76,#77. Повтор |
| 79 | — / 32 / `-1376 1388 -272` | Character (насл.), 0, 0 | `0x110;Roomspawn1;1` → #336; `0x110;tdoor10;2` → #76,#77. Повтор |
| 104 | `ArenaExitTrg` / 36 / `556 862 -494` | Character (насл.), `WaitSpawn`, 0 | `0x110;tdoor11;2` → #102,#103; `0x110;Rushers1;1` → #279. Включается #562 (ключ); повтор. Дубликат #571 |
| 108 | `SkattBackdoor` / 39 / `476 192 -224` | Character (насл.), `0` явно, 0 | `0x110;SkrattRatte;1` → #286 (звук `rattledoor`). Повтор |
| 109 | — / 40 / `568 192 -224` | Character (насл.), 0, 0 | `TARGET=tdoor12,MODE=2` игнорируются; `0x110;Rushers1;1` → #279; `0x110;SkrattRatte;1` → #286. Повтор. Дверь `tdoor12` открывается только этим путем косвенно? Нет — ей шлёт только #109? Нет: #109 шлёт лишь Rushers1/SkrattRatte; `tdoor12` без входящих (см. проблемы) |
| 120 | — / 44 / `1464 416 -224` | Character (насл.), 0, 0 | `0x110;LookedDoorSnd1;1` → #265 (`rattledoor` у запертой `tdoor13`). Повтор |
| 127 | — / 47 / `0 1392 -224` | `Player`, 0, 0 | `0x110;tdoor2;1` → #125,#126; `0x110;Rushers1;1` → #279. Повтор |
| 135 | — / 50 / `888 2496 -216` | Character (насл.), 0, 0 | `0x110;tdoor14;1` → #133,#134; `0x100b;orc4;0` → #425. Повтор |
| 141 | — / 55 / `1392 1304 -192` | Character (насл.), 0, 0 | `0x110;GasRunnerEP;1` → #370; `0x110;tdoor15;2` → #138,#139; `0x100b;BigCrawler2;0` → #470. Повтор |
| 147 | — / 56 / `576.25 2402 -235` | Character (насл.), 0, 0 | `MESSAGE=0x110;tdoor5;1` → #28,#29 (та же группа, что `MESSAGE_INSTANT*`). Повтор |
| 148 | `YardDoorTrg` / 57 / `0 1307 -210` | `Player`, `WaitSpawn`, 0 | `0x110;tdoor2;2` → #125,#126. Включается `Pickups3EP`; повтор |
| 151 | `Key_Door02` / 58 / `-572 2324 -236` | `Player`, `WaitSpawn`, 0 | `0x110;tdoor3;2` → #24,#25; `0x100b;orc3;0` → #292,#342; `0x100b;orc3_2;0` → #467. Включается `AncaCtrl` t=29; повтор |
| 152 | `Key_Door03` / 59 / `572 2324 -236` | Character (насл.), `WaitSpawn`, 0 | `0x110;tdoor5;2` → #28,#29. Включается `AncaCtrl` t=29; повтор |
| 184 | — / 62 / `1024 768 -604` | `Player`, `Once`, 0 | `0x110;CrawlerCtrl;1` → #189 (волна 1); `0x100b;EnterFirst;0` → #562; `0x30;StillLeave;0` → #563,#570 (оба!); `0x100b;EnterFirst2;0` → #564. Разовое, самоудаляется |
| 185 | — / 63 / `1024 768 -624` | Character (насл.), 0, `0.2` | `0x111;$activator;7;-1` — урон −1 себе = лечение 1 входящему. Перезарядка 0.2 с |
| 195 | `GruntTrg` / 64 / `1024 768 -612` | `Player`, `Once+WaitSpawn`, 0 | `0x110;GruntCtrl;1` → #204 (волна 2). Включается `Pickups1EP`; разовое |
| 210 | `GladiatorTrg` / 65 / `1024 768 -596` | `Player`, `Once+WaitSpawn`, 0 | `0x110;AncHeadCam;1` → #207 (интро волны 3). Включается `Pickups2EP`; разовое |
| 224 | `ChallangeTrg` / 66 / `0 1276 -222` | `Player`, 0, 0 | `0x110;ArenaChallange;1` → #225. Уничтожается `Pickups3EP`; повтор до этого |
| 236 | — / 67 / `0 2618 -206` | `Player`, `Once`, 0 | `0x110;Fadoss;1` → #552 (старт интро). Разовое |
| 284 | `FwTrg1` / 70 / `8 508 -182` | `Player`, `Once+WaitSpawn`, 0 | `0x100b;FallingWulf;0` → #283 (падающий всадник). Включается `AncaCtrl` t=29; разовое |
| 324 | `Key_Door01lok` / 72 / `-480 192 -492` | `Player`, `0` явно, 0 | `0x110;Key_Door01lokS;1` → #325 (`rattledoor` + реплика `Anc_Guard03` 103). Уничтожается `AncaCtrl` t=29; повтор |
| 327 | `Gladren1Trg` / 73 / `318 620 -484` | `Player`, 0, 0 | `0x110;Gladren1;1` → #326 (реплика `Anc_Guard06` 108 + открыть вход). Уничтожается `Pickups3EP`; повтор |
| 340 | `Infomercal` / 75 / `102 3448 -62` | `Player`, 0, 0 | `0x110;BaloTalkEP;1` → #341 (реплика `BaloGuard` 114). Уничтожается смертью `BaloGuard` #338 / `SnipaWulfCtrl` / `Baloonclear`; повтор |
| 364 | `Arenaloked` / 82 / `477 827 -498` | Character (насл.), 0, 0 | `0x110;loksnd;1` → #365 (`rattledoor`). Уничтожается `ArenaChallange`/`Gladren1`; повтор |
| 366 | `YardDoorLokd` / 83 / `0 1319 -206` | Character (насл.), `0` явно, `10` | `0x31;tdoor2;0;rattledoor` — звук в точке #125,#126. Уничтожается `Pickups3EP`; перезарядка 10 с |
| 405 | `GasTrg2` / 100 / `-1061 960 -434` | `Use`, `Once`, 0; `USE_RPGOBJECT=pickup_gascanister` | USE цепочка (подсказка `0x101F`, расход предмета без `DONTDESTROY` — наличие флага у канистры не установлено, `Sv.xrg` отсутствует): `0x110;GasCan;1` → #531; `0x30;GasTrg1;0` → #534. Разовое |
| 407 | `FinishFilm` / 101 / `-304 3552 53` | `Player`, `WaitSpawn`, `0.5` | `0x12a;$game;500` (затемнение 500 мс); `MESSAGE_DELAYED0=0x110;ShipBackCam;1` → #542; `MESSAGE_DELAYED1=0x110;AICONTROLL;1` → #543. Включается `Baloonclear`; перезарядка 0.5 с |
| 426 | — / 106 / `1028 2496 -198` | `Player`, `Once`, 0 | `0x100b;gobby6;0` → #343; `0x100b;orc3;0` → #292,#342; `0x100b;PoorThing;0` → #465. Разовое |
| 427 | — / 107 / `1120 2496 -184` | `Player`, `Once`, 0 | `0x110;Flyer1Releaser;1` → #423. Разовое |
| 439 | `SpeakTrg1` / 108 / `-80 -128 -496` | `Player`, 0, 0 | `0x110;Anc_Guard01EP;1` → #438 (диалог стража 104–106). Уничтожается `Anc_Guard02EP`; повтор |
| 441 | `SpeakTrg2` / 109 / `80 -128 -496` | `Player`, 0, 0 | `0x110;Anc_Guard02EP;1` → #440. Уничтожается `Anc_Guard01EP`; повтор |
| 448 | — / 114 / `1430 2148 -266` | `Player`, 0, 0 | `0x110;Flyer2Releaser;1` → #424. Повтор (перезапуск таймлайна) |
| 449 | — / 115 / `1238 2388 -208` | `Player`, `Once`, 0 | `0x110;Flyer3Releaser;1` → #447. Разовое |
| 450 | — / 116 / `1238 2608 -208` | `Player`, `Once`, 0 | то же → #447. Разовое |
| 451 | — / 117 / `1324 2498 -208` | `Player`, `Once`, 0 | то же → #447. Разовое |
| 452 | `NiceDoneTrg` / 118 / `318 620 -496` | `Player`, `WaitSpawn`, 0 | `0x110;NiceDone;1` → #453 (реплики `Anc_Guard06` 110,111). Включается `Pickups3EP`, НО уничтожается `AncaCtrl` t=30 — порядок-зависимо (см. проблемы); повтор |
| 454 | `NiceDoneTrg2` / 119 / `0 1204 -226` | `Player`, `Once+WaitSpawn`, 0 | `0x110;NiceDone2;1` → #455 (реплика `Anc_Guard04` 112). Включается `Pickups3EP`; разовое |
| 460 | `Infomercal2` / 120 / `102 3448.5 -64` | `Player`, `WaitSpawn`, 0 | `0x110;BaloTalk2EP;1` → #461 (реплика `BaloGuard` 115). Включается `SnipaWulfCtrl`, уничтожается `Baloonclear`; повтор |
| 463 | — / 121 / `-152 -1988 -1032` | `Player`, `Once`, 0 | `0x100b;Jumper1;0` → #253; `0x100b;Jumper2;0` → #464. Разовое |
| 530 | `Balospeak3` / 163 / `103 3347 -36` | `Player`, `Once+WaitSpawn`, `1` | `0x100c;BaloGuard;122` → #338; `MESSAGE_DELAYED0=0x100c;BaloGuard;117`. Включается `BaloGuardEP`; разовое, затем самоудаление |
| 534 | `GasTrg1` / 165 / `-1117 960 -434` | `Use`, `Once`, 0; `USE_RPGOBJECT=pickup_gascanister` | `0x110;GasCan;1` → #531; `0x30;GasTrg2;0` → #405. Разовое (парный к #405) |
| 535 | `GasTrg3` / 166 / `-1061 960 -432` | `Use`, `Once+WaitSpawn`, 0 (предмет не задан → `use_generic`) | `0x110;GasCan;1` → #531 (повторный пуск идущего пути — пустой). Включается/уничтожается самим `GasCan` (t=0.025/t=3); разовое |
| 536 | `GasTrg4` / 167 / `-1117 960 -432` | то же, что #535 | то же → #531. Разовое |
| 538 | — / 169 / `-1160 -2496 -1148` | `Player`, `Once`, 0 | `0x110;FakeShip;1` → #537 (корабль-фантом; срабатывает сразу на старте — рядом со спавном). Разовое |
| 560 | `Dlock1` / 175 / `-572 2324 -234` | `Player`, `0` явно, `5` | `0x31;;0;rattledoor` (себе). Уничтожается `AncaCtrl` t=10; перезарядка 5 с. Та же точка, что #151 |
| 561 | `Dlock2` / 176 / `572 2324 -234` | то же | то же. Та же точка, что #152 |
| 562 | `EnterFirst` / 177 / `552 828 -486` | `Use`, `WaitSpawn`, 0; `USE_RPGOBJECT=pickup_key_rusty` | `0x100b;ArenaExitTrg;0` → #104,#571. Включается #184; повтор (ключ расходуется по общим правилам, если нет `DONTDESTROY` — не установлено) |
| 563 | `StillLeave` / 178 / `552 860 -492` | Character (насл.), `0` явно, 0 | `0x110;tdoor11;2` → #102,#103; `0x110;Rushers1;1` → #279. Уничтожается #184; повтор. Дубликат #570 |
| 564 | `EnterFirst2` / 179 / `552 828 -482` | `Player` + `USE_RPGOBJECT=pickup_key_rusty` БЕЗ флага `Use`, `WaitSpawn`, `5` | В оригинале — срабатывание от касания (ветка USE не включается, `GC:1006D240`): `0x31;;0;rattledoor`; `0x100c;narr;2` → #565 (строка рассказчика 2, `DM08`). Включается #184, уничтожается подбором ключа #214; перезарядка 5 с. Ремейк сохраняет касание (решение 5.9.6) |
| 568 | `ArenaEnterTrg` / 182 / `472 800 -492` | Character (насл.), `WaitSpawn`, 0 | `0x110;tdoor11;1` → #102,#103. Включается `ArenaChallange`/`Gladren1`; повтор. Дубликат #569 |
| 569 | `ArenaEnterTrg` / 183 / `472 860 -492` | то же | то же. Дубликат #568 |
| 570 | `StillLeave` / 184 / `552 796 -492` | Character (насл.), `0` явно, 0 | как #563. Уничтожается #184; повтор |
| 571 | `ArenaExitTrg` / 185 / `556 794 -494` | Character (насл.), `WaitSpawn`, 0 | как #104. Включается #562; повтор |
| 572 | `Key_Door01` / 186 / `-476 224 -496` | Character (насл.), `WaitSpawn`, 0 | как #63. Включается `AncaCtrl` t=29; повтор |
| 573 | — / 187 / `-552 224 -496` | Character (насл.), 0, 0 | как #62 → #60,#61 + #279. Повтор |

### `trigger_ext` шагов/звуков (39): идентичные настройки, DELAY=3, Player+Character, без имени и флагов

Все шлют `0x31;;0;<звук>` себе (звук шагов в точке триггера), перезарядка 3 с, повторные. BSPMODELINDEX 122–160 (по порядку индексов), ORIGIN рядом с BSP (см. строку).

`ft_bush01a` (34): #480 (`-900 352 -528`), #481 (`-900 48 -528`), #482 (`-1220 360 -528`), #483 (`-1220 672 -528`), #484 (`-892 672 -528`), #485 (`-892 976 -528`), #490 (`-1212 1568 -272`), #491 (`-1540 1568 -272`), #494 (`-448 3080 -264`), #495 (`-576 3320 -272`), #496 (`-496 3480 -264`), #497 (`-168 3312 -264`), #498 (`464 3080 -264`), #499 (`-240 1536 -272`), #500 (`240 1528 -272`), #501 (`464 1912 -264`), #502 (`688 2168 -272`), #503 (`456 2168 -264`), #504 (`128 1920 -264`), #505 (`-128 1912 -264`), #506 (`-448 1912 -264`), #507 (`-456 2168 -272`), #508 (`-696 2168 -272`), #510 (`1536 2488 -256`), #511 (`1728 1824 -256`), #512 (`1024 1824 -256`), #513 (`1024 3064 -256`), #514 (`1072 3184 -224`), #515 (`1384 3192 -224`), #516 (`1696 3192 -224`), #517 (`1720 3064 -256`), #518 (`1024 2776 -240`), #519 (`1024 2224 -240`), #520 (`-724 -1508 -1000`).

`ft_water01a` (5): #479 (`-384 -2272 -1460`), #492 (`-1568 1984 -312`), #493 (`-1184 1984 -312`), #521 (`1844 2476 -280`), #527 (`1028 752 -622`).

### Остальные (6)

| # | Класс | BSP / ORIGIN | Настройки и эффект |
|---|---|---|---|
| 111 | `trigger_damage` | 41 / `-966 -2636 -1232` | `DAMAGE=40`, `PARENT=shark1` (вне выгрузки — внешняя ссылка). Урон касающемуся по общим правилам (`DAMAGETYPE` насл. 1, интервал насл.), отправитель — триггер; на месте ORIGIN, пока нет родителя |
| 547 | `trigger_waterjump` | 171 / `-1184 1984 -292` | Без ключей (маска `USE`→`USE\|PLAYER` из класса). Скорость (10,0,20) в курсе активатора + режим движения (`GC:10137BE0`); только через USE-цепочку |
| 548 | `trigger_waterjump` | 172 / `-1568 1984 -292` | То же |
| 554 | `trigger_aidie` | 174 / `-384 -2272 -1476` | `VELOCITY=0,0,-2`: каждый тик задаёт ИИ внутри скорость ·0.05; >40 тиков (`ACTIVATIONDELAY` насл.) — урон 10000/тик (`Suffocate`). Ловушка для ИИ в воде у старта |
| 566 | `trigger_aidie` | 180 / `-1184 1984 -321` | Без ключей (скорость насл. 0 — только урон застойникам). Пара к #547 |
| 567 | `trigger_aidie` | 181 / `-1568 1984 -321` | То же. Пара к #548 |

## Двери (`engine_path` пары) и порталы

Все двери: `FLAGS=GamePhysics+AutoReset+AutoReverse+BlockNav`, `LIGHTINGMODE=1`, две створки с одним `TARGETNAME`, одна створка несёт `TIMEDMESSAGE0–4` звуков `door_wd03*`. Импульс 1/2 = seq 0/1 (открыть/закрыть — вывод). `USERPORTAL=u_tdoor*` + объекты `func_userportal` 1–12,14 (14 шт.; #13 отсутствует — см. проблемы).

| Дверь | Створки | Открыть | Закрыть | Портал |
|---|---|---|---|---|
| `tdoor` | #3,#4 | #7 (после интро) | #6 (до интро) | `u_tdoor` #5 |
| `tdoor2` (двор) | #125,#126 | #127 (юг, всегда) | #148 (после арены) | `u_tdoor2` #128 |
| `tdoor3` | #24,#25 | #19 (юг, всегда) | #151 (после интро) | `u_tdoor3` #18 |
| `tdoor4` | #26,#27 | #20 | #22 | `u_tdoor4` #21 |
| `tdoor5` | #28,#29 | #147 (всегда) | #152 (после интро) | `u_tdoor5` #34 |
| `tdoor6` | #30,#31 | #575,#576 (север) | #32,#574 (юг) | `u_tdoor6` #33 |
| `tdoor7` | #50,#51 | #54 (до интро; после — нет!) | #52 | `u_tdoor7` #53 |
| `tdoor8` | #60,#61 | #62,#573 (запад) | #63,#572 (после интро) | `u_tdoor8` #64 |
| `tdoor9` | #65,#66 | #67 | #68 | `u_tdoor9` #69 |
| `tdoor10` | #76,#77 | #78 | #79 | `u_tdoor10` #80 |
| `tdoor11` (арена) | #102,#103 | #568,#569 (после вызова) | #563,#570 (до входа) / #104,#571 (после ключа) | `u_tdoor11` #105 |
| `tdoor12` | #106,#107 | — (нет входящих!) | — | `u_tdoor12` #110 |
| `tdoor13` | #118,#119 | — (нет входящих!) | — | объекта `u_tdoor13` нет |
| `tdoor14` | #133,#134 | #135 | #136 | `u_tdoor14` #137 |
| `tdoor15` | #138,#139 | #140 | #141 | `u_tdoor15` #142 |

`tdoor12`/`tdoor13` никогда не открываются (данные): у #109 ключи `TARGET/MODE` игнорируются классом; рядом `rattledoor`-затычки #108/#120. `tdoor12` — возможно, открывается скриптом пути? Нет: входящих `0x110`/`TIMEDMESSAGE` нет (проверено). Декоративные/запечатанные.

## Ключевые контроллеры (`engine_path` таймлайны)

`Fadoss` #552 (от #236): `0;0x12a;$game;1000` (затемнение) → `1;PlayaTellyHead;1` → `1.3;0x111;AHead;5;Gameplay\LM8Alecto_10Sec:0` (анимация) → `1.4;fade −1000` → `1.5;AheadCam;1` → `2.7;Aheadspeak;1`. `PlayaTellyHead` #553: `0x100e;$player;1` (под ИИ) + `0x111;$player;16` (приклеить, режим 8) + `15;1` (призрак) + `29;AHead` (приказ смотреть) + `15;0` + `0x100e;$player;0` (вернуть).

`AheadCam` #160 → `JUMP=23,Aheadcam2` → #472 → `JUMP=32,Aheadcam3` → #473 → `JUMP=36,Aheadcam4` → #474. `TIMEDMESSAGE0=0;0x1008;$player;0` (режим ролика; камера следует отправителю, после JUMP матрица пересылается цели — вывод из [world.md](../../analysis/gameplay/world.md)). Снятие ролика — `WaterCam` t=7.8 (`0x1009`).

`Aheadspeak` #471 (монолог ~87 с, реплики `AHead` 100–151) → t=64 `0x110;AncaCtrl;1`. `AncaCtrl` #233: t=0 `ShipLoopCtrl;1`; t=10 уничтожить `Dlock1/2`; t=25 `ReporterEP;1`; t=27 `WaterCam;1`; t=28.1 `0x1;;2` (пауза до импульса 2); t=29 включить `Key_Door01/02/03`, `TalkingDone`, `FwTrg1`, спавн `Berz1/Berz2/Wride1`, уничтожить `oldexitdoor`, `Key_Door01lok`, `NomoreEnter`, `Anc_Guard01/02/06`, включить `newexitdoor` (нет!), `Rushers1;2` (seq 1 — эффект не установлен); t=30 уничтожить `NiceDoneTrg`, реплика `Ahead;153`. Пауза снимается `WaterCam` t=6.8 (`0x110;AncaCtrl;2`) — синхронизация веток (вывод).

`WaterCam` #246 (флешбэк высадки): камеры `CamBoat/CamBoat2`, `BoatGate`, `BoatfakePhys`, спавн `BoatOgre/BD1–BD6` (из них существуют только `BoatOgre` #260, `BD3` #263, `BD6` #264 — остальные ссылки в никуда), `OrgeRun1–4`, `sandCloud` (пыль, t=2,4), `AHead` анимация, уничтожить `Reporter`, `AncaCtrl;2`, затемнения `800/−400`, снять ролик, зачистить огров.

Арена: `CrawlerCtrl` #189 → `CrawlCam` (0x1008/0x1009), спавн `SmallCrawl1/2`,`BigCrawler`, `GladGate1/2`, EP-интро (`SmallCrawl1EP` ×2 — #190 и #191 обе!, `BigCrawlerEP`), `DoorCloser`. `GruntCtrl` #204, `AncHeadCam` #207 (манекен `AncHeadDumy`, реплика 155), `GladiatorCam` #208, `GladiatorEP` #216 аналогично. `Pickups1EP` #181 (автостарт!): три паузы `0;0x1;;2` → нужны ТРИ импульса 2 (три смерти ползунов — вывод), затем спавн `pick1–4Trg` (нет!), пауза `0.25;0x1;;1` (первый подбор `p1_*` через `MSG_ONPICKUP`), уничтожить остатки `p1_*`, включить `GruntTrg`. `Pickups2EP` #200 то же с одной паузой (смерть `Grunt`), `pick5–8Trg` (нет!). `Pickups3EP` #213: пауза (смерть `Gladiator`) → зачистить арену-триггеры, включить `YardDoorTrg`, `NiceDoneTrg(2)`.

Прочее: `Roomspawn1` #336 / `Roomspawn2` #337 (засады комнат); `Rushers1` #279 (автостарт: `BombEm1` + спавн `BerZ3/Bomba1`); `GasRunnerEP` #370 (спавн + приказ 1 + реплика 100 + `7;200` суицид); `SnipaWulfCtrl` #374; `GasCan` #531 (секвенция заправки → `GasSprut`, `Newcan`, самоликвидация); `Baloonclear` #406 (снос `BaloonBlocker`, `BaloGuardEP`, `FinishFilm`, `Finalspeak` (нет!)); `ShipLoopCtrl` #412 (автостарт `ship;2`); `ShipBackCam` #542 → `Wincam` #408: `BlowGob`, `GobBombEm1/2`, `sandCloud`, `AICONTROLL2`, тряска `0x1011;$player;0;3, 2, 1` (×2), `0x1017;$player;6000;Gameplay\lookDownFromZeppelin:0`, `ship;5`, `AICONTROLL3`, t=29 `0x128;$game;1` ПОБЕДА, t=38 `fade 5000`. `AICONTROLL(2,3)` #543/#545/#546: `0x100e` + `0x111` 15/16 (захват/приклеивание игрока на ролики). `FlyerNReleaser` #423/#424/#447: `ninja;2`, спавн летуна, анимация `happy_victory`, t=5.5 снять (`5;0`, `0`, `15;0`), t=13 снести круговые пути. `ReporterEP` #285, `AxSwap` #258, `orc3_2Rise` #468 (`22` — встать), `Gladren1` #326, `ArenaChallange` #225, `Anc_Guard01EP` #438 / `02EP` #440 (диалоги 104–106, взаимное уничтожение `SpeakTrg`), `NiceDone` #453 / `NiceDone2` #455, `BaloTalkEP` #341 / `BaloTalk2EP` #461 / `BaloGuardEP` #413, звуковые `LookedDoorSnd1` #265 / `SkrattRatte` #286 / `Key_Door01lokS` #325 / `loksnd` #365. `Plate1` #400 + `move1–5` + `coinEm`/`SapEm`: входящих НЕТ — мёртвая цепь (данные). `boat` #529/`roder` #386/крылья `ninja/flycenter/wing*`/`inter` #95/`FakeShip` #537/`Newcan` #556/`GasSprut` #533/`BaloonBlocker` #339/`9_path1` #150 (патруль `orc2`) — окружение/пути.

## NPC: события и импульсы

`AI_EVENT_ON_SPAWN`: #153 `30` (без цели — взгляд в P1, эффективно пустой, вывод); #154,#157 `30;$player` (держать взгляд; у #157 `AI_ONENEMYSPOTTED_RELEASE=1` снимает); #230 `30;$player` + `AI_ONSTART_PAUSE=1`; #260 `0x111;bd3;3` (вести); #263/#264 `Follow` (`AI_LEADER=BoatOgre` — ключ `Lead` у #260 в оригинале теряется, станет `Survive`: [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md)); #371/#372 `22` (присесть); #376/#418/#446 `15;1` (призрак); #467 `22` (орк сидит до `orc3_2Rise`). `ON_DIE`: ползуны → `Pickups1EP;2`; `Grunt` → `Pickups2EP;2`; `Gladiator` → `Pickups3EP;2`; #292 `orc3` → `orc3_2Rise` (+`ON_ENEMY_SPOTTED`); #467 → `orc3_2Rise`; `GasRunner`/снайперы → `SnipaWulfCtrl`; `BaloGuard` → уничтожить `Infomercal`. `ON_INJURED`: `BigCrawler(2)` → `0x111;BigCrawler;0` (сброс себе? цель — #186, чужой объект для #470: вывод — сброс блока #186); `Grunt`/`Gladiator` → `0` себе; `WolfSnippa` → `AxSwap` (приказ 24: смена оружия). `ON_ENEMY_SPOTTED` #342: `0x111;orc3;64` — бьёт в ОБОИХ `orc3` (#292+#342, поведение 64=`Survive`). Дубли имён: `orc3` ×2, `Berz3` (#280+#469 — `Roomspawn2` спавнит обоих), `Anc_Guard08` ×3 (#231/#232/#457, входящие отсутствуют — безвредно), `Dead` #456 и `Anc_Guard08` #457 — трупы (`SpawnDead+KeepBody`). Диалоги: `Dlg_Alecto` (`AHead`, `AncHeadDumy`), `Dlg_Knight` (`GasRunner`), иначе `Dlg_Ancestor` (насл. из `Tpl_AICharacters.xrg`: `Ai_AncestorWarrior`, `Ai_Special_AncestorHead`); `narr` — `DM08`. Номера реплик перечислены выше; тексты — в `Sv.xrg` (не скопирован) — не установлено.

Предметы: `p1_*`/`p2_*` (8 шт., `MSG_ONPICKUP=0x110;PickupsNEP;1` — второй ключ паутины наград); ключ `pickup_key_rusty` #214 (`MSG_ONPICKUP=0x30;EnterFirst2;0`); канистра `pickup_gascanister` #555 (`PARENT=Newcan`, `MSG_ONPICKUP=0x110;Baloonclear;1`); `DROPITEM`: `GasRunner` → канистра, `orc2` → зелье, прочие — монеты/болты. `USE_RPGOBJECT`: #405/#534 канистра (флаг `Use` есть), #562 ключ (есть), #564 ключ (НЕТ флага — см. ремейк).

## Цепочки

1. Старт (лодка) → #538 `FakeShip` + автостарты (`Rushers1`, `CamBoat(2)`, круги летунов, `ShipLoopCtrl`) → шаги/вода/aidie → #463 прыгуны → снайпер #257 → западные двери (#19→#20→#22, орки) → #236 `Fadoss` → ролик → `Aheadspeak` → `AncaCtrl` → разблокировка (`tdoor`, `tdoor3/5/8`, снос затычек `Dlock*`, `NomoreEnter`, `oldexitdoor`, `Key_Door01lok`) + `WaterCam`-флешбэк (пауза `0x1;;2` держит `AncaCtrl` до t=6.8 `WaterCam`).
2. Двор/арена: #127 → #224 `ArenaChallange` (реплики `Anc_Guard04`) → #327 `Gladren1` → `ArenaEnterTrg` → вход → #184 (лечение, `CrawlerCtrl`, снос `StillLeave`, вкл. `EnterFirst(2)`) → 3 смерти → `Pickups1EP` → подбор → `GruntTrg` → смерть → `Pickups2EP` → подбор → `GladiatorTrg` → `AncHeadCam` → смерть → `Pickups3EP` → ключ → USE на #562 → `ArenaExitTrg` → выход (закрыть + `Rushers1`).
3. Газ/шар: #140/#141 (`tdoor15`) → `GasRunnerEP` → суицид → канистра → USE #534/#405 → `GasCan`-секвенция → `Newcan` → подбор #555 → `Baloonclear` (снос `BaloonBlocker`) → `BaloGuardEP` → #530 реплики → #407 `FinishFilm` → `ShipBackCam`+`AICONTROLL` → `Wincam` → победа `0x128`. Разрыв: `Finalspeak` отсутствует (безвредно).
4. Летуны: #427/#448/#449–451 → releasers → бой. Восточная засада #426, `tdoor14`/`orc4` #135/#136, `FallingWulf` #284, `Berz1/2/Wride1` от `AncaCtrl`.
5. Двери-ловушки: `tdoor7` после интро без открывателя (`newexitdoor` отсутствует) — центр запечатан, обход запад/восток/главная (вывод). `tdoor12/13` — вечно закрыты. `Plate1`-сокровищница — мертва.

## Проблемы и особенности (данные vs вывод)

Данные: `newexitdoor`, `SmallCrawl2EP`, `pick1–8Trg`, `BD1/2/4/5/7/8` (и `OrgeRun2`→`BD4`), `Finalspeak`, `u_tdoor13` — адресаты отсутствуют (проверено по карте имён); `Plate1`/`move1–5`/`coinEm`/`SapEm` без входящих; `tdoor12/13` без входящих; дубли имён `SmallCrawl1EP` (#190+#191), `StillLeave`, `ArenaEnter/ExitTrg`, `Key_Door01`, `orc3`, `Berz3`, `Anc_Guard08`; `#22/#109` мёртвые `TARGET/MODE`; `TRIGGERFLAGS=0` явно у #108,#324,#366,#560,#561,#563,#570 (эквивалент умолчания); `TIMEDSOUND` с запятой/пробелом (#265,#286,#325,#365 `0. rattledoor`, #377 `9.5 misc_wbeats07a`, #445 `wol` — без разделителя).

Проверено по функциям: #564 без `Use` срабатывает от касания (`GC:1006D240`); `0x100b`/`0x30` бьют всех однофамильцев (`GW:100AEDC0`); пауза `0x1` держит таймлайн (`GC:10019150`); `KeyFlags`/маски — см. [objects.md](../../analysis/gameplay/objects.md).

Вывод: тройная пауза `Pickups1EP` = затвор на 3 смерти; `AncaCtrl`+`WaterCam` — синхронизация паузой; `NiceDoneTrg` гибнет от интро раньше включения ареной (видимо, вместо `0x100b` с P0<0 — арена после интро теряет диалог `NiceDone`, порядок-зависимо); `tdoor7` после интро запечатана, но есть обходы; второй `orc3` #342 — вероятно копипаста; #153 приказ 30 без цели — пустышка; #109 не открывает `tdoor12`.

Не установлено: тексты реплик (`Sv.xrg` нет); seq 1 `Rushers1`; точный эффект `wol` в оригинале; `DONTDESTROY` у ключа/канистры; геометрия BSP-объёмов (покрытие `fleezone`, достижимость комнат наград — пешком, телепортов на карте нет).

## Ремейк (существенное для карты)

1. #564 `EnterFirst2`: касание → `rattledoor`+реплика в оригинале и ремейке. Решение пользователя 2026-10-09 (5.9.6) отменяет автоматическое включение USE по предмету; `WaitSpawn` и перезарядка сохранены ([разбор](../plans/stage-5-9-remainders.md)).
2. `TIMEDSOUND "wol"` #445: ремейк пропускает (`Attach.cs`, `SplitTimedSound`); оригинал — не установлено. Остальные «кривые» записи ремейк разбирает (`,`/пробел — разделители).
3. Поддержано и соответствует карте: `trigger` `TARGET/MODE` (`Triggers.cs`), `Once`/`WaitSpawn`/`DELAY`, пауза `0x1` (`Attach.cs`), приказы ИИ 0,1,2,3,5,7,15,16,22,24,28–32,64 (`AI/AiCore.Impulses.cs`), эмиттеры на `0x110` (`Emitters.cs`), `mergedsolid`→дети (`AttachWorld.cs`/мир). Особенность оригинала `Lead`→потеря у `BoatOgre` #260 в ремейке исправлена (безвредно — катсцена). Статический разбор паритет не доказывает.

## Проверки (предложены, НЕ выполнены)

1. Западный вход: старт → юг `tdoor3` → дверь открылась (#19), проход → спавн `orc3`×2+`orc3_2` и открытие `tdoor4` (#20).
2. Интро: подход к #236 → затемнение, захват камеры, `AheadCam`-цепочка, монолог, `AncaCtrl` t=29–30: `Key_Door*`/`TalkingDone` активны, затычки снесены; `WaterCam` снял паузу (t=30 сообщения ушли).
3. Арена: вход → #184 (лечение 1, старт волны, `StillLeave` снесён); 3 смерти → продолжение `Pickups1EP`; подбор → `GruntTrg`; далее волны → ключ; USE ключа → `ArenaExitTrg`; выход закрыл `tdoor11`.
4. Газ: `tdoor15` → `GasRunnerEP`; смерть → канистра; USE на `GasTrg1` → секвенция `GasCan` → `Newcan`; подбор → `Baloonclear` (`BaloonBlocker` снесён, `FinishFilm` активен).
5. Финал: касание `FinishFilm` → затемнение 500 мс → `ShipBackCam` → `Wincam` → победа (`0x128;$game;1`); отдельно: 6 с в `fleezone` → провал побегом.
6. Касание #564 без ключа после взвода — оригинал и ремейк играют `rattledoor`+реплика (решение 5.9.6).
7. Мёртвые цепи: `Plate1`/`tdoor12`/`tdoor13`/`newexitdoor`/`SmallCrawl2EP`/`pick*Trg`/`Finalspeak` — в игре эффектов нет (подтвердить отсутствием).

## Ссылки

Выгрузка: [ancestors.json](../../analysis/work/muse-levels/worlds/ancestors.json). Реестры: [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) (l_m8: 655–669; l_sb3: 371–376), [Templates.xrg](../../analysis/work/muse-levels/registry/Templates.xrg), [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg) (`Ai_AncestorWarrior` ~4121, `Ai_Special_AncestorHead` ~3906), [TplCharacters.xrg](../../analysis/work/muse-levels/registry/TplCharacters.xrg). Теория: [objects.md](../../analysis/gameplay/objects.md) (триггеры, коды, USE-цепочка `GC:1006D240`, `GC:1006C8D0`, `GW:100AEDC0`), [world.md](../../analysis/gameplay/world.md) (пути `GC:1001CA10`, пауза `GC:10019150`, `JUMP`, порталы), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (приказы/импульсы `GC:100AD750`, следование), [ai.md](../../analysis/gameplay/ai.md) (`AI_SCRIPTONLY` `GC:1014B4E0`/`GC:1014C930`), [character.md](../../analysis/gameplay/character.md) (камера, `0x1011`/`0x1017`), [game.md](../../analysis/gameplay/game.md) (`0x128`/`0x12A`, побег `GC:101505A0`), [multiplayer.md](../../analysis/gameplay/multiplayer.md) (политика `$player`), [level-objects.md](../../analysis/formats/level-objects.md), [paths.md](../../analysis/formats/paths.md), [physics.md](../../analysis/engine/physics.md) (флаги персонажа `GC:101562C0`, пересечения), [server.md](../../analysis/engine/server.md). Ремейк: [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [AttachWorld.cs](../../src/Reclave.Game.Server/AttachWorld.cs), [Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs), [AiCore.Impulses.cs](../../src/Reclave.Game.Server/AI/AiCore.Impulses.cs).
