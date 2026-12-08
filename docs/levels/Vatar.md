# Vatar

Финальная миссия светлой кампании: арена босса Vatar. Источник: `Sbz1/Worlds/Vatar.XW`, имя мира `Portal of Caos` (так в данных, #0).

- Роль: **миссия** (подтверждено). [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) `l_m14`: `*location ArkMoor`, `*type mission`, `*map Vatar`, награда `special:unlockdarkcampaign, special:quittomenu, character:golem`, ролик победы `l_sb5, l_endcredits`. Это последний уровень света.
- Старт: один [info_player_start](../../analysis/gameplay/world.md) #73 `(0,-4544,-88)`, рядом триггеры #260/#275.
- Цель: убить Vatar (#45). Его `AI_EVENT_ON_DIE0 = 0x110;endgame;1;` запускает путь #495, который через 3 с шлёт `0x128;$game;1` — победа ([game.md](../../analysis/gameplay/game.md)). Отдельных выходов/чекпоинтов нет.
- `SERVERFLAGS`/`DIFFICULTY`: ключей нет ни у одного из 388 объектов (проверено сканом выгрузки) — фильтрация спавна не применяется, сложность из класса.
- Связанные шаблоны: `Ai_Special_Vatar` ([Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg), 3500 HP, `ai_type/ai_behaviour Vatar`), оружие [TplVatar.xrg](../../analysis/work/muse-levels/registry/TplVatar.xrg), скелеты `AI_SKELETON_L8`, личи `AI_LICH_L3`, союзник `AI_SPECIAL_JASINDRA`.

## Перепись

Всего 519 объектов, удержано 388. Исключены из разбора: `light` 126, `prefab` 5 (корневые; их вложенные триггеры не разворачивались). Явных `trigger*`: **50** (индексы ниже — нулевые индексы ORIGINAL OBJECTATTRIBS).

| Класс | N | Роль на карте |
|---|---|---|
| engine_path | 188 | Таймлайны, двери, точки телепорта |
| character | 48 | Vatar, Jasindra, скелеты, личи |
| trigger_ext | 41 | Переключатели, реле, засады |
| sound | 25 | Точечные звуки (часть — одноимённы путям) |
| model | 23 | Щит, телепорт-эффекты |
| item | 13 | Подбор (без связи с триггерами) |
| ext_model | 13 | Декоративные модели |
| dynamic | 6 | Подвижные части |
| static | 6 | Статика |
| trigger_teleport | 5 | Телепорты игрока |
| mergedsolid | 5 | Блокеры, телепорт-эффекты |
| trigger_damage | 4 | Зоны урона |
| info_teleport_destination | 4 | Цели телепортов |
| func_userportal | 3 | Порталы видимости у дверей |
| worldspawn | 1 | Корень мира |
| info_intermission | 1 | Камера финала |
| worldsky | 1 | Небо |
| info_player_start | 1 | Старт игрока |

Коды сообщений на карте (подробно — [objects.md](../../analysis/gameplay/objects.md)):

| Код | Имя | Роль здесь |
|---|---|---|
| 0x110 | IMPULSE | Запуск путей/дверей/эффектов |
| 0x111 | Команда ИИ | Тип 120 — телепорт-точки Vatar |
| 0x100B | SPAWN | Снятие WaitSpawn |
| 0x30 | DESTROY | Удаление блокеров/реле |

Формат `КОД;ЦЕЛЬ;P0;СТРОКА`; цели без `$` бьются по `TARGETNAME` без учёта регистра, дубли получают все. `RESOURCEDATA` у путей — номер пути в `.xw`, не координата.

## Каталог триггеров

Умолчания `trigger_ext` — из класса ([objects.md](../../analysis/gameplay/objects.md)): `INTERSECTIONFLAGS=CHARACTER`, `TRIGGERFLAGS=0`, `HITPOINTS=5`, без `Once` — повторный. `PHYSMODEL`/`ACTIVE`/`MODE`/`WAIT`/`Random`/`INTERSECTOBJECTS`/`TARGETS`/`USE_RPGOBJECT` ни у одного триггера карты нет (проверено сканом ключей). Все 50 имеют `BSPMODELINDEX` и `ORIGIN`.

### Двери и «лица» (открытие проходов)

- **#50 `bdoor1_t`** — trigger_ext, BSP#6 @ 0,-832,-248. Касание Player; `WaitSpawn` — до активации молчит. Активация: `0x100B;bdoor1_t;0` от пути #389. → `0x110;bdoor1_1;1`, `0x110;bdoor1_2;1`, `0x110;bdoor1_3;1` (#47/#48/#49, створки/эффекты двери). Повторный.
- **#70** (безымянный) — trigger_ext, BSP#10 @ 0,-2136,-212. Касание Player. → `0x110;d_face1;1` (#71). Повторный.
- **#169 `first_d_t`** — trigger_ext, BSP#13 @ 0,-3200,44. Касание Player; `WaitSpawn`, активация `0x100B;first_d_t;0` от #263 `open_f_d_s`. → `0x110;d_face2;1` (#170). Повторный.
- Пути #71/#170 (`AutoReset`, без BSP): `TIMEDMESSAGE 0;0x110;d_face1a/2a;2` — дёргают дверные полотна #68–69/#166–167 (те — `GamePhysics+AutoReset+AutoReverse+BlockNav`, озвучка `door_*`).

### Разрушаемые реле щитов (бьются только Special-уроном)

Фильтр урона (применение правила [objects.md](../../analysis/gameplay/objects.md) к данным): засчитывается урон > `MINDAMAGE`=1 с пересечением `SPECIALDAMAGE=Special`; превышение `MAXDAMAGE`=1 при `MAXDAMAGETYPE` по умолчанию (0) срезается до 1. Итого #191 держит 24, #211/#229 — по 21 результативному попаданию Special. `INTERSECTIONFLAGS=0` — касаний нет, только урон/импульс. `AUTOTARGETNAME` (§Ltarget_l_vatar_*) — цели автоприцела.

- **#191 `bltrig`** — trigger_ext, BSP#14 @ -28,-1147.5,200. `Destroyable+WaitSpawn`, HP 24. Активация: `0x100B;bltrig;0` от #234 `shield_off`. `MESSAGE_DAMAGED0 = 0x110;blm;1` → оба `blm` (#187 с таймлайном взрыва + #192 со звуком). При HP 0 — срабатывание и самоудаление.
- **#211 `hstrig2`** — trigger_ext, BSP#18 @ -3.6,-2556,477. `Destroyable`, HP 21, активен сразу. `MESSAGE_DAMAGED0 = 0x110;hsit2;1` → оба `hsit2` (#212 звук/вспышка, #213 таймлайн → `str_2`).
- **#229 `hstrig`** — trigger_ext, BSP#19 @ 0,-4880,575. `Destroyable`, HP 21. `MESSAGE_DAMAGED0 = 0x110;hsit;1` → оба `hsit` (#216 звук/вспышка, #228 таймлайн → `hsit_skells` + `str_1`).

### Зоны урона

- **#236** — trigger_damage, BSP#23 @ 0,-2640,-188. Безымянный. `DAMAGE` наслед./20, тип наслед. Маска класса `PICKUP|CHARACTER`.
- **#237** — trigger_damage, BSP#24 @ 0,-1648,-520. `DAMAGE=100`.
- **#238** — trigger_damage, BSP#25 @ 0,-368,-408. `DAMAGE` наслед./20.
- **#239** — trigger_damage, BSP#26 @ -4,-4140,-236. `DAMAGE=200`.
- Остальные ключи (`DAMAGETYPE`, `HITSPERSECOND`) отсутствуют — значения из класса; импульсов на `TARGET` у класса нет.

### Платформа и телепорт-точки Vatar

- **#241** (безымянный) — trigger_ext, BSP#27 @ -416,-1776,-64. Касание Player, `DELAY=1` (задержка и перезарядка 1 с; `MESSAGE_DELAYED` нет — отложенная часть пуста). → `0x110;plat1;1`. **Адресат `plat1` не найден в индексе TARGETNAME** в границах разбора (в исключённые префабы не заглядывали) — видимого эффекта нет. Повторный.
- **#244** (безымянный) — trigger_ext, BSP#28 @ 0,-1876,-240. Касание Player, `Once` (с нулевой задержкой удаляется после первого срабатывания). → `0x111;Vatar;120;ADDPOINTS;tele1..tele12` (все 12 точек #252/#246/#247/#253/#248/#249/#250/#245/#242/#243/#319+518/#325), `0x111;Vatar;120;PLATTFORMPOINTS;tele1;tele4;tele4a;tele4b`, `0x111;Vatar;120;TELEPORTTIME;2;3`. Главная настройка телепортов босса ([ai.md](../../analysis/gameplay/ai.md)).
- **#251** (безымянный) — trigger_ext, BSP#29 @ 36,-2252,220. Касание Player, `TRIGGERFLAGS=0`. Только `MESSAGE_INSTANT1 = 0x111;Vatar;120;ONPLATTFORM` (записи `INSTANT0` нет — уходит одна запись). Повторный.

### Катсцены и спавн

Без `INTERSECTIONFLAGS` — маска наслед./`CHARACTER` (срабатывают от персонажей, включая игрока). Без `TRIGGERFLAGS` — повторные.

- **#260** — trigger_ext, BSP#30 @ 3.4,-4542.6,-64. → `0x110;cam_vat1;1` (#266, ролик: `0x1008;$activator`, реплика `Main\Vatar:8`, `0x100C` 100/101/102, звук `vat_roar01`, → `cam_vat2`).
- **#275** — trigger_ext, BSP#32 @ 0,-4544,-40. → `0x110;spawn_vat;1` (#276, появление Vatar: эффекты `tele_eff2`, `0x111;vatar;15;1/0` призрак вкл/выкл, `0x111;vatar;16`, снос `vatarblock`, реплика `Main\Vatar:3`, показ щита `0x1012;vatarsheild;1`, через 5 с `start_tele_t`); → `0x101a;$game;0;VATARSPAWN` — **без эффекта: обработчика 0x101A у объекта игры нет** ([game.md](../../analysis/gameplay/game.md)).
- **#313** — trigger_ext, BSP#36 @ -8,-2520,-216. Касание Player. → `0x110;spawn_3;1` (#307, эффект + через 7 с `0x100B;spawn_s3;0` и снос себя).
- **#361/#362** (безымянные) — trigger_ext, BSP#39/#40 @ ±336,-3560,384. → `0x110;start_tele_E/W;1` (#359/#360: `ADDPOINTS up_t1..3 / up_t4..6`, #353–358).

### Телепорты игрока

Класс переносит с сохранением позиции/поворота относительно триггера ([objects.md](../../analysis/gameplay/objects.md)).

- **#321** — trigger_teleport, BSP#37 @ 688,-1040,-216. `TARGET=sigetele` → #322 (0,-2256,192).
- **#350** — trigger_teleport, BSP#38 @ -672,-3616,-32. `TARGET=telly1` → #352 (-400,-3344,336).
- **#365** — trigger_teleport, BSP#41 @ 672,-3616,-32. `TARGET=telly2` → #363 (368,-3344,336).
- **#384** — trigger_teleport, BSP#47 @ 0,-3328,2416. `TARGET=telly3` → #383 (0,-4224,-56). `PARENT=spawn_p3` (#386).
- **#458** — trigger_teleport, BSP#61 @ 304,-1328,-120. `TARGET=sigetele` → #322 (дубль #321 с другой точки).

### Vatar: доводка телепортов

- **#456** (безымянный) — trigger_ext, BSP#60 @ 0,-4076,324. Касание Player, `Once`. → `0x111;vatar;120;TELEPORTTO;vat_mess` (#455, голый `ENGINE_PATH`-маркер @ 0,-3680,336 без таймлайна — проверено в JSON).

### Засады скелетов (SkelFx*): триггер → эффект → `0x100B` → скелет

Общий шаблон (данные): триггер `Once` + касание Player → путь `SkelFx*` (`GamePhysics`: `TIMEDSOUND forc_magicc03b`, через 1 с `0x100b;Skel*;1`) → персонаж `WaitSpawn`/`TEAM 1` появляется. Триггеры с `WaitSpawn` (#412/#418/#483/#486) активируются смертью другого скелета (`ON_DIE → 0x100B;<триггер>;0`), т.е. вторая волна открывается убийством первой. Ниже: триггер → цель → скелет.

Верхняя арена (триггеры безымянные; пути #370/#373/#376/#379/#382):

- **#368** BSP#42 @ -232,-3672,376 → `SkelFx1` → Skel1 #369.
- **#371** BSP#43 @ 232,-3672,376 → `SkelFx2` → Skel2 #372.
- **#374** BSP#44 @ 224,-3924,376 → `SkelFx3` → Skel3 #375.
- **#377** BSP#45 @ -224,-3924,376 → `SkelFx4` → Skel4 #378.
- **#380** BSP#46 @ 0,-4096,376 → `SkelFx5` → Skel5 #381.

Север (пути #405/#407/#410/#414/#417/#420):

- **#403** BSP#50 @ -640,-3988,-24 → `SkelFxN1` → SkelN1 (#404 и дубль #416 — импульс будит оба).
- **#406** BSP#51 @ 640,-3988,-24 → `SkelFxN2` → SkelN2 #408 (его смерть включает #412).
- **#409** BSP#52 @ -32,-3988,-24 → `SkelFxN3` → SkelN3 #411 (его смерть включает #418).
- **#412 `SkelFxNT4`** BSP#53 @ -640,-4628,-24, `Once+WaitSpawn` → `SkelFxN4` (#414) → SkelN4 #413.
- **#415** BSP#54 @ 608,-4628,-24 → `SkelFxN1` (повтор цели #403; имя несут оба пути #405 и #417 — срабатывают оба).
- **#418 `SkelFxNT5`** BSP#55 @ 32,-4340,-24, `Once+WaitSpawn` → `SkelFxN5` (#420) → SkelN5 #419.

Низ/вход (пути #427/#430/#433/#462/#465/#468/#473):

- **#425 `SkelFxDT1`** BSP#56 @ -16,-1796,-248 → `SkelFxD1` → SkelD1 #426.
- **#428 `SkelFxDT2`** BSP#57 @ 368,-1796,-248 → `SkelFxD2` → SkelD2 #429.
- **#431 `SkelFxDT3`** BSP#58 @ 784,-2100,-216 → `SkelFxD3` → SkelD3 #432.
- **#460 `SkelFxDT4`** BSP#62 @ -352,-1796,-216 → `SkelFxD4` → SkelD4 #461.
- **#463 `SkelFxDT5`** BSP#63 @ -784,-1780,-72 → `SkelFxD5` → SkelD5 #464.
- **#466 `SkelFxDT6`** BSP#64 @ -752,-1364,-72 → `SkelFxD6` → SkelD6 #467.
- **#471 `SkelFxDT7`** BSP#65 @ -4,-1328,-104 → `SkelFxD7` → SkelD7 #472.

Зал Vatar (пути #476/#479/#482/#485/#488/#491/#494):

- **#474 `SkelFxVT1`** BSP#66 @ -4,-288,-248 → `SkelFxV1` → SkelV1 #475; плюс `0x110;VatarAdScript;1` (#517: `CLEARPOINTS`, `last_vat`, через 1 с `TELEPORTTO;tele9`).
- **#477 `SkelFxVT2`** BSP#67 @ -4,-112,-168 → `SkelFxV2` → SkelV2 #478.
- **#480 `SkelFxVT3`** BSP#68 @ -4,192,-8 → `SkelFxV3` (#482, но он будит **SkelV2**, см. особенности).
- **#483 `SkelFxVT4`** BSP#69 @ 276,0,8, `Once+WaitSpawn` (включается смертью SkelV7 #493) → `SkelFxV4` → SkelV4 #484.
- **#486 `SkelFxVT5`** BSP#70 @ -212,-208,8, `Once+WaitSpawn` (включается смертью SkelV6 #490) → `SkelFxV5` → SkelV5 #487.
- **#489 `SkelFxVT6`** BSP#71 @ -180,-552,8 → `SkelFxV6` → SkelV6 #490.
- **#492 `SkelFxVT7`** BSP#72 @ 156,-552,8 → `SkelFxV7` → SkelV7 #493.

Таймерный спавн:

- **#397** (безымянный) — trigger_ext, BSP#49 @ 20,-476,-220. Касание Player, `Once`. Только `MESSAGE_INSTANT1 = 0x110;SkelFxU57_tv;1` (#502: на 40/90/130 с будит SkelU5v/U6v/U7v #496/#498/#497; смерти U5v/U6v перезапускают #502 — цикл). Не путать с #444 `SkelFxU57_t` (U5–U7 + `TELEPORTTO;tele4b`, запускается из #187 `blm`).

## Цепочки

- Старт → #275 → `spawn_vat` → Vatar в мире, щит показан, точки `s_t1..s_t11` (#292 `start_tele_t`). Параллельно #260 → `cam_vat1` → `cam_vat2` → `startcut2` (затемнения `0x12a ±1000`, `tele_eff`).
- #244 (Once) → 12 точек + точки платформы + `TELEPORTTIME;2;3`; #251 держит `ONPLATTFORM`; #361/#362 добавляют `up_t*`; #456 уводит босса на `vat_mess`; #474 (`VatarAdScript`→`last_vat` #393) в конце переводит на `tele10*`+`tele9`.
- Щиты: урон Special по `hstrig`/`hstrig2` → `hsit`/`hsit2` → `str_1`/`str_2` (звуки `sma_*`/`smb_*`, снос `sa_*`/`sb_*`, `shield_off` #234) → `shield_off` гасит лучи `enbeams*`, включает `bltrig`; урон по `bltrig` → `blm` → `bsprep` (сносит `blp_*`, `bhit`, `vh1`, `vatarsheild`; `0x100d;vatar;0`, `0x111;vatar;7;100`, `0x100c;vatar;61`) → `bdoor1_t_s` #389 (сносит `door_block3`/`phys_f_d3`, `CLEARPOINTS`, `TELEPORTTO;tele11`) + включает #50 → двери `bdoor1_*`.
- Скелеты сюжета: #313 → `spawn_3` → скелет `spawn_s3` → его смерть → `spawn_4` (лич `spawn_s4`) → смерти → `spawn_5`+`spawn_6` → их смерти → `door_block2_s` #314 (сносит `door_block2`/`phys_f_d2`). Ветка `str_1` → `spawn_skell_s` → `spawn_skell_tur` (Vatar к точке тура, реплики, `spawn_1/2/3n`, возврат на `tele9`).
- Двери-лица: `open_f_d_s` #263 (из `str_1`) сносит `door_block`/`phys_f_d`, включает #169 → #170 → полотна `d_face2a`; #70 → #71 → `d_face1a`.
- Финал: смерть Vatar → `endgame` #495 → `0x128;$game;1` победа. Jasindra (#265, `ON_SPAWN → jas_sp`) участвует в `cam_vat2` (реплика 109, `f6_painmed`).

## Проблемы, особенности, ремейк

- Данные: `SkelFxV3` (#482) будит `SkelV2`, а не `SkelV3`; отправителя `0x100B;SkelV3` в выгрузке нет — скелет #481, видимо, никогда не появляется. Особенность данных оригинала.
- Данные: `plat1` (#241) и `bdoor1` (путь #4 `camera`, t=54) отсутствуют в индексе TARGETNAME в границах разбора; префабы не проверялись — не объявляю сломанным, фиксирую необнаруженных адресатов.
- Данные: #389 шлёт `0x111;;120;ADDPOINTS;tele11` с пустой целью — т.е. себе (`engine_path`), у которого ИИ-обработчика нет; вероятный no-op (вывод).
- Данные: #502 + `ON_DIE` #496/#498 образуют цикл перезапуска спавна U5v/U6v — фарм скелетов до убийства U7v (вывод из данных).
- Проверено по коду (доки): `0x101A` без обработчика ([game.md](../../analysis/gameplay/game.md)); семантика `Once`/`WaitSpawn`/`Destroyable`, фильтров урона, `0x100B` ([objects.md](../../analysis/gameplay/objects.md)); телепорт-точки Vatar тип 120 ([ai.md](../../analysis/gameplay/ai.md)). Точечных чтений `.c/.asm` для этой карты не потребовалось.
- Ремейк: `TriggerExtObject` ([TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs)) моделирует те же флаги (`Once`, `Random`, `Destroyable`, `Waitspawn`), `MESSAGE_DAMAGED` и `DELAY` — расхождений, ломающих сценарии карты, в прочитанном объёме не видно; поведение `Vatar = 77` зарегистрировано в [AiConfiguration.cs](../../src/Reclave.Game.Server/AI/AiConfiguration.cs). Полнота босс-логики (тип 120) статическим разбором не доказывается. Р15: баг `SkelV3`/`plat1` — чинить только как ошибки данных при переносе, дизайн волн сохранить.

## Проверки (предложены, не выполнены)

1. Старт → шаг вперёд: срабатывают #275/#260, идёт ролик `spawn_vat`, Vatar виден со щитом.
2. Удар обычным оружием по `hstrig2`: счётчик не движется; ударами Special (21+) — запускается `str_2`, гаснет щит.
3. Касание #244 один раз: точки телепорта заданы; повторный вход — тишина (Once, объект удалён).
4. Убийство SkelN2/SkelN3: открываются #412/#418, вторая волна N4/N5 появляется при подходе.
5. Вход в #474: скелет V1 + `VatarAdScript` уводит босса на `tele9`.
6. Убийство Vatar: через ~3 с победа (`0x128;$game;1`), награды `l_m14`.
7. Вход в #241: видимого эффекта нет (`plat1` не найден) — зафиксировать поведение.
8. Ожидание 40+ с после #397: появление SkelU5v; его убийство перезапускает таймер #502.
