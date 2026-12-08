# Kam-Zara

Миссия светлой кампании (испытание `l_m12`) — штурм замка с тремя частями тёмного ключа, эскортом Зала и финалом у лича. Источник: `Sbz1/Worlds/Kam-Zara.XW`, запись мира `NAME "Kam-Zara High Pass"` (#0).

## Роль карты, кампания, старт и цели

- **Роль — подтверждена реестром.** [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) (`*l_m12`): `*location KamZara`, `*type mission`, `*map Kam-Zara`, все классы героев, `*award challenge:l_m13,gold:600`, `*cutscene_win l_sb4,l_cs02`. Следующая миссия — `Ark_Moor_L`.
- **Старт.** Один [INFO_PLAYER_START](../../analysis/work/muse-levels/worlds/Kam-Zara.json) #1581 (`-368,3570,544`), рядом Зале (#1580) и `start_zale`/`start_zale2` (#831/#833). Вывод: игрок начинает у ворот замка, ролик не блокирует управление сразу (у `start_zale` только анимация).
- **Цели (вывод из сценария).** Подобрать 3 части ключа (`#1544` middle, `#1545` bottom, `#1548` top) → по порядку использовать их в `Trg1`/`Trg2`/`Trg3` (#1618/#1621/#1622) → `DoorCtrl` → `keys_fbigd` открывает дверь `fbigd` → убить `master_lich` (#817) → `zale_end` → `fetras_cam` → победа. Поражение: смерть Зала (`AI_EVENT_ON_DIE` → `LooseGame` → `0x128;$game;0`), гибель игрока, побег (`fleezone` #373).
- **Выходы.** Победа — `0x128;$game;1` из `fetras_cam2` (#1519, t=8). Телепорт #1136 → `Tele_01` (#1615). Чекпоинт #1688 (`CP_trg1`, `COST 10`). Смены мира нет.
- **SERVERFLAGS (данные + [level-objects.md](../../analysis/formats/level-objects.md)).** Ключ есть только у чекпоинт-зоны: #1675, #1676 (`l_m2`), #1677, #1679, #1680, #1681, #1682, #1684, #1686, #1688 — везде `S0+S1+S3+S4+S5+S6+S7` (без `S2`). На высокой сложности (`DIFFICULTY > 1`, маска `S2`) чекпоинта нет; всё остальное без ключа = все режимы. Отдельных настроек сложности у триггеров нет.

## Перепись

Всего 1693 объекта, удержано 926. Исключены из разбора: 766 `light`, 1 `prefab` (корневые объекты). `template_flora` в карте нет. Ссылки сценария на исключённое — внешние к разбору, не «сломанные».

Классы удержания (из выгрузки): `engine_path` 226, `dynamic` 185, `model` 135, `trigger_ext` 99, `static` 83, `character` 46, `item` 32, `ext_model` 24, `mergedsolid` 24, `sound` 18, `emitter` 12, `engine_rotate` 6, `trigger_destroy` 8, `trigger_message` 4, `rpg` 3, `objanim`/`hook_to_target`/`worldsky`/`wallmark` по 2, по 1: `worldspawn`, `fleezone`, `func_userportal`, `trigger_teleport`, `trigger_waterjump`, `trigger_aidie`, `trigger_checkpoint`, `info_player_start`, `info_teleport_destination`, `info_intermission`, `ai_berserker_noweap_level0`.

Явных `trigger*` — **117**: 99 `trigger_ext`, 4 `trigger_message`, 8 `trigger_destroy`, 2 `trigger_damage`, по 1 `teleport`/`waterjump`/`aidie`/`checkpoint`. `messagepipe`, `messagebranch`, `teleportcontroller`, `system` отсутствуют (по переписи классов). Все `trigger*` — прямые `CLASSNAME` без шаблонов (`TemplateChain` из одного класса): наследуемых из `.xrg` значений нет, остальное — умолчания класса из кода (выборочно сверено с JSON).

Ни один триггер не задаёт `ACTIVE`, `INTERSECTOBJECTS`, `Random`, `WAIT`, фильтры урона, `TARGETS`/`IMPULSE`, `LINKEDTRIGGERS`, `AUTOTARGETNAME`, `LIGHTID`, `PHYSMODEL` (данные: поиск по выгрузке пуст). Касания — только уведомления `0x03`, опроса нет.

Коды сообщений — по [objects.md](../../analysis/gameplay/objects.md): `0x110` импульс (P0 — значение), `0x111` приказ ИИ, `0x30` удалить, `0x31` звук, `0x100B` спавн, `0x100C` реплика, `0x1011` тряска камеры, `0x1012` маска частей, `0x100D` неуязвимость, `0x1018` непрозрачность, `0x35` модель, `0x128` конец испытания, `0x12A` затемнение. Импульс пути `p`: 0 стоп, ≥1 — играть `p−1`, −1 сброс, −2 назад, −3 в конец ([world.md](../../analysis/gameplay/world.md)). Приказы ИИ — по [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md): 0 сброс, 1/3/8 следование, 2 пауза, 5/6 анимация, 7 урон себе, 22 присед, 33/34 оружие/предмет, 36 атака, 64+ поведение (64 Survive, 65 Patrol, 69 Hold, 72 Engage).

## Каталог триггеров

Формат: индекс, имя (`—` = безымянный), BSP-модель, ORIGIN, условие → исходящие, повторяемость. Умолчания помечены (класс).

### A. Ворота старта

- #223 `—`, BSP 12, (−368,708,472). `TRIGGER_EXT`, `Use`, `DELAY −1`, `Once`. Use-цепочка → `MESSAGE_INSTANT0 "0x110;GateCam;1;"` (импульс 1 → `GateCam` #1661, отправитель — игрок). Срабатывает один раз навсегда, объект остаётся (класс: счётчик −1).

### B. Шуточные надписи (`trigger_message`, текст в консоль)

`WAIT` отсутствует → 0 (класс): текст один раз, затем самоудаление. Опрос не идёт (без `ACTIVE`).

- #377 `—`, BSP 24, (160,−352,600). Касание (маска класса `CHARACTER`, игрок входит) → `Well done...`.
- #717 `—`, BSP 34, (−384,2632,728) → `I didn't epect you to find this one :)` (опечатка `epect` — данные).
- #718 `—`, BSP 35, (−384,2640,916) → `Impressive, you are the jump master!`.
- #1538 `—`, BSP 426, (−3068,2068,744) → `Nice jump!`.

### C. Окно RB1 (`trigger_destroy`: урон `0x102` > `MINDAMAGE` 0 (класс); на нуле — `0x110` с `MODE` на `TARGET`, затем себе на имя; одноимённые удаляются)

- #733 `RB1_t2`, BSP 45, (−264,1790,322). HP 50 → `MODE 1` → `RB1_td` (#1172). Повтор нет (самоудаление по имени).
- #734 `RB1_t`, BSP 46, (−259,1790,322). HP 50 → `MODE 2` → `RB1_td2` (#1305). Повтор нет.

### D. Зоны урона (`trigger_damage`, маска `PICKUP|CHARACTER` (класс), импульсов на `TARGET` нет)

- #755 `—`, BSP 61, (−448,−384,124). `DAMAGE 1000`, `HITSPERSECOND 1` → интервал 20 тиков, 1000 ед. раз в секунду. Фактически мгновенная смерть.
- #1038 `—`, BSP 174, (−384,−1664,−480). `DAMAGE 100`, без `HITSPERSECOND` → интервал 1 (класс) → 5 ед. каждый тик (~100/с). Яма под спиральной зоной.

### E. Финал: Зале, дверь ключей, лич

- #790 `—`, BSP 70, (−254,2944,168). Касание `Player` → `MESSAGE "0x110;master_lich_s;1;"` + `INSTANT0 "0x110;LichDown;1;"` + `INSTANT1 "0x30;Zale_entercastl;0;"`. Повтор на каждое уведомление (без `Once`/`DELAY`).
- #798 `t_close_fbigd`, BSP 73, (−600,3004,224). Касание `Player` → `0x110;close_fbigd;1;`. Повтор. Спавнится извне: `Zale_entercastl` t=2 шлёт `0x100B;t_close_fbigd;0` (снимает `WaitSpawn`; у триггера флага нет — безвредно).
- #819 `LastTrg`, BSP 75, (−128,3200,241). `Player` + `WaitSpawn` → `0x110;secretpanel;1;`. Ждёт `0x100B`; отправитель `0x100B` в данных не найден (см. находки).
- #832 `—`, BSP 76, (−368,3552,581). `Player` + `Once` → `0x110;start_zale2;1;`. Один раз, удаление.
- #834 `—`, BSP 77, (−316,3169,480). `Player` → `0x110;StartUpOrcEP;1;`. Повтор.
- #836 `ZaleEP6Trg`, BSP 78, (−448,3396,302). `Player` + `Once` → `MESSAGE "0x110;ZaleEP6;1;"` (играть сиквенс 0 пути 52). Один раз. Спавн `0x100B` из `ZaleEP5`; уничтожается из `#1597`/`#1601`.
- #837 `keytalkTrg`, BSP 79, (−640,3388,268). `Player` + `Once+WaitSpawn` → `INSTANT0 "0x110;ZaleEP6;2;"` (сиквенс 1 / продолжение паузы). Спавн из `ZaleEP6` t=4.9, удаление t=5.0 и при подборе ключей (`1stPick`/`2nd`/`3rd` шлют `0x30;keytalkTrg`).
- #1561 `SafetyBackup`, BSP 437, (−640,3388,270). `Player` + `Once+WaitSpawn` → `0x110;keys_fbigd;1;`. Отправителя `0x100B` нет — мёртвый объект (данные).
- #1574 `ZaleEP2Trg`, BSP 439, (−444,3084,707). `Player`, `DELAY 2` (перезарядка 40 тиков) → `0x110;ZaleEP2;1;`. Повтор.
- #1575 `—`, BSP 440, (−447,3203,657). `Player` + `Once` → `0x110;LichStone01EP;1;`. Один раз.
- #1576 `—`, BSP 441, (−384,3377,584). `Player` → `0x110;LichStone01EPS;1;`. Повтор.
- #1577 `ZaleEP1Trg`, BSP 442, (−384,3364,575). `Player`, `DELAY 2` → `0x110;ZaleEP1;1;`. Повтор.
- #1579 `—`, BSP 443, (−368,3468,581). Маска класса `CHARACTER` (ключа нет) + `Once`, без `MESSAGE` → `MESSAGE "0x110;StartRUSH;1;"`. Один раз: стартовая засада.
- #1582 `ZaleEP3Trg`, BSP 444, (−320,3170,481). `Player`, `DELAY 2` → `0x110;ZaleEP3;1;`. Повтор.
- #1583 `—`, BSP 445, (−448,3240,338). `Player` + `Once` → `0x110;StartBombEP;1;`. Один раз.
- #1584 `ZaleEP5Trg`, BSP 446, (−448,3204,334). `Player`, `DELAY 2` → `0x110;ZaleEP5;1;`. Повтор.
- #1585 `ZaleEP4Trg`, BSP 447, (−384,2944,414). `Player`, `DELAY 2` → `0x110;ZaleEP4;1;`. Повтор.
- #1597 `—`, BSP 448, (128,3148,282). `Player` + `Once` → `MESSAGE StartbackwayEP;1` + `INSTANT0 ZaleEP8;1` + `INSTANT1 0x30;ZaleEP6Trg;0`. Один раз.
- #1601 `—`, BSP 449, (−885,3164,277). То же, что #1597, вторая точка обхода. Один раз.
- #1602 `StartBombTrg`, BSP 450, (−448,3302,335). `Player` → `0x110;StartBomberEP;1;`. Повтор (без `Once`).
- #1617 `ImOutaHere`, BSP 451, (−444,3134,260). `Player` + `WaitSpawn` → `INSTANT0 "0x110;fetras_cam;1;"`. Спавн из `zale_end` t=28. Повтор после спавна.
- #1618 `Trg1`, BSP 452, (−640,3344,272). `Use` + `Once`, `USE_RPGOBJECT pickup_darkkey_middle`, `DELAY 0.2` → `INSTANT0 "0x110;DoorCtrl;1;"`. Use ключом в инвентаре → запуск `DoorCtrl`. Один раз.
- #1621 `Trg2`, BSP 453, (−640,3344,273). `Use` + `Once+WaitSpawn`, `pickup_darkkey_bottom`, `DELAY 0.2` → `DoorCtrl;1`. Спавн из `DoorCtrl` t=4. Один раз.
- #1622 `Trg3`, BSP 454, (−640,3344,274). `Use` + `Once+WaitSpawn`, `pickup_darkkey_top`, `DELAY 0.2` → `DoorCtrl;1`. Спавн из `DoorCtrl` t=8. Один раз.

### F. Взрыв дома InHo (все с `PARENT InHoDebrie` — родителя нет в удержании, см. находки; дети стоят в мировых координатах)

- #846 `InHoExpTrg`, BSP 80, (−667,1784,268). `Player` → `0x110;InHoFuseOrcE2;1;`. Повтор. Удаляется по `ON_DIE` подрывника.
- #848 `—`, BSP 81, (−897,1792,274). `Player` → `0x110;InHoSpawner;1;`. Повтор.
- #849 `InHoDoorTrg`, BSP 82, (−772,1776,236). `Player` → `0x110;H1D1;2;` (дверь: сиквенс 1). Удаляется из `InHoExploCtrl`.
- #850 `InHoDoorTrg2`, BSP 83, (−748,1776,236). `Player+Character` → `0x110;H1D1;3;` (сиквенс 2). Удаляется из `InHoExploCtrl`.
- #863 `—`, BSP 96, (−542,1792,270). Маска класса `CHARACTER` (ключа нет) → `0x110;InHoLichWarn;1;`. Повтор.
- #865 `—`, BSP 98, (−426,1792,270). `Player` + `Once` → `0x110;InHoLichCtrl;1;`. Один раз.
- #874 `—`, BSP 99, (−299,2004,271). `Player` → `0x110;InHoSpawner;1;`. Повтор (дубль #848 в другой точке).
- #875 `—`, BSP 100, (340,2082,272). `Player` → `0x110;CastPatrolr03EP;1;`. Повтор.
- #876 `—`, BSP 101, (340,2112,272). `Player` → `0x110;InHoSpawner;1;`. Повтор (третий дубль).
- #877 `—`, BSP 102, (−640,2292,283). `Player` → `0x110;CastPatrolr03EP;1;`. Повтор (дубль #875).
- #1657 `—`, BSP 467, (−278,1792,334). `Player` + `Once` → `MESSAGE InHoLichCtrl;1` + `INSTANT0 InHoFuseOrcRel;1`. Один раз.

### G. Дверь H1, доски, бочки

- #932 `—`, BSP 115, (−546,1200,316). `Player` → `0x110;DoorKickCtrl;1;`. Повтор.
- #942 `—`, BSP 121, (−875,1180,306). `trigger_destroy` HP 10 → `MODE 1` → `Plank3EP`. Без имени: не удаляется, зовёт снова при каждом уроне после нуля (класс).
- #943 `—`, BSP 122, (−875,1178,290) → то же → `Plank2EP`. Повторный огонь.
- #944 `—`, BSP 123, (−875,1183,274) → то же → `Plank1EP`. Повторный огонь.
- #945 `—`, BSP 124, (−368,1344,314). `Player` → `0x110;ArcSpawner;1;`. Повтор.
- #946 `BarLTrg`, BSP 125, (−30,1200,306). `Player` → `0x110;BarrelOrcEp;1;`. Повтор. Удаляется по `ON_DIE` толкателя.
- #953 `—`, BSP 132, (269,852,419). `Player` → `0x110;BarrelHidOrcEP;1;`. Повтор.

### H. Ловушка-дверь trappgate

- #968 `—`, BSP 137, (540,898,476). `Use` (без предмета: use_generic) → `0x110;TrapDoorCtrl;1;`. Повтор.
- #969 `TDCloseTrg`, BSP 138, (227,771,398). `Use` → `0x110;TrapDoorCLOSE;1;`. Повтор.
- #971 `—`, BSP 139, (222,732,400). `Player+Character` → `0x110;TrapDoorT1;1;`. Повтор.
- #972 `—`, BSP 140, (66,732,400). `Player+Character` → `0x110;TrapDoorT2;1;`. Повтор.
- #974 `—`, BSP 142, (144,664,427). `Player` → `0x110;TGaterGuards;1;`. Повтор.

### I. Социальные сценки и молния

- #1041 `—`, BSP 175, (−176,2496,272). `Player` → `0x110;m_soc_p1;1;`. Повтор.
- #1061 `—`, BSP 177, (−784,432,504). `Player` + `Once` → `0x110;small_l_s;1;` (удар молнии). Один раз.
- #1063 `—`, BSP 178, (−608,424,504). `Player` + `Once` → `0x110;small_l_s2;1;` (воскрешение жертвы). Один раз.
- #1067 `—`, BSP 179, (−888,552,504). `Player` + `Once` → `0x110;jump_soc01_p;1;`. Один раз.
- #1179 `—`, BSP 255, (−768,1680,528). `Player` → `0x110;m_soc_p2;1;`. Повтор.
- #1183 `—`, BSP 256, (−172,432,498). `Player` → `0x110;LongRushr1EP;1;`. Повтор. Дублируется из #1650 `INSTANT2`.
- #1658 `—`, BSP 468, (−884,804,488). `Player` + `Once` → `0x110;small_l_s;1;`. Дубль #1061, один раз.

### J. Окна R1/R2 (пары «разрушаемый детектор + реле»)

`trigger_destroy` HP 50, `MODE 1`, `TARGET` = собственное имя (данные): импульс уходит всем трём одноимённым (детектор + реле + корпус).

- #1068 `R1G1`, BSP 180, (−652,1668,302) → `R1G1` (#1068/#1071/#1080).
- #1069 `R1G3`, BSP 181, (−637,1668,350) → `R1G3` (#1069/#1072/#1079).
- #1070 `R1G2`, BSP 182, (−624,1668,302) → `R1G2` (#1070/#1073/#1074).
- #1071 `R1G1`, BSP 183, (−652,1671,302). HP 1, `GamePhysics+Destroyable`, `INTERSECTIONFLAGS 0` (чистое реле/мишень) → `INSTANT0 "0x110;R1G1;2;"` + `INSTANT1 "0x31;;0;gls_brk02c"`. Петли нет: повторный `0x110` себе гасится флагом занятости (класс). Гибнет от урона.
- #1072 `R1G3`, BSP 184 → `INSTANT0 звук gls_brk02c` + `INSTANT1 "0x110;R1G3;2;"` (порядок ключей обратный #1071 — данные).
- #1073 `R1G2`, BSP 185 → `INSTANT0 звук gls_brk03c` + `INSTANT1 "0x110;R1G2;2;"`.
- #1084 `R2G1T2`, BSP 196, (−396,1668,434). HP 1, `Destroyable`, IF 0 → `INSTANT0 "0x110;R2G1;1;"` + `INSTANT1 "0x30;R2G1T1;0;"` (ломает стекло, удаляет парный T1).
- #1085 `R2G3T2`, BSP 197 → `R2G3;1` + `0x30;R2G3T1;0`.
- #1086 `R2G2T2`, BSP 198 → `R2G2;1` + `0x30;R2G2T1;0`.
- #1087 `R2G1T1`, BSP 199 → звук + `R2G1;2` + `0x30;R2G1T2;0`.
- #1088 `R2G3T1`, BSP 200. Отличие (данные): HP 50, **без** `TRIGGERFLAGS`/`INTERSECTIONFLAGS` → маска `CHARACTER`, неуязвимый к урону (урон только у `Destroyable`), срабатывает от касания → звук + `R2G3;2` + `0x30;R2G3T2;0`. Вероятная опечатка данных (вывод).
- #1089 `R2G2T1`, BSP 201 → `R2G2;2` + звук + `0x30;R2G2T2;0`.

### K. Шипастые ловушки

- #1116 `—`, BSP 225, (−637,3026,129). Маска класса `CHARACTER` (ключа нет) → `0x110;spiketrap01;1;` (корпус #1101: показать обломки, сиквенс 0). Повтор.
- #1117 `—`, BSP 226, (129,432,449). То же → `spiketrap02`. Повтор.

### L. Телепорт и второй лич

- #1136 `—`, BSP 240, (−389,−1998,−562). `TRIGGER_TELEPORT`, `TARGET Tele_01`, `PARENT tele_spawn` (#1137). Касание → перенос с сохранением смещения/поворота, `0x211` прибывшему. Без `TELEPORT_SILENT` (эффект/схема из класса; звуков `TELEPORT1/2` в данных нет — оригинал беззвучен).
- #1139 `—`, BSP 241, (−389,−1998,−563). Тот же объём, `PARENT tele_spawn` → `0x110;tele_eff;1;`. Повтор.
- #1141 `—`, BSP 242, (−383,−1965,−310). `Player` → `0x110;InHoLichCtrl2;1;`. Повтор.

### M. Вода, Барри, бомбы, галерея

- #1162 `—`, BSP 245, (−745,880,439). `Player`, `DELAY 0.1` → `MESSAGE fallgaller01;1` + `INSTANT0 TaggBlocka;1` + `INSTANT1 TaggerGallCtrl;2` + `DELAYED0 TaggerGallCtrl;2` (через 0.1 с, с тем же активатором). Единственный `MESSAGE_DELAYED` карты. Повтор после перезарядки.
- #1163 `WaterBumper`, BSP 246, (−592,896,440). `Player` + `Once` → `0x110;WaterCover;1;`. Один раз. Удаляется из #1650.
- #1164 `—`, BSP 247, (−593,816,430). `Player` → `0x110;BoxBombCTRL;1;`. Повтор.
- #1165 `KickBarryBacTrg`, BSP 248, (−518,749,484). `Player` → `0x110;BarryBackSave;1;`. Повтор. Отключается из `KickBarryEP`.
- #1166 `—`, BSP 249, (−535,976,418). `Player` → `0x110;NoBoomEP;1;` (обезвредить бомбу). Повтор. Дублируется из #1643.
- #1167 `SwimR1`, BSP 250, (−409,973,462). `Player` → `0x110;OrcSwimr2EP;1;`. Повтор. Удаляется из #1643.
- #1168 `SwimR2`, BSP 251, (−409,753,494). То же → `OrcSwimr2EP;1`. Повтор. Удаляется из #1643.
- #1169 `BarryKickTrg`, BSP 252, (−228,976,415). `Player` → `0x110;KickBarryEP;1;`. Повтор. Отключается из `BarryBackSave`.

### N. Засады трёх ключей, спираль, землетрясение

- #1198 `3k_ev1_t1`, BSP 257, (144,568,491). `Player` + `Impulse+WaitSpawn` → `0x110;3k_ev1_s1;1;`. Спавн из `Got_three_keys`. Бит `Impulse` без `TARGETS` — импульсная часть без адресатов (класс). Повтор после спавна.
- #1228 `—`, BSP 264, (−442,−1242,268). `Player` → `0x110;SpirOrc1EP;1;`. Повтор.
- #1229 `—`, BSP 265, (−296,−1268,292). То же → `SpirOrc1EP;1`. Повтор.
- #1230 `—`, BSP 266, (−382,−1498,178). `Player` → `0x110;SpirrOrcEplorEP;1;`. Повтор.
- #1231 `—`, BSP 267, (−379,−1663,−36). `Player` → `0x100b;3KojeOrc;0;`. Повтор. Цель без `WaitSpawn` — спавн холостой (данные, см. находки).
- #1232 `—`, BSP 268, (−379,−1663,−102). `Player` → `0x100b;SpirLastOrc;0;`. Повтор.
- #1233 `quakekiller`, BSP 269, (−276,−1102,166). `Player` + `Impulse+WaitSpawn` → `0x110;QkillRas;1;` (обвал: корпус #1216 + обломок #1218). Спавн из #1234.
- #1234 `—`, BSP 270, (−300,−1128,268). `Player` → `0x100b;quakekiller;0;`. Повтор.
- #1243 `3k_ev2_t1`, BSP 271, (−46,1200,306). Как #1198 → `3k_ev2_s1;1`.
- #1245, #1246, #1247, #1248 `3k_ev3_t1` (одно имя у четырёх!), BSP 272–275, ORIGIN соответственно (−897,1986,269), (−417,1986,269), (255,1970,269), (−767,1666,557). `Player` + `Impulse+WaitSpawn`, `PARENT InHoDebrie` → `0x110;3k_ev3_s1;1;`. Спавн из `Got_three_keys` — одним сообщением все четыре (совпадения без учёта регистра).

### O. Галерея-обвал

- #1309 `—`, BSP 306, (−798,780,426). `Use` → `INSTANT0 "0x110;CPSPAK2;1;"`. Повтор.

### P. Финальный ролик

- #1518 `—`, BSP 420, (−1744,2592,264). Маска класса `CHARACTER` (ключа нет) → `0x110;fetras_cam;1;`. Повтор. Всегда активен; достижимость до финала — геометрией (не установлено).

### Q. Фоновые звуки/вода/кусты (`TRIGGER_EXT`, `DELAY 2.5`, маска класса `CHARACTER`, без `MESSAGE`, только `MESSAGE_INSTANT*`)

- #1640 `—`, BSP 455, (−92,1562,232) → `0x31;;0;ft_bush01a` (звук себе). Перезарядка 2.5 с.
- #1641 `—`, BSP 456, (0,1730,276) → `ft_bush01a`.
- #1642 `—`, BSP 457, (−312,832,408) → `ft_water01a`.
- #1643 `—`, BSP 458, (−312,832,244) → `ft_uwater01a` + `0x30;SwimR1;0` + `0x30;SwimR2;0` + `BarryBackSave;1` + `NoBoomEP;1` (подводная развилка).
- #1644 `—`, BSP 459, (−464,832,408) → `ft_water01a`.
- #1645 `—`, BSP 460, (−464,832,244) → `ft_uwater01a`.
- #1647 `—`, BSP 461, (−830,−730,254) → `ft_bush01a`.
- #1648 `—`, BSP 462, (−252,−848,326) → `ft_bush01a`.
- #1649 `—`, BSP 463, (304,−848,286) → `ft_bush01a`.
- #1650 `—`, BSP 464, (−368,668,182) → `ft_uwater01a` + `small_l_s2;1` + `LongRushr1EP;1` + `0x30;WaterBumper;0`.

### R. Прыжок из воды, смерть ИИ, чекпоинт

- #1660 `—`, BSP 470, (−304,832,436). `TRIGGER_WATERJUMP`: наследник `trigger_ext`, только Use-цепочка (класс). Скорость (10,0,20) в курсе активатора + режим движения (гипотеза кода: прыжок из воды).
- #1673 `—`, BSP 474, (−312,832,280). `TRIGGER_AIDIE`: не-игрокам скорость `VELOCITY 0,0,-2` ×0.05 каждый тик; дольше `ACTIVATIONDELAY` 40 (класс) — 10000 урона `Suffocate`/тик. Ловушка для ИИ.
- #1684 `—`, BSP 476, (−642,3060,234). `Player`, `DELAY 10`, `SERVERFLAGS` без `S2` → `INSTANT0 "0x110;CP1count;1;"`. На высокой сложности объекта нет. См. находку о клине `CP1count`.
- #1688 `CP_trg1`, BSP 478, (−640,2912,140). `TRIGGER_CHECKPOINT`, `COST 10`, без `S2`: вход с золотом ≥10 → активация (`MSG_ACTIVATE0/3/4`), иначе `MSG_NOGOLD0`; смерть → `MSG_SPAWN*` (возрождение, `REACTIVEDELAY` 60 (класс)). Записи: `ACTIVATE0 0x35;l_m2;0;World\Stuff\Statue`, `ACTIVATE3 0x31;ch_iglow;0;ev_event01`, `ACTIVATE4 0x110;ch_iglow;1`, `NOGOLD0 0x110;c_nogolds;1`, `SPAWN0 0x31;CP_trg1;0;ev_event04`, `SPAWN1 0x110;ch_cam;1`, `SPAWN2 0x35;l_m2;0;`, `SPAWN5 0x110;partspawn_s;1`, `SPAWN6 0x12a;$game;0` (затемнение 0 мс — данные).

## Связанные объекты

### Ключевые пути `engine_path` (таймлайны)

- `GateCam` #1661 (путь 369): t=0 `vbrygga;1` + `last_p1;2` + `last_p2;2`; t=1 `0x1008;$player;0`; t=2 `gate;2` + `RopePhysics;1`; t=3.3 `VFX1;1` + `VFX2;1`; t=5 `0x1009;$player;0`. Пара `0x1008/0x1009` — ветки управления игроком ([character.md](../../analysis/gameplay/character.md)); точный смысл пары здесь не установлен, по контексту — блок на время ролика (вывод).
- `vbrygga` #1662: t=0 звук + `lingrupp1/2;1`, `linhallare;1`, `vev;1`; t=7 всё `;0`. Мост (`engine_rotate` #217–#218, #330–#337, #954–#957).
- `vb_upp` #301 / `vb_ner` #305 (`objanim`): пинг-понг `gate`/`g_string` (`gate −1/1/2`, `g_string −1/1`, `gateclonk`). Мёртв: `wait impulse 1` без отправителя (данные).
- `DoorCtrl` #1619: магия Зала, `KeyReminder`, `0x30;Trg1`, `DarkKey_1;1` (t=1.5), `0x100B;Trg2` (t=4), `DarkKey_2;1` (t=5.6), `0x100B;Trg3` (t=8), реплика 116 `ls12_01` (t=9.1), `DarkKey_3;1` (t=9.6), `keys_fbigd;1` (t=12).
- `keys_fbigd` #765: t=4 `open_fbigd;1`; t=13 `0x100C;Zale;117`; t=14 `Zale_entercastl;1`.
- `open_fbigd` #754: t=0 `krot01/02/03;1` + `0x110;;1` себе; t=4 `0x30;flare_krot*` (адресатов нет), `powerfeeld;2`, `fbigd;1`, `Dk_ef04;1` (нет); t=8 `krot*;2`, `DarkKey_11/21/31;2`, `powerfeeld;3`, `0x30;DarkKey_1/2/3`.
- `close_fbigd` #797: t=0 `fbigd;2`, `powerfeeld;4`, `krot*;3`, `0x111;Zale;6;stand_attack:21`; t=1 `0x111;Zale;0`.
- `fbigd` #753 (путь 60, `BlockNav`): t=3 `0x110;up_fbigd;1`.
- `ZaleEP1/2/3/4` (#1578/#1568/#1587/#1586, `AutoReset`): `0x111;Zale;0/36/1` (сброс, приказ 36 атаковать, следование). `ZaleEP5` #1588 + t=0.15 `0x100B;ZaleEP6Trg;0`.
- `ZaleEP6` #835 (путь 52): t=0 `Destroy_ZaleEP;1`; t=0.05/4.8/22 `0x111;Zale;1`; t=4.9 `0x100B;keytalkTrg`; t=4.9 `0x1;;2` себе (пауза!); t=5 `0x100C;Zale;110;ls12_03` + `0x30;keytalkTrg`; t=8.5 `0x100C;Zale;112`. Пауза `0x1` ждёт импульс 2 — его даёт #837 (вывод; зависит от пути 52).
- `Destroy_ZaleEP` #838: t=0 `0x30` всем `ZaleEP1–5Trg`, `ZaleEP1–5`, `ZaleEP8` (кроме `ZaleEP6Trg` и себя).
- `ZaleEP8` #1611: t=0.05 `0x111;Zale;1`; t=8 `ZaleEP6;1` (перезапуск сиквенса 0 — вывод).
- `zale_end` #841 (путь 55): реплики 101–109, `endskull;2`, `skull_d1/d2;1`, магия, `0x31;Zale;0;zal_atksml01`, тряска `0x1011;$player;0;10, 6, 6` (сила 10, 6 с, скорость 6 — не урон!), `rotators;1`, `SkullFXCtrl;1`, `staff_down;2` (нет адресата), `open2_fbigd;1`, `0x100B;ImOutaHere`, `0x111;Zale;5;0`.
- `Got_three_keys` #1191 (`AutoStart`? нет — обычный; запускается импульсом): `0x1;;1` ×3 (паузы), `0x100B` трём `3k_ev*_t1`, `0x100C;narr/narr2/narr3;2` (t=3.5, банк `LM12`). Рестарт при каждом ключе (данные).
- `fetras_cam` #1520 (путь 324): t=0 `0x1008;$player;1`; t=11.9 `strike;1` + `strikesky;1` (нет); t=12 `fetras_cam2;1`. `fetras_cam2` #1519: `fetras_s`, `fool_p`, `ras_smoke`, тряски, t=8 `0x128;$game;1` (победа), t=13.75 `0x1009;$player;1`.
- Взрыв: `InHoSpawner` #847 → `InHoFuseOrcE1` #881 (спавн+присед 22) / `E2` #882 → `InhouseFuse` #883 (t=4 `InHoExploCtrl;1`) → #845: `InHoDebrie2;1`, `H1D1;1`, `0x30` дверным триггерам, `InHoExploEM;1`, `InHoMissPlank;1`, `InHoOrcArcEP;1`, `LeftOvers1/2;1`, `SoffFys;1`. `InHoFuseOrcRel` #1666 (релиз). `InHoLichCtrl` #866 → `FX3/FX4` + спавн летуна; `Ctrl2` #1143 → `FX7/FX8` + `InHoLichFlyer2`.
- Ловушки: `TrapDoorCtrl` #960 (t=0.05 пуск `sparr/lingrupp3/vev2Snd/trappgateSndUp`(нет)/`trappgate/vev2`; t=7 стоп + `TrapDoorCLOSE;3`); `TrapDoorCLOSE` #970 (`AutoStart`: паузы `0x1`, t=0.1 `TrapDoorCtrl;5`, `trappgate;2`, `CPSPAK;1`); `trappgate` #973 (t=8.4 тряска `0x1011;$player;0;5, 2, 4`). `Plank*EP` #921–923 → `0x30;Plank*Trg` + `Plank*;1`. `TGaterGuards` #975 → `TGateRusher1P/2P`. `TaggerGallCtrl` #1310 → `fallgaller01;2` + `TaggBlocka;2`. `CPSPAK2` #1306 → t=0.4 `TaggerGallCtrl;1`.
- Прочее: `LongRushr1EP`→`2EP`; `OrcSwimr2EP` (спавн, приказ 8 «везти», релиз); `KickBarryEP`/`BarryBackSave` (взаимоисключение); `BoxBombCTRL`/`NoBoomEP`; `m_soc_p1/p2`, `jump_soc01_p`; `small_l_s` (t=0.9 `0x100D` снять неуязвимость, t=1 `small_lighting;1` + `0x111 7;200` урон себе 200 + кровь + тряска) / `small_l_s2` (спавн, `0x100D;1` вернуть); `SpirOrc1EP/2EP` (взаимные `0x30`); `QkillRas` (#1216 корпус + #1218 обломок); `tele_spawn` (#1137: `0x1012;TELFX1/2;1`) / `tele_eff` (#1140: `last_s1;1`, `TELFX3` вкл/выкл); `SkullFXCtrl` (#1627: тряски + `R1_1..R3_4`); `LichDown` (#1624: `0x111;master_lich;1/0`); `CP1count` (#1685, см. находки); `ch_cam` (#1682: `0x1008`, `0x1018` 0→255, `0x1009`, `CP_trg1;1`).

### NPC: классы и события (все 47 именованы; без `WaitSpawn` активны сразу: `Zale`, `fool`, `3KojeOrc`)

- `Zale` #1580 `AI_SPECIAL_ZALE` (Survive): `ON_DIE → 0x110;LooseGame;1` (поражение). Приоритет ИИ всегда 255 (класс).
- `master_lich` #817 `AI_LICH_L3` (`WaitSpawn`): `ON_DIE0 → 0x110;zale_end;1`. Спавн: `master_lich_s` #820 (`0x100B`).
- `InHoFuseOrc` #880 `AI_BOMBARDIER_L2` (Hold, `WaitSpawn`): `ON_DIE → 0x30;InHoExpTrg;0`, `ON_INJURED0 → 0x110;InHoFuseOrcRel;1`.
- `BarrelPusher` #962 (Hold, `WaitSpawn`): `ON_DIE → 0x30;BarLTrg;0`.
- `InHoLichFlyer2` #1142 `AI_LICH_L3` (Survive, `WaitSpawn`): `ON_DIE → 0x110;tele_spawn;1`.
- `fool` #1521 `AI_BERSERKER_NOWEAP_LEVEL0` (активен): `ON_DIE → 0x110;funstuff;1`.
- `3KojeOrc` #1212 (Hold, активен): `ON_ENEMY_SPOTTED → 0x110;3KojeSkrik;1`.
- `3k_ev1_e1/e2` #1193/#1195 (`WaitSpawn`): `ON_INJURED → 0x111;self;0` (сброс блока при ранении).
- `efterk1_e1` #1237 / `efterk1_e2` #1238 (`AI_BOMBARDIER_L3`, Engage) / `3k_ev3_e1` #1250 (сорб) / `last_e2` #1256 (Engage) / `last_e3` #1259: `ON_INJURED (+SPOTTED) → 0x111;self;0`.
- `3k_ev2_e1` #1240 (сорб, Hold): `ON_INJURED → 0x111;self;72;$activator` (Engage в обидчика), `ON_SPOTTED → 0x110;3k_ev2_e1_s;1` (атака + разбить `R2G2` + звук).
- `3k_ev2_e2` #1241 (Survive): события целят в `efterk1_e1` (чужое имя — данные, вероятный copy-paste).
- Остальные спавн-NPC (`WaitSpawn` сверен выборочно: #868 лич-патруль `Patrol` HP 150, #879 `Patrol` по `CastPatrolr03EP`, скорость 3.7, друзья 01/02): `BarrelHidOrc`, `CastPatrolr01/02/03`, `DKickRoof`, `DorcKicker`, `InHoOrcArc`, `SpirLastOrc`, `SpirOrc1`, `SpirrOrcEplorer`, `3k_ev3_e2`, `last_e1`, `BoxBombOrc`, `LongRushr1/2`, `TGateRusher1/2`, `WaterLich`, `StartSoc`, `StartBower01/02`, `StartUpOrc`, `StartBomber`, `LichStone01`, `OrcSwimr2`, `KickBarry`, `lighting_victim`, `jump_soc01`, `m_soc_e1/e2`. Входящие `0x111` — из путей (следование 1/8, сброс 0, пауза 2, анимации 5/6, поведения 64/69).

### Предметы-ключи, эмиттеры, порталы, зоны

- `PICKUP` #1544 `pickup_darkkey_middle` (−476,1796,396) → `MSG_ONPICKUP 0x110;1stPick;1`; #1545 `pickup_darkkey_bottom` (−384,900,472) → `2nd`; #1548 `pickup_darkkey_top` (−408,−1304,444) → `3rd`. `1stPick` #1132: звук + `Got_three_keys;1` + `efterk1_p1/p2;1` + `0x30;keytalkTrg`. `2nd` #1546: `Got_three_keys;1` + `WaterLichCTRL;1` + `0x30;keytalkTrg;2`. `3rd` #1547: `E_DarkKey_Top;1` + `Got_three_keys;1` + `0x30;keytalkTrg;3`. Остальные 29 `item` — вне триггерных цепочек.
- Эмиттеры (получатели `0x110`/`0x30`): `InHoExploEM` #884 (`explosion_bomb_normal`, vel 5) ← `InHoExploCtrl`; `BoxBombEM` #1161 ← `BoxBombCTRL`/`NoBoomEP`(`0x30`); `BombEmmy` #1591 ← `StartBombEP`, `0x30` из `StartbackwayEP`; `trap_blood2` #1135 ← `spiketrap02` (пуск t=0.3, стоп t=0.4); `lighting_blood` #1100/#1114/#1115 ← `small_l_s`; `fetras_expo01` #1514–1517 ← `fetras_s`; `funstuff` #1523 ← смерть `fool`.
- Портал `up_fbigd` #756 (`USERPORTAL 1`, `PORTALSTATE 0`) ← `0x110;up_fbigd;1` из `fbigd` t=3. Штатный путь управления — `0x200/0x201` ([world.md](../../analysis/gameplay/world.md)); реакция `func_userportal` на `0x110` не установлена.
- `fleezone` #373 (BSP 21, −384,−2208,−160): 6 с внутри → провал «побег» (класс). `info_intermission` #1176 (`PARENT cam_s`, −438,−1916,1015). `rpg` `narr/narr2/narr3` #1668–1670 (`DIALOGUE LM12`) ← реплика 2 из `Got_three_keys`. Двери-корпуса: `H1D1` #1651 (путь 368, `Pushing`), `H1D2` #887, `fbigd` #753, `trappgate` #973, `gate` #26, `g_string` #302, `Plank1/3` (#888/#918 корпуса; `Plank2` #917 — `dynamic`), `RB1` #724 + обломки #729/#732, `Glasstoppa` #1304 (удаляется при бое стекла), `WaterCover` #1152, `KickbarryBarrl` #1153, `fallgaller01` #739 + 11 движков #740–751, `spiketrap01/02` + `_p`, `QkillRas` #1216, `InHoDebrie2` #851 + обломки, `LeftOvers1/2`, `SoffFys` #1562 (путь 340, `Pushing`), `R1G1/R1G2` (#1080/#1074 корпуса; `R1G3` #1079 и `R2G3` #1095 — `dynamic`), `R2G1/R2G2` (#1096/#1090), `fetras` #1402.

## Цепочки

1. **Мост и ворота.** Use #223 → `GateCam` (камера 369): `vbrygga` разводит мост, `last_p1/p2;2` выпускают засаду, `gate;2` открывает ворота, `RopePhysics`, `VFX1/2`. Параллельно `vb_upp/vb_ner` мертвы (нет `vb_upp;1`).
2. **Ключи → дверь.** Подбор любого ключа → фанфары `Got_three_keys` (спавн `3k_ev*_t1`, реплика narr 2) — уже на первом ключе; `2nd` будит `WaterLichCTRL`, `3rd` взрывает `E_DarkKey_Top`. Use middle в `Trg1` → `DoorCtrl` → (t=4) `Trg2` → use bottom → (t=8) `Trg3` → use top → (t=12) `keys_fbigd` → (t=4) `open_fbigd`: `krot*`, `powerfeeld`, `fbigd;1` (дверь едет, t=3 шлёт `up_fbigd;1`), `DarkKey_*11/21/31;2`, удаление `DarkKey_1/2/3` → (t=13/14) реплика 117 + `Zale_entercastl` → спавн `t_close_fbigd`.
3. **Эскорт Зала.** `start_zale` (автостарт, idle) → #832 → `start_zale2` (жест, реплика 117, `ZaleEP1`) → триггеры EP1–EP5 ведут Зала следованиями → `ZaleEP5` спавнит `ZaleEP6Trg` → #836 → `ZaleEP6`: убивает остальные EP, пауза `0x1;;2`, ждёт #837 (`ZaleEP6;2`) → реплики 110/112. Обход (#1597/#1601): `StartbackwayEP` (убить `BombEmmy`, поднять орков) + `ZaleEP8` (вести Зала, t=8 перезапуск `ZaleEP6;1`) + удалить #836.
4. **Лич и финал замка.** #790: спавн `master_lich`, `LichDown` (поднять), удалить `Zale_entercastl`. Смерть лича → `zale_end` (28 с: черепа, реплики 101–109, тряска, `rotators`, `SkullFXCtrl`, `open2_fbigd`, спавн `ImOutaHere`) → #1617 → `fetras_cam`. Запасной вход — #819→`secretpanel`→`zale_end` (но #819 ждёт `0x100B` без отправителя). Смерть Зала в любой момент → `LooseGame` → поражение.
5. **Взрыв дома.** #848/#874/#876 → `InHoSpawner` → `E1` (спавн подрывника, присед) → #846 → `E2` → `InhouseFuse` (бикфордов 4 с) → `InHoExploCtrl`: взрыв, обломки, `H1D1;1`, удаление дверных триггеров. Ранение подрывника → `InHoFuseOrcRel` (релиз). #865/#1657 → `InHoLichCtrl` (летун `InHoLichFlyer`), #863 → предупреждение.
6. **Засады.** `Got_three_keys` спавнит `3k_ev1_t1`/`3k_ev2_t1`/4×`3k_ev3_t1` → пути `3k_ev*_s1/p*` (спавн, следование, релиз). Спираль: #1228/#1229 → `SpirOrc1EP` (гасит `SpirOrc2EP`); #1230 → разведчик; #1231/#1232 спавн последних; #1234 → #1233 (`quakekiller`) → обвал `QkillRas`.
7. **Вода и ловушки.** #1162: обвал галереи + блок + `TaggerGallCtrl` (мгновенно и с задержкой 0.1). Вилки «прошёл/обошёл»: `KickBarryEP`↔`BarryBackSave`, `BoxBombCTRL`↔`NoBoomEP`; подводные #1643/#1650 чистят `SwimR1/2`, `WaterBumper`, дублируют развилки. Шипы #1116/#1117, люк #968–#972, доски #942–#944 (повторный огонь), `TGaterGuards` #974.
8. **Телепорт.** #1141 → `InHoLichCtrl2` → летун 2; его смерть → `tele_spawn` (вспышки `TELFX1/2`); #1136 переносит в `Tele_01`, #1139 → `tele_eff` (`last_s1`, `TELFX3`).

## Находки и расхождения с ремейком

Легенда: **[Д]** данные, **[К]** проверено по функции, **[В]** вывод, **[?]** не установлено.

- **[Д/В] Вероятный клин `CP1count` (#1685).** Сиквенс ставит себе паузу `0.05;0x1;;2`, снять её может только импульс 2. Единственный отправитель `CP1count;2` — #1680 в t=1 с после старта мира, т.е. заведомо раньше касания #1684. Итог: `CP1ActCam`, скорее всего, никогда не играет. Сам чекпоинт #1688 работает независимо. Нужна runtime-проверка.
- **[Д] Мёртвая пара `vb_upp`/`vb_ner` (#301/#305).** `ACTION0 wait impulse 1` без отправителя в удержании; ворота едут через `GateCam`. Безвредно.
- **[Д] `SafetyBackup` (#1561) и `LastTrg` (#819) ждут `0x100B` без отправителя.** Первое — запасной ключ двери (недоступен), второе — запасной вход в `zale_end`.
- **[Д] Адресаты без объектов в удержании:** `trappgateSndUp`, `staff_down`, `strikesky`, `flare_krot01–03`, `Dk_ef01–04`, `5`. Первые три и `5` — холостые отправления. `flare_krot*`, `Dk_ef*`, `strikesky` по именам похожи на исключённый свет — вне границ разбора, сломанными не объявляю.
- **[Д] Висячий `PARENT InHoDebrie`** у 16 объектов (#846, #848–#850, #863, #874–#877, #878, #880–#882, #1245–#1248; в рассмотренной выгрузке есть только `InHoDebrie2`; префабы исключены). Если родитель действительно отсутствует при создании мира, объект сохраняет мировые координаты **[К]** `10033930`. Влияние на последующее движение и прохождение сцены здесь не проверялось.
- **[Д/В] #1088 выбивается из группы R2** (HP 50 без `Destroyable`, маска касания вместо мишени). Вероятная опечатка данных.
- **[Д/В] `3k_ev2_e2` (#1241) отвечает за `efterk1_e1`.** Похоже на copy-paste событий.
- **[Д] #1231 шлёт `0x100B` активному `3KojeOrc`** (без `WaitSpawn`) — холостое. **[Д] `Got_three_keys` срабатывает уже на первом ключе** — счётчика «3 из 3» нет; порядок обеспечивают `Trg1–3`.
- **[Д/?] `ZaleEP6`: спавн `keytalkTrg` в t=4.9 и удаление в t=5.0.** Осмысленно только через паузу `0x1;;2` (путь ждёт импульс 2 от #837). Подтвердить можно лишь данными пути 52.
- **[Д/В] #1600 шлёт `0x111` самому пути `CastPatrolr02P2`** (P0=65 Patrol). Путь приказ ИИ не исполняет — вероятно, перепутан адресат (должен быть `CastPatrolr02`).
- **[Д/?] `0x110;up_fbigd;1`** вместо штатных `0x200/0x201`. Реакция портала на импульс не установлена; в любом случае портал влияет только на отсечение при отрисовке.
- **[Д] Опечатка `epect` в #717** — flavour оригинала, сохранить.
- **Ремейк (существенное для карты).** Все три `Trg` требуют и расходуют ключ по явному флагу `Use`, как в оригинале ([TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs)); `USE_RPGOBJECT` сам этот флаг не включает (решение 5.9.6). `DELAY −1`, `Once`, `WaitSpawn`, `0x100B`, опрос/уведомления, `trigger_destroy`/`damage`/`teleport`/`checkpoint` покрыты ([Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs)); делений на ноль (`HITSPERSECOND` 0/>20, пустой `Random`) на карте нет. Порталы ремейк переключает из путей с ключом `USERPORTAL` ([Attach.cs](../../src/Reclave.Game.Server/Attach.cs)); у `fbigd` такого ключа нет — паритет ветки `0x110 → up_fbigd` не заявляю. Статический разбор parity не доказывает.

## Проверочные сценарии (предложены, не выполнены)

1. **Мост.** Состояние: старт миссии. Действие: Use в объёме #223. Ожидается: ролик `GateCam`, развод моста (`vbrygga`), открытие `gate`, засада `last_e1–e3`. Результат: проход открыт.
2. **Ключи.** Состояние: три `PICKUP` на местах. Действие: подобрать все, затем Use middle/bottom/top в `Trg1/2/3`. Ожидается: `DoorCtrl` по стадиям (t=4/8/12), `open_fbigd`, `fbigd;1`, реплика 117. Результат: дверь в финал открыта; без нужного ключа Use даёт только подсказку.
3. **Лич.** Состояние: дверь открыта. Действие: войти в #790, убить `master_lich`. Ожидается: `LichDown`, затем `zale_end` (черепа, реплики, тряска), `open2_fbigd`, спавн `ImOutaHere`. Результат: доступен проход к `fetras_cam`.
4. **Финал.** Состояние: `zale_end` завершён. Действие: войти в #1617. Ожидается: `fetras_cam` → `fetras_cam2` → t=8 победа `0x128;1`. Результат: табло, награда `l_m13` + 600 золота.
5. **Поражение.** Состояние: середина эскорта. Действие: дать убить Зала. Ожидается: `ON_DIE → LooseGame → 0x128;0`. Результат: провал миссии.
- **Чекпоинт.** Состояние: ≥10 золота, низкая сложность. Действие: войти в #1688, затем погибнуть. Ожидается: списание 10, возрождение (`MSG_SPAWN*`, `ch_cam`). На высокой сложности объектов зоны нет — возрождения нет.
7. **Взрыв и ловушки.** Состояние: подход к дому/воде. Действие: пройти #848 → #846; отдельно #1164 vs #1166, доски #942–#944 стрельбой. Ожидается: спавн и подрыв `InHoFuseOrc`, `H1D1`, обломки; вилка бомбы; доски ломаются повторно. Результат: проходы и засады по цепочкам 5/7.

## Источники

Первичные: [Kam-Zara.json](../../analysis/work/muse-levels/worlds/Kam-Zara.json) (OBJECTATTRIBS #0–#1692, Branch `Sbz1/Worlds/Kam-Zara.XW`), компакт [Kam-Zara-scenario.txt](../../analysis/work/muse-levels/worlds/Kam-Zara-scenario.txt), [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) (`*l_m12`). Семантика: [objects.md](../../analysis/gameplay/objects.md) (триггеры GC:`1006C3E0`–`1006EBF0`, сообщения), [world.md](../../analysis/gameplay/world.md) (пути `1001CA10`, корпуса `100222C0`, порталы), [game.md](../../analysis/gameplay/game.md) (кампания `10045465`, чекпоинты), [ai.md](../../analysis/gameplay/ai.md) и [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (приказы `0x111`), [character.md](../../analysis/gameplay/character.md) (камера, тряска `0x1011`, коды `0x1008–0x1018`), [level-objects.md](../../analysis/formats/level-objects.md) (`SERVERFLAGS`, `PARENT`), [physics.md](../../analysis/engine/physics.md) (флаги персонажа `101562C0`). Ремейк: [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs).
