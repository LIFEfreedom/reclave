# Mansion_of_Dreams_II

## Источник и роль

- **Файл:** `Sbz1/Worlds/Mansion_of_Dreams_II.XW` (оригинал Enclave). Выгрузка: RawObjects=632, Retained=437 (`analysis/work/muse-levels/worlds/Mansion_of_Dreams_II.json`).
- **WORLDSPAWN #0:** NAME `Mansion of Dreams`, AUTHOR `Gish`, PLAYERS `1`, RESOURCES `Mansion_of_Dreams_II.xrs`, BSPMODELINDEX 0. Других ключей у #0 нет.
- **Роль — подтверждено:** миссия тёмной кампании. Запись `*d_m6` в `Campaign.xrg`: `*location Mansion`, `*type mission`, `*map Mansion_of_Dreams_II`, награда `challenge:d_m7,character:bombardier,gold:350`, ролик победы `d_cs5`. Идётся любым из 8 персонажей, открывает бомбардира.
- **Старт:** #474 `INFO_PLAYER_START` (−156,1664,−776), углы 0,0,180. Других стартов нет.
- **Конец миссии:** только через #416 `endep1`: `1;0x128;$game;1;` (победа, награды). Поражение — смерть героя или 6 с в `fleezone`. Внимание: отправитель к `endep1` в границах разбора НЕ найден (см. «Проблемы»).
- **Не выходы:** #332 `FUNC_USERPORTAL` (`portal_1edm6`) — только отсечение видимости для клиента; #281 `INFO_INTERMISSION` — точка камеры табло.
- **SERVERFLAGS:** ни у одного из 437 объектов ключа нет (проверено по JSON). Разделения по сложности/режиму нет, все объекты общие. SKY: #31 `SKY_INDOOR` (`SKY_EDM6`).

## Перепись

Relevant-классы в retained-выгрузке (437): engine_path 89, model 76, character 56, trigger_ext 55, sound 39, dynamic 34, item 26, ext_model 23, static 8, areainfo 7, mergedsolid 6, fleezone 6, engine_rotate 2, hook_to_target 2, rpg 2, по одному worldspawn, worldsky, info_intermission, func_userportal, info_player_start, darkzone.

Исключено из разбора: light 192, prefab 3 (корневые объекты), template_flora 0. В retained нет messagepipe, messagebranch, relay-объектов, objanim, teleportcontroller, trigger_teleport, trigger_damage, trigger_destroy, trigger_message, чекпоинтов, trigger_changeworld — все 55 явных trigger* это `TRIGGER_EXT → trigger_ext` с цепью `[["TRIGGER_EXT"]]`.

Умолчания trigger_ext (наследуются из класса движка, в .xrg-шаблонов для них нет): INTERSECTIONFLAGS=CHARACTER, TRIGGERFLAGS=0, DELAY=0, IMPULSE=0. Ни у одного триггера нет ACTIVE, MODE, TARGET, IMPULSE, TARGETS, PHYSMODEL, MESSAGE_DELAYED*, MESSAGE_DAMAGED*. Объём везде — BSPMODELINDEX мира (2–168).

Коды сообщений (расшифровка по [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), [character.md](../../analysis/gameplay/character.md), [game.md](../../analysis/gameplay/game.md)):

| Код | Имя | Параметры на карте |
|---|---|---|
| 0x110 | IMPULSE | P0: пути — номер seq+1; 0 — стоп |
| 0x111 | приказ ИИ | P0: 0 сброс, 3/8 след., 14 толчок, 28/30 |
| 0x100B | SPAWN | P0 ≥ 0 — появиться/снять WaitSpawn |
| 0x100C | реплика | P0 — номер реплики диалога |
| 0x30 | DESTROY | удалить адресата |
| 0x31 | PLAY_SND | строка — имя звука в точке |
| 0x1 | пауза пути | ждёт импульс P0 |
| 0x12A | затемнение | P0 мс: >0 в чёрное, <0 из чёрного |
| 0x128 | конец миссии | P0=1 победа → объект игры |
| 0x1008/9 | ScriptOnly | вкл/выкл режима ролика |
| 0x100D/E | неуязвимость/под ИИ | P0 флаг |

Формат записей `КОД;ЦЕЛЬ;PARAM0;СТРОКА`; у 0x110 отправитель — активатор, у остальных — владелец записи. MESSAGE и MESSAGE_INSTANT* уходят вместе в момент сработки, в порядке ключей.

## Каталог триггеров: условия

| # | Имя | Сработка | Объём |
|---|---|---|---|
| 43 | — | Player, повтор | BSP 2, −475 40 495 |
| 44 | — | Player, повтор | BSP 3, −501 40 495 |
| 52 | — | Player, DELAY −1 | BSP 5, −472 −172 264 |
| 55 | — | Player, DELAY −1 | BSP 8, −552 121 508 |
| 126 | gonetr | Player, DELAY −1 | BSP 23, −386 1200 −496 |
| 127 | gonetr | Player, DELAY −1 | BSP 24, −512 1326 −496 |
| 129 | — | Player, Once | BSP 26, −638 1200 −496 |
| 191 | gonetr | Player, повтор | BSP 32, −512 836 −468 |
| 278 | gonetr | Player, повтор | BSP 58, −514 590 −472 |
| 279 | gonetr | Player, повтор | BSP 59, −512 604 −472 |
| 280 | gonetr | Player, повтор | BSP 60, −514 626 −472 |
| 282 | gonetr | Player, повтор | BSP 61, −514 746 −472 |
| 283 | gonetr | Player, повтор | BSP 62, −514 710 −472 |
| 310 | gonetr | Player, повтор | BSP 72, −200 608 −416 |
| 311 | — | Player, Once | BSP 73, −104 608 −408 |
| 312 | gonetr | Player, повтор | BSP 74, −328 608 −432 |
| 333 | — | CHARACTER, повтор | BSP 94, −296 304 −360 |
| 334 | — | CHARACTER, повтор | BSP 95, −296 352 −360 |
| 341 | gonetr | Player, повтор | BSP 96, −392 608 −440 |
| 357 | gonetr | Player, повтор | BSP 105, −232 608 −420 |
| 358 | gonetr | Player, повтор | BSP 106, −296 608 −428 |
| 359 | gonetr | Player, повтор | BSP 107, −360 608 −436 |
| 360 | gonetr | Player, повтор | BSP 108, −424 608 −444 |
| 368 | — | Use, Once | BSP 116, −752 1248 −528 |
| 497 | — | Player, Once | BSP 127, −848 1440 −524 |
| 500 | — | Player, Once | BSP 128, −848 1276 −524 |
| 504 | — | Player, Once | BSP 130, −896 1004 −520 |
| 508 | segat_tri | Use+ключ, Once | BSP 131, −880 636 −588 |
| 513 | — | Player, Once | BSP 134, −880 516 −562 |
| 514 | — | Player, Once | BSP 135, −516 416 −654 |
| 518 | — | Player, Once | BSP 136, −864 824 −744 |
| 523 | — | Player, DELAY −1 | BSP 137, −888 772 −372 |
| 530 | — | Player, DELAY −1 | BSP 139, −848 1256 −372 |
| 535 | — | Player, Once | BSP 140, −112 872 −740 |
| 537 | — | Player, Once | BSP 141, −112 600 −482 |
| 538 | — | Player, Once | BSP 142, −308 368 −360 |
| 545 | — | Player, Once | BSP 143, −532 416 −924 |
| 551 | — | Player, DELAY 3 | BSP 149, −664 1200 −498 |
| 560 | — | Player, Once | BSP 152, −768 1240 −740 |
| 562 | — | Player, Once | BSP 153, −768 1012 −892 |
| 568 | — | Player, Once | BSP 154, −768 1020 −740 |
| 572 | — | Player, Once | BSP 155, −584 1296 −740 |
| 586 | — | Player, Once | BSP 156, −536 1306 −900 |
| 589 | — | Player+Character, DELAY 3 | BSP 157, −768 924 −930 |
| 590 | — | Player+Character, DELAY 3 | BSP 158, −768 1124 −930 |
| 591 | — | Player+Character, DELAY 3 | BSP 159, −648 1308 −930 |
| 592 | — | Player+Character, DELAY 3 | BSP 160, −256 1264 −930 |
| 593 | — | CHARACTER, DELAY 3 | BSP 161, −556 704 −930 |
| 597 | — | Player+Character, DELAY 3 | BSP 162, −832 478 −930 |
| 598 | — | Player+Character, DELAY 3 | BSP 163, −644 416 −930 |
| 602 | — | INTERSECT bombman, Once | BSP 164, −64 704 −224 |
| 603 | playtri | Player, Once+WaitSpawn | BSP 165, −64 704 −228 |
| 605 | hoppsan | Player, DELAY 4 | BSP 166, −880 628 −574 |
| 610 | — | Player, Once | BSP 167, −296 68 −208 |
| 627 | sttrigg | Player, Once+WaitSpawn | BSP 168, −432 1814 −568 |

Примечания: CHARACTER у #333/#334/#593 — умолчание класса (ключа нет), срабатывают от любого персонажа, не только игрока. DELAY −1 — одна сработка, объект живёт. Once при DELAY 0 — самоуничтожение после сработки. #508 требует `pickup_key_rusty_zale` через USE_RPGOBJECT, флаг Use на месте (корректная связка). #602 без INTERSECTIONFLAGS — фильтр только по имени bombman.

## Каталог триггеров: сообщения

| # | Записи | Адресаты |
|---|---|---|
| 43 | 0x110;EDM6_RoofD;2 | #42 |
| 44 | 0x110;EDM6_RoofD;1 | #42 |
| 52 | 0x110;EDM6_Hatchet;1 | #51 |
| 55 | 0x110;EDM6_Closet;1 | #53, #54 |
| 126 | 0x110;FaDoorT_1;1 | #349 |
| 127 | 0x110;FaDoorT_2;1 | #353 |
| 129 | 0x110;MC_Door;1 | #128 |
| 191 | 0x110;backtrap_ep;1 | #348 |
| 278 | 0x110;spike_1ep;1 | #346 |
| 279 | 0x110;spike_2ep;1 | #344 |
| 280 | 0x110;spike_3ep;1 | #345 |
| 282 | 0x110;spike_5;1 | #112, прямо |
| 283 | 0x110;spike_4ep;1 | #347 |
| 310 | 0x110;stairs1_ep;1 | #335 |
| 311 | 0x110;stairs3_ep;1 | #337 |
| 312 | 0x110;stairs5_ep;1 | #339 |
| 333 | 0x110;EDM6_BaseD;2 | #56 |
| 334 | 0x110;EDM6_BaseD;1 | #56 |
| 341 | 0x110;stairs7_ep;1 | #342 |
| 357 | 0x110;stairs2_ep;1 | #336 |
| 358 | 0x110;stairs4_ep;1 | #338 |
| 359 | 0x110;stairs6_ep;1 | #340 |
| 360 | 0x110;stairs8_ep;1 | #343 |
| 368 | 0x110;stoptr_ep;1 | #369 |
| 497 | cawa2_wr;1 + dead_sent;0 | #499,#501 + #587 |
| 500 | 0x100b;cawa0_wr;1 | #529,#531 |
| 504 | 0x100b;strw_we;1 | #505,#506,#522 |
| 508 | S_Door_1;1 + dead_sc;0 | #554,#555 + #588 |
| 513 | 0x100b;sewrat_wr;1 | #511 |
| 514 | 0x100b;snc01_ch;1 | #515,#516 |
| 518 | 0x110;snc02_ep;1 | #519 |
| 523 | 0x100b;brw_wr;1 | #525,#526,#527 |
| 530 | 0x100b;cawa1_wr;1 | #495,#498,#502 |
| 535 | 0x100b;snc03_ch;1 | #536 |
| 537 | 0x110;SewerH;1 | #550 |
| 538 | endportal;0 + bombman;0 | нет + #609 |
| 545 | 0x100b;snc04_ch;1 | #544 |
| 551 | звук rattledoor | себе |
| 560 | 0x100b;new_sew1;0 | #559 |
| 562 | new_sew0 + звук + 01 + 02 | #561, звук, #584,#585, #583 |
| 568 | 0x110;new_sewep;1 | #569 |
| 572 | 0x100b;new_sew3;0 | #571,#573,#574,#575,#576 |
| 586 | new_sew02;0 + 0x30 new_sew01 | #583 + снос #584,#585 |
| 589 | звук ft_water01a | себе |
| 590 | звук ft_water01a | себе |
| 591 | звук ft_water01a | себе |
| 592 | звук ft_water01a | себе |
| 593 | звук ft_water01a | себе |
| 597 | звук ft_water01a | себе |
| 598 | звук ft_water01a | себе |
| 602 | 0x111;bombman;30;$player | #609, плюс #603 |
| 603 | 0x100c;bombman;106 | #609 |
| 605 | 0x100c;gatekea;2 | #606 |
| 610 | bombman_ep;1 + ncgand;0 | #608 + 6 шт. |
| 627 | 0x110;zalefix;1 | #626 |

Полный список именованных `gonetr` (15): 126, 127, 191, 278, 279, 280, 282, 283, 310, 312, 341, 357, 358, 359, 360. Все записи 0x100B/0x100C/0x111 выше — MESSAGE или MESSAGE_INSTANT* (у #538 записи INSTANT1/2, INSTANT0 нет — порядок по ключам сохранён).

## Связанные объекты

- **Двери EDM6:** #42 RoofD (AutoReset+AutoReverse+BlockNav, звуки), #51 Hatchet, #53/#54 Closet (две створки), #56 BaseD (AutoReset+AutoReverse+BlockNav). P0=1 играет seq 0, P0=2 — seq 1.
- **Ловушки-mergedsolid:** #349 FaDoorT_1 + дитя #352; #353 FaDoorT_2 + дитя #356; #186 backtrap + дети #187,#188,#189; #253 spike_1 + дети #255,#266; рычаг #364 spak_3 + #367 (TARGETNAME spak) и крюки #365/#366 (PARENT spak_3). Импульс показывает детей и играет seq P0−1.
- **Таймеры _ep:** stairs #335–#343 (t 0.5/0.7/0 → Stairs_1–8), spike #344–#347 (t 0.2/0.5), backtrap #348 (t 1), stoptr #369 (spak_3; снос gonetr; tr_spawn — нет; стоп axestop), snc02 #519 (спавн + звук), new_sewep #569 (спавн new_sew2).
- **Топоры:** #124/#125 engine_rotate (AutoStart+NeverInterrupt), #362 клинок (DAMAGE 100, AutoStart+Loop+NeverInterrupt), #363 зацикленные стоны.
- **Канализация:** #550 SewerH → `0x30;phys_hatchet;1` (снос коллизии #361); #554/#555 S_Door_1 → `0x30;sewd_ph;0` (снос #509).
- **Зал:** #491 AI_SPECIAL_ZALE2 (WaitSpawn, IMMUNE+PAUSE, SKILL 75, HP 250, DROPITEM ключ, ON_DIE → segat_tri); свита #477,#482,#493,#494 AI_WRAITH_L1 (WaitSpawn, TEAM 0); #486 spawnwrth (t3 спавн свиты); #487/#490 zaleboss_ep (спавн + реплика 185); #480 zb_steer (ролик 8.75 с); #476 zb_pl_ep (игрок следует по пути); #481 zb_cam (ScriptOnly); #475/#483/#496 zb_particles; #626 zalefix (затемнение + пуск); #628 pl_pusher (толчок 14;5); #614 ZalleCam (без отправителя).
- **Финал:** #609 AI_BOMBARDIER_L3 bombman (WaitSpawn, PAUSE, Berserker); #608 bombman_ep (приказы 3, 30, реплика 105, сброс); #601 endbom (пять пауз 0x1 + приказ 28); стая ncgand #540,#541,#542,#611,#612,#613 (ON_DIE → endbom; #540 ещё ON_INJURED → сброс стаи).
- **Засады:** wraith cawa0 #529,#531; cawa1 #495,#498,#502; cawa2 #499,#501; strw #505,#506,#522; sewrat #511; brw #525–527 (без WaitSpawn — активны сразу); tbw_ra_ch #417,#419,#420 (WaitSpawn, спавнера нет); gh #409–413 (без имён, активны). Ночные ползуны: snc01 #515,#516; snc02 #520,#521,#532,#533,#534; snc03 #536; snc04 #544; new_sew0 #561; new_sew1 #559; new_sew2 #570; new_sew3 #571,#573–576; new_sew01 #584,#585; new_sew02 #583. Трупы: #587 dead_sent, #588 dead_sc (SpawnDead+NonPushable).
- **Предметы:** #553 фолиант (`pickup_tomeofsouls`, ONPICKUP → sttrigg) у старта; #510 факел (ONPICKUP → реплика 52 pickt); зелья, монеты, камни — без событий.
- **Диалоги:** #604 pickt (`lm01`), #606 gatekea (`dm06`).
- **Зоны:** areainfo 7 (gh_ainf #408, tbw_ra_ar #418, ww_a_info #478, cawa_ainf #485, str_ainf #503, sewrat_ainf #512, bdw_ainf #524); fleezone 6 (#372–377, z=352); darkzone #629.
- **Без отправителя в границах разбора:** #607 zalekey_ep (снос hoppsan), #416 endep1 (победа), #427 grs_goblin1 (звук), #404 spiralkey64 (модель ключа). Без владельца: tr_spawn, endportal, soulbook.

## Цепочки

1. **Интро Зала.** Старт #474 → подбор фолианта #553 → `0x100b;sttrigg;0` → #627 → #626 (затемнение 150 мс, t0.2 пуск) → #480 zb_steer: t0 ScriptOnly+AI игроку, пуск zb_pl_ep/zb_cam/zb_particles; t1 zaleboss_ep (спавн Зала, реплика 185); #475 t1 → #486 t3 спавн 4 wraith; t7 затемнение 1000; t8 idle-скорость 8, снятие неуязвимости Зала, сброс свиты, проявление 300; t8.1 возврат управления; t8.15 pl_pusher толкает игрока; t8.75 сброс Зала в бой.
2. **Ключ и ворота.** Смерть Зала → DROPITEM `pickup_key_rusty_zale` (+ холостой `0x100b;segat_tri;1`) → Use ключа в #508 → S_Door_1 открывается со сносом sewd_ph + появляется труп dead_sc. Реплика-призрак: #605 hoppsan шлёт `0x100c;gatekea;2` каждые 4 с, пока игрок рядом.
3. **Ловушки коридора.** Касание → _ep-таймеры → spike/stairs/backtrap/FaDoor играют seq 0. Рычаг #368 (Use) → stoptr_ep: дёргает spak_3, уничтожает все 15 gonetr (`0x30;gonetr;1`), шлёт в пустоту tr_spawn, останавливает axestop. #311 (stairs3, Once, без имени) зачистку переживает.
4. **Двери особняка.** RoofD/BaseD — двусторонние (P0 2/1 с двух сторон); Hatchet/Closet — одноразовые (DELAY −1); MC_Door — Once + дребезг rattledoor #551 (DELAY 3, повтор).
5. **Канализация.** Проходные Once-триггеры поднимают wraith-стаи и трупы; люк SewerH #537 сносит свою коллизию; snc01–04 и new_sew0–3 поднимают ползунов (у части ON_SPAWN — звуки nc_special*); #586 добивает: спавн new_sew02 + `0x30` снос new_sew01.
6. **Финал бомбардира.** #610 → bombman_ep (подводка: следование, взгляд, реплика 105, сброс) + спавн стаи ncgand → #538 → спавн bombman (+ пустой endportal) → смерти ползунов → endbom: пять пауз 0x1 требуют пять импульсов → приказ 28 гонит бомбардира в точку endbom → #602 (INTERSECT bombman) → взгляд на игрока + активация playtri → #603 → реплика 106. Ранение #540 будит всю стаю (приказ 0).
7. **Победа (разрыв).** #416 endep1 готов: endfv-частицы + soulbook (нет) + `0x128;$game;1`. Отправителя к endep1 в retained-выгрузке нет — цепь обрывается; возможен запуск из исключённых префабов (вне разбора).

## Проблемы и расхождения

- **Данные:** endep1 (#416) — единственный отправитель 0x128, сам без отправителя; tr_spawn, endportal, soulbook — без владельцев; zalekey_ep, grs_goblin1, spiralkey64, tbw_ra_ch — без отправителей/спавнеров в границах разбора. Отсутствие в отфильтрованной выгрузке не доказывает отсутствие в исключённых префабах.
- **Вывод:** победа недостижима средствами retained-объектов; hoppsan повторяется бесконечно (DELAY 4 без Once, снощик-сирота); #311 переживает зачистку gonetr; spike_5 срабатывает напрямую без _ep; brw_wr спавнится лишний раз (уже активны); endbom требует 5 смертей из 6.
- **Проверено по оригинальной функции:** `0x100b;segat_tri;1` по смерти Зала — no-op (у #508 нет WaitSpawn, [objects.md](../../analysis/gameplay/objects.md)); паузы 0x1 в endbom — счётчик импульсов (`GC:10019150`); USE-цепь #508 корректна (флаг Use + ключ); 0x1008/0x1009 — ScriptOnly (ремейк подтверждает семантику).
- **Не установлено:** умолчания AXIS/SPEED у #124/#125; остановит ли `0x110;axestop;0` роторы с NeverInterrupt без loop; поведение 6-го импульса в endbom; TEAM 0 свиты Зала — союзники или недосмотр (у остальных wraith ключа TEAM нет).
- **Ремейк:** [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs) покрывает DELAY −1, Once, WaitSpawn, INTERSECTOBJECTS, USE_RPGOBJECT; [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs) — ScriptOnly 0x1008/0x1009. Существенных расхождений для сценариев этой карты не выявлено; статическим разбором parity не доказывается. #508 требует и расходует ключ по явному флагу Use, как в оригинале; USE_RPGOBJECT сам этот флаг не включает (решение 5.9.6).

## Проверки (предложены, не выполнены)

1. **Интро:** старт → взять фолиант → войти в #627. Ожидание: затемнение, камера едет, в t8.15 толчок, Зал и 4 wraith активны, управление возвращено.
2. **Ключ:** убить Зала → ключ в дропе → Use у #508. Ожидание: S_Door_1 открыта, sewd_ph удалён, труп dead_sc лежит.
3. **Рычаг:** Use #368. Ожидание: spak_3 движется, 15 gonetr удалены (#311 жив), топоры остановлены, шипы/ступени больше не стреляют.
4. **Двусторонняя дверь:** пройти #333→#334 и обратно. Ожидание: BaseD получает P0 2 затем 1 (и наоборот); проверить отсутствие дёрганья.
5. **Счётчик стаи:** убить 5 из 6 ncgand. Ожидание: после 5-й смерти bombman идёт в точку endbom; вход бомбардира в #602 будит playtri; вход игрока в #603 — реплика 106.
6. **Сироты:** поиск отправителей endep1/zalekey_ep/tbw_ra_ch в полном .xw включая префабы. Ожидание: подтвердить внешнее управление или признать разрыв.

## Ссылки

- Выгрузка: `analysis/work/muse-levels/worlds/Mansion_of_Dreams_II.json`, сценарий `analysis/work/muse-levels/worlds/Mansion_of_Dreams_II-scenario.txt`.
- Реестр: `analysis/work/muse-levels/registry/Campaign.xrg` (*d_m6), `Tpl_AICharacters.xrg` (*Ai_Special_Zale2* → *Ai_Zale*), `TplCharacters.xrg`.
- Теория: [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), [character.md](../../analysis/gameplay/character.md), [game.md](../../analysis/gameplay/game.md).
- Ремейк: [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs).
- Адреса: срабатывание `GC:1006C8D0`, тик `GC:1006C750`, импульс пути `GC:1001CA10`, пауза `GC:10019150`, mergedsolid `GC:100222C0`, персонаж `GC:10152EE0`, OnImpulse `GC:100AD750`, EndChallenge `GC:1003FEF5`.
