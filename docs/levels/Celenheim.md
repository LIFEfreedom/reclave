# Celenheim

## Карта и роль

- Источник: `Sbz1/Worlds/Celenheim.XW`, имя мира `Celenheim Castle`, автор `Gish`, `PLAYERS 1`, ресурсы `Celenheim.xrs` (данные: [Celenheim.json](../../analysis/work/muse-levels/worlds/Celenheim.json), компакт: [Celenheim-scenario.txt](../../analysis/work/muse-levels/worlds/Celenheim-scenario.txt)). Индексы ниже — ObjectIndex в ORIGINAL OBJECTATTRIBS с нуля.
- Роль — **миссия тёмной кампании** (подтверждено): запись `d_m13` в [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg): `location Celenheim`, `type mission`, `map Celenheim`, музыка `light_01_a/b`, победа ведёт в ролики `d_sb5,d_endcredits`, награда `character:stonegnome,special:quittomenu`. Записи `l_cs01/l_cs02` с `location Celenheim` — ролики на картах `csl01/csl02`, не этот `.xw`.
- Старт: один [INFO_PLAYER_START](../../analysis/gameplay/game.md) #34 в `(-480,-416,-664)`, углы `0,0,90`. Выходов-порталов миссии и `trigger_changeworld` нет; победа — `0x128;$game;1` в конце EndCut-линейки (#331), поражение — смерть (чекпоинтов нет) или 6 с в `fleezone` (побег, результат 3). Правила — [game.md](../../analysis/gameplay/game.md).
- `SERVERFLAGS`: ни у одного объекта ключа нет (проверено по JSON) — gating по сложности отсутствует, всё появляется на любой сложности. `DIFFICULTY` на ИИ не влияет ([ai.md](../../analysis/gameplay/ai.md)).
- Цели (вывод из цепочек): зачистить замок, взять ржавый ключ у `ass_end_ch`, открыть ворота 05, пережить призыв Шестерых и речь Айлиндель, ранить её (замена на боевого клона), открыть финал рычагом и убить клона.

## Перепись

- Всего 346 объектов, удержано 284; исключены из выгрузки 62 корневых `light` (свет не входит в разбор; факелы-модели `LIGHT_STANDBOWL*` вне сценария). Классы удержания: `worldspawn` 1, `worldsky` 1, `trigger_ext` 33, `engine_path` 124, `model` 66, `func_userportal` 5, `fleezone` 3, `info_player_start` 1, `mergedsolid` 3, `dynamic` 8, `item` 11, `character` 17, `static` 4, `teleportcontroller` 1, `emitter` 1, `sound` 3, `rpg` 2.
- Явных `trigger*`: **33**, все — `TRIGGER_EXT` напрямую (TemplateChain `TRIGGER_EXT`, наследования нет; в [Templates.xrg](../../analysis/work/muse-levels/registry/Templates.xrg) шаблона триггера нет). Других семейств (`trigger`, `trigger_message/destroy/damage/teleport`, чекпоинты) и реле (`messagepipe/messagebranch/system/objanim`) на карте нет. `TARGETNAME` есть у 6 из 33 (#60, #234, #313, #316, #322, #344), остальные безымянны.
- Умолчания класса — из [objects.md](../../analysis/gameplay/objects.md): `INTERSECTIONFLAGS` по умолчанию `CHARACTER`, `DELAY` 0, `TRIGGERFLAGS` 0. Без `BSPMODELINDEX` триггеров нет; все объёмы — BSP (`BSPMODELINDEX` 1–106).

## Каталог триггеров

Формат строк: `КОД;ЦЕЛЬ;PARAM0;СТРОКА`, таймлайны: `t;КОД;ЦЕЛЬ;PARAM0;СТРОКА`. Коды — [objects.md](../../analysis/gameplay/objects.md), ИИ-приказы — [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), таймлайны/`0x1`/`JUMP` — [world.md](../../analysis/gameplay/world.md).

### Двусторонние двери 01–04, 06

Одинаковые настройки: без флагов/задержки/имени; повтор каждый тик уведомлений. #2–#23 ловят любой `CHARACTER` (ключ не задан, умолчание класса), #93/#94 — только `Player`.

| Idx | Объём / сторона | Строка | Эффект |
|---|---|---|---|
| #2 | BSP 1, (-672,-1128,-495) | `0x110;edm15_door01;1;` | Дверь 01, seq 0 |
| #3 | BSP 2, (-672,-1080,-495) | `0x110;edm15_door01;2;` | Дверь 01, seq 1 |
| #8 | BSP 7, (-592,-960,-207) | `0x110;edm15_door02;1;` | Дверь 02, seq 0 |
| #9 | BSP 8, (-544,-960,-207) | `0x110;edm15_door02;2;` | Дверь 02, seq 1 |
| #20 | BSP 13, (-672,-1376,-495) | `0x110;edm15_door03;1;` | Дверь 03, seq 0 |
| #21 | BSP 14, (-672,-1328,-495) | `0x110;edm15_door03;2;` | Дверь 03, seq 1 |
| #22 | BSP 15, (-544,-1456,-495) | `0x110;edm15_door04;1;` | Дверь 04, seq 0 |
| #23 | BSP 16, (-592,-1456,-495) | `0x110;edm15_door04;2;` | Дверь 04, seq 1 |
| #93 | BSP 31, (608,-1008,-495) | `0x110;edm15_door06;2;` | Дверь 06, seq 1 |
| #94 | BSP 32, (608,-1056,-495) | `0x110;edm15_door06;1;` | Дверь 06, seq 0 |

- Адресаты (пары с одним именем, `GamePhysics+AutoReset+AutoReverse+BlockNav`, самозакрытие): 01 — #4/#5 (RD 0/1, портал 01), 02 — #6/#7 (RD 2/3, портал 02), 03 — #16/#17 (RD 4/5), 04 — #18/#19 (RD 6/7), 06 — #91/#92 (RD 16/17, портал 04). Звуки дверей — `TIMEDMESSAGE 0x31` ведущих половинок. Импульс p≥1 играет seq p−1.
- Наблюдение (данные): двери 01–04 открываются и от монстров, дверь 06 — только от игрока.

### Ворота 05 и ржавый ключ

| Idx | Условие | Строки | Эффект |
|---|---|---|---|
| #60 `assaas` | Use, Once, ключ `pickup_key_rusty_zale`, BSP 21 | `0x110;edm15_door05;1;` + `0x30;ass_endph;0;` + `0x100b;hejhopp;0;` | Открыть 05, снять фантом, разбудить #313 |
| #313 `hejhopp` | Player, WaitSpawn, тот же ключ, BSP 100 | `0x110;edm15_door05;1;` | Держать 05 открытой касанием |
| #316 `hoppsan` | Player, тот же ключ, DELAY 6, BSP 101 | `0x100c;gatekea;1;` | Реплика 1 каждые 6 с |

- #60 (32,-384,-134.5): штатная USE-цепочка (`0x101F` → применение ключа → `0x110`); Once+DELAY 0 — удаляется после срабатывания. Ключ падает с `ass_end_ch` (#309 `DROPITEM`).
- #313/#316 (34/36,-384,-134.5): ключ `USE_RPGOBJECT` без флага `USE` — предмет не проверяется, оба срабатывают от касания в оригинале и ремейке ([objects.md](../../analysis/gameplay/objects.md), решение 5.9.6).
- #316 никогда не уничтожается: её чистильщик `zalekey_ep` (#315, `0x30;hoppsan;0;`) — сирота без входящих (данные; вывод: напоминалка вечная, вероятно, недопривязанная к подбору ключа).

### Топор дровосека и деревянный ключ

| Idx | Условие | Строки | Эффект |
|---|---|---|---|
| #339 | Use, ключ `pickup_key_wood`, BSP 105 | `0x110;hatchet_sd;1;` + `0x100b;hatchet_sn;0;` | Люк + разбудить зверя |
| #344 `hatch_tri` | Player, DELAY 4, BSP 106 | `0x100c;hatchet_nk;1;` | Реплика 1 каждые 4 с |

- #339 (560,-936,-508) открывает крышку #335 и будит найткраулера #337; повтор без Once, спавн идемпотентен. #344 (560,-920,-520) замолкает навсегда: ключ #342 несёт `MSG_ONPICKUP 0x30;hatch_tri;0;`.

### Обвалы

| Idx | Условие | Строка | Эффект |
|---|---|---|---|
| #98 | Player, DELAY −1, BSP 33 | `0x110;bricks_fall;1;` | Кирпичи #63, один раз |
| #102 | Player, Once, BSP 34 | `0x110;box_fall;1;` | Ящик #103, затем удаляется |

- DELAY −1 (#98): одно срабатывание, счётчик не тикает, объект остаётся. Дети #64–#69 (`UNSTABLE`, скорости, `rock_*`) и #104/#105 (`wd_brk*`) разлетаются как seq 0 `mergedsolid`.

### Засады и патрули

| Idx | Условие | Строки | Эффект |
|---|---|---|---|
| #115 | Player, DELAY −1, BSP 39 | `0x110;roofgrd_ep;1;` + `0x110;roofgrd_ep2;1;` | Два стражника крыши |
| #162 | Player, Once, BSP 42 | `0x110;stora_ep;1;` | Страж кладовой |
| #164 | Player, DELAY −1, BSP 43 | `0x110;stora_ep;1;` | Тот же EP, второй вход |
| #303 | Player, Once, BSP 96 | `0x110;ent_ep_1;1;` + `0x110;ent_ep_2;1;` | Пара у входа |
| #305 | Player, Once, BSP 97 | `0x110;ass_int_ep;1;` | Патруль + башня |
| #311 | Player, Once, BSP 98 | `0x110;ass_end;1;` | Ключник + фантом |

- #114/#218 будят `roofgrd_ch`/`roofgrd_ch2` и шлют `0x111 …;1` (следовать за путём, режим 0); но `AI_PATH` у обоих — `roofgrd_ep` (данные): второй страж следует за первым путём, не за своим EP.
- #161 `stora_ep`: спавн `stora_a`, `0x110;edm15_door06;2;`, `0x111` 3 затем 1 (режимы следования 1→0).
- #301/#302: спавн `ent_ass1/2`, `0x111` 1, через 1 с `0x111` 0 (релиз к поведению). #306: спавн `ass_int_ch` (Patrol) и `ass_tow` без приказов. #310 `ass_end`: спавн `ass_end_ch`, открыть дверь 05, `0x111` 1→0, спавн статика `ass_endph` (преграда с `WAITSPAWN 1`).

### Катсцена королевы и обстрел

| Idx | Условие | Строка | Эффект |
|---|---|---|---|
| #204 | Player, Once, BSP 44 | `0x110;queen_cut_ep;1;` | Старт ролика |
| #210 | Player, PARENT master, DELAY 1, BSP 46 | `0x110;fire_em;1;` | Выстрел бомбой, кд 1 с |

- #204 (284,-384,-156.5). #165: `0;0x1008;$activator;0;` (заморозка игрока, AI_SCRIPTONLY), `2;…ass_enter_ep`, `3;…Soundep1`, `JUMP 5,queen_cut_ep2`. #224: `12.3;0x12a;$game;700;` (затемнение), `13;…run_fight_ep`, `13;0x1009;$activator;0;` (релиз), `13;0x12a;$game;-250;` (проявление).
- #210 (342.5,-256,-74): `PARENT master` — удалится вместе с #217 при зачистке; эмиттер #211 `SPAWN bomb_celenheim`, `VELOCITY 30` (шаблон снаряда — [TplProjectiles.xrg](../../analysis/work/muse-levels/registry/TplProjectiles.xrg)).

### Скрипящие двери (6 шт, настройки одинаковые)

#226 (492,-1516,-495) BSP 47, #227 (164,-1456,-495) BSP 48, #228 (259.5,-1148,-477) BSP 49, #229 (-200,-1456,-495) BSP 50, #230 (-8,-960,-207) BSP 51, #231 (-8,-960,33) BSP 52. Все: Player, DELAY 3, `0x31;;1;rattledoor` — звук в точке триггера (цель пуста = себе) не чаще раза в 3 с. P0=1 у `0x31` база игнорирует (вывод).

### Финальный рычаг и зона лечения

| Idx | Условие | Строка | Эффект |
|---|---|---|---|
| #234 `la_finaletr` | Use, Once+WaitSpawn, BSP 54 | `0x110;lafinale_ep;1;` | Финал, после ранения |
| #322 `Qhealth_tr` | Только `ayndirel2`, WaitSpawn, DELAY 0.2, BSP 102 | `0x111;ayndirel2;7;-5` | Лечение 5 HP / 0.2 с |

- #234 (640,-384,-216) спит до `0x100b;la_finaletr;0;` от ранения Айлиндель (#189); Use без предмета — подсказка `use_generic`. #322 (256,-383,-440): `INTERSECTOBJECTS` — только клон; приказ 7 с N=−5 — лечение (регенерация королевы в круге, будят из #235).

## Связанные объекты

- Призыв (#186 `ass_enter_ep`, RD 35): 0–1.1 с — парные `spawn_eff/mag` и `0x100b` шести `assembly*` (WaitSpawn-волшебники, [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg): `Ai_Assembly_L0`, посох, 500 HP); 1.4–1.8 с — `prot_sphere`+`grow_ring`; 2.3–2.6 с — спавн `ayndirel`, `sphere_pars`, речь `Aylindelspeak` (реплики 139/141/143/149/150 диалога `Dlg_Aylindel`), пауза (`0x111 …;2`) и неуязвимость (`0x100d …;1`) всех семерых; 3.8 с `outer_ring`; 13 с `master` (Loop-пар).
- Поэтапный бой (#208 `run_fight_ep`, RD 50): старт импульсом 1 из #224. Паузы `0x1;;2..7` ждут смертей по порядку: телепорт `0x5001;teleporter;…;assemblyN` (цели — дети-контроллеры #168/#169/#174/#198/#203/#205 с парными `tel_eff/mag`), затем `0x111 …;0` (релиз) и `0x100d …;0` (снять неуязвимость). После шестой: `prot_sphere` импульс 2 (снять её паузу `0x1;;2`), `0x30;sphere_phys;0;`, релиз+уязвимость Айлиндель, 6.6 с — `newonw` (#232 гасит `sph_gone`, `masterJ/master/fire_em/outer_ring/grow_ring/sphere_pars/prot_sphere`). Причуда данных: у записи для `assembly2` P0=1, у остальных 0 — контроллер читает имя из строки, P0 не влияет (вывод).
- Подмена королевы: #189 `ayndirel` (Hold, `AI_MAXDISTANCE 0`, `AI_ONSTART_IMMUNE`, HP 150 поверх шаблонных 350): `ON_INJURED0 0x100b;la_finaletr;0;`, `ON_INJURED1 0x110;ep;1;`. #304 `ep`: спавн `ayndirel2` (#314: Hold 128, Berserker, пауза+релиз, HP 150, `ON_DIE 0x110;EndCut_st;1;`), `QFX_ep` (#318–#320, третий через 3 с зовёт `QFX_ep2`), `0.2;0x30;ayndirel;0;` (удаление оригинала гасит повторные ON_INJURED).
- Финал (#235 `lafinale_ep`): `lafinale_ch` (звуки камня/двери), `le_finaleup` (портал 5, `PORTALSTATE 0`), спавн `Qhealth_tr`, через 2 с `lafinale_st` (группа ступеней #237–#274 с `TIMEDSOUND lock_*`) и `Qhealth_fx1` (5 Loop-пар `#323–#327`). Реакция `func_userportal` на `0x110` по коду не установлена.
- EndCut (#329←смерть клона): `0x30;hejhopp;0;`, `0x12a` 3000/−1000, открыть дверь 05, `0x100e;$player;1;` (игрок под ИИ), `EndCut_pl` (#328: `0x5001` на себя → телепорт игрока к маркеру, `0x1017` idle), `EndCut_cam` (#330: `0x1008;$player;0;`, `JUMP 5,EndCut_cam2`); #331: `20;0x12a;$game;6000;`, `26;0x128;$game;1;` — победа. Релиза `0x1009` в ветке нет — не нужен, уровень кончается (вывод).
- Прочее: `fleezone` #29/#30/#106 (провал при 6 с); предметы — 8 лечилок, изумруд #292, алмаз #338, деревянный ключ #342; `rpg` #317/`gatekea` и #345/`hatchet_nk` (`DIALOGUE dm12`, реплика 1; говорящие объекты, строка `Dialogue id %i…`, GC:101630B0); звуки ветра #220–#222; порталы 1–4 у дверей.

## Цепочки

1. Вход → #303 → `ent_ep_1/2` → двое стражей у входа (спавн→след→релиз).
2. Двор → #305 → `ass_int_ep` → патрульный и башенный стражники.
3. Коридор → #311 → `ass_end` → ключник + фантом `ass_endph` + дверь 05 → убийство → ключ → #60 (Use) → дверь открыта, фантом снят, #313 разбужен → дальше касания #313 держат проход.
4. Трон → #204 → ролик → призыв семерых → речь → поэтапный бой (смерть N открывает N+1) → зачистка эффектов.
5. Первое ранение Айлиндель → рычаг разбужен + подмена на боевого клона → Use рычага → лестница/портал/зона регенерации → убийство клона → EndCut → победа.
6. Запад → #342 ключ → молчание #344 → #339 (Use) → люк + найткраулер из засады.
7. Крыша/кладовая: #115 → двое стражей; #162/#164 → страж + доворот двери 06.
8. Обвалы #98/#102 и скрипы #226–#231 — локальные, без продолжений.

## Проблемы, особенности, ремейк

- Данные: `zalekey_ep` (#315) без входящих — мёртвая ветка; `hoppsan` (#316) повторяется вечно. `teleport1–6`, `queen_cut_ep2`, `EndCut_cam2` без текстовых входящих — запуск механизмом (контроллер/JUMP), не разрыв.
- Данные: оба крышных стражника (`AI_PATH`) следуют за `roofgrd_ep`; `roofgrd_ep2` их разводит только спавном. Двери 01–04 реагируют на любых персонажей, 06 — только на игрока.
- Проверено по документации движка: DELAY −1 (#98/#115/#164) — один раз без удаления; `0x1` — паузы run_fight_ep; `0x5001` читает имя из строки; `PARENT` даёт каскад удаления (чистка через `master`, `teleporter`, `lafinale_st`).
- Ремейк ([TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs)): по решению пользователя 2026-10-09 в 5.9.6 #313/#316 сохраняют касание. Настоящий USE у #60 расходует ключ (`DONTDESTROY=false`, реестры проверены); повторный ключ для #313 не требуется. [Разбор и проверки](../plans/stage-5-9-remainders.md).
- Ремейк ([Relays.cs](../../src/Reclave.Game.Server/Relays.cs)) повторяет семантику телепортера, включая строковое имя, — ветка `run_fight_ep` переносима. [Attach.cs](../../src/Reclave.Game.Server/Attach.cs) покрывает `JUMP`/паузы/флаги дверей. [Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs): импульс → залп `bomb_celenheim`.
- Не установлено: реакция `func_userportal` (`le_finaleup`) на `0x110`; точные границы BSP-объёмов (влияет на зону лечения #322 и скрипы); тексты реплик `Dlg_Aylindel`/`dm12`. Статический разбор parity не доказывает.

## Проверки (предложены, не выполнены)

1. Старт → юг к #303: оба `ent_ass*` появляются, дёргаются за путями и через ~1 с переходят к ИИ.
2. #311 → убить `ass_end_ch`, подобрать ключ, Use у #60: дверь 05 открывается, `ass_endph` исчезает, повторные касания у #313 открывают дверь без ключа (оригинал).
3. Стоять у #316 20 с: реплика `gatekea` каждые ~6 с, триггер не исчезает (сирота `zalekey_ep`).
4. #204 → не двигаться: лок игрока, призыв, речь, через ~18 с релиз и первый телепорт сборки; убивать по одной — следующая приходит только после смерти предыдущей.
5. Ранить Айлиндель после релиза: появление эффектов QFX, замена на `ayndirel2`; Use рычага #234 → лестница, портал, зелёный круг лечит клона ~25 HP/с внутри.
6. Убить клона: затемнения, телепорт игрока, камеры, победа `0x128;1` на ~26 с. Отдельно: подобрать #342 до подхода к #344 — напоминание молчит.

## Ссылки

- Выгрузка: [Celenheim.json](../../analysis/work/muse-levels/worlds/Celenheim.json), [сценарий](../../analysis/work/muse-levels/worlds/Celenheim-scenario.txt); кампания/шаблоны: [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg), [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg), [TplCharacters.xrg](../../analysis/work/muse-levels/registry/TplCharacters.xrg).
- Семантика: [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md), [game.md](../../analysis/gameplay/game.md), [ai.md](../../analysis/gameplay/ai.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), [character.md](../../analysis/gameplay/character.md), [rpg.md](../../analysis/gameplay/rpg.md), [physics.md](../../analysis/engine/physics.md).
- Ремейк: [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [Relays.cs](../../src/Reclave.Game.Server/Relays.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs).
