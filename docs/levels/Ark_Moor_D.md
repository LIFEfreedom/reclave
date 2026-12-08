# Ark_Moor_D

Источник: `Sbz1/Worlds/Ark_Moor_D.XW` (NAME «Ark Moor», автор Mikael Wahlberg,
`RESOURCES Ark_Moor_D.xrs`, `SUBMAPS Ark_Moor_lands.xmp`). Выгрузка:
[Ark_Moor_D.json](../../analysis/work/muse-levels/worlds/Ark_Moor_D.json) (индексы ниже —
нулевой ORIGINAL OBJECTATTRIBS), компактный вид — `Ark_Moor_D-scenario.txt`.
Всего 689 объектов, удержано 571; исключены свет (116) и префабы (2),
флоры/шаблонов флоры в выгрузке нет.

Роль карты — **миссия тёмной кампании** (подтверждено): запись `*d_m3` в
[Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) (`*location ArkMoor`,
`*type mission`, `*map Ark_Moor_D`, награда `challenge:d_m4, character:sorceress,
gold:200`, ролик победы `d_cs4,d_sb2`). Это согласуется с NPC-волшебницей
Socress2 на карте: миссия открывает sorceress. `PLAYERS SP`.
`SERVERFLAGS` есть только у монеты #510 и пути #674 (оба `S0+..+S7`, т.е. без
фильтра); зависимости от сложности/режима нет. Чекпоинтов, `trigger_changeworld`
и явного выхода с карты нет; победа — убийство boss `head` → `GameWin` →
`0x128;$game;1`; провал побегом — `fleezone` #679 (см. цепочки).

Старт игрока: `INFO_PLAYER_START` #415 `(0,796,516)` — одна точка. Зритель при
появении — `INFO_INTERMISSION` #285 (родитель `inter` #284). Цели миссии
текстом в мире не заданы (брифинг — вне `.xw`); фактическая цель — дойти до
арены головы предка и убить её.

## Перепись

По `Classes` из выгрузки (571): `engine_path` 183, `model` 104, `trigger_ext` 58,
`character` 51, `static` 30, `item` 24, `trigger_destroy` 19, `func_userportal` 14,
`dynamic` 10, `wallmark` 10, `trigger` 9, `ext_model` 9, `emitter` 8,
`info_teleport_destination` 7, `sound` 7, `trigger_teleport` 6, `hook_to_target` 5,
`trigger_damage` 3, `mergedsolid` 3, `engine_rotate` 2, `func_door` 2,
по одному: `worldspawn`, `objanim`, `info_intermission`, `info_player_start`,
`worldsky`, `rpg`, `fleezone`. Явных `trigger*` — **95** (все разобраны ниже):
9 `trigger`, 6 `trigger_teleport`, 3 `trigger_damage`, 19 `trigger_destroy`,
58 `trigger_ext`. `trigger_message`, реле (`messagepipe`/`messagebranch`/`system`),
`teleportcontroller` на карте отсутствуют — честно фиксирую, их нет.
Свет/флора/префабы исключены из разбора; ссылки сценариев на них не встретились.
Шаблоны триггеров не используются: у всех `TemplateChain=["TRIGGER_*"]`, т.е.
прямые классы движка. NPC — шаблоны `Ai_AncestorWarrior` (`*dialogue Dlg_Ancestor`),
`ai_Sorceress`, `ai_bombardier`, `AI_SPECIAL_ANCESTORHEAD` из `Tpl_AICharacters.xrg`.

Коды сообщений (по [objects.md](../../analysis/gameplay/objects.md), `world.md`, `ai.md`,
`ai-behaviours.md`, `character.md`, `game.md`): `0x110` импульс (путям: 0 стоп,
≥1 играть последовательность p−1); `0x111` команда ИИ (0 отпустить+активировать,
1/3/16 следование, 5 анимация, 7 урон себе, 11 враг, 14 толчок, 22 защёлка
приседа, 23–32/36 приказы, 55 здоровье, 64–95 поведение, 64=Survive);
`0x100B` появление, `0x100C` реплика, `0x100D` неуязвимость=P0, `0x100E` отдать под
ИИ, `0x1011` тряска камеры, `0x1012` маска частей модели, `0x1008/0x1009`
режим ролика вкл/выкл, `0x30` удалить, `0x31` звук (пустая цель — у владельца
записи), `0x33` слот звука, `0x1` пауза пути до импульса N, `0x128` конец
испытания. Формат записей `КОД;ЦЕЛЬ;P0;СТРОКА`; цели без `$` — все объекты с
именем (связь ниже — без учёта регистра).

## Каталог триггеров

Умолчания класса (не выдумываю, помечаю): `trigger`: ACTIVE 0 (только уведомления,
без опроса), TRIGGEROBJECTS CHARACTER; `trigger_ext`: INTERSECTIONFLAGS CHARACTER,
TRIGGERFLAGS 0, DELAY 0 (каждое касание), HITPOINTS 5 (только Destroyable);
`trigger_destroy`: HITPOINTS 100, MINDAMAGE 0; `trigger_damage`: DAMAGE 20.
Ни у одного триггера нет ACTIVE/PHYSMODEL/INTERSECTOBJECTS/Random/WAIT — полей нет
в данных. ORIGIN сокращаю до целых.

### trigger — касание → 0x110 MODE на TARGET (9)

- #7: → `BlomDoor` MODE 2. BSP 2, `(-192,1128,-600)`. Безымянный.
- #8: → `d_eu` MODE 2. BSP 3, `(248,1128,-600)`. Безымянный.
- #225: → `ut_d` MODE 2. BSP 41, `(0,560,320)`. Безымянный.
- #234: → `trappd` MODE 2. BSP 46, `(-376,720,-464)`. Безымянный.
- #246: → `stairs` MODE 1. BSP 50, `(-347,423,-74)`. Безымянный.
- #266: → `d_alt` MODE 2. BSP 52, `(232,628,-188)`. Безымянный.
- #267: → `d_alt` MODE 1. BSP 53, `(184,628,-188)`. Безымянный.
- #383: → `mainr` MODE 1. BSP 109, `(-232,796,-464)`. Безымянный.
- #384: → `mainr` MODE 2. BSP 110, `(-168,796,-464)`. Безымянный.

### trigger_teleport — касание → перенос к цели (6)

- #41 → `t2a` (#40). BSP 9, `(380,332,-882)`. Безымянный.
- #43 → `t4a` (#193). BSP 10, `(-372,332,-882)`. Безымянный.
- #192 → `t1` (#55). BSP 35, `(380,332,-612)`. Безымянный.
- #194 → `t3` (#42). BSP 36, `(-372,332,-612)`. Безымянный.
- #319 → `2ndFloor` (#321), PARENT `TellyFX` (#320). BSP 74,
  `(402,1024,-3008)`. Безымянный.
- #414 → `1stFloorTarg` (#513). BSP 125, `(16,418,-169)`. Безымянный.
  Та же точка, что у #567 (звук+`tele_con`).

### trigger_damage — урон касающимся (3)

- #2: DAMAGE 1000, HITSPERSECOND 1 (≈1000 ед./с). BSP 1, `(0,464,-1552)`.
- #222: DAMAGE 1000, HITSPERSECOND −1 (особый режим: огромный урон на каждое
  уведомление). BSP 38, `(0,864,268)`.
- #687: DAMAGE 1000, HITSPERSECOND нет (умолчание класса). BSP 230,
  `(64,736,-3232)`. Все безымянные.

### trigger_destroy — урон → 0x110 MODE на TARGET и на своё имя (19)

- #300: HP 10, MODE 1 → `HiddnCoins` (#287). BSP 63, `(74,789,-1007)`.
  Безымянный (не удалится, будет звать снова). Сейф с монетами.
- #642 `C9`: HP 5, MODE 2 → `P1D3` (#674). BSP 194.
- #643 `C8`: HP 5, MODE 2 → `P2D3` (#673). BSP 195.
- #644 `C7`: HP 5, MODE 2 → `P3D3` (#672). BSP 196.
- #645 `C6`: HP 5, MODE 2 → `P4D3` (#671). BSP 197.
- #646 `C5`: HP нет (=100 по классу!), MODE 1 → `PlankDest02` (#675). BSP 198.
- #647 `C4`: HP 5, MODE 2 → `P1D1` (#670). BSP 199.
- #648 `C3`: HP 5, MODE 2 → `P2D1` (#669). BSP 200.
- #649 `C2`: HP 5, MODE 2 → `P3D1` (#668). BSP 201.
- #650 `C1`: HP 5, MODE 2 → `P4D1` (#667). BSP 202.
- #651 `D4`: HP 5, MODE 1 → `P1D1` (#670). BSP 203.
- #652 `D3`: HP 5, MODE 1 → `P2D1` (#669). BSP 204.
- #653 `D2`: HP 5, MODE 1 → `P3D1` (#668). BSP 205.
- #654 `D1`: HP 5, MODE 1 → `P4D1` (#667). BSP 206.
- #655 `D5`: HP нет (=100!), MODE 1 → `PlankDest01` (#676). BSP 207.
- #656 `D9`: HP 5, MODE 1 → `P1D3` (#674). BSP 208.
- #657 `D8`: HP 5, MODE 1 → `P2D3` (#673). BSP 209.
- #658 `D7`: HP 5, MODE 1 → `P3D3` (#672). BSP 210.
- #659 `D6`: HP 5, MODE 1 → `P4D3` (#671). BSP 211.
  Все C/D около `(12..16,-1174..-1226,-1062..-1126)` — опоры моста-ловушки.
  C-ряд шлёт MODE 2, D-ряд MODE 1 на те же доски.

### trigger_ext — юг/ворота/жертвенник (12)

- #54: IF Player+Character. INST0 `0x110;gate;1`. BSP 15, `(1,238,-996)`.
- #66: IF Player, Once. INST0 `0x110;SpawnOrder;1`. BSP 17, `(-36,-940,-1160)`.
- #83: IF Player, DELAY 1 (перезарядка 1 с). INST0 `0x110;ship;35`.
  BSP 18, `(1,-22,-996)`.
- #87: IF Player, Once. INST0 `0x100c;Socress2;162`, INST1 `0x100b;SocrunTrg;0`.
  BSP 19, `(-136,-1200,-1105)`.
- #88 `SocrunTrg`: IF Player, Once+WaitSpawn (ждёт #87). INST0
  `0x110;SocWalker;1`. BSP 20, `(-66,-1288,-1090)`.
- #227: IF Player. INST0 `0x110;ut_d;1`. BSP 42, `(0,496,320)`.
- #233 `FpsTrg2`: IF Player, WaitSpawn (активация — смертью downstairs1, #480).
  INST0 `0x110;trappd;1`. BSP 45, `(-376,656,-464)`.
- #291: IF Use + USE_RPGOBJECT `pickup_arkmoorkey`. Цепочка USE: подсказка,
  использование ключа → INST0 `0x110;gate2;1`, INST1 `0x100b;offerkille;0`.
  BSP 58, `(-1,664,-995)`. Безымянный.
- #295: IF Player. INST0 `0x110;gate;1`, INST1 `0x110;Soc2DumyEP;1`, INST2
  `0x110;ship;35`. BSP 61, `(1,280,-996)`. Безымянный.
- #296 `cam_kjula_t`: IF Use, Impulse. Только MESSAGE_INSTANT1
  `0x110;cam_kjula;1` (INSTANT0 отсутствует — так в данных). BSP 62,
  `(405,585,-632)`. USE-подсказка без предмета (`use_generic`).
- #477 `MyckePain`: IF Player, DELAY −1 (одно срабатывание, без повторов и без
  удаления). INST0 `0x110;offerkille_s;1`. BSP 145, `(0,608,-988)`.
  Отключается из `cam_kjula` через `0x30`.
- #478 `MyckePain2`: IF Player+Character, TRIGGERFLAGS «0». INST0
  `0x111;$activator;7;8000` (8000 урона касающемуся). BSP 146,
  `(0,450,-1014)`. Отключается из `cam_kjula`.

### trigger_ext — потайные двери, импульсные реле (8)

Все с TRIGGERFLAGS Impulse и TARGETNAME; срабатывают от касания (IF по
умолчанию CHARACTER, кроме указанных) и от входящего `0x110`.

- #289 `HiddenDoor2T`: MESSAGE `0x110;HiddenDoor2P;1`. BSP 56, `(232,728,-968)`.
- #290 `HiddenDoor2T2`: MESSAGE `0x110;HiddenDoor2P2;1`. BSP 57, `(184,728,-968)`.
- #292 `HiddenDoor1T`: MESSAGE `0x110;HiddenDoor1P;1`. BSP 59, `(-184,728,-968)`.
- #293 `HiddenDoor1T2`: MESSAGE `0x110;HiddenDoor1P2;1`. BSP 60, `(-232,728,-968)`.
- #307 `HiddnDoor3Trg`: MESSAGE `0x110;HiddnDoor3Ctrl;1`. BSP 66,
  `(-240,1024,-984)`.
- #309 `HiddnDoor3Trg2`: MESSAGE `0x110;HiddnDoor3Ctrl2;1`. BSP 67,
  `(-192,1024,-984)`.
- #313 `HiddnDoor4Trg`: IF Player. MESSAGE `0x110;HiddnDoor4Ctrl;1` +
  INST0 `0x110;downstairs2s;1`. BSP 70, `(192,1024,-982)`.
- #315 `HiddnDoor4Trg2`: IF Player+Character. MESSAGE `0x110;HiddnDoor4Ctrl2;1`.
  BSP 71, `(240,1024,-982)`.

### trigger_ext — север/галерея/двор (12)

- #348 `TaggalotTrg`: IF Player, Once. INST0 `0x110;Taggalot;1`. BSP 90,
  `(344,891,-618)`. Дубликат имени с #611.
- #392 `FpsTrg1`: IF Player, WaitSpawn (активация — смертью downstairs1).
  INST0 `0x100b;AmsFegisVakt;0` (адресат НЕ найден — см. проблемы), INST1
  `0x100b;firstpol;0`. BSP 113, `(-376,646,-442)`.
- #393 `AmsCatSnipps`: IF Player, Once. Внимание: ключи TARGET `mainr` + MODE 1
  классом trigger_ext ИГНОРИРУЮТСЯ (мертвые ключи). Действуют только INST0
  `0x100b;AmsCatGenny;0`, INST1 `0x100b;AmsCatSnipps;0` (в т.ч. себе — безвредно,
  WaitSpawn нет). BSP 114, `(-232,796,-452)`. Имя делит с NPC #394.
- #396: IF Use. Только INST1 `0x110;HjulController;1` (INST0 нет). BSP 115,
  `(8,1144,-400)`. Безымянный. USE без предмета.
- #400: IF нет (=CHARACTER). INST0 `0x100b;BlomDuckare;0`, INST1
  `0x100b;BlomDuckare2;0`. BSP 117, `(-340,1128,-506)`. Безымянный.
- #405: IF нет (=CHARACTER), Once. INST0 `0x110;Taggalot2;1`. BSP 120,
  `(-396,860,-614)`. Безымянный.
- #406 `GallerDoorTrg2`: TRIGGERFLAGS «0», IF нет (=CHARACTER). INST0
  `0x110;BlomDoor;1`, INST1 `0x100b;TopCirkleAms;0`, INST2
  `0x100b;TopCirkleAms2;0`, INST3 `0x110;ship;33`. BSP 121, `(-238,1128,-600)`.
- #410: IF Player+Character. INST0 `0x100b;AmsAnother1;0`, INST1 `0x110;d_eu;1`,
  INST2 `0x100b;TopCirkleAms2a;0`. BSP 123, `(192,1128,-600)`. Безымянный.
- #412: IF Player+Character. INST0 `0x100b;AmsBridgeGuar;0`. BSP 124,
  `(348,1120,-504)`. Безымянный.
- #429: IF Player. INST0 `0x100b;AmsWS2;0` (адресат НЕ найден), INST1
  `0x100b;AmsWS2c;0`. BSP 132, `(188,1228,550)`. Безымянный.
- #430: IF Player. INST0 `0x100b;AmsWS1;0`. BSP 133, `(-160,1232,550)`.
- #435: IF Player. INST0 `0x100b;AmsWS2;0` (адресат НЕ найден). BSP 134,
  `(128,360,550)`. Безымянный.
- #436: IF Player. INST0 `0x100b;AmsWS1;0`. BSP 135, `(-128,360,550)`.
  Безымянный.

### trigger_ext — взрыв двери, лагерь, засады (12)

- #416: IF Player. INST0 `0x110;TrappAIEP;1` (адресат НЕ найден), INST1–4 спавн
  `downstairs1/1a/1b/1c`, INST5 `0x110;ship;34`, INST6 `0x30;balon_p2;0`, INST7
  `0x30;balon_p2a;0` (уничтожает пути!). BSP 126, `(-376,524,340)`. Безымянный.
- #418: IF Player, Once, DELAY 0.5. Только MESSAGE_DELAYED0 `0x110;DoorBlowCtrl;1`
  (уйдёт через 0.5 с; INST-ключей нет). BSP 127, `(0,1020,568)`. Безымянный.
- #419 `TopDoorUTTrg`: WaitSpawn, IF нет. INST0 `0x110;TopDoorUT;1`. BSP 128,
  `(0,1084,556)`. Активация из `DoorBlowCtrl` через 10 с.
- #424 `TopDoorINTrg`: WaitSpawn, IF нет. INST0 `0x110;TopDoorIN;1`. BSP 131,
  `(0,1155,556)`. Активация аналогично.
- #448: IF Player. INST0 `0x110;BlowThaCampCtr;1`. BSP 137, `(0,536,344)`.
- #454: IF Player. INST0 `0x110;AmsWG2EP2;1`, INST1 `0x110;AmsWG2EP3;1`.
  BSP 138, `(-132,610,339)`. Безымянный.
- #458: IF нет (=CHARACTER). INST0 `0x30;DoorKnuff;0` (остановить стук),
  INST1 `0x110;ship;1` (кораблю играть последовательность 0!), INST2
  `0x110;roder;1`. BSP 139, `(0,884,576)`. Безымянный.
- #470: IF Player. INST0 `0x110;AmsWBow_s;1`. BSP 143, `(404,492,558)`.
- #471: IF Player. INST0 `0x110;AmsWBow_s;1`. BSP 144, `(-404,492,558)`.
- #499: IF Player, Once, DELAY −1. INST0 `0x110;downstairs2_r;1`. BSP 147,
  `(336,864,-960)`. Безымянный.
- #506: IF Player, DELAY 10 (перезарядка 10 с; отложенных ключей нет).
  INST0 `0x110;stairgupaa;1`. BSP 148, `(-64,720,-976)`. Безымянный.
  Внимание: имя похоже на `stairgupaa`, но это `stairgupaa`? Нет — цель
  `stairgupaa`? Сверено: цель — `stairgupaa` (#505)? В данных `stairgupaa`.
  Да: `0x110;stairgupaa;1` → #505.
- #507: IF Player. INST1 `0x100b;downstairs1da;0`, INST2 `0x100b;downstairs1aa;0`,
  INST3 `0x100b;downstairs1ba;0` (адресат НЕ найден), INST4
  `0x100b;downstairs1ca;0`. INST0 отсутствует. BSP 149, `(276,788,-926)`.

### trigger_ext — корабль, телепорты, финал (14)

- #528 `ship_ev2_t`: IF Player, WaitSpawn (активация кораблём на t=54.9).
  INST0 `0x110;ship_ev2;1`. BSP 152, `(372,460,550)`.
- #529 `ship_ev2_t2`: IF Player, WaitSpawn. INST0 `0x110;ship_ev2;1`. BSP 153,
  `(-124,396,422)`.
- #537 `AlectoSpawner`: IF Player+Character, Once+WaitSpawn (активация кораблём
  на t=140), DELAY 2. INST0 `0x110;head_p2;1`, INST1 `0x110;head_p1;1`.
  BSP 154, `(120,-3412,-1364)`.
- #563: IF нет (=CHARACTER), Once. INST0 `0x110;DA6025;1`. BSP 164,
  `(0,794,518)`. Безымянный.
- #564: IF Player, Once. INST0 `0x30;balon_p1;0`, INST1 `0x30;balon_p1aa;0`
  (уничтожает пути!). BSP 165, `(-384,768,568)`. Безымянный.
- #567: IF нет (=CHARACTER), DELAY 3. INST0 `0x110;tele_con;1`, INST1
  `0x31;;0;forc_ether02` (звук у триггера), INST2 `0x110;tsound5;1`. BSP 166,
  `(16,418,-169)`. Безымянный. Пара к телепорту #414.
- #610: IF нет (=CHARACTER), Once. INST0 `0x110;Taggalot2;1`. BSP 174,
  `(-404,628,-614)`. Безымянный.
- #611 `TaggalotTrg`: IF Player, Once. INST0 `0x110;Taggalot;1`. BSP 175,
  `(408,635,-618)`. Дубликат имени с #348.
- #615 `Uneedakey`: IF Player + USE_RPGOBJECT `pickup_arkmoorkey` БЕЗ флага Use
  (в оригинале и ремейке срабатывает от касания без проверки ключа;
  исходное поведение восстановлено в 5.9.6 по решению пользователя 2026-10-09).
  INST0 `0x100c;narr;2` (реплика рассказчика DM03). BSP 177, `(-1,664,-996)`.
  Удаляется подбором ключа (#294 MSG_ONPICKUP).
- #618: IF нет (=CHARACTER), DELAY 3. INST0 `0x31;;0;forc_ether02`, INST1
  `0x110;tsound1;1`. BSP 178, `(378,332,-882)`. Безымянный (у телепорта #41).
- #621: IF нет, DELAY 3. INST0 `0x31;;0;forc_ether02`, INST1 `0x110;tsound2;1`.
  BSP 179, `(378,332,-611)`. Безымянный (у #192).
- #624: IF нет, DELAY 3. INST0 `0x110;tsound3;1`, INST1 `0x31;;0;forc_ether02`.
  BSP 180, `(-372,332,-883)`. Безымянный (у #43).
- #625: IF нет, DELAY 3. INST0 `0x110;tsound4;1`, INST1 `0x31;;0;forc_ether02`.
  BSP 181, `(-372,331,-614)`. Безымянный (у #194).
- #319 упомянут в телепортах; итого trigger_ext 58 — все перечислены.

## Связанные объекты

Двери (engine_path, AutoReset+AutoReverse+звуки `door_mt0*`): `d_eu` #174,
`ut_d` #223, `trappd` #231, `d_alt` #268, `mainr` #381, `BlomDoor` #407,
`HiddenDoor1` #512, `HiddenDoor2` #302, `HiddnDoor3` #310, `HiddnDoor4` #318.
Дубликаты имён (импульс получают оба): `d_alt` #264+#268, `trappd` #231+#232,
`ut_d` #223+#224, `mainr` #381+#382. `stairs` #245 dynamic, `stairs_roof` #399,
`lucka_v` #401/`lucka_h` #402 + реле `lucka_open` #398/`lucka_close` #326,
`trappd_up` #377 портал. Порталы `func_userportal` (14): `gate_p` #1, `gate2_p` #3
и др.; открываются таймлайнами ворот (`gate` #11: `gate_p` 1→0; `gate2` #96).
`func_door` #237/#238 безымянные, статичны.

Ключ: `PICKUP` #294 (`RPGOBJECT pickup_arkmoorkey`, `(-416,520,-640)`),
`MSG_ONPICKUP 0x30;Uneedakey;0`. Рассказчик: `rpg` #616 `narr` (DIALOGUE DM03).
Решётки: `mergedsolid` `Taggalot` #337 / `Taggalot2` #349 (импульс 1 → детям,
обломки разлетаются) с путями-детьми по PARENT.

Ключевые NPC (все WaitSpawn, появление из сценария): `offerkille` #59
(ON_INJURED → `offerkille_s`); `Socress2` #86 волшебница (Hold, MAXDISTANCE 0);
`Soc2Dumy` #93 волшебница; `bsup_e1` #64/`bsup_e2` #65 (смерть bsup_e2 → реплика
151); `downstairs1` #480 (ON_SPAWN→`stairstart`, ON_INJURED→`stairgup`,
ON_DIE→активация FpsTrg1/2) + `1a/1b/1c` #481–483 (ON_SPAWN→G1EP/G2EP/G3EP —
адресаты НЕ найдены); `downstairs2a/2b/2d` #491–493; `firstpol` #495;
`DoorBackholder` x4 (#422 bombardier + #561/#569/#613); `balon_e*` 6 стрелков
(ON_ENEMY_SPOTTED→`balon_e2s*`: простые `balon_e2s`/`balon_e2sa` НЕ найдены,
есть только `...s3`/`...sa3`); `head` #535 (`AI_SPECIAL_ANCESTORHEAD`,
ON_DIE → `GameWin`); `headGuard` #574. Эмиттеры: `e1`–`e4` #518–521
(`bomb_normal`, бомбардировка с корабля), `BombEmmy1/2`, `DoorExploEm1/2`.
`fleezone` #679 `(804,-4732,-1212)` — провал побегом (6 с). `objanim offra` #191,
`engine_rotate hjul` #189 + `rope` #190 — вне триггерных цепочек.

## Цепочки

- Южные ворота: касание #54/#295 → `gate` #11 (портал `gate_p`, звуки замков);
  #295 также запускает `Soc2DumyEP` #94 (спавн+анимации+удаление Soc2Dumy)
  и продолжает корабль импульсом 35.
- Ключ→ворота: #294 подобран (гасит #615) → USE #291 → `gate2` #96 +
  спавн `offerkille`; раненый offerkille → `offerkille_s` #58 (amp_v/amp_h,
  DFX1/2, `blockpart` — НЕ найден); USE `cam_kjula_t` #296 → ролик `cam_kjula`
  #297: гасит MyckePain(2), `ship;34`, DFX выкл → `ParticleCam` #298
  (scriptonly, добивание offerkille, возврат управления).
- Волшебницы: #66 → `SpawnOrder` #92 (спавн Socress2/bsup_e2/bsup_e1) →
  #87 (реплика 162 + активация #88) → #88 → `SocWalker` #89
  (следование, реплики 103/159); смерть bsup_e2 → реплика 151.
- Мост: урон по C/D #642–659 → доски `P*D*` #667–674 (проигрыш излома + `0x30`
  парным триггерам); #646/#655 (HP 100!) → `PlankDest02/01` #675/#676 —
  обрушение всех 15 досок.
- Люк: USE #396 → `HjulController` #397 (kjul1/2, `ship;33`, камера,
  `lucka_open`) → люк + портал `trappd_up`.
- Взрыв двери: #418 (0.5 с) → `DoorBlowCtrl` #455: BlowDoor1/2, `up_tdoor`,
  спавн охраны AmsW1/WG1(+a), `Recoil`, тряска `0x1011 $player 5,2,3`,
  через 10 с — активация #419/#424 и самоликвидация; `DoorKnuff` #456
  (AutoStart+Loop) стучит до взрыва; гасится также #458.
- Лагерь: #448 → `BlowThaCampCtr` #447 (спавн CamperOrc/AMSBomber, эмиттеры,
  0x111 урон 500).
- Корабль-часы `ship` #544: стартует сам (двигатели, бомбардировка e1–e4,
  волны `balon_*`); паузы `0x1` на 55/90/110/120 с снимаются импульсами
  33 (#406, #397), 34 (#416, #297), 35 (#83, #295), 36 (`ship_ev23` #61);
  на 54.9 активирует #528/#529 → `ship_ev2` #527 (вторая волна); на 140 —
  `AlectoSpawner` #537 → `head_p1`/`head_p2` (спавн `head`+`headGuard`,
  реплики 169/154) → смерть `head` → `GameWin` #602 → `0x128;$game;1` победа.
- Телепорты: пары #41↔t2a, #43↔t4a, #192↔t1, #194↔t3, #319→2ndFloor,
  #414→1stFloorTarg (+#567: `tele_con`→спавн t_w2/3/4, t_w1 НЕ найден;
  звук `forc_ether02` + `tsound1..5`). Назначение `t2` #306 не найдено —
  висячее.
- Потайные двери: #289/#290→HiddenDoor2P(P2), #292/#293→HiddenDoor1P(P2),
  #307/#309→HiddnDoor3Ctrl(2), #313/#315→HiddnDoor4Ctrl(2); #300→`HiddnCoins`
  (`SpawaCoinsí` с «í» — НЕ найден). #313 также будит `downstairs2s`.
- Засады: #416 (спавн downstairs1*, `ship;34`, снос путей balon_p2/2a;
  `TrappAIEP` НЕ найден), #392 (firstpol; `AmsFegisVakt` НЕ найден),
  #499→`downstairs2_r`, #507 (da/aa/ca; `downstairs1ba` НЕ найден),
  #494→спавн 2a/2b/2c(`downstairs2c` НЕ найден)/2d.
- Taggalot: #348/#611→Taggalot, #405/#610→Taggalot2, `PickedKey` #336→Taggalot
  (`MooreKey` НЕ найден). `ImTraped` #459, `TrapActivator` #460,
  `DamnScripting` #462 (ссылаются на `BoRoTrapTrg`, `GallerDoorTrg`,
  `DoorBlocksi`, `MirOgreEP`, `CrazyBomberEP`, `BackstabberEP` — все НЕ
  найдены) — входящие не обнаружены: сиротские контроллеры.
- Мертво/сироты (входящих нет в выгрузке): #305 `HidnDoor2Trgs` — AutoStart,
  но TIMEDMESSAGE0 ставит паузу `0x1` себе же (`HD2_P1`, `HidnDoor2Trg` также
  НЕ найдены); `cut_top`→`cut_middle`→`cut_down2`, `cam_down1`, `p_kjula`
  (`topl2/3/4`, `c_topl`, `lighting_stuff`, `OrcSpiralGuEP` НЕ найдены);
  `cut_hgb`/`hangbro_s`→`hangbro` (мост, видимо, никогда не падает);
  `stairs_up/down`, `t_sleeping_orc`(t2) (`sleeping_orc` НЕ найден),
  `MyckePain_c` (`offerl2` НЕ найден).

## Проблемы и расхождения

Данные (первичная выгрузка): HP 100 у #646/#655 (ключа HITPOINTS нет,
умолчание `trigger_destroy` 100); мертвые ключи TARGET/MODE у #393;
пропуски номеров INSTANT (нет INSTANT0 у #296/#396/#507); DELAY −1 у #477/#499;
дубли TARGETNAME (`d_alt`, `trappd`, `ut_d`, `mainr`, `TaggalotTrg` x2,
`DoorBackholder` x4, `AmsCatSnipps` триггер+NPC); `SpawaCoinsí` с не-ASCII.
Висячие адресаты (только ссылки, определений нет): G1EP/G2EP/G3EP, t_w1,
downstairs1ba, downstairs2c, sleeping_orc, MooreKey, GallerDoorTrg, HidnDoor2Trg,
HD2_P1, DoorBlocksi, MirOgreEP, CrazyBomberEP, BackstabberEP, BoRoTrapTrg,
SpawaCoinsí, TrappAIEP, offerl2, balon_e2s, balon_e2sa, AmsFegisVakt, AmsWS2,
AmsWG1a, blockpart, topl2/3/4, c_topl, lighting_stuff, OrcSpiralGuEP; висячий
пункт `t2` #306. Проверено по оригинальной функции (objects.md/world.md):
#615 — USE_RPGOBJECT без Use: контактное напоминание без ключа; #305 — самопауза;
корабль — паузы `0x1`/импульсы 33–36. Вывод: hangbro и роликовые цепочки выше —
незапускаемый остаток; fleezone у арены — анти-побег. Не установлено: замысел
`0x30` сносов путей (#416/#455/#564), INST3 `ship;1` у #458 (рестарт шкалы?).
Ремейк: `TriggerExt.cs` включает предметную цепочку только при явном флаге Use.
#615 сохраняет касание и реплику без ключа; #291 с явным Use требует и расходует
ключ. Это решение 5.9.6 отменяет прежнюю трактовку #615 как ошибки данных; остальные
механики карты (Once/WaitSpawn/DELAY/0x100B-спавн/0x111/AI-события) в коде есть,
но статический разбор parity не доказывает — нужны пробы.

## Проверки (предложены, НЕ выполнены)

1. Ключ: старт → взять #294 → USE у #291 → открылся `gate2`, заспавнился
   offerkille, `narr` больше не говорит (Uneadakey удалён).
2. USE без ключа: новый заход, USE у #291 без ключа → ворота закрыты (оригинал
   требует предмет; касание #615 в оригинале и ремейке говорит реплику без ключа).
3. Мост: бить доски → сломалась одна пара C/D; бить #646/#655 → рухнули все
   доски (учесть HP 100 против 5).
4. Взрыв: дойти до #418 → через ~0.5 с взрыв, охрана, тряска; через ~10 с
   активны #419/#424 (двери TopDoor).
5. Корабль: форсировать паузы 33/34/35 → таймлайн идёт дальше, волны спавнятся;
   на 140 с активен #537.
6. Финал: убить `head` → через 5 с `0x128` победа; простой 6 с в fleezone →
   провал побегом.
7. Soc-цепь: идти #66→#87→#88 → диалоги 162/103/159, SocWalker ведёт Socress2.
8. Потайные: импульс/касание #289–293, #307–315 → соответствующие двери играют
   последовательности 0/1.

## Ссылки

- [Ark_Moor_D.json](../../analysis/work/muse-levels/worlds/Ark_Moor_D.json),
  `.../Ark_Moor_D-scenario.txt`; [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg)
  (`*d_m3`), `Tpl_AICharacters.xrg` (`Ai_AncestorWarrior`, `ai_Sorceress`).
- [objects.md](../../analysis/gameplay/objects.md) (триггеры, коды, P15), `world.md`
  (пути/порталы/mergedsolid), `ai.md`, `ai-behaviours.md` (импульсы 0x111),
  `character.md` (0x100B/D/E, 0x1011), `game.md` (0x128, fleezone).
- [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs) (Once, касание и явный Use),
  `Triggers.cs` (destroy/damage/teleport).
