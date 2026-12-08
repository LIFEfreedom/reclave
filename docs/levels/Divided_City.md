# Divided_City

## Источник и роль карты

- Файл: `Sbz1/Worlds/Divided_City.XW`; `WORLDSPAWN #0`: `NAME` — `The Divided City`, `AUTHOR` — `SBZ`, `RESOURCES` — `Divided_City.xrs`, `BSPMODELINDEX 0`. Выгрузка: `RawObjects 1154`, `Retained 922`.
- Роль (подтверждено): миссия кампании светлых, запись `l_m5` в `Campaign.xrg`: `location DividedCity`, `type mission`, музыка `dark_02_a` / `dark_02_b`, персонажи `paladin+archer+druid+boarrider+engineer+wizard+9320+golem`, `map Divided_City`, награда `challenge:l_m6,character:boarrider,gold:250`. Не тест, не ролик, не frontend.
- Старт: `#277 INFO_START_LIGHT` (`info_player_start`), `ORIGIN -410,496,-46` — единственная точка старта. Камера простоя: `#477 INFO_INTERMISSION` (`-96,-272,-16`, `PARENT interm`) на пути `#475 interm` (`TYPE 1`, `FLAGS GamePhysics+Loop`, без сообщений — чистый путь камеры).
- Выход и победа (подтверждено данными): `#315 wintrig` (`WAITSPAWN`) → `#673 wintrig_ep` → `0x128;$game;1` — победа миссии. Отдельных `EXIT` / `trigger_changeworld` / телепортов в карте нет (вывод в границах разбора; таких классов в переписи нет).
- Цели (вывод из цепочек): пройти город от старта, открыть `e5door6` с помощью `hall_eng2`, пережить засады (`sup_micke1`, бочки, катапульта, `vinchblow`, мост `sb`), пройти пушку `#741`, убить `ogreboss_ch` и двух `GobBomber`, дойти до `wintrig`. Чекпоинт `#1143 CP_trg1` (`COST 10`) — возрождение за золото.
- `SERVERFLAGS` (режим и сложность): почти все объекты без ключа (наслед. `0xFF` — все сложности). `#924 CannonNull` явно `S0+S1+S2+S3+S4+S5+S6+S7` (= умолчание). Кластер чекпоинта `#1141–#1153` — `S0+S1+S3+S4+S5+S6+S7` (без `S2`): на высокой сложности (`DIFFICULTY > 1` → только `S2`) чекпоинта и его эффектов нет. Остальные явные `trigger*`, кроме чекпоинта `#1143`, не задают `SERVERFLAGS` и создаются на всех сложностях.

## Перепись классов и триггеров

- Исключения выгрузки (не входят в разбор): корневые `light` — 231, `prefab` — 1, `flora` / `template_flora` — 0. Свет, флору и префабы не разбираю; ссылки сценариев на исключённые объекты считаю внешними к разбору, не сломанными. Вложенные триггеры префабов и факелов не разворачиваю.
- Удержано 922 объекта. Точные counts (`ResolvedClass` из JSON):

| класс | шт |
|---|---:|
| `worldspawn` | 1 |
| `model` | 113 |
| `ext_model` | 63 |
| `trigger` | 10 |
| `mergedsolid` | 33 |
| `dynamic` | 307 |
| `engine_path` | 149 |
| `info_player_start` | 1 |
| `trigger_destroy` | 16 |
| `sound` | 28 |
| `character` | 47 |
| `trigger_ext` | 94 |
| `worldsky` | 1 |
| `trigger_damage` | 2 |
| `item` | 28 |
| `info_intermission` | 1 |
| `model_butterfly` | 11 |
| `emitter` | 12 |
| `func_userportal` | 1 |
| `static` | 3 |
| `trigger_checkpoint` | 1 |

- Явных `trigger*` — 123 (`10+16+94+2+1`); разобран каждый индекс из `trigger_indices`. `TemplateChain` у всех `trigger*` одноэлементный (ровно `CLASSNAME`): наследования из `Tpl*.xrg` нет, умолчания — из кода классов (`Templates.xrg` хранит лишь `game_trigger_exit` и прочее, не `TRIGGER`).
- Ни у одного `trigger*` нет `PHYSMODEL` / `MODEL`; объём всегда `BSPMODELINDEX`. Ни у одного `trigger` нет `ACTIVE` / `TRIGGEROBJECTS`. Ни у одного `trigger_ext` нет `Random` / `LINKEDTRIGGERS` / `USE_RPGOBJECT` / `AUTOTARGETNAME` / `LIGHTID`. Классов `messagepipe` / `messagebranch` / `system` / `teleportcontroller` / `objanim` / `trigger_teleport` / `trigger_message` в карте нет; роль реле несут `trigger_ext` с `INTERSECTIONFLAGS 0`.
- Предметы (28, только добыча): `PICKUP` / `PICKUP_COIN` `#368,#471,#472,#473,#685,#770,#774,#1012,#1066,#1098–#1114,#1126,#1127`; `MSG_*` в компактном виде нет — в сценарии не участвуют (вывод в границах разбора). `sound` (28), `model_butterfly` (11), `static` (3), `worldsky` (1) — амбиент и декор, кроме `TIMEDSOUND` путей и динамиков.

## Каталог явных trigger* (123)

Общее: формат текстовых записей `КОД;ЦЕЛЬ;PARAM0;СТРОКА`; у `0x110` отправитель — активатор (`P1` — владелец записи), у остальных кодов наоборот. `TARGETNAME` связывается без учёта регистра. `RESOURCEDATA` — номер пути, не координата. Ниже `наслед.` = поле отсутствует, значение из класса.

### `trigger` (10): касание → импульс на `TARGET`

Общее: `CLASSNAME TRIGGER`, без `TARGETNAME`, `ACTIVE` наслед. `0` (только уведомления `0x03`, без опроса), `TRIGGEROBJECTS` наслед. `CHARACTER`. Исходящее: `0x110;TARGET;MODE` (отправитель — активатор). Повторяемость: каждое уведомление.

- `#42` (`BSP 1`, `2537 1076 -132`): → `Elm5_crack1 #44`, `MODE 1` (последовательность 0 — разлом).
- `#43` (`BSP 2`, `2610 1384 -132`): → `Elm5_crack2 #53`, `MODE 1`.
- `#79` (`BSP 13`, `2444 38 -52`): → `Elm5_crack3 #69`, `MODE 1`.
- `#133` (`BSP 15`, `3308 720 42`): → `e5door2 #68`, `MODE 1` (открыть).
- `#134` (`BSP 16`, `3268 720 42`): → `e5door2 #68`, `MODE 2` (закрыть).
- `#190` (`BSP 17`, `2112 398 46`): → `e5door4 #85`, `MODE 1`.
- `#191` (`BSP 18`, `2112 434 46`): → `e5door4 #85`, `MODE 2`.
- `#192` (`BSP 19`, `440 512 51`): → `e5door6 #654,#655` (две створки), `MODE 2` (закрыть).
- `#364` (`BSP 69`, `1198 736 46`): → `d_micke1 #470`, `MODE 2`.
- `#365` (`BSP 70`, `1250 736 46`): → `d_micke1 #470`, `MODE 1`.

### `trigger_destroy` (16): урон → импульс, затем самоубийство по имени

Общее: касаний не замечает, бьют снаряды (`0x102`; `0x101` — по радиусу, с известной ошибкой оригинала). `MINDAMAGE` наслед. `0` (у всех). На нуле `HP`: `0x110;TARGET;MODE`, затем `0x110;собственное имя;MODE` (отправитель `-1`); одноимённые удаляются без своего `TARGET`. Именованные — один раз; безымянные остаются и повторяют.

- `#278` (безымянный, `HP 2`, `BSP 20`, `3357 1246 235`): → `hank #789`, `MODE 1`. Повторяет (имени нет).
- `#355` (безымянный, `HP 10`, `BSP 63`, `1112 728.5 47`): → `r_micke1 #656`, `MODE 1`. Повторяет.
- `#422 quack4` (`HP 10`, `BSP 123`, `519 -192 345.5`): → `gls_brk_gls4 #396`, `MODE 1`. Пара с `#425`.
- `#423 quack1` (`HP 10`, `BSP 124`, `519 -64 345.5`): → `gls_brk_gls5 #383`, `MODE 1`. Пара с `#424`.
- `#424 quack1` (`HP 10`, `BSP 125`, `515 -64 345.5`): → `gls_brk_gls5`, `MODE 2`.
- `#425 quack4` (`HP 10`, `BSP 126`, `515 -192 345.5`): → `gls_brk_gls4`, `MODE 2`.
- `#426 quack2` (`HP 10`, `BSP 127`, `380 -64 345.5`): → `gls_brk_gls6 #370`, `MODE 1`. Пара с `#428`.
- `#427 quack3` (`HP 10`, `BSP 128`, `380 -192 345.5`): → `gls_brk_gls7 #409`, `MODE 1`. Пара с `#429`.
- `#428 quack2` (`HP 10`, `BSP 129`, `376 -64 345.5`): → `gls_brk_gls6`, `MODE 2`.
- `#429 quack3` (`HP 10`, `BSP 130`, `376 -192 345.5`): → `gls_brk_gls7`, `MODE 2`.
- `#430 quack5` (`HP 10`, `BSP 131`, `1849 413 59.5`): → `gls_brk_gls3 #431`, `MODE 2`. Пара с `#459`.
- `#444 quack6` (`HP` наслед. `100` — ключа нет, `BSP 145`, `2005 413 59.5`): → `gls_brk_gls2 #445`, `MODE 2`. Пара с `#458`; несимметрия `HP 100` против `10` (данные).
- `#458 quack6` (`HP 10`, `BSP 159`, `2005 417 59.5`): → `gls_brk_gls2`, `MODE 1`.
- `#459 quack5` (`HP 10`, `BSP 160`, `1849 417 59.5`): → `gls_brk_gls3`, `MODE 1`.
- `#518 hejhopp` (`HP 25`, `BSP 180`, `1628 516 203.5`): → `glyff01 #955`, `MODE 1`.
- `#1021 FloorHitMe` (`HP 15`, `BSP 456`, `1211 1434 135.5`): → `NoDoorPlease #1015`, `MODE 1`.

### `trigger_damage` (2): зона смерти

Общее: `DAMAGE 1000`, без `TARGETNAME`; маска `PICKUP|CHARACTER` наслед.; урон `0x102` касающемуся сразу (отправитель — триггер), по тикам, один объект в тик.

- `#329` (`BSP 42`, `2560 936 -832`): яма смерти.
- `#571` (`BSP 206`, `1736 108 -832`): яма смерти.

### `trigger_ext`, группа A: импульсные реле `TARGETS`/`IMPULSE` (9)

Общее: без `TARGETNAME` и `MESSAGE`; `IMPULSE 1`, `DELAY -1` (один раз, остаётся, отложенного нет); `TRIGGERFLAGS` наслед. `0` (`TARGETS` ставит `Impulse`). Условие — пересечение (`Player`, кроме `#311,#312` — наслед. `CHARACTER`). Исходящее: `0x110;TARGETS;1`.

- `#284` (`Player`, `BSP 21`, `3600 708 -8`) → `gob_lure_ep #289`.
- `#285` (`Player`, `BSP 22`, `3316 716 48`) → `gob_lure_ep`.
- `#291` (`Player`, `BSP 23`, `3008 1472 -52`) → `gob_lure_ep`.
- `#292` (`Player`, `BSP 24`, `520 396 48`) → `gob_1_ep #294`.
- `#295` (`Player`, `BSP 25`, `448 -32 320`) → `gob_1_ep`.
- `#311` (`CHARACTER`, `BSP 39`, `3735 213 4`) → `gls_ass_ep #313`.
- `#312` (`CHARACTER`, `BSP 40`, `3375 292 41`) → `gls_ass_ep`.
- `#630` (`Player`, `BSP 255`, `3214 714 60`) → `ogr_doorbrk_ep #632`.
- `#648` (`Player`, `BSP 271`, `2440 468 32`) → `ogr_doorbrk_ep`.

### `trigger_ext`, группа B: одноразовые `Player`, `DELAY -1`, `MESSAGE` (19)

Общее: `TRIGGERFLAGS` наслед. `0`, `DELAY -1`; условие — касание (`Player`, кроме `#627,#1071,#1074` — наслед. `CHARACTER`). Один раз, остаётся.

- `#500 RushT2` (`BSP 165`, `1290 -256 74`): `0x110;Rush_GobEm01;1` → emitter `#495`.
- `#501 RushT1` (`BSP 166`, `1226 -256 90`): `0x110;Rush_orcsniff;1` → `#496`.
- `#532` (`BSP 181`, `-160 312 0`): `0x110;gobemit1;1` → emitter `#530` + путь `#531` (оба).
- `#561` (`BSP 200`, `392 188 320`): `0x110;assnip2_ep1;1` → `#567`.
- `#562` (`BSP 201`, `448 -28 324`): `0x110;gls_brk_gls5;1` → `#383` (стекло без стрельбы).
- `#563 ondiedestr` (`BSP 202`, `444 -158 320`): `0x110;gls_brk_gls4;1` → `#396`; убивается смертью `assnip2_ch`.
- `#564` (`BSP 203`, `448 -276 320`): `0x110;assnip2_ep2;1` → `#566`.
- `#624` (`BSP 252`, `2004 1152 6`): `0x110;vblow_expl0;1` → `#679`.
- `#627` (`CHARACTER`, `BSP 253`, `2620 1268 -96`): `0x110;klyftras1;1` → `#581`.
- `#628` (`BSP 254`, `3276 1472 -38`): `0x110;dstr_blower;1` → `#629`.
- `#758` (`BSP 308`, `3868 832 0`): `0x110;kfajt_ep;1` → `#753`.
- `#759` (`BSP 309`, `3942 512 72`): `0x110;kfajt_ep;1` → `#753`.
- `#760` (`BSP 310`, `4200 260 8`): `0x110;kfajt_ep;1` → `#753`.
- `#890` (`BSP 420`, `3960 -76 -46`): `0x110;sb_ep;1` → `#866`.
- `#1045` (`BSP 458`, `3088 714 56`): `0x110;mb_gob_ep;1` → `#1044`.
- `#1068` (`BSP 464`, `1208 1440 148`): `0x110;BarrelFloor;1` → `#1016`.
- `#1070` (`BSP 466`, `3840 320 48`): `0x100b;freddebugg;1` → `#778` (снять `WaitSpawn`).
- `#1071` (`CHARACTER`, `BSP 467`, `2928 -118 -48`): `0x110;fakepult1_ep;1` → `#1072`.
- `#1074` (`CHARACTER`, `BSP 468`, `2932 -170 -44`): `0x110;fakepult2_ep;1` → `#1073`.

### `trigger_ext`, группа C: запертые двери `rattledoor` (5)

Общее: `MESSAGE 0x31;;0;rattledoor` (звук в точке триггера, цель пусто — себе); `INTERSECTIONFLAGS Player`; `DELAY` — перезарядка; `WAIT` классом игнорируется (данные + код); повторяемые.

- `#653 doorlocked1` (`WAIT 2`, `DELAY 2`, `BSP 272`, `412 512 51`); убивается `unlock_trg_ep`.
- `#663` (`WAIT 2`, `DELAY 2`, `BSP 278`, `2040 1308 50`).
- `#664` (`WAIT 2`, `DELAY 4`, `BSP 279`, `-560 496 90`).
- `#777 Assdoorlock` (`WAIT 2`, `DELAY 2`, `BSP 313`, `3904 374 44`); убивается `AssDoorNull`.
- `#957` (`WAIT 2`, `DELAY 2`, `BSP 435`, `4456 776 44`).

### `trigger_ext`, группа D: шаги `ft_bush01a` / вода `ft_water01a` (10)

Общее: только `MESSAGE_INSTANT0 0x31;;0;звук`; `INTERSECTIONFLAGS Player+Character`; `DELAY 2.5/3` — перезарядка; повторяемые.

- `#1076` (`3`, `BSP 469`, `-228 276 -12`) bush; `#1077` (`3`, `BSP 470`, `72 768 20`) bush; `#1078` (`2.5`, `BSP 471`, `188 -236 -64`) bush; `#1079` (`3`, `BSP 472`, `884 -16 -52`) bush; `#1080` (`3`, `BSP 473`, `2064 184 -12`) bush; `#1081` (`3`, `BSP 474`, `4376 -44 -68`) bush; `#1082` (`3`, `BSP 475`, `4668 28 -36`) bush; `#1083` (`3`, `BSP 476`, `4136 364 -208`) water; `#1084` (`3`, `BSP 477`, `2184 1204 -60`) bush; `#1085` (`3`, `BSP 478`, `596 844 -24`) bush.

### `trigger_ext`, группа F: повторяемые `MESSAGE` без `DELAY` (27)

Общее: `DELAY` наслед. `0`, `TRIGGERFLAGS` наслед. `0`; условие — `Player` (явно) либо наслед. `CHARACTER` (где ключа нет); каждое уведомление.

- `#330` (`Player`, `BSP 43`, `1320 792 24`): `0x110;sup_micke1;1` → `#331,#332,#352,#353` (4 пути).
- `#359` (`CHARACTER`, `BSP 67`, `1028 704 13.5`): `0x110;r_micke1sang;1` → `#356`.
- `#360` (`CHARACTER`, `BSP 68`, `1004 856 164`): `0x110;sup_micke1bombp;1` → `#350`.
- `#467` (`Player`, `BSP 162`, `800 -4 24`): `0x110;break_door;1` → `#469`.
- `#499 RushT3` (`Player`, `BSP 164`, `1294 -256 74`): `0x100b;Rush_orcs01;0` → `#493,#497` (оба).
- `#570` (`Player`, `BSP 205`, `1656 -121 -98`): `0x110;SmallFall01;1` → `#578`.
- `#684` (`Player`, `BSP 281`, `1847 12 -78`): `0x110;SmallFall02;1` → `#572`.
- `#686` (`CHARACTER`, `BSP 282`, `1498 708 42`): `0x100b;TunnelGob;0` → `#687`.
- `#688 StarRunnersTrig` (`Player`, `BSP 283`, `1836 638 42`): `0x110;StairStarter;1` → `#690`; убивается `BackWayDestr`.
- `#689` (`CHARACTER`, `BSP 284`, `1834 586 42`): `0x100b;TunnelGob;0` → `#687`.
- `#691 StaiRunWinTrig` (`Player`, `BSP 285`, `1984 416 54`): `0x110;StairStarter;1` → `#690`; убивается `BackWayDestr`.
- `#693` (`CHARACTER`, `BSP 286`, `2156 556 16`): `0x110;StairPpath01_01;1` → `#692`.
- `#698 BoxBlocktrig` (`Player`, `BSP 287`, `1630 566 214`): `0x110;BlockStarter;1` → `#700`; убивается `BackWayDestr`.
- `#702` (`Player`, `BSP 289`, `1688 200 336`): `0x110;BackWayDestr;1` → `#701`.
- `#714` (`Player`, `BSP 290`, `2307 24 20`): `0x110;GobPultScene;1` → `#713`.
- `#716` (`Player`, `BSP 291`, `2215 72 9`): `0x110;CatgobWarning;1` → `#711`.
- `#718 RemoveGobCat` (`CHARACTER`, `BSP 292`, `3347.5 292 44`): `0x110;CatRemover;1` → `#717`.
- `#725` (`CHARACTER`, `BSP 299`, `2831 -150 -73`): `0x110;GobPultfake;1` → `#706`.
- `#726 PultBackStarter` (`Player`, `BSP 300`, `3334 292 44`): `0x110;PultBackBirther;1` → `#727`; убивается `GobPultScene`.
- `#736` (`Player`, `BSP 301`, `2000 188 8`): `0x110;CatgobBirther;1` → `#715`.
- `#993` (`Player`, `BSP 441`, `1040 1262 -48`): `0x110;BarrelGobs;1` → `#1011`.
- `#994` (`Player`, `BSP 442`, `1776 1452 28`): `0x110;BarrelGobs;1` → `#1011`.
- `#1050` (`Player`, `BSP 459`, `4608 832 32`): `0x110;t2_sleeping_orc;1` → `#1048`.
- `#1051` (`Player`, `BSP 460`, `3800 516 8`): `0x110;t_sleeping_orc;1` → `#1049`.
- `#1052` (`CHARACTER`, `BSP 461`, `-410 496 -30`): `0x110;startcut2;1` → `#1128` (интро у старта).
- `#1054` (`Player`, `BSP 462`, `1546 -256 352`): `0x100b;pat_boworc_ch;0` → `#1053`.
- `#1055` (`CHARACTER`, `BSP 463`, `1722 568 208`): `0x100b;pat_boworc_ch;0` → `#1053`.

### `trigger_ext`, группа E: именованные / `Once` / `WaitSpawn` / разрушаемые / `INTERSECTOBJECTS` (24)

- `#315 wintrig` (`WAITSPAWN 1`, `Player`, `DELAY -1`, `BSP 41`, `4804 -268 44`): после спавна от `WinWait01/02` касание `Player` → `IMPULSE 1` → `wintrig_ep #673`. Один раз. Реле победы.
- `#560` (безымянный, `INTERSECTIONFLAGS Use` → `USE|PLAYER`, `Once`, `BSP 199`, `-32 960 24`): `USE` (подсказка `use_generic`, `USE_RPGOBJECT` нет) → `0x110;event_karra;1` → `#556`. Один раз, удаляется.
- `#568 unlock_trg` (`WAITSPAWN 1`, `Player+Character`, `BSP 204`, `397 512 51`): после спавна от `unlock_trg_ep` касание → `0x110;e5door6;1` → `#654,#655`. Повторяемый.
- `#741` (безымянный, `Player`, `Once`, `BSP 302`, `4716 370 24`): касание → `0x110;CannonNull;1` → `#924` и `0x110;CP_trg1;1` → `#1143` (в порядке ключей), затем удаление. Реакция чекпоинта на `0x110` — не установлено, raw сохранён.
- `#775 AssDoorInTrig` (`WAITSPAWN 1`, `Player`, `BSP 311`, `3904 354 16`): → `0x110;e5door1;1` → `#779`. Спавнится `AssDoorNull`.
- `#776 AssDoorOutTrig` (`WAITSPAWN 1`, `Player`, `BSP 312`, `3904 402 16`): → `0x110;e5door1;2` → `#779`. Спавнится `AssDoorNull`.
- `#778 freddebugg` (`WAITSPAWN`+`Destroyable`+`Impulse`, `IF 0`, `HP 10`, `BSP 314`, `3904 365 41.5`): после спавна от `#1070` любой урон `>0` → при `HP 0` срабатывание `0x110;AssDoorNull;1` → `#780` + удаление. Флаг `Impulse` без `TARGETS` — инертен (вывод). Только урон или входящий `0x110`.
- `#916 DoorFallIn` (`Player`, `BSP 423`, `1406 736 46`): `0x110;BrokenDoorNull;1` → `#914`.
- `#917 DoorFallOut` (`Player`, `BSP 424`, `1426 736 46`): `0x110;BrokenDoorNull2;1` → `#915`.
- `#929 BomAiTrig` (`CHARACTER`, `BSP 428`, `5095 4 338`): `0x110;GobBomPath02;1` → `#965`; убивается им же.
- `#930 BomAiTrig2` (`CHARACTER`, `BSP 429`, `4784 -136 528`): `0x110;GobBomPath04;1` → `#970`; убивается им же.
- `#982 WindoGobStart` (`Player`, `BSP 438`, `-96 16 -64`): `0x110;WindoGobContr;1` → `#983`.
- `#995 AddonTriggy` (`Player`, `BSP 443`, `1480 1648 8`): `0x110;BarLJumpers;1` → `#1006`. Пара с `#996`; оба убиваются `NoBarrels`.
- `#996 AddonTriggy` (`Player`, `BSP 444`, `1376 1501 -4.5`): то же.
- `#1042` (безымянный, `Player`, `DELAY 14`, `BSP 457`, `3268 716 56`): `0x111;ogr_doorbrk_ch;6;gameplay\\elm_5:7` → `#631` (полнотелая анимация ИИ; отправитель — триггер). Перезарядка 14 с, повторяемый.
- `#1089` (безымянный, `Destroyable`, `IF 0`, `MINDAMAGE 5`, `MAXDAMAGE 5`, `HP` наслед. `5`, `BSP 480`, `2661 1565 303`): урон `>5` (clamp до 5) → `MESSAGE_DAMAGED 0x110;cwsecret;1` → `#1088`; затем гибель с пустым срабатыванием. Только урон. Нужны стволы с уроном `>5` (вывод из `MINDAMAGE`).
- `#1096` (безымянный, `Once`, `INTERSECTOBJECTS hall_eng2`, `IF` наслед. `CHARACTER`, `BSP 481`, `398 516 8`): пересечение объектом `hall_eng2` (без учёта регистра) → `0x110;unlock_trg_ep;1` → `#988`. Один раз, удаляется.
- `#1097` (безымянный, `Once`, `INTERSECTOBJECTS hunted2_ch`, `BSP 482`, `276 512 40`): → `0x100d;hunted2_ch;0` → `#649` (снять неуязвимость). Один раз.
- `#1119 sorc1_trg` (`Once`, `Player`, `BSP 483`, `2762 -176 -12`): → `0x110;sorc1_fx1;1` → `#1115,#1116` и `0x30;sorc2_trg;0` → `#1124`. Взаимоисключение с `#1124`.
- `#1124 sorc2_trg` (`Once`, `Player`, `BSP 484`, `2628 1280 -28`): → `0x110;sorc2_fx1;1` → `#1120,#1121` и `0x30;sorc1_trg;0` → `#1119`.
- `#1131 tmz_sec_tr1` (`Once`, `Player`, `BSP 487`, `1636 -128 -62`): → `0x100b;tmz_sec_tr2;0` → `#1134` и `0x100b;tmz_sec_tr3;0` → `#1133` (спавн пары).
- `#1133 tmz_sec_tr3` (`Once+Destroyable+WaitSpawn`, `IF 0`, `MINDAMAGE 20`, `HP 200`, `BSP 489`, `1844 -200 -10`): после спавна урон `>20` → при `HP 0` срабатывание `0x110;tmz_sec_ep1;1` → `#1135` + удаление. Конкурирует с `#1134` (тот его убивает).
- `#1134 tmz_sec_tr2` (`Once+WaitSpawn`, `Player`, `BSP 490`, `1716 -60 -78`): после спавна касание `Player` → `0x30;tmz_sec_tr3;0` → `#1133`.
- `#1137 tmz_sec_tr4` (`Destroyable+WaitSpawn`, `IF 0`, `MINDAMAGE 5`, `MAXDAMAGE 50`, `HP 5000`, `BSP 491`, `1750 -46 -58`): после спавна от `tmz_sec_ep2` каждый урон `>5` (clamp 50) → `MESSAGE_DAMAGED 0x111;$player;7;50` (урон 50 ближнему игроку) + `HP −= ...`. Ловушка; без `Once` — до ~100 попаданий.

### `trigger_checkpoint` (1)

- `#1143 CP_trg1` (`COST 10`, `SERVERFLAGS` без `S2`, `REACTIVEDELAY` наслед. 60 тиков, `BSP 494`, `4640.25 195.25 -52`): вход игрока (золото `>=10` → активация: игрокам `0x13B`, другим чекпоинтам импульс 0; иначе `MSG_NOGOLD`); смерть → возрождение + списание `COST` + `0x13C` (`MSG_SPAWN`) + реактивация. Списки (в порядке файла): `MSG_ACTIVATE0 0x35;l_m2;0;World\\Stuff\\Statue` → `#1141`; `MSG_ACTIVATE3 0x31;ch_iglow;0;ev_event01` → `#1142`; `MSG_ACTIVATE4 0x110;ch_iglow;1`; `MSG_NOGOLD0 0x110;c_nogolds;1` → `#1149`; `MSG_SPAWN0 0x31;CP_trg1;0;ev_event04` (себе); `MSG_SPAWN1 0x110;ch_cam;1` → `#1148`; `MSG_SPAWN2 0x35;l_m2;0` (очистить модель); `MSG_SPAWN5 0x110;partspawn_s;1` → `#1147`; `MSG_SPAWN6 0x12a;$game;0` (затемнение 0 мс — raw, вероятно no-op).

## Связанные объекты (только участники)

- Двери `engine_path` (все `FLAGS GamePhysics+AutoReset+AutoReverse+BlockNav`, звуки `TIMEDMESSAGE 0x31`): `e5door2 #68` (`RES 6`, `BSP 11`); `e5door4 #85` (`RES 8`, `BSP 14`); `e5door6 #654` (`RES 241`, `BSP 273`) + `#655` (`RES 242`, `BSP 274`) — две створки, одно имя; `e5door1 #779` (`RES 285`, `BSP 315`); `d_micke1 #470` (`RES 136`, `BSP 163`). `MODE 1/2` триггеров — импульс `P0` (последовательность `P0−1` / направление).
- `bossdoor`: `#926 mergedsolid bossdoor` + `#927 engine_path` (`PARENT bossdoor`, `RES 387`, `BSP 426`); открывает `#925 bossdoor_ep` (`0x110;bossdoor;1` + `0x110;ogreboss_ep;1`). `BrokenDoor`: `#913 dynamic` + нули `#914/#915` (открыть `MODE 1/2`, убить парный триггер, затем `DoorFallBlockNu #912`). `DoorBar #950` ломается `AssDoorNull`; `DoorClip` из `#780` в индексе имён отсутствует (необнаруженный адресат в границах разбора).
- Разрушаемые `mergedsolid` и их дети `dynamic`/`engine_path` (`PARENT` + `TIMEDSOUND`): `Elm5_crack1 #44` ← `#46`; `Elm5_crack2 #53` ← `#55`; `Elm5_crack3` — сам `#69 dynamic`; `hank #789` ← `#790,#791`; `gls_brk_gls #298` ← `#303`; `gls_brk_gls2 #445` ← `#450`; `gls_brk_gls3 #431` ← `#436`; `gls_brk_gls4 #396` ← `#401`; `gls_brk_gls5 #383` ← `#388`; `gls_brk_gls6 #370` ← `#375`; `gls_brk_gls7 #409` ← `#414`; `r_micke1 #656` ← `#657`; `r_micke1sang #356` ← `#358`; `sup_micke1ruta #333` ← `#340`; `karra #533` ← `#535,#537`; `glyff #505` ← `#517`; `doorbrk_dyn #633` ← `#641`; `klyftras1 #581` ← `#582,#583`; `vinchblow #586` ← `#604–#607,#613,#617`; `sb_windows #863` ← `#864,#865`; `sb_bridge #870` ← `#880,#881`; `kf_lwin #848` ← `#851`; `kf_rwin #855` ← `#857,#858`; `kf_chair #859`, `kf_table #860` (динамики с именем); `Barrels #997` ← `#1000–#1002`; `BarrelFloor #1016` ← `#1017–#1020`; `Second_hit #792` ← `#812,#814,#815,#820,#847`; `SmallFall01 #578` ← `#579,#580`; `SmallFall02` — сам `#572 dynamic`; `cwsecret` — сам `#1088 dynamic`.
- Ключевые таймлайны `engine_path` (`TIMEDMESSAGE t;код;цель;P0;строка`; `0x1` — пауза до импульса `P0`): `gob_lure_ep #289` (будит `gob_4_ch/orc_lure_ch/gob_6_ch/gob_5_ch`, `RES 10`); `gob_1_ep #294` (`Loop`, `RES 11`); `gls_ass_ep #313` (бьёт стекло + будит `gls_ass_ch`); `break_door #469` (цепочка зала `hall_eng2_ep/w_micke_s/hall_orc2_ep/l_micke_s/d_micke_s/cra_phys`); `hunted_ep #1027` (закрыть `e5door6`, диалоги и погоня `hunted1/2`); `unlock_trg_ep #988` (диалоги `0x100c 148/130`, `0x111 54;3`, открыть `e5door6`, спавн `unlock_trg`); `unlock_ep #1025` (анимации `gameplay\\elm_5:13`, `53;200`, `43;200`, `74;unlock_ep`); `CannonNull #924` (вся цепочка пушки и босса, `SERVERFLAGS` все); `ogreboss_ep #1046` (анимации `gameplay\\elm_5:3/4`, `11;$activator`, снять неуязвимость); `BombsAway #975` (спавн бомберов); `WinWait01 #972` / `WinWait02 #974` (`AutoStart`, паузы `0x1` в разном порядке — ровно один дожимает, см. цепочки); `NoBarrels #1008` (`AutoStart`, паузы `0x1;Ninja1;1/2` — `Ninja1` здесь не адресат, а заглушка цели паузы); `startcut2 #1128` (`0x1008 $player`, `hunted_ep`, `0x12a $game 500/-300`, `0x1009 $player`); `ch_cam #1148` (захват камеры, `0x1018 0/255`, `0x1009`, `0x110;CP_trg1;1`); `#1146 AutoStart` (гасит `ch_part1/2/ch_iglow`, `0x110;CP1count;2` — `CP1count` отсутствует в индексе, затем `0x30` себе).
- Ключевые `ON_*` персонажей: `#286 ON_ENEMY_SPOTTED → gob_4_ch`; `#314 ON_DIE → borire_tr` (адресат отсутствует); `#351 ON_INJURED → себе 0`; `#468 ON_DIE → unlock_ep`; `#565 ON_DIE → 0x30 ondiedestr`; `#707 ON_DIE → CatPoltDestr2`; `#710 ON_DIE → CatPoltDestr`; `#962 ON_DIE → BoGobRem01`; `#967 ON_DIE → BoGobRem02`; `#976 ON_DIE → GobBomDown`; `#989 ON_DIE → 0x30 unlock_ep`; `#1009 ON_DIE → NoBarrels;1`; `#1010 ON_DIE → NoBarrels;2`; `#1047 ON_INJURED → t2_sleeping_orc`. `SCRIPT_*` в компактном виде отсутствуют. Стартовые `AI_IMPULSE0`: `2` (пауза) — `#286,#287,#288,#290,#293,#314,#468,#585,#631,#649,#651,#752` и др.; `0` (сброс) — `#282,#296`. Поведения: `Patrol` / `Survive` / `Hold` по ключу, иначе умолчание `Survive` (вывод).
- Эмиттеры (12, все по импульсу): `Rush_GobEm01 #495` ← `#500`; `gobemit1 #530` (+ путь `#531`) ← `#532`; `event_expo1 #540` + `event_expo #541` ← `#556`; `vblow_expl2 #625`, `vblow_expl3 #626`, `vblow_expl4 #681`, `vblow_expl1 #683` ← `#679`; `OrgJumper #712` ← `#713`; `Explo02 #745` ← `#924`; `sb_expl1 #891`, `sb_expl2 #892` ← `#866`. Параметры спавна — в полном JSON, вне компактного вида.
- Порталы и выходы: `brake_doorp #1067 func_userportal` (`USERPORTAL 1`, `3904,376,46` — у `e5door1`); победа — `wintrig_ep`; возрождение — `CP_trg1`. Телепортов нет.

## Цепочки событий

- Интро: старт `#277` → касание `#1052` → `startcut2 #1128`: `0x1008 $player` (режим ролика) + `hunted_ep #1027` (закрыть `e5door6`, диалоги `gameplay\\elm_5:1`, погоня `hunted1/2`, урон) + затемнение `500/-300` + `0x1009 $player`. Ролик повторяется при каждом касании (у `#1052` нет `Once`/`DELAY` — особенность).
- `e5door6` и `hall_eng2`: смерть `hall_orc2 #468` → `unlock_ep #1025` (анимации и параметры `hall_eng2`); приход `hall_eng2` в `#1096` → `unlock_trg_ep #988`: реплики, `door_unlock01`, `0x30 doorlocked1`, открыть `e5door6`, спавн `#568 unlock_trg`, приказ следовать. Смерть `hall_eng2 #989` → `0x30 unlock_ep` (ветка умирает). `#1097` снимает неуязвимость с `hunted2_ch`.
- Дверь ассасина `e5door1`: касание `#1070` → спавн `#778 freddebugg`; урон по нему → `AssDoorNull #780`: ломает `DoorBar`, спавнит `#775/#776`, убивает `#777 Assdoorlock`, открывает `e5door1`, импульс `DoorClip` (адресат отсутствует). До взлома — только `rattledoor #777`.
- Стёкла `quack`: стрельба по `#422–#430,#444,#458,#459` → импульс `MODE 1/2` своему `gls_brk_gls*` + самоубийство пары по общему имени (первый выстрел решает `MODE`, второй триггер пары молча удаляется). Обходные пути без стрельбы: `#562/#563` (касание) и `#983 WindoGobContr` (ломает `gls_brk_gls6`, убивает `quack2`, спавнит оконного гоблина). Смерть `assnip2_ch` убивает `#563`.
- Зал `micke`: `#467` → `break_door #469` (таймлайн зала + `hall_orc2_ep`); `#330/#359/#360` — суппорты и бомбардир-засада; `#355` ломает `r_micke1`; `#364/#365` — дверь `d_micke1`; `#916/#917` — падающая `BrokenDoor` с убийством парного триггера.
- Бочки: `#993/#994` → `BarrelGobs #1011` (спавн `BarrelGob01/02` + `gobbilob`) → `BarrelGobs2 #1014` (приказы `65`); `#995/#996` → `BarLJumpers #1006` (прыжки + `Barrels`); смерти гоблинов → `NoBarrels #1008` (паузы `0x1`: сначала `1`, затем `2` — порядок `Gob02`→`Gob01` обязателен, иначе второй импульс игнорируется и `AddonTriggy` не умрёт); урон `#1021` или касание `#1068` → `NoDoorPlease #1015` → `BarrelFloor` + `Barlcoin_3`.
- Катапульта гоблинов: `#736` спавнит `JumpDummy`; `#714` → сцена (`OrgJumper`, убить `PultBackStarter`); `#725` → фейк (`Fakepult`, звуки); смерти дамми → `CatPoltDestr(2)`; `#726` → задняя волна `NoJump*`; `#718` → `CatRemover` убивает 12 объектов сцены (чистка). `#1071/#1074` вешают `$activator` на короткие пути `fakepult1/2_ep` (`AI 3` → `0`).
- Пушка → босс → победа: `#741` → `CannonNull #924` (запал, `stop_player`, выстрел, `First_hit`/`Second_hit`, `bossdoor_ep`, через 6 с `BombsAway`) + импульс чекпоинту; `#925` → `bossdoor` + `ogreboss_ep #1046`; смерть `ogreboss_ch` → `GobBomDown` → оба `Downer01`; `#975` спавнит бомберов; `#929/#930` включают их атаки; смерти бомберов → `BoGobRem01/02` → `WinWait01/02`: паузы в зеркальном порядке (`2,1` и `1,2`), поэтому при любом порядке смертей завершается ровно один и спавнит `wintrig #315`; касание `wintrig` → `wintrig_ep` → `0x128;$game;1`.
- `vinchblow` и мост: `#624` → `#679` (запал, `fuse_bomb_ep`, взрывы, `powderbrl`, `vinchblow`); `#628` → `dstr_blower` (дубль + убить `fuse_bomb_ep`); `#627` — обвал `klyftras1`; `#890` → `sb_ep` (окна, огр `sb_ogre_ch` с `player:61`, бомба, мост `sb_bridge`). Аргументы вида `player:61/86/78` — не `gameplay\\elm_5:N`, значение не установлено, raw сохранён.
- Огр у двери: `#630/#648` → `ogr_doorbrk_ep #632` (`doorbrk_dyn`, `AI 0/3`, снять неуязвимость, `AI 5;player:86`); `#1042` периодически шлёт `AI 6;gameplay\\elm_5:7` (каждые 14 с). `#1045` будит `mb_gob_ch`; `#1050/#1051` — спящий орк (спавн + анимации `gameplay\\elm_5:10/11`, `11;$activator`); `#1054/#1055` спавнят `pat_boworc_ch`.
- Колдуны: `#1119` и `#1124` взаимоисключают друг друга (`0x30` парному) — срабатывает только первый; эффекты `sorc1/2_fx1` (по два пути на имя: `#1115/#1116`, `#1120/#1121`; `#1115/#1120` в компактном виде без сообщений — чистые пути/FX, вывод) → `sorc*_fx2` + спавн `sorc*_ch`.
- Секрет `tmz_sec`: `#1131` спавнит `#1134` и `#1133`; `#1134` (касание) убивает `#1133`, а `#1133` (урон `>20`, `HP 200`) запускает `#1135` → `#1136` (спавн `#1137`, тряска `0x1011 $player 6,1,6`) + `#1132` (в компактном виде без сообщений — чистый путь, вывод). `#1137` — ловушка: каждый урон бьёт игрока на 50.
- Чекпоинт: активация меняет модель `l_m2` на статую + звук и импульс `ch_iglow`; спавн — звук себе, `ch_cam` (захват/прозрачность/отпускание + импульс `CP_trg1`), очистка модели, частицы `partspawn_s`, `0x12a 0`; без золота — `c_nogolds` (звук замка). `#1146` гасит эффекты при старте и шлёт `CP1count` (адресат отсутствует), затем удаляется.

## Проблемы, особенности и расхождения ремейка

- Данные: `borire_tr` (`ON_DIE #314`), `DoorClip` (`#780`), `CP1count` (`#1146`) отсутствуют в индексе `TARGETNAME` выгрузки — цепи обрываются; в границах разбора (без префабов) — необнаруженные адресаты, не объявляю сломанными вне разбора.
- Данные: `#444 quack6` без `HITPOINTS` (наслед. `100`) в паре с `#458` (`HP 10`) — несимметрия урона.
- Проверено по оригинальной функции: пары `quack*` удаляются по общему имени после первого разрушения (`GC:0x1006B7A0`, [objects.md](../../analysis/gameplay/objects.md)); безымянные `#278,#355` остаются и повторяют; `WAIT` у `trigger_ext` игнорируется (`GC:0x1006D2F0`); `DELAY -1` — один раз без удаления (`GC:0x1006C750`); `0x1` игнорирует чужие импульсы (`GC:0x10019150`) — отсюда порядок `NoBarrels` и зеркальные `WinWait`; чекпоинт без `S2` отсутствует на высокой сложности (`GC:0x1006E490`, [game.md](../../analysis/gameplay/game.md)).
- Вывод: `#1052` (интро) и все повторяемые триггеры группы F срабатывают при каждом касании — долгие стояния внутри спамят; `#778` флаг `Impulse` без `TARGETS` инертен; 18 `trigger_ext` без `INTERSECTIONFLAGS` (наслед. `CHARACTER`: `#311,#312,#359,#360,#627,#686,#689,#693,#718,#725,#929,#930,#1052,#1055,#1071,#1074,#1096,#1097`) реагируют и на NPC, не только на игрока; `Ninja1` в `NoBarrels` — не адресат, а заглушка цели паузы `0x1`.
- Не установлено: реакция чекпоинта на входящий `0x110` (`#741`, `ch_cam`); смысл `0x12a;$game;0`; аргументы `player:61/86/78` у `0x111 5/23`; содержимое `#1115/#1120/#1132` и recipient-only путей (`#694,#695,#980,#981,#986,#987,#1003,#1005,#1013,#1090–#1093,#1095,#1117,#1123,#1138,#1125,#868,#557` и др.) beyond имён — в полном JSON, вне компактного вида; точные номера поведений `64/65/74` без имён не расшифровываю.
- Ремейк (существенное для карты): `Trigger_Checkpoint` не реализован — в [GameServerClasses.cs](../../src/Reclave.Game.Server/GameServerClasses.cs) класс лишь `Known`, поведения нет (данные), поэтому `#1143` и вся цепочка `ch_*`/`CP1count` в ремейке инертны. Остальное (`trigger`/`trigger_ext`/`trigger_destroy`/`trigger_damage`/`engine_path`/эмиттеры) имеет реализации в [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs), [GameObject.cs](../../src/Reclave.Game.Server/GameObject.cs); решение 5.9.6 сохранить касание у `USE_RPGOBJECT` без явного USE на карту не влияет (таких ключей нет). Статический разбор parity не доказывает; поведение `player:*`, `WinWait`-порядка и `NoBarrels`-порядка требует runtime-проверки.

## Предложенные проверки (не выполнены)

- Старт и интро: появление на `#277`, шаг в `#1052` → `startcut2`: затемнение туда-обратно, `hunted_ep` закрывает `e5door6`, гоблины бегут; повторный вход снова запускает ролик.
- Дверь `e5door6`: гул `doorlocked1 #653` до разблокировки; убить `hall_orc2` → довести `hall_eng2` до `#1096` → звук отпирания, `e5door6` открывается, `#568` активен; смерть `hall_eng2` ломает ветку.
- Стёкла: выстрел по `#423` → звон, `gls_brk_gls5` ломается, пара `#424` исчезает без своего `MODE`; касание `#562` ломает то же стекло без стрельбы.
- Бочки: войти через `#993` → `BarrelGobs`; убить `BarrelGob02`, затем `BarrelGob01` → `AddonTriggy` умирает; обратный порядок оставляет его живым; урон `#1021` рушит `BarrelFloor`.
- Финал (оба порядка): пушка `#741` → босс → бомберы; убить `GobBomber01`→`02` и `02`→`01`: в обоих случаях ровно один `WinWait` спавнит `wintrig`, касание даёт победу `0x128;1`.
- Чекпоинт: на низкой сложности вход с `>=10` золота активирует `CP_trg1` (статуя, звук), смерть возрождает с доплатой; с `<10` — звук `c_nogolds`; на высокой сложности объектов `#1141–#1153` нет.
- Колдуны и секрет: вход к `#1119` гасит `#1124` (и наоборот); в `tmz_sec` касание `#1134` раньше урона `#1133` отменяет секрет, иначе — тряска камеры и ловушка `#1137` бьёт игрока при стрельбе по ней.

## Источники

- Первичные: [Divided_City.json](../../analysis/work/muse-levels/worlds/Divided_City.json) (поля, `TemplateChain`, `ResolvedClass`), [Divided_City-scenario.txt](../../analysis/work/muse-levels/worlds/Divided_City-scenario.txt) (компакт тех же данных), [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) (`l_m5`).
- Семантика: [objects.md](../../analysis/gameplay/objects.md) (триггеры `GC:0x1002E560/0x1006C3E0/0x1006BA90/0x1006BAE0`, сообщения `GC:0x100261E0`), [game.md](../../analysis/gameplay/game.md) (победа `GC:0x1003FEF5`, чекпоинт `GC:0x1006E490`), [world.md](../../analysis/gameplay/world.md) (пути `GC:0x10019150`, `0x1`), [character.md](../../analysis/gameplay/character.md) (`0x1008/0x1009/0x100D/0x1011/0x1018`), [ai.md](../../analysis/gameplay/ai.md) и [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (импульсы `0x111`, `GC:0x100AD750`), [level-objects.md](../../analysis/formats/level-objects.md), [paths.md](../../analysis/formats/paths.md), [physics.md](../../analysis/engine/physics.md) (уведомления `0x03`), [server.md](../../analysis/engine/server.md) (имена, `SERVERFLAGS`).
- Ремейк: [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs), [GameObject.cs](../../src/Reclave.Game.Server/GameObject.cs), [GameServerClasses.cs](../../src/Reclave.Game.Server/GameServerClasses.cs).
