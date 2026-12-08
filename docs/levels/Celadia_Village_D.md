# Celadia_Village_D

Источник: `Sbz1/Worlds/Celadia_Village_D.XW` (NAME «Celadia Village», AUTHOR SBZ, `RESOURCES Celadia_Village_D.xrs`, BSP 0). Выгрузка: [Celadia_Village_D.json](../../analysis/work/muse-levels/worlds/Celadia_Village_D.json) (индексы ниже — нулевой ORIGINAL OBJECTATTRIBS, не runtime ID), компактный вид — [Celadia_Village_D-scenario.txt](../../analysis/work/muse-levels/worlds/Celadia_Village_D-scenario.txt). Всего 528 объектов, удержано 387; исключены свет (139) и префабы (2), флоры/шаблонов флоры в исключениях нет.

Роль карты — **миссия тёмной кампании** (подтверждено): запись `*d_m2` в [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) (`*location Celadia`, `*type mission`, музыка `light_01_a/b`, ролик победы `d_cs3`, персонажи тёмной стороны, `*map Celadia_Village_D`, награда `challenge:d_m3, character:berserker, gold:200`). `SERVERFLAGS` нет ни у одного удержанного объекта — фильтра по сложности/режиму нет (данные); маске мира S0/S2 ([game.md](../../analysis/gameplay/game.md)) здесь нечего фильтровать.

Старт игрока: `INFO_PLAYER_START` #237 `(-2032,476,32)` — единственная точка. Камера поражения/наблюдения — `INFO_INTERMISSION` #88 `(-712,-160,-56)`. Чекпоинтов, `trigger_changeworld`, телепортов нет. Выход — `endportal`, появляющийся по `winner_ep` #371 (адресат вне удержанной выгрузки — внешний к этому разбору, см. проблемы). `fleezone` #73 `(692,672,-64)` — провал побегом (6 с внутри, [game.md](../../analysis/gameplay/game.md)). Цели текстом не заданы; фактические (вывод из цепочек): убить торговца Маркуса (`mack2_ch` #373: ON_DIE → `winner_ep`) и не дать погибнуть связанному огру (`rescogr_ch` #370: ON_DIE → `ogrondie_ep` #444 → `0x128;$game;0` провал). Награда `character:berserker` согласуется с линией спасения огра-берсерка.

## Перепись

По `Classes` из выгрузки (387): `model` 98, `trigger_ext` 80, `engine_path` 55, `character` 39, `sound` 32, `item` 25, `dynamic` 21, `model_butterfly` 9, `rpg` 8, `mergedsolid` 5, `emitter` 5, `ext_model` 2, по одному: `worldspawn`, `fleezone`, `info_intermission`, `trigger_destroy`, `func_userportal`, `info_player_start`, `worldsky`, `static`. Явных `trigger*` — **81** (все разобраны ниже): 1 `trigger_destroy` + 80 `trigger_ext`. Честно фиксирую отсутствие: `trigger`, `trigger_message`, `trigger_damage`, `trigger_teleport`, `trigger_accpad`, `messagepipe`/`messagebranch`/`system`, `teleportcontroller`, `objanim`, чекпоинтов. Роль реле выполняют `engine_path` без физики (`_st`-стартеры, `_ep`-таймлайны). Свет/флора/префабы исключены из разбора; ссылки сценариев на них не встретились, кроме, возможно, `endportal` (см. ниже). Все триггеры — прямые классы (`TemplateChain=["TRIGGER_*"]`), наследование проверять негде. NPC — классы `AI_*` поверх шаблонов [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg).

Коды сообщений (по [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), [character.md](../../analysis/gameplay/character.md), [game.md](../../analysis/gameplay/game.md)): `0x110` импульс (путям: 0 стоп, ≥1 играть последовательность p−1; `mergedsolid` — разрушиться и переслать детям); `0x111` команда ИИ (0 отпустить+активировать, 1/3/8 следование, 5 анимация, 11 враг, 22 защёлка приседа, 40 смена команды); `0x100B` появление/снятие WaitSpawn (P0≥0; P0<0 — ждать), `0x100C` реплика (P0 — номер, строка — звук), `0x100D` неуязвимость=P0, `0x30` удалить, `0x31` звук (пустая цель — у владельца записи), `0x1` пауза пути до импульса N, `0x128` конец испытания. Формат `КОД;ЦЕЛЬ;P0;СТРОКА`, у путей `t;КОД;ЦЕЛЬ;P0;СТРОКА`; связь по TARGETNAME — без учёта регистра.

## Каталог триггеров

Умолчания класса (помечаю, не выдумываю): `trigger_ext` — INTERSECTIONFLAGS CHARACTER, TRIGGERFLAGS 0, DELAY 0 (каждое уведомление; −1 — один раз без самоудаления; >0 — перезарядка), HITPOINTS 5 (только Destroyable); `trigger_destroy` — HITPOINTS 100, MINDAMAGE 0. Ни у одного триггера нет ACTIVE (ключ семейства `trigger`, не `trigger_ext`), PHYSMODEL, INTERSECTOBJECTS, Random, WAIT, MESSAGE_DELAYED/DAMAGED, TARGETS/IMPULSE — полей нет в данных. MESSAGE и MESSAGE_INSTANT* — обе мгновенные группы (уходят при срабатывании в порядке ключей). ORIGIN округлён до целых.

### trigger_destroy (1)

- #127: BSP 2, `(-1848,455,237)`. Безымянный. HITPOINTS 10 (своё; класс 100), MINDAMAGE наслед. 0, MODE 1, TARGET `celadia` → #128. Касаний не замечает (маска PROJECTILE); урон `0x102`/`0x101` выше MINDAMAGE. На нуле — `0x110` MODE=1 на `celadia` и на своё имя (GC:1006B7A0). Без TARGETNAME — **не самоудаляется, при новом уроне зовёт TARGET снова** (особенность оригинала, [objects.md](../../analysis/gameplay/objects.md)). Результат: `mergedsolid` #128 показывает детей #129/#130, те играют seq 0 (обломки).

### trigger_ext — двери и люк (9)

| # | Имя | BSP / ORIGIN | Условие | Сообщения → адресаты |
|---|---|---|---|---|
| 168 | — | 6 / `(-924,520,412)` | Player, DELAY насл. 0 (каждое касание) | `0x110;hatchet;1;` → люк #510 seq 0 |
| 224 | — | 7 / `(-844,526,312)` | Player, DELAY насл. 0 | INSTANT0 `0x110;hatchet;1;` → #510 (дубль #168) |
| 284 | — | 22 / `(-1048,570,88)` | **CHARACTER насл.** (и NPC!), DELAY насл. 0 | INSTANT0 `0x110;cv_door4;2;` → створки #477+#478 seq 1 |
| 285 | — | 23 / `(-1048,526,92)` | CHARACTER насл., DELAY 0 | INSTANT0 `0x110;cv_door4;1;` → #477+#478 seq 0 |
| 286 | — | 24 / `(-1412,292,86)` | CHARACTER насл., DELAY 0 | INSTANT0 `0x110;cv_door3;1;` → #476 seq 0 |
| 287 | — | 25 / `(-1452,292,82)` | CHARACTER насл., DELAY 0 | INSTANT0 `0x110;cv_door3;2;` → #476 seq 1 |
| 322 | — | 42 / `(-350,896,84)` | CHARACTER насл., DELAY 0 | INSTANT0 `0x110;cv_door2;2;` → #475 seq 1 |
| 324 | — | 44 / `(-378,896,84)` | CHARACTER насл., DELAY 0 | INSTANT0 `0x110;cv_door2;1;` → #475 seq 0 |
| 351 | — | 62 / `(-104,118,80)` | **Use** + Once + DELAY −1 + USE_RPGOBJECT `pickup_key_rusty` (ключ #207) | INSTANT0 `0x110;cv_door1;1;` → #474 seq 0; INSTANT1 `0x30;gfaag;1;` → удалить #381 |

#284–287/#322/#324 без INTERSECTIONFLAGS — двери открываются и от NPC (наследованное поведение класса). Двери #475/#476/#478 — AutoReset+AutoReverse (сами закрываются, звуки `door_wd02*`); #474 `cv_door1` без автосброса — открывается ключом один раз. #351: DELAY −1 + Once — срабатывает раз, объект **остаётся** (по коду). #381 `gfaag` (стук `rattledoor`, см. ворота) — пара к #351.

### trigger_ext — ворота канализации и стуки (4)

| # | Имя | BSP / ORIGIN | Условие | Сообщения → адресаты |
|---|---|---|---|---|
| 296 | — | 29 / `(-640,248,-68)` | Player, DELAY −1 (один раз) | `0x110;Gate_02;1;` → ворота #297 (те удаляют #298) |
| 298 | gateclo_02 | 31 / `(-640,200,-68)` | Player, DELAY 2 (перезарядка) | `0x31;;0;met_rattle01c` (стук у себя) |
| 308 | — | 35 / `(96,328,-68)` | Player, DELAY −1 | `0x110;Gate_01;1;` → ворота #309 (те удаляют #310) |
| 310 | gateclo_01 | 37 / `(96,376,-68)` | Player, DELAY 2 | `0x31;;0;met_rattle01c` |
| 381 | gfaag | 75 / `(-104,120,82)` | Player, DELAY 2 | INSTANT0 `0x31;;0;rattledoor`; удаляется #351 |

Стуки — «заперто» до открытия; после открытия триггер стука удаляется таймлайном ворот/дверным ключом.

### trigger_ext — стартеры засад и сцен (одноразовые, Player + DELAY −1, безымянные)

| # | BSP / ORIGIN | Сообщение → адресат |
|---|---|---|
| 243 | 8 / `(-1208,132,148)` | `0x110;stsew1_st;1;` → #238 |
| 249 | 9 / `(-1704,216,-76)` | `0x110;stsew_st;1;` → #248 |
| 515 | 122 / `(-1656,104,236)` | `0x110;stsew_st;1;` → #248 (дубль #249) |
| 252 | 10 / `(-1320,176,128)` | `0x110;corat_st;1;` → #253 |
| 387 | 77 / `(-448,108,124)` | INSTANT0 `0x110;corat_st;1;` → #253 (дубль #252) |
| 263 | 12 / `(-1460,292,228)` | `0x110;lad_ep;1;` → лестница #264 |
| 270 | 16 / `(-1248,292,392)` | `0x110;lad2_st;1;` → #266 (обходной путь лестницы) |
| 271 | 17 / `(-1116,900,408)` | `0x100b;roof_sni1_ch;1;` → спавн снайпера #275 |
| 274 | 18 / `(-906,523,376)` | `0x100b;roof_pat1_ch;1;` → спавн патрульного #273 |
| 280 | 19 / `(-1080,808,132)` | `0x110;fh_run_ep;1;` → #277 |
| 283 | 21 / `(-1048,596,76)` | `0x110;jmp_pal_ep;1;` → #279 |
| 288 | 26 / `(-1336,348,-68)` | `0x110;sewambep;1;` → #289 |
| 292 | 27 / `(-1092,760,-72)` | `0x110;sewambep;1;` → #289 (дубль #288) |
| 293 | 28 / `(-756,760,-68)` | `0x110;NC_ep;1;` → #294 |
| 303 | 33 / `(-624,238,138)` | `0x110;smedeng_ep2;1;` → #304 |
| 307 | 34 / `(-596,78,176)` | `0x110;smedeng_ep2;1;` → #304 (дубль #303) |
| 323 | 43 / `(-384,896,80)` | `0x100b;vh_arch;1;` → спавн лучницы #321 |
| 361 | 71 / `(-102,150,240)` | `0x110;secr_ep;1;` → #362 |
| 379 | 74 / `(-49,351,230)` | INSTANT0 `0x110;kjhuy_ep;1;` → #378; INSTANT1 `0x100b;seceng;1;` → спавн #376 |

Все — касание игрока, один раз (DELAY −1), без TARGETNAME (внешний запуск/удаление невозможны — только обход).

### trigger_ext — взаимоисключающие реле (именованные, Player + DELAY −1)

| # | Имя | BSP / ORIGIN | Сообщения → адресаты |
|---|---|---|---|---|
| 314 | coreng_tri | 39 / `(-144,924,-30)` | `0x110;vagch_ep;1;` → #315; INSTANT0 `0x30;wcsasf;0;` → удалить #317 |
| 317 | wcsasf | 40 / `(-268,1100,60)` | `0x30;coreng_tri;1;` → удалить #314; INSTANT0 `0x100b;vagch_chz;0;` → спавн #516 |
| 318 | — | 41 / `(-332,1100,196)` | `0x30;trgpal_tri;1;` → удалить #342 (обезвредить засаду) |
| 342 | trgpal_tri | 56 / `(-424,740,208)` | `0x110;trg_amb_ep;1;` → #319 |

Кто первый сработал — тот отменяет альтернативу (порядок касания решает).

### trigger_ext — ловушки со WaitSpawn (включаются сценарием)

| # | Имя | BSP / ORIGIN | Флаги / DELAY | Сообщения → адресаты | Включение |
|---|---|---|---|---|---|
| 281 | mckfin_tri | 20 / `(-920,620,64)` | Impulse+WaitSpawn / −1 | INSTANT0 `0x100c;mack2_ch;180;` (реплика 180, без звука); INSTANT1 `0x111;mack2_ch;0;` (отпустить ИИ) | #372 TM15 (t=7.7); удаляется ON_DIE1 #373 |
| 302 | mrc_hnt_tr | 32 / `(104,-48,52)` | Impulse+WaitSpawn / −1 | `0x110;flnc_ep;1;` → #300 | #372 TM1 |
| 349 | mrc_hnt_tr | 60 / `(-46,-48,54)` | Impulse+Once+WaitSpawn / насл. 0 (самоудаление) | `0x110;mrc_trp_ep;1;` → #348 | #372 TM1 |
| 384 | mrc_hnt_tr | 76 / `(-1076,102,76)` | WaitSpawn / −1 | INSTANT0 `0x100b;rolorpa;1;` → спавн #385+#386 | #372 TM1 |
| 390 | mrc_hnt_tr | 78 / `(36,-48,13)` | WaitSpawn / −1 | INSTANT0 `0x110;kjhuy1;1;` → выстрел эмиттера #382 | #372 TM1 |
| 487 | mrc_hnt_tr | 116 / `(-142,810,-28)` | Impulse+Once+WaitSpawn / насл. 0 (самоудаление) | `0x110;mrc_trp_ep;1;` → #348 | #372 TM1 |
| 313 | sewknig_tr | 38 / `(120,676,-52)` | Impulse+WaitSpawn / −1 | `0x110;sewknig_ep;1;` → #312 | #372 TM4; удаляется #511 |
| 511 | contsk_tr | 121 / `(98,460,-68)` | Once+WaitSpawn / насл. 0 (самоудаление) | INSTANT0 `0x30;sewknig_tr;0;` → удалить #313 | #372 TM5 |
| 442 | mrc_trp_tr | 79 / `(-256,292,80)` | WaitSpawn / −1 | INSTANT0 `0x110;mrc_trp_ph;1;` → путь #350 | #350 TM0 |
| 486 | rastrigrr | 115 / `(-196,-44,64)` | Once+WaitSpawn / насл. 0 (самоудаление) | INSTANT0 `0x110;mrc_trp_dn;1;` → обрушить #345 | #348 TM1 |
| 488 | rastrigrr | 117 / `(-144,832,-36)` | Once+WaitSpawn / насл. 0 (самоудаление) | INSTANT0 `0x110;mrc_trp_dn;1;` → #345 | #348 TM1 |
| 335 | affwwf | 55 / `(-296,416,40)` | **Use**+Once / насл. 0 (самоудаление) | `0x110;barr_ep;1;` → #338 | активен сразу; удаляется #366 TM3 |
| 367 | rescogr_tr | 73 / `(520,56,42)` | **Use**+Impulse+Once+WaitSpawn / насл. 0 (самоудаление) | `0x110;rescogr_ep;1;` → #368 | #507 TM2 (после смерти обоих стражей) |

Флаг `Impulse` без TARGETS здесь холостой (целей импульса нет в данных). P0=0 в `0x100b` — тоже «появиться» (P0≥0 снимает WaitSpawn).

### trigger_ext — сюжетный мультитриггер и эмбиент

- #366: BSP 72, `(236,64,124)`. Безымянный, без флагов, Player, DELAY −1. INSTANT0 `0x110;mack2_ep;1;` → речь Маркуса #372; INSTANT1 `0x111;ogreguard;0;` → отпустить стража #509; INSTANT2 `0x110;barr_ep;1;` → автоподрыв бочки #338; INSTANT3 `0x30;affwwf;0;` → удалить ручной подрыв #335. Один раз.
- #445–#453 (9): Player+Character, DELAY 2.5, INSTANT0 `0x31;;0;ft_bush01a` (шорох кустов у себя). BSP 81–89: #445 `(-240,647,56)`, #446 `(-171,557,56)`, #447 `(379,-38,44)`, #448 `(548,-66,36)`, #449 `(366,198,44)`, #450 `(499,234,44)`, #451 `(543,374,44)`, #452 `(787,394,44)`, #453 `(761,72,44)`. Перезарядка 2.5 с, бесконечно.
- #454–#473 (20): Player+Character, DELAY 2.5, INSTANT0 `0x31;;0;ft_water01a` (шаги по воде). BSP 90–109: #454 `(-2014,210,-108)`, #455 `(-1864,208,-108)`, #456 `(-1692,264,-108)`, #457 `(-1504,208,-108)`, #458 `(-1336,264,-108)`, #459 `(-1336,480,-108)`, #460 `(-1336,692,-108)`, #461 `(-1200,760,-108)`, #462 `(-1000,760,-108)`, #463 `(-706,760,-108)`, #464 `(-640,630,-108)`, #465 `(-610,516,-108)`, #466 `(-642,370,-108)`, #467 `(-640,216,-108)`, #468 `(-640,86,-108)`, #469 `(-644,-40,-108)`, #470 `(-464,-192,-108)`, #471 `(-28,-158,-108)`, #472 `(94,324,-108)`, #473 `(390,676,-108)`.

## Связанные объекты

Реле `messagepipe`/`messagebranch`/`system` на карте отсутствуют (проверено по Classes). Их роль — `engine_path` без физики/RESOURCEDATA (чистые таймлайны). RESOURCEDATA ниже — номер пути/ресурса, не координата.

### engine_path — стартеры и сцены (ключевые TIMEDMESSAGE)

- #238 `stsew1_st`: t0 `0x110` → `stsew1_ep1` #241, `stsew1_ep2` #239, `stsew1_ep3` (**нет в выгрузке**); t0 `0x30` → удалить `stsew_st` (взаимное исключение с #248).
- #248 `stsew_st`: t0 `0x110` → `stsew_ep1` (**нет в выгрузке**), `stsew_ep2` #244, `stsew_ep3` #245; t0 `0x30` → удалить `stsew1_st`.
- #253 `corat_st`: t0 `0x110` → `corat_ep1` #255, `corat_ep2` #254.
- EP-паттерн (GamePhysics + RESOURCEDATA): t0 `0x100b;<ch>;1` спавн + `0x111;<ch>;1/3/8` следование + позже `0x111;<ch>;0` отпустить. Так устроены: #241/#239 (stsew1), #244/#245 (stsew), #255/#254 (corat; #254 Loop — зациклен, #257 при обнаружении врага удаляет его `0x30;corat_ep2;1`), #277 `fh_run_ep`, #279 `jmp_pal_ep`, #294 `NC_ep`, #300 `flnc_ep`, #312 `sewknig_ep` (следование 3), #315 `vagch_ep`, #319 `trg_amb_ep`, #362 `secr_ep`, #375 `mrcesc1_ep`, #341 `mftrg_ep` (Loop; #340 при обнаружении удаляет его).
- #289 `sewambep` (без физики): t0 `0x100b;sewamb1;1` → #291; t0.3 `0x100b;sewamb2;1` → #290; звук `m3_atkmed01`.
- #264 `lad_ep`: t0 спавн+следование `lad_ch` #265; t0.5 `0x110;lad_dn;1` → разрушить #267 + `0x111;lad_ch;8`; t0.6 `0x111;lad_ch;0`; t0.75 `0x110;lad_ph;1` → физика #262; звук `gno_atksml01`.
- #266 `lad2_st`: t0 `0x30;lad_ep;1` (удалить #264) + `0x110;lad_dn;1` + `0x110;lad_ph;1` — обходной путь.
- #297 `Gate_02` / #309 `Gate_01`: звуки `door_mt03*`; t0 `0x30;gateclo_02/01;1` — удалить стуки #298/#310.
- #305 `smedeng_ep` (AutoStart, чистый таймлайн): t3 `0x111;smedeng_ch;5;gameplay\elm_5:10` (анимация). #304 `smedeng_ep2`: t0 `0x111;smedeng_ch;5;gameplay\elm_5:11`; t1.5 `0x111;smedeng_ch;0`; звук `gno_special02a`. Запускается триггерами #303/#307 и ранением #306.
- #336 `barr_fuse` (модель Fuse): звук `dem_fuse05sb`. #338 `barr_ep`: t0 `0x110;barr_fuse;1`; t5 → `barr_exp1` #343 + `barr_dn` #325 + `gubafish3` #391 + `treepfys` #506/#508; t5.1 `0x30;boombarrel;1` (удалить модель #337) + `0x110;bmbr_ph;1` (#443) + `0x110;robbiz;1` (#526, DESTROYTIME 0.7); t5.2 → `barr_exp2` #344.
- #348 `mrc_trp_ep` (дым MODEL): t0 `0x30;kjhuy1;0` (удалить эмиттер #382) + `0x100b;rastrigrr;0` (включить #486/#488); t0.5 `0x110;kjhuy2;1` (#383) + `0x110;mrc_trp_ph;1` (#350).
- #350 `mrc_trp_ph`: t0 `0x100b;mrc_trp_tr;0` (включить #442); t0.15 `0x1;;1` — **пауза до импульса 1** (GC:10019150), его шлёт #442.
- #352 `h1_barr_ep`: t0 `0x110;h1_barr_dn;1` (#353) + `0x110;h1_barr_ph;1` (**нет в выгрузке**).
- #368 `rescogr_ep`: t0 `0x111;rescogr_ch;5;Gameplay\Dark_2_Berserker_tied-up:1` (развязать) + t0.01 `0x111;rescogr_ch;40;1` (команда → 1); t5 `0x100c;rescogr_ch;101;ogre_special01a`; t6.2/t8.8 `0x31` звуки огра. #369 (AutoStart): t1 спавн #370; t2 анимация `:0` (связанный).
- #372 `mack2_ep` (16 записей): t0 `0x111;mack2_ch;1` + `0x100b;mrc_hnt_tr;1` (включить 5) + `0x110;mrcesc1_ep;1` + `0x110;mftrg_ep;1` + `0x100b;sewknig_tr;1` + `0x100b;contsk_tr;0`; t0.2 `0x100c;mack2_ch;158;`; t0.5 `0x100b;macgrd_ch;1` (#282); t0.8 `0x111;mack2_ch;3`; t2 `0x100d;mack2_ch;0` (**снять неуязвимость**); t2.2 `0x100c;...;161;ds02_06`; t3.9 `0x111;...;8`; t4.1 `0x111;...;1`; t5.1 `0x100c;...;167;ds02_04`; t6 `0x100c;...;159;ds02_02`; t7.7 `0x100b;mckfin_tri;1` (включить #281).
- #371 `winner_ep`: t0 `0x100c;narre;1;` → 8× `rpg` Teleporter #517–524; t0.5 `0x100b;endportal;1;` — **адресат вне выгрузки**.
- #444 `ogrondie_ep`: t1 `0x128;$game;0;` — провал миссии через 1 с после смерти огра.
- #507 `rescogr_wt` (AutoStart): t0 `0x1;;1` + `0x1;;1` — **две паузы**, снимаются смертями стражей (#374 и #509 шлют `0x110;rescogr_wt;1`); затем `0x100b;rescogr_tr;0` — включить Use-спасение #367.
- #378 `kjhuy_ep`: t0 `0x110;kjhuy;1` (#377); t3 → `h1_barr_ep` #352 + `gubafish` #380 (дым).
- #474 `cv_door1` (звуки `door_move06/door_cl06`, BlockNav); #475/#476/#478 `cv_door2/3/4` (AutoReset+AutoReverse, звуки `door_wd02*`); #477 — вторая створка `cv_door4` без своих сообщений. #510 `hatchet` (AutoReset+AutoReverse, USERPORTAL `hatch_up` → #223).
- Петли патрулей (Loop+AutoStart+RESOURCEDATA): #250 `ennepat` (путь #251), #260 `fh_pat` (путь #261), #272 `roof_pat1_ep` (путь #273). #380/#391 `gubafish*` — дымовые MODEL-пути; #443 `bmbr_ph`, #506/#508 `treepfys` (два объекта на одно имя), #262 `lad_ph` — физические пути обломков.

### NPC (39) — классы, флаги, сценарные связи

Активны со старта (без WaitSpawn): #251 `1steng` (Engineer L0, Patrol `ennepat`; ON_INJURED0 `0x111;1steng;11;$player` — сделать игрока своим врагом); #258/#259 `trg_arch_ch` (Archer L0, Hold); #261 безымянный (Paladin L1, Patrol `fh_pat`; ON_INJURED0 `0x111;;11;$player` — себе); #301 `sewsnip1` (Archer L0, Hold, AI_IMPULSE0 22 присед); #306 `smedeng_ch` (Engineer L1, пауза; ON_INJURED `0x110;smedeng_ep2;1`); #339 `barr_ch` (Bombardier L0, TEAM −2, SpawnDead+KeepBody — труп у бочки); #373 `mack2_ch` (AI_SPECIAL_Marcus, KeepBody+NonPushable; ON_INJURED0 → `mack2_ep`; ON_DIE → `winner_ep`; ON_DIE1 `0x30;mckfin_tri;0`); #388/#389 безымянные (Huntress L1/L0, Hold); #509 `ogreguard` (Knight L0, пауза; ON_INJURED `0x111;ogreguard;0` + `0x111;;0`; ON_DIE → `rescogr_wt`).

Со WaitSpawn (спят до `0x100B`): #240/#242 `stsew1_ch2/ch1`, #246/#247 `stsew_ch3/ch2`, #256/#257 `corat_ch1/ch2` (#257: ON_ENEMY_SPOTTED0 `0x30;corat_ep2;1`), #265 `lad_ch`, #273 `roof_pat1_ch` (Patrol), #275 `roof_sni1_ch` (Hold, пауза, AI_IMPULSE0 22), #276 `fh_run_ch`, #278 `jmp_pal_ch`, #282 `macgrd_ch` (Hold), #290/#291 `sewamb2/1` (взаимные AI_FRIEND0), #295 `NC_ch`, #299 `flnc_ch`, #311 `sewknig_ch`, #316 `vagch_ch`, #320 `trg_amb_ch`, #321 `vh_arch` (Hold), #340 `mftrg_ch` (ON_ENEMY_SPOTTED0 `0x30;mftrg_ep;0`), #363 `secr_ch` (Paladin L2, дроп `item_stone_emerald`), #370 `rescogr_ch` (Berserker L0, TEAM −2, пауза+иммун; ON_DIE0 → `ogrondie_ep`), #374 `mrcesc1_ch` (ON_DIE0 → `rescogr_wt`), #376 `seceng`, #385/#386 `rolorpa` (Paladin+Engineer L0), #516 `vagch_chz`.

Шаблон Маркуса `*Ai_Special_Marcus` ([Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg)): team 0, 110 HP, безоружен, NonPushable, `alwaysaggressive`; объект переопределяет DIALOGUE на `Dlg_Marcus`.

### Двери, разрушения, эмиттеры, порталы

- `mergedsolid`: #128 `celadia` (дети-обломки #129/#130; их TIMEDMESSAGE0 с `<NULL>` отбрасывается при разборе — no-op, [world.md](../../analysis/gameplay/world.md)); #267 `lad_dn` (дитя #268); #325 `barr_dn` (дети #326–#334, урон 10–15); #345 `mrc_trp_dn` (дитя #347 UNSTABLE); #353 `h1_barr_dn` (дети #354–#360). На `0x110`/`0x100B` показывают детей и пересылают им P0 (GC:100222C0).
- Эмиттеры: #343/#344 `barr_exp1/2` (`instant_explosion`); #377/#382/#383 `kjhuy/kjhuy1/kjhuy2` (`bomb_los_bananos`, скорость 14/16/20). Пуск — `0x110`, удаление `kjhuy1` — `0x30` из #348.
- `FUNC_USERPORTAL` #223 `hatch_up` (портал BSP 1) + USERPORTAL у #510 — только отсечение отрисовки клиента ([world.md](../../analysis/gameplay/world.md)). `rpg` #517–524 `narre` (DIALOGUE Teleporter, 8 точек карты) — говорящие объекты ([rpg.md](../../analysis/gameplay/rpg.md)); реплика 1 — из `winner_ep`.
- Предметы (25): ключ #207 `pickup_key_rusty` `(-680,128,186)` + монеты/зелья/стрелы. `model_butterfly` (9), `sound` (32), `static`, `worldsky`, `ext_model` — вне сценария.

## Цепочки

1. **Канализация**: старт #237 → #249/#515 → `stsew_st` #248 → `stsew_ep2` #244 + `stsew_ep3` #245 (спавн `stsew_ch2` #247 + `stsew_ch3` #246) и удаление `stsew1_st`; альтернатива #243 → `stsew1_st` #238 → `stsew1_ep1` #241 + `stsew1_ep2` #239 (спавн #242 + #240) и удаление `stsew_st`. `stsew_ep1`/`stsew1_ep3` — разорваны (см. проблемы).
2. **Лестница**: #263 → `lad_ep` #264 (спавн `lad_ch` → падение `lad_dn` → физика `lad_ph`); обход #270 → `lad2_st` #266 (удалить `lad_ep`, сразу уронить). Двор: #252/#387 → `corat_st` → два EP.
3. **Ворота**: #296/#308 → `Gate_02/01` → удаление стуков #298/#310. Стук до открытия — звук; после — тишина.
4. **Ключ**: подобрать #207 → Use #351 → открыть `cv_door1` + удалить стук #381. Далее #379 → `kjhuy_ep` (бомба #377, взрыв баррикады `h1_barr_ep`, дым) + спавн `seceng`; секрет #361 → `secr_ep` (паладин L2 с изумрудом).
5. **Бочка**: Use #335 (или авто #366) → `barr_ep` #338: фитиль → t5 взрыв (эмиттер, `barr_dn`, дым, деревья) → удалить бочку → физика + `robbiz` → второй взрыв. #366 одновременно удаляет #335.
6. **Маркус**: ранение #373 или касание #366 → `mack2_ep` #372: речь (реплики 158/161/`ds02_06`/167/`ds02_04`/159/`ds02_02`), t2 снять неуязвимость, спавн `mrcesc1_ch`+`mftrg_ep`+`macgrd_ch`, включение 5× `mrc_hnt_tr` + `sewknig_tr` + `contsk_tr`, t7.7 включить `mckfin_tri` → касание #281: реплика 180 + отпустить ИИ. Смерть Маркуса → `winner_ep` → реплика `narre` + спавн `endportal`; `mckfin_tri` при этом удаляется.
7. **Ловушка с потолком**: включённые `mrc_hnt_tr` #349/#487 → `mrc_trp_ep` #348 (удалить эмиттер `kjhuy1`, включить `rastrigrr`, выстрел `kjhuy2`, пуск `mrc_trp_ph`) → путь #350 включает `mrc_trp_tr` #442 и встаёт на паузу `0x1` → касание #442 продолжает путь; #486/#488 → обрушить `mrc_trp_dn` #345. Параллельно #302 → `flnc_ep`, #384 → спавн `rolorpa`, #390 → выстрел `kjhuy1` (если эмиттер ещё цел — гонка с #348, порядок касаний решает).
8. **Огр**: автостарт #369 (спавн + связанная анима) → убить стражей #374 + #509 → две паузы `rescogr_wt` #507 → включить Use #367 → `rescogr_ep` (развязать, команда → 1, реплика 101). Смерть огра → `ogrondie_ep` → `0x128;$game;0` (провал). #366 отпускает `ogreguard` раньше времени (0x111 0).
9. **Отключения**: #314 × #317 (коридор vaga: путь или прямой спавн); #318 удаляет #342 (обход засады `trg_amb`); #511 удаляет #313 (обход рыцаря канализации).
10. **Разрушение стены**: урон по #127 → `celadia` #128 → обломки #129/#130 seq 0. Безымянность #127 — повторный огонь.

Циклов-зависаний нет: паузы `0x1` (#350, #507) имеют поставщиков импульса 1; `Loop`-пути #254/#341 удаляются событиями NPC. Внешний запуск: `endportal` (код/префаб).

## Проблемы, особенности и ремейк

**Данные** (первичный источник — выгрузка/JSON): (1) `stsew_ep1` (#248 TM0) и `stsew1_ep3` (#238 TM2) — адресаты не найдены в удержанной выгрузке; в границах разбора цепи разорваны, сообщения уходят в пустоту (no-op, без диагностики). По одному бойцу в каждой группе канализации так и не поднимается (нет и `stsew_ch1`/`stsew1_ch3`). (2) `h1_barr_ph` (#352 TM1) — адресат не найден; семейство `h1_barr` без `_ph` при живых `lad_ph`/`mrc_trp_ph`/`bmbr_ph`. (3) Дверные #284–287/#322/#324 без INTERSECTIONFLAGS — срабатывают от любого CHARACTER, включая NPC (наследованное умолчание класса). (4) #129/#130 TIMEDMESSAGE0 `0;0x110;<NULL>;0;<NULL>` — отбрасывается при разборе ([world.md](../../analysis/gameplay/world.md)), мусорные no-op записи. (5) `cv_door4` — два объекта (#477 RESOURCEDATA 57 + #478 RESOURCEDATA 58) на одно имя: створки, обе получают импульс. (6) #368: TIMEDMESSAGE3 (t5) записан раньше TIMEDMESSAGE2 (t6.2) — спасает сортировка по времени. (7) Дубли-стартеры (#249/#515, #252/#387, #288/#292, #303/#307, #168/#224) и 5 триггеров на имя `mrc_hnt_tr` / 2 на `rastrigrr` / `rolorpa` / `treepfys` / `trg_arch_ch` — особенность дизайна, сохранить (P15). (8) #127 без TARGETNAME — повторный огонь; #335/#349/#487/#367/#486/#488/#511 (Once + DELAY насл. 0) самоудаляются, а #351 (Once + DELAY −1) остаётся — оба поведения корректны по коду, различать при переносе.

**Проверено по оригинальной функции** (точечно, без повторения RE): срабатывание `trigger_ext` GC:1006C8D0 (флаг +592, DELAY −1, Once), OnMessage GC:1006CC10, USE-цепочка через `0x101F`+`0x110`, импульс пути GC:1001CA10, пауза `0x1` GC:10019150, `mergedsolid` GC:100222C0, `trigger_destroy` GC:1006B7A0, коды персонажа/ИИ/игры — по [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), [character.md](../../analysis/gameplay/character.md), [game.md](../../analysis/gameplay/game.md); пересечения — [physics.md](../../analysis/engine/physics.md), загрузка/тик — [server.md](../../analysis/engine/server.md); пути — [paths.md](../../analysis/formats/paths.md), объекты — [level-objects.md](../../analysis/formats/level-objects.md).

**Вывод**: цель миссии (убить Маркуса, спасти огра); `endportal` — выходной портал, создаваемый кодом/префабом (тот же адресат-без-объекта в Mansion_of_Dreams_II — системный паттерн, не поломка карты); TEAM 1 огра после `0x111;40` — сторона игрока.

**Не установлено**: содержимое 2 исключённых префабов; геометрия BSP-объёмов (только индексы/ORIGIN); звуки реплик `ds02_*`; точная роль `robbiz`/`bmbr_ph` без путей из `.xw`.

**Ремейк** ([TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs)): #351 требует и расходует ключ по явному флагу Use, как в оригинале; USE_RPGOBJECT сам по себе этот флаг не включает (решение 5.9.6). DELAY −1/Once/WaitSpawn/`0x100B`, пауза `0x1`, `trigger_destroy` без имени, импульс эмиттерам — покрыты кодом. Существенных расхождений для сценариев этой карты статическим разбором не выявлено; runtime-паритет не доказан.

## Проверки (предложенные, здесь НЕ выполнены)

1. **Ключ**: старт без ключа → коснуться #381 — стук `rattledoor`; подобрать ключ #207 → Use #351 → `cv_door1` открыт, #381 удалён (повторного стука нет).
2. **Ворота**: коснуться #298 до #296 — стук `met_rattle01c`; коснуться #296 → ворота #297 играют, повторное касание #298 невозможно (удалён).
3. **Лестница**: коснуться #263 → `lad_ch` появляется, t0.5 `lad_dn` разрушается; альтернатива: обойти к #270 → `lad_ep` удалён, лестница падает сразу.
4. **Маркус**: ранить #373 → речь #372 (реплики, снятие неуязвимости t2), включаются 5× `mrc_hnt_tr`; коснуться #349 → потолок `mrc_trp_ep`; убить Маркуса → `winner_ep` (реплика `narre`, спавн `endportal`), #281 удалён.
5. **Огр**: убить #374 и #509 → #367 активен; Use → анимация развязывания, команда 1; убить #370 до/после → `ogrondie_ep` → провал `0x128;$game;0`.
6. **Бочка**: Use #335 → через ~5 с двойной взрыв, `barr_dn` разрушен, модель `boombarrel` удалена; альтернатива: дойти до #366 — подрыв без Use, #335 удалён.
7. **Развилки**: коснуться #317 раньше #314 → #314 удалён, `vagch_chz` #516 появляется напрямую; коснуться #318 раньше #342 → засада `trg_amb_ep` не стартует.

## Ссылки

Выгрузка и сценарий: [Celadia_Village_D.json](../../analysis/work/muse-levels/worlds/Celadia_Village_D.json), [Celadia_Village_D-scenario.txt](../../analysis/work/muse-levels/worlds/Celadia_Village_D-scenario.txt); реестр: [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) (`*d_m2`), [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg) (`*Ai_Special_Marcus`); теория: [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md), [ai.md](../../analysis/gameplay/ai.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), [character.md](../../analysis/gameplay/character.md), [game.md](../../analysis/gameplay/game.md), [rpg.md](../../analysis/gameplay/rpg.md), [paths.md](../../analysis/formats/paths.md), [level-objects.md](../../analysis/formats/level-objects.md), [physics.md](../../analysis/engine/physics.md), [server.md](../../analysis/engine/server.md); ремейк: [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs). Адреса: GC:1006C8D0/1006CC10/1006D240 (триггер/USE), GC:1006B7A0 (destroy), GC:1001CA10/10019150 (путь/пауза), GC:100222C0 (mergedsolid), GC:1003FEF5 (конец испытания), GW:100BC3F5 (фильтр SERVERFLAGS).
