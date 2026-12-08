# Outland_Wastes

## 1. Источник и роль карты

- **Источник (данные):** `Sbz1/Worlds/Outland_Wastes.XW`. Выгрузка: `WORLDSPAWN` #0 `NAME="Wilderness"`, `AUTHOR="Mikael Wahlberg"`, `PLAYERS="6-12"`, `RESOURCES="Outland_Wastes.xrs"`, `BSPMODELINDEX 0`.
- **Роль — подтверждено:** миссия светлой кампании `l_m6` в [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg): `*location Wastes`, `*type mission`, `*music_atmosphere dark_01_a`, `*music_battle dark_01_b`, `*character paladin+archer+druid+boarrider+engineer+wizard+9320+golem`, `*map Outland_Wastes`, `*award challenge:l_m7,character:engineer,gold:300,item:...:weapon_sword_frost2...`. Следующая миссия — `l_m7` (`Ark_Amar`). Имя `Wilderness` в `WORLDSPAWN` — наследие данных, не отдельная карта.
- **Старт/камера (данные):** #6 `INFO_PLAYER_START` `ORIGIN 398,-1440,72`, `ANGLES 0,0,270` — единственный старт; #99 `INFO_INTERMISSION` (`PARENT inter`, #100 `engine_path` с `TARGETNAME inter`).
- **Выход/цель (данные + проверено по коду):** отдельного выхода-портала смены мира в retained-наборе нет. Победа — убийство `Durzu` #245: `AI_EVENT_ON_DIE "0x110;Wingamer;1;"` → #860 `Wingamer` (`TIMEDMESSAGE0 "2;0x128;$game;1;"`) → `0x128` результат 1 = «миссия выполнена» по [game.md](../../analysis/gameplay/game.md). `Congratulations!` #230 — только текст, не конец миссии. `bigdoor1_up` #373 — `func_userportal` отсечения видимости, не выход уровня (см. [world.md](../../analysis/gameplay/world.md)).
- **Режим/сложность (данные):** ни у одного retained-объекта нет ключа `SERVERFLAGS`; `SPAWNTYPE`/`DIFFICULTY` в мире не встречаются. Пустое `SERVERFLAGS` = `0xFF`, то есть фильтрации по сложности нет: все объекты создаются при любой маске мира. Семантика масок — [objects.md](../../analysis/gameplay/objects.md).

## 2. Перепись relevant классов и триггеров

- **Объём (данные):** `RawObjectCount 914`, исключено `light 170 + prefab 2`, `RetainedObjectCount 742`. `template_flora` в исключениях нет (0). Вложенные триггеры префабов/факелов не разворачивались; ссылки на исключённые объекты ниже отмечены как внешние к разбору.
- **Классы retained (данные):** `worldspawn 1, static 139, info_player_start 1, ext_model 24, info_intermission 1, engine_path 150, model 87, trigger_damage 7, hook_norotate 8, trigger 4, trigger_message 1, worldsky 1, character 61, emitter 10, item 31, dynamic 84, mergedsolid 12, trigger_ext 55, engine_rotate 4, func_userportal 1, sound 59, areainfo 1`.
- **Явных `trigger*` — 67, изучены все:** `trigger_damage` 7, `trigger` 4, `trigger_message` 1, `trigger_ext` 55. `messagepipe`/`messagebranch`/`teleportcontroller`/`objanim`/`trigger_teleport`/`checkpoint` в retained-наборе не участвуют в сценарии.
- **Умолчания (проверено по [objects.md](../../analysis/gameplay/objects.md), класс, не данные):** `trigger`: `TRIGGEROBJECTS=CHARACTER`, `ACTIVE=0` (без опроса), `MODE=0`. `trigger_ext`: `INTERSECTIONFLAGS=CHARACTER`, `TRIGGERFLAGS=0`, `DELAY=0`, `HITPOINTS=5`, `MINDAMAGE=0`, `MAXDAMAGE=-1`, `SPECIALDAMAGE=0`. `trigger_damage`: `DAMAGE=20`, интервал по умолчанию 1 тик, маска `PICKUP|CHARACTER`. `trigger_message`: `WAIT` в секундах ×20. Ниже «насл.» = ключа нет в `OBJECTATTRIBS`, значение наследуемое/классовое; отсутствующее поле не выдумывается.
- **Форматы строк (проверено):** `MESSAGE_INSTANT*/AI_EVENT*/MSG_*` = `КОД;ЦЕЛЬ;PARAM0;СТРОКА`; `TIMEDMESSAGE*` = `t;КОД;ЦЕЛЬ;PARAM0;СТРОКА`. У `0x110` отправитель = активатор, `P1` = владелец записи; у остальных кодов наоборот. `RESOURCEDATA` — номер элемента пути, не координата и не runtime-индекс.

## 3. Полный каталог явных trigger* (индексы OBJECTATTRIBS)

Ни у одного из 67 нет ключей `ACTIVE`, `PHYSMODEL`/`MODEL`, `RANDOM` отдельным ключом, `WAIT` (кроме #230), `MINDAMAGE`/`MAXDAMAGE`/`MAXDAMAGETYPE`/`SPECIALDAMAGE`/`MESSAGE_DAMAGED*`/`LINKEDTRIGGERS`/`TARGETS`/`IMPULSE*`. `CLASSNAME`/`TemplateChain` везде совпадают с классом (`TRIGGER`, `TRIGGER_DAMAGE`, `TRIGGER_MESSAGE`, `TRIGGER_EXT`), то есть наследования из `.xrg` нет.

### 3.1 `trigger_damage` (7): #112, #212, #238, #239, #240, #241, #242

| Idx | BSP / ORIGIN | Явные ключи | Условие | Урон | Повтор |
|---|---|---|---|---|---|
| 112 | BSP 27 / `-192 1600 -240` | `DAMAGE 1000` | касание (`PICKUP\|CHARACTER`, насл.) | интервал насл. 1 тик → `1*1000*0.05=50` за тик, один объект за тик | каждый тик касания |
| 212 | BSP 70 / `512 6208 -224` | `DAMAGE 1000` | то же | то же, 50/тик | каждый тик |
| 238 | BSP 79 / `-1472 6240 30` | `DAMAGE 1000` | то же | то же, 50/тик | каждый тик |
| 239 | BSP 80 / `400 6784 -66` | `DAMAGE 1000`, `HITSPERSECOND 1` | то же | интервал 20 тиков → 1000 раз в секунду | раз в секунду |
| 240 | BSP 81 / `1408 6416 -146` | `DAMAGE 1000`, `HITSPERSECOND 1` | то же | 1000/с | раз в секунду |
| 241 | BSP 82 / `1614 6336 -226` | `DAMAGE 1000`, `HITSPERSECOND 1` | то же | 1000/с | раз в секунду |
| 242 | BSP 83 / `976 6688 -90` | `DAMAGE 1000`, `HITSPERSECOND 1` | то же | 1000/с | раз в секунду |

Все безымянные, без `TARGET`. Импульсов на `TARGET` у класса нет: только `0x102` касающемуся, отправитель — сам триггер. Семантика — [objects.md](../../analysis/gameplay/objects.md), реализация — [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs).

### 3.2 `trigger` (4): #223, #224, #225, #226

| Idx | BSP / ORIGIN | `MODE` → `TARGET` (#) | Условие | Результат |
|---|---|---|---|---|
| 223 | BSP 73 / `-1920 6632 312` | `MODE 1` → `d2` (#214 `engine_path`) | уведомление `0x03`, `ACTIVE 0` насл. | `0x110 P0=1 P1=0` всем `d2` = `Play` seq 0 |
| 224 | BSP 74 / `-1920 6672 312` | `MODE 2` → `d2` (#214) | то же | `0x110 P0=2` = `Play` seq 1 |
| 225 | BSP 75 / `-1792 6488 312` | `MODE 2` → `d1` (#213) | то же | `0x110 P0=2` = `Play` seq 1 |
| 226 | BSP 76 / `-1792 6448 312` | `MODE 1` → `d1` (#213) | то же | `0x110 P0=1` = `Play` seq 0 |

Все безымянные. Отправитель импульса — активатор касания. `#213 d1` (`RESOURCEDATA 5`, звуки `door_wd02*`) и `#214 d2` (`RESOURCEDATA 6`) — двери с `GamePhysics+AutoReset+AutoReverse+BlockNav`. Пара MODE 1/2 с двух сторон каждой двери = открыть/закрыть (вывод из геометрии и `Play(n)`; точная seq — данные пути `.xw`).

### 3.3 `trigger_message` (1): #230

- #230 `TRIGGER_MESSAGE`, BSP 78, `ORIGIN 1680 7580 80`, безымянный. Явные ключи: `MESSAGE "Congratulations! You have escaped."`, `WAIT 2` (=40 тиков). `TARGET` нет.
- Условие: `0x03` (касание; `ACTIVE 0` насл.). Действие: печать текста в консоль + срабатывание как `trigger` с активатором −1, но без `TARGET` импульс никуда не уходит (данные). Счётчик `WAIT`: пока >0 — только тикает по уведомлениям; `WAIT 0` удалил бы себя, отрицательный — срабатывал бы всегда. Здесь — текст не чаще чем раз в 40 уведомлений, объект остаётся.

### 3.4 `trigger_ext` (55)

Легенда кодов: `0x110` IMPULSE (`P0` — значение; для `engine_path`/`dynamic`: 0 стоп, ≥1/`<-3` играть seq `P0-1`, −1 сброс, −2 реверс, −3 в конец; для `mergedsolid`: показать обломков + переслать детям; для `emitter`: излучить); `0x111` команда ИИ (`P0` — тип, строка — аргумент); `0x100B` SPAWN (снять `WaitSpawn` при `P0≥0`); `0x100D` неуязвимость (`P0`); `0x100C` реплика (`P0`); `0x30` DESTROY; `0x31` PLAY_SOUND (строка — имя звука; пустая цель = себе); `0x1012` маска частей модели. Детали — [objects.md](../../analysis/gameplay/objects.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), [character.md](../../analysis/gameplay/character.md), [world.md](../../analysis/gameplay/world.md).

| Idx | Имя / BSP / ORIGIN | Условие и явные флаги | Исходящие строки → адресаты | Повтор |
|---|---|---|---|---|
| 277 | безымянный / BSP 108 / `376 76 136` | `Player`, `Once`, `DELAY 0.1` (2 тика) | `0x100b;Pilpangare;0;`→#259 spawn; `0x110;bang_p3;1;`→#304 Play0; `0x110;StoneBlower2_p2;1;`→#308 Play0; `0x100b;StoneBlower2t;0;`→#310 spawn; `0x110;FXRoll1;1;`→#712; `0x110;FXRoll2;1;`→#713; delayed `0x110;Roller1;1;`→#710, `0x110;Roller2;1;`→#711 | один раз, удаление после delayed |
| 284 | безым. / BSP 110 / `381 -852 131` | `Player`, `Once` | `0x110;Lavaboys1;1;`→#873 | один раз, удаление сразу |
| 285 | безым. / BSP 111 / `386 -616 9` | `Player`, `Once`, `DELAY -1` | `0x100b;StoneBlower;0;`→#264 spawn; `0x110;RasTrap;1;`→#265 развал | сработка один раз, delayed нет, объект остаётся со счётчиком −1 |
| 286 | безым. / BSP 112 / `386 -596 9` | `Once`, `INTERSECTIONFLAGS` насл. `CHARACTER` | `0x110;RasTrapCtrl;1;`→#293; `0x100b;rockwulf;0;`→#276 spawn | один раз |
| 297 | безым. / BSP 119 / `376 -184 40` | `Player`, флаги насл. 0 | `0x110;bang_doors;1;`→#294 развал; `0x110;bang_sup;1;`→#298 Play0 | каждое касание (повторы безвредны: `Play` на ходу ничего не делает) |
| 305 | безым. / BSP 120 / `386 -768 9` | `Player`, `Once`, `DELAY -1` | `0x110;StoneBlower2_p;1;`→#307 | один раз, остаётся |
| 329 | безым. / BSP 136 / `-628 -44 24` | `Player`, `Once` | `0x110;Lavaboys3;1;`→#881 | один раз |
| 332 | безым. / BSP 137 / `-336 1528 52` | `Player`, `Once` | `0x110;Lavaboys4;1;`→#882 | один раз |
| 340 | безым. / BSP 141 / `-152 -504 108` | `Player`, флаги 0 насл. | `0x110;Lavaboys2;1;`→#876 | каждое касание |
| 348 | безым. / BSP 143 / `-516 920 216` | `Player`, `Once` | `0x110;JumperwolfEP;1;`→#347; `0x110;wolfer_01EP;0;`→ **не найден в границах разбора** (вторая запись теряется) | один раз |
| 349 | безым. / BSP 144 / `-496 1088 112` | `Player`, `Once`, `DELAY 0.1` | порядок файла: `INSTANT2 0x110;orch_01EP;1;`→#339, `INSTANT3 0x110;orch_02EP;1;`→#337, `INSTANT4 0x110;stone_12_s;1;`→#358, затем `INSTANT0 0x110;FXRoll3;1;`→#741, `INSTANT1 0x110;Ras2impact;1;`→#742, `INSTANT5 0x110;Ras3impact;1;`→#743, `INSTANT6 0x110;ExploEM2;1;`→#837, `INSTANT7 0x110;ExploEM3;1;`→#838; delayed `0x110;stone_1;1;`→#341, `0x110;stone_2;1;`→#333 | один раз; порядок отправки — порядок ключей файла, не номеров |
| 375 | безым. / BSP 159 / `1948 3012 20` | `Player`, флаги 0 | `0x110;bigdoor1;1;`→#808 Play0 (дверь + портал) | каждое касание |
| 378 | безым. / BSP 160 / `240 2424 68` | `Player`, `Once` | `0x110;Lavaboys5;1;`→#885 | один раз |
| 379 | безым. (`AUTOTARGETNAME §Ltarget_l_m6_1`) / BSP 161 / `-23 1084 366` | `INTERSECTIONFLAGS 0` (чистое реле), `Destroyable`, `HITPOINTS 10` | `0x110;rastower_s;1;`→#380; `0x110;Torn1Part;1;`→#822 | только уроном; при HP 0 — сработка + самоудаление |
| 387 | безым. / BSP 162 / `208 1861 76` | `Player`, `Once` | `0x110;b_p1;1;`→#386; `0x110;b_p2;1;`→#385 | один раз |
| 390 | безым. / BSP 163 / `944 3000 0` | `Player`, `Once` | `0x110;Lavaboys6;1;`→#888 (половина цепи битая, см. §6) | один раз |
| 409 | безым. / BSP 173 / `208 3504 36` | `Player`, `Once` | `0x110;p1;1;`→#398 развал; `0x110;s1;1;`→#408; `0x110;stonepusher_p;1;`→#437; `0x110;ExploEM4;1;`→#839 | один раз |
| 410 | безым. / BSP 174 / `-27 3844 140` | `Player`, `Once` | `0x110;s2;1;`→#407; `0x110;stonepusher_p2;1;`→#438; `0x110;ExploEM5;1;`→#840 | один раз |
| 411 | безым. / BSP 175 / `-440 3968 204` | `Player`, `Once` | `0x110;s3;1;`→#406; `0x110;s4;1;`→#405; `0x111;stonepusher_p;0;`→#437 (no-op: адресат `engine_path`); `0x100d;stonepusher_p;0;`→#437 (no-op); `0x110;stonepusher2_p;1;`→#439; `0x100b;StoneBlower2t2;0;`→#473 spawn; `0x110;ExploEM6;1;`→#841 | один раз |
| 425 | безым. / BSP 176 / `2444 3056 -50` | `Player`, флаги 0 | `0x110;ambwolfer_01EP;1;`→#420; `0x100b;jumpwolfer_01;1;`→#419 spawn (регистр не важен) | каждое касание |
| 426 | безым. / BSP 177 / `2268 3010 -50` | `Player`, флаги 0 | `0x110;ambwolfer_02EP;1;`→#412 | каждое касание |
| 427 | безым. / BSP 178 / `1968 2992 0` | `Player`, флаги 0 | `0x110;treewolfer_01EP;1;`→#424; `0x100b;treewolfer_02;1;`→#422 spawn (`INSTANT1` пропущен — суффикс игнорируется) | каждое касание |
| 428 | безым. / BSP 179 / `1880 3008 0` | `Player`, `Once` | только `INSTANT1 0x110;wolfsniper_01EP;1;`→#418 | один раз |
| 429 | безым. / BSP 180 / `2060 2724 -72` | `Player`, флаги 0 | `0x110;pickcoin_p;1;`→#430 + #433 (оба `engine_path` с одним именем) | каждое касание |
| 447 | безым. / BSP 184 / `-1753 4492 586` | `Player`, флаги 0 | `0x110;bang_sup2;1;`→#444; `0x100b;StoneBlower2t2;0;`→#473 spawn | каждое касание |
| 448 | безым. (`AUTOTARGETNAME §Ltarget_l_m6_1`) / BSP 185 / `-1943 4765 678` | `INTERSECTIONFLAGS 0`, `Destroyable`, `HITPOINTS 10` | `0x110;rastower_s2;1;`→#470; `0x110;Torn2Part;1;`→#827 | только уроном |
| 546 | безым. / BSP 230 / `-1800 5288 552` | `Player`, флаги 0 | `0x110;deft_p5;1;`→#553; `0x110;deft_p5b;1;`→ **не найден** | каждое касание |
| 556 | безым. / BSP 234 / `1376 4496 40` | `Player`, `Once` | `0x110;Lavaboys7;1;`→#892 | один раз |
| 561 | безым. (`AUTOTARGETNAME §Ltarget_l_m6_2`) / BSP 235 / `1257 4233 225` | `INTERSECTIONFLAGS 0`, `Destroyable`, `HITPOINTS 10` | `0x110;PlattFormCtrl;1;`→#751 | только уроном |
| 582 | безым. / BSP 244 / `1780 3998 40` | `Player`, флаги 0 | `INSTANT1 0x110;sleep_orch01A2;1;`→#558; `INSTANT2 0x100b;firegoblin01;1;`→#578 + #579 (оба) | каждое касание |
| 583 | безым. / BSP 245 / `2256 4192 32` | `Player`, флаги 0 | `0x110;orch_sniper01EP;1;`→#570; `0x110;sleep_orch01A1;1;`→#559; `0x110;firegoblin03EP;1;`→#581; `0x110;firegoblin04EP;1;`→ **не найден**; `0x110;sleep_orch03A1;1;`→#575 (чей `sleep_orch03` отсутствует) | каждое касание |
| 619 | безым. / BSP 262 / `2792 3988 256` | `Player`, `Once` | `0x100d;FighterOrc;0;`→#625 снять неуязвимость (`AI_ONSTART_IMMUNE 1`) | один раз |
| 620 | `HousemanMove1` / BSP 263 / `2602 3756 38` | `Player`, `Once+WaitSpawn` | `0x110;HouseOwnerEP;5;`→#624 возобновить паузу `0x1;;5` | спит до `0x100B`, затем один раз |
| 621 | безым. / BSP 264 / `2628 3592 0` | `Player`, `Once` | `0x110;HoPusherOrc1EP;1;`→#633; `0x110;HoPusherOrc2EP;1;`→#627 | один раз |
| 636 | безым. / BSP 269 / `2792 4144 176` | `Player`, `Once` | `0x111;HouseOrcBoRus;24;`→#635 приказ «оружие N», пустая строка → `N=0` = следующее (вывод) | один раз |
| 637 | безым. / BSP 270 / `2707 4338 182` | `Player`, `Once` | `0x100b;HouseOrcBoRus;0;`→#635; `0x100b;FighterOrc;0;`→#625; `0x100b;HouseOwner;0;`→#623; `0x110;GnomeMoanSnd;1;`→#628 (`Loop`) | один раз |
| 640 | безым. / BSP 271 / `2458 4257 168` | `Player`, `Once` | `0x100b;HouseWolfBow;0;`→#639; `0x100b;HouseOrcLow;0;`→#638 | один раз |
| 641 | безым. / BSP 272 / `2672 3840 48` | `Player`, `Once` | те же `HoPusherOrc1EP/2EP`, что #621 (второй объём-дубликат) | один раз |
| 642 | `HousemanMove2` / BSP 273 / `1996 3022 -10` | `Player`, `Once+WaitSpawn` | `0x110;HouseOwnerEP;3;`→#624 возобновить `0x1;;3` | спит, затем один раз |
| 643 | `HousemanMove3` / BSP 274 / `568 3066 -46` | `Player`, `Once+WaitSpawn` | `0x110;HouseOwnerEP;4;`→#624 возобновить `0x1;;4` | спит, затем один раз |
| 644 | `ThankUTrg` / BSP 275 / `696 3114 -44` | `Player`, `WaitSpawn` (без `Once`) | `0x110;TankU;1;`→#645 реплика `ge_engineer075` | спит до `t=40` HouseOwnerEP, затем каждое касание |
| 646 | безым. / BSP 276 / `-1816 4653 608` | `Player`, `Once` | `0x30;ThankUTrg;0;`→#644 удалить; `0x30;HouseOwner;0;`→#623 удалить | один раз (зачистка) |
| 647 | безым. / BSP 277 / `2800 2944 4` | `Player`, флаги 0 | `0x100b;errornisse;0;`→#414 spawn | каждое касание |
| 656 | безым. / BSP 278 / `424 -1512 168` | `Player`, `DELAY 2` (40 тиков), флаги 0 | `0x31;;1;rattledoor` — звук себе, `P0=1` | троттлинг 2 с |
| 717 | `SwordGateTrg` / BSP 283 / `-561 6784 320` | `Player`, `WaitSpawn`, `USE_RPGOBJECT weapon_sword_frost` | `0x110;SwordOpener;1;`→#716; `0x30;Bridgeblowa;0;`→#764 удалить | спит до `Oldschool`; см. особенность USE |
| 730 | `SwordGateTrg` / BSP 293 / `-561 5760 192` | `Player`, `WaitSpawn`, `USE_RPGOBJECT weapon_sword_frost` | `0x110;SwordOpener2;1;`→#729; `0x30;Bridgeblowa;0;`→#764 | то же, второй экземпляр имени |
| 761 | безым. / BSP 311 / `1216 5414 122` | `INTERSECTOBJECTS DurzProject`, `Once`, маска насл. `CHARACTER` | `0x110;BridgeExpCtrl;1;`→#762 | один раз, только от #760 |
| 764 | `Bridgeblowa` / BSP 312 / `1460 4936 132` | маска насл. `CHARACTER`, `Once` | `0x110;DurzProjectEP;1;`→#759 | один раз касанием ИЛИ удаление от #717/#730 (гонка веток) |
| 813 | безым. / BSP 319 / `104 -368 8` | `Player+Character`, `DELAY 2.5` | `0x31;;0;ft_bush01a` себе | троттлинг 2.5 с |
| 814 | безым. / BSP 320 / `2728 3920 24` | `Player+Character`, `DELAY 2.5` | `0x31;;0;ft_bush01a` себе | то же |
| 815 | безым. / BSP 321 / `2568 3988 16` | `Player+Character`, `DELAY 2.5` | `0x31;;0;ft_bush01a` себе | то же |
| 816 | безым. / BSP 322 / `2856 4312 20` | `Player+Character`, `DELAY 2.5` | `0x31;;0;ft_bush01a` себе | то же |
| 817 | безым. / BSP 323 / `520 5760 104` | `Player+Character`, `DELAY 2.5` | `0x31;;0;ft_bush01a` себе | то же |
| 870 | безым. / BSP 341 / `-1968 6440 296` | маска насл. `CHARACTER`, `DELAY 0.2` (4 тика), флаги 0 | `0x111;$activator;7;100` — ИИ-урон 100 самому активатору | каждые 0.2 с нахождения |
| 906 | безым. / BSP 346 / `1184 3008 -144` | маска насл. `CHARACTER`, флаги 0 | `0x100d;$activator;0;` — неуязвимость=0 активатору | каждое уведомление |

Реализация поведения — [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs); формат путей — [paths.md](../../analysis/formats/paths.md).

## 4. Связанные пути, NPC, двери, эмиттеры, порталы

- **Двери `d1/d2`:** #213 (`RESOURCEDATA 5`, `TIMEDMESSAGE 0/0/7/2/9` звуки `door_wd02op/mv1/opcl/cl` себе) и #214 (`RESOURCEDATA 6`, без таймлайна). Управляются только #223–#226.
- **Засады `bang_*`:** #298 `bang_sup` → `bang_p1/p2` + `0x100b;bang_e3`; #299 `bang_p1` → `0x100b;bang_e1` + `0x111;bang_e1;1`(следовать режим 0) … `0x111;bang_e1;0`(отпустить); #301 `bang_p2` аналогично `bang_e2`; #304 `bang_p3` → `0x111;bang_e3;1`, `0x110;stenrull1;1` (**не найден**), `0x111;bang_e3;0/24/72;$activator/22` — запись `72;$activator` цель не задаёт (ограничение движка, см. §6). #303 `bang_e3` (`WaitSpawn`, `Hold`) при ранении шлёт `0x111;bang_e3;64` (Survive себе).
- **Камни/тараны:** #293 `RasTrapCtrl` → `RasTrap/Ras1Fall/ExploEM1` + `Ras1impact` в 2.3 с; #265 `RasTrap`, #294 `bang_doors`, #441 `bang_doors2`, #311 `rastower`, #450 `rastower2`, #333 `stone_2`, #398 `p1`, #753 `BridgeFall` — `mergedsolid` (на `0x110`/`0x100B` открывают обломки и пересылают детям). #341 `stone_1`, #710 `Roller1`, #711 `Roller2`, #749 `PlatStone1`, #750 `PlatStone2` — `dynamic` с офлайн-путями обломков.
- **Лавовые гномы:** #873/#876/#881/#882/#885/#888/#892 `Lavaboys1..7` — один шаблон: `0;0x100b;<пара>;0` + `0;0x1012;lp*;1`, в 3 с `0x1012;lp*;0`, в 5 с `0x30;lp*;0`. Пары: `Lavaboy1/2`, `lavaboy_04/03`, `lavaboy_01/02`, `lavaboy_05/06`, `lavaboy_m2/m1`, `lavaboy_m3?/m4`, `lavaboy005/006`. `ON_SPAWN` гномов — `0x31 ... lav_special*` звуки. Дефект `Lavaboys6` см. §6.
- **Волки/орки-пути:** типовой EP-путь: `0;0x100b;X;0/1` (spawn) → `0x111;X;1` (вести режим 0) → … → `0x111;X;0` (отпустить). Покрыты: `JumperwolfEP` #347 (+цепочка `Jumperwolf2EP` #343), `orch_01EP/02EP` #339/#337 (+`_sw` #381/#382 при ранении), `b_p1/p2` #386/#385, `ambwolfer_*`, `treewolfer_01EP` #424, `wolfsniper_01EP` #418, `pickcoin_p` #430/#433 (дубликат имени: оба играют), `deft_p1/p2/p5` #542/#543/#553, `sleep_orch01A1/A2/A3` #559/#558/#557 (цепочка `0x100b` → `0x111;5;Gameplay\elm_5:10/11` замещающие анимации), `firegoblin03EP` #581, `ef_sv_p2` #652, `stonepusher_p/p2/2_p` #437/#438/#439, `s1..s4` #408/#407/#406/#405 (болдеры: `0x33` петлевой звук `rock_bould*` себе).
- **Дом/гном-инженер:** #637 спавнит `HouseOrcBoRus/FighterOrc/HouseOwner` + запускает `GnomeMoanSnd` #628 (`Loop`: `0x100c;HouseOwner;100/101` стоны). #625 `FighterOrc` при смерти → #622 `Mortality`: `0x30;GnomeMoanSnd` (стоп стонов), реплики `130/118`, в 6 с `0x110;HouseOwnerEP;1`. #624 `HouseOwnerEP` (путь эскорта): `0.05 0x111;HouseOwner;64`(Survive) → `0.1 0x111;HouseOwner;1`(вести) → `14 0x100b;HousemanMove1` + `14 0x1;;5`(пауза до #620) → `14.1 0x100c;HouseOwner;115` → `21 0x100b;HousemanMove2` + `21 0x1;;3` → `21.1 0x100d;HouseOwner;1`(неуязвимость) → `23 0x100c;117` → `30 0x100b;HousemanMove3` + `30 0x1;;4` → `30.1 0x111;HouseOwner;23`(прыжок) → `31 0x110;MachineCtrl;1` → `40 0x100b;ThankUTrg`. #644 → #645 `TankU` (`0x100c;130;ge_engineer075`, `AutoReset`). #646 удаляет `ThankUTrg`+`HouseOwner` (точка зачистки на северо-западе). #633/#627 `HoPusherOrc*EP` толкают `HouseBox1..4` (#631/#632/#629/#630) с паузами `0x1;;1` (возобновляются повторными `0x110;...;1` от #621/#641 или `ON_ENEMY_SPOTTED` #626/#634).
- **Меч/ворота/мост:** #596 `PICKUP weapon_sword_frost` (`MSG_ONPICKUP 0x110;Oldschool;1`). #707 `Oldschool` → `0x100b;SwordGateTrg` (оба #717/#730) + `0x110;cooleff` + спавн `ef_sv_e1/e1a/e1b/e1c` + `0x110;ef_sv_p2` + `0x100b;SwordGateTrga` (**не найден**) + `0x30;FrostSword` (удалить подбор). #716/#729 `SwordOpener/2` → каскад `SwBolt1..6`/`SwBolt12..62` (0–1 с) → `CoolingPartics5/52` → `0x1012;CoolingPartics/22;0` → в 6.5 с `ZeSword/ZeSword2` #718/#731. #764 `Bridgeblowa` (касание) → #759 `DurzProjectEP` → `0x100b;DurzProject` + `0x111;DurzProject;16` (приклеить, режим 8). #760 `DurzProject` (`WaitSpawn`, `ON_SPAWN 0x111;DurzProject;15;1` призрак) летит по пути; #761 (только он) → #762 `BridgeExpCtrl` → `BridgeExpEM` #763 + `0x111;DurzProject;7;500` (урон себе 500) + `BridgeFall` #753 + `BridgeImpact` #765 + `0x111;DurzProject;15;0/0` (снять призрака, отпустить).
- **Финал:** #245 `Durzu` (`AI_SPECIAL_DURZU`, `AI_AREA DurzBox` #807) при смерти → #860 `Wingamer` → `0x128;$game;1` победа. #859 `DurzuComer` (в retained есть, но никем не вызывается в границах разбора — запуск извне/неиспользуемый) шлёт `0x111;Durzu;15/2/16/5`.
- **Большая дверь:** #808 `bigdoor1` (`GamePhysics+AutoReset`, `DAMAGE 50`, `RESOURCEDATA 186`): `0;0x110;bigdoor1_up;1` + звуки замков, в 10 с `0x110;bigdoor1_up;0`. #373 `bigdoor1_up` — только клиентское отсечение.
- **Машина:** #364 `MachineCtrl` запускает `Kuggis1..3/Tyngd/Stegdel/Uppsten/DontFaller` (#361/#362/#363/#359/#368/#367/#714) и в 10–12 с гасит `LavaSmoke1..6`/`Machinesmoke`/`Kuggis*` — все `LavaSmoke*` **не найдены** в retained (см. §6); `Machinesmoke` есть дважды (#715/#773).

## 5. Цепочки «условие → триггер → получатели → мир → дальше"

1. **Старт → обвал RasTrap:** игрок #6 → #285 (касание) → спавн `StoneBlower` #264 + развал `RasTrap` #265; рядом #286 → `RasTrapCtrl` #293 (таймлайн обвала) + спавн `rockwulf` #276; #297 → развал `bang_doors` #294 + `bang_sup` #298 (цепь засад `bang_p1/p2/p3`). Дальше #277 → `bang_p3`, `StoneBlower2_p2`, спавн `StoneBlower2t`, `FXRoll1/2`, delayed `Roller1/2` (катящиеся камни).
2. **Лава-засады:** семь объёмов #284/#340/#329/#332/#378/#390/#556 → `Lavaboys1/2/3/4/5/6/7` → пары гномов + вспышки `lp*` (появление/затухание/удаление). `Lavaboys6` наполовину пуст (см. §6).
3. **Башни-мишени:** урон по #379/#448 (HP 10, автоприцел `§Ltarget_l_m6_1`) → `rastower_s/s2` #380/#470 (таймлайны падения + добивание `StoneBlower2t/t2` уроном 30/режимами 0/24/64) + `Torn1/2Part` #822/#827; урон по #561 (`§Ltarget_l_m6_2`) → `PlattFormCtrl` #751 → `FXRoll4/5` + `PlatStone2/treeplatform/PlatStone1` (обвал платформы).
4. **Болдеры stonepusher:** #409 → `p1` развал + `s1` + `stonepusher_p` + взрыв; #410 → `s2` + `stonepusher_p2`; #411 → `s3/s4` + `stonepusher2_p` + спавн `StoneBlower2t2` (две записи в `stonepusher_p` — no-op, см. §6).
5. **Восточные засады:** #425/#426 → `ambwolfer_01/02EP` + спавн `jumpwolfer_01`; #427 → `treewolfer_01EP` + спавн `treewolfer_02`; #428 → `wolfsniper_01EP`; #429 → оба `pickcoin_p` (два пути одновременно); #582/#583 → `sleep_orch*` анимации сна/пробуждения + гоблины (часть целей отсутствует).
6. **Дом гнома (эскорт с паузами):** #637 (спавн дома + стоны) → убийство `FighterOrc` → `Mortality` → `HouseOwnerEP` едет с паузами `0x1;;5/3/4`, которые снимают #620/#642/#643 (сами спавнятся таймлайном) → `MachineCtrl` → `ThankUTrg` → `TankU` реплика; #646 в другом конце карты удаляет гнома и триггер благодарности. #621/#641 + `ON_ENEMY_SPOTTED` запускают/возобновляют `HoPusherOrc*EP` с ящиками.
7. **Морозный меч → ворота:** подбор `FrostSword` #596 → `Oldschool` #707 → спавн обоих `SwordGateTrg` + засада `ef_sv_*` + удаление подбора → касание/использование #717/#730 → `SwordOpener/2` (болты → охлаждение → `ZeSword/2`) + удаление `Bridgeblowa` (мостовая ветка отрезается).
8. **Мост Дурзу:** касание #764 (если не удалён мечами) → `DurzProjectEP` → призрак-снаряд #760 летит → #761 → `BridgeExpCtrl` → взрыв/падение моста/урон 500 снаряду. Цикла нет; повтор невозможен (`Once` на обоих триггерах).
9. **Финал:** смерть `Durzu` → `Wingamer` → `0x128;$game;1` победа через 2 с. `DurzuComer` в retained ниоткуда не запускается (неустановлено/внешний запуск).
10. **Двери/звуки/пол:** #223–#226 открывают/закрывают `d1/d2`; #375 открывает `bigdoor1`; #656/`#813–#817` — троттлированные звуки `rattledoor`/`ft_bush01a` себе; #870 — периодический урон 100 активатору у дверей; #906 — снятие неуязвимости с любого входящего персонажа; #112/#212/#238–#242 — пол-лава/смерть.

## 6. Подтверждённые проблемы/особенности и ремейк

- **Данные (отсутствуют в retained, в исключённых префабах не проверялось):** `wolfer_01EP` (#348), `deft_p5b` (#546), `firegoblin04EP` (#583), `lavaboy_m3` + модель `lp11` (#888 `Lavaboys6`: есть только `m1/m2/m4` и `lp12`, вторая половина эффекта/спавна не сработает), `pickcoin_e1_sb` (#434; есть `pickcoin_e1_s` #432/#435 — опечатка `b`), `deft_p34` (#444; есть `p1/p2/p5`), `StoneBlower2t_s2` (#470; есть `_s/_i/_2`), `sleep_orch03` (пути #575–#577; персонаж отсутствует), `stenrull1` (#304), `bomb1` (#385), `LavaSmoke1..6` (#364), `SwordGateTrga` (#707). Формулировка ограничена границами разбора.
- **Проверено по коду/докам:** `0x111;bang_e3;72;$activator` (#304) не задаёт цель: импульсы 64–95 ищут простое имя через `GW:100AF000`, `$`-имена не понимаются ([ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md)). `0x111`/`0x100D` в `stonepusher_p` (#411) — no-op: адресат `engine_path` эти коды не обрабатывает ([world.md](../../analysis/gameplay/world.md)); вероятно, имелся в виду персонаж `stonepusher` (вывод).
- **Проверено:** #717/#730 задают `USE_RPGOBJECT`, но `INTERSECTIONFLAGS=Player` без `USE`; после взвода срабатывают от касания в оригинале и ремейке. Решение пользователя 2026-10-09 в 5.9.6 отменяет автоматический USE: морозный меч лежит в инвентаре 0, а USE ищет в инвентаре 1 ([разбор](../plans/stage-5-9-remainders.md)). Полное прохождение этим не доказано.
- **Особенности (проверено):** #349 шлёт в порядке ключей файла, не номеров (`INSTANT2/3/4` раньше `INSTANT0/1`); пропуски номеров (#427/#428/#582) значения не имеют — суффикс не читается. `DELAY -1` (#285/#305) = одна сработка без delayed и без удаления. Дубликаты имён (`SwordGateTrg` #717/#730, `pickcoin_p`, `pickcoin_e1_s`, `firegoblin01`, `machinesmoke`) получают широковещательно все совпадения. #230 без `TARGET` — только текст. #764 — ветвление: касание запускает мост, мечи его удаляют.
- **Вывод:** `0x111;HouseOrcBoRus;24` с пустой строкой (#636) = приказ «следующее оружие» (`N=0`). #870 у дверей — штрафная зона 100 ед./0.2 с; #906 у `1184 3008` снимает неуязвимость и с NPC тоже (маска `CHARACTER`).
- **Не установлено:** кто запускает `DurzuComer` #859 и `MachineCtrl` вне `HouseOwnerEP`; точные seq `d1/d2`/болдеров (данные путей `.xw`); слышимость/баланс урона — только предложенные проверки ниже.

## 7. Предложенные проверки (здесь НЕ выполнены)

1. **Старт/обвал:** исходно `RasTrap` цел, `StoneBlower/rockwulf` спят. Пройти `386 -616` → `386 -596` → `376 -184`. Ожидается: развал #265, таймлайн #293, спавн #264/#276, затем `bang_doors`/`bang_sup` и цепь `bang_p*`.
2. **Лава-пары:** исходно гномы `WaitSpawn`. По очереди задеть #284/#340/#329/#332/#378/#390/#556. Ожидается: соответствующие `Lavaboys*` спавнят пары + `lp*` вспыхивают/гаснут/удаляются; у #390 вторая пара отсутствует (дефект данных).
3. **Башни:** исходно HP 10. Выстрелить в #379/#448/#561. Ожидается: `rastower_s/s2`/`PlattFormCtrl` играют падение/обвал; касание без урона не срабатывает (`INTERSECTIONFLAGS 0`).
4. **Меч/ворота/мост:** исходно `SwordGateTrg` спят, `Bridgeblowa` жив. Подобрать `FrostSword` → задеть #717 и #730. Ожидается: `Oldschool` спавнит ворота и `ef_sv_*`; ворота играют `SwordOpener/2` и удаляют #764; после этого мост через #764 уже не запустить (в оригинале — касанием, в ремейке — использованием меча).
5. **Мост без меча:** исходно `DurzProject` спит. Задеть #764, не подбирая меч. Ожидается: `DurzProjectEP` → полёт призрака → #761 → `BridgeExpCtrl` (взрыв, падение `BridgeFall`, урон 500).
6. **Дом гнома:** исходно `HouseOwner/FighterOrc` спят. Задеть #637 → убить `FighterOrc` → следовать за `HouseOwnerEP` через #620/#642/#643 → задеть #644. Ожидается: стоп стонов, реплики `Mortality`, паузы `0x1` снимаются объёмами, `MachineCtrl`, реплика `TankU`; #646 удаляет гнома.
7. **Двери и штрафы:** исходно `d1/d2` закрыты. Задеть #223–#226 с двух сторон, постоять в #870 и #906, войти в #112/#239. Ожидается: `Play 0/1` дверей; тикающий урон 100/0.2 с; снятие неуязвимости; 50/тик vs 1000/с у damage-объёмов.
8. **Финал:** исходно `Durzu` жив. Убить #245. Ожидается: через 2 с `Wingamer` шлёт `0x128;$game;1` и миссия завершается победой; текст #230 сам по себе победу не даёт.

## 8. Источники

- Первичная выгрузка и компакт: [Outland_Wastes.json](../../analysis/work/muse-levels/worlds/Outland_Wastes.json), [Outland_Wastes-scenario.txt](../../analysis/work/muse-levels/worlds/Outland_Wastes-scenario.txt); реестр [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg).
- Механика: [objects.md](../../analysis/gameplay/objects.md) (`GC:1006C8D0` сработка `trigger_ext`, `GC:10026850` разбор `КОД;ЦЕЛЬ;P0;СТРОКА`, `GC:100294A0` сработка `trigger`), [world.md](../../analysis/gameplay/world.md) (`GC:1001CA10` импульс пути, `GC:100222C0` развал `mergedsolid`), [game.md](../../analysis/gameplay/game.md) (`GC:1003FEF5` конец миссии), [character.md](../../analysis/gameplay/character.md) (`GC:10152EE0` `0x100B/0x100D/0x100C`), [ai.md](../../analysis/gameplay/ai.md) и [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (`GC:100AD750` импульсы `0x111`, `GW:100AF000` поиск имени), [physics.md](../../analysis/engine/physics.md) (`GW:100B8730`/`GW:100B8B80` уведомления `0x03`), [server.md](../../analysis/engine/server.md) (`GW:100BC3F5` фильтр `SERVERFLAGS`, `GW:100AEDC0` рассылка по имени), [level-objects.md](../../analysis/formats/level-objects.md), [paths.md](../../analysis/formats/paths.md).
- Ремейк: [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Relays.cs](../../src/Reclave.Game.Server/Relays.cs), [Models.cs](../../src/Reclave.Game.Server/Models.cs), [Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs), [GameObject.cs](../../src/Reclave.Game.Server/GameObject.cs), [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs).
