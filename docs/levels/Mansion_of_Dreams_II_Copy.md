# Mansion_of_Dreams_II_Copy

## Источник и роль карты

- **Файл:** `Sbz1/Worlds/Mansion_of_Dreams_II_Copy.XW` (выгрузка: [Mansion_of_Dreams_II_Copy.json](../../analysis/work/muse-levels/worlds/Mansion_of_Dreams_II_Copy.json), компакт: [Mansion_of_Dreams_II_Copy-scenario.txt](../../analysis/work/muse-levels/worlds/Mansion_of_Dreams_II_Copy-scenario.txt)).
- **Worldspawn #0:** `NAME "Mansion of Dreams"`, `RESOURCES Mansion_of_Dreams_II.xrs`, `PLAYERS 1`, автор Gish. Данные: карта-**копия** повторно использует ресурсы оригинала `Mansion_of_Dreams_II` (без `_Copy`).
- **Campaign:** [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) содержит `*map Mansion_of_Dreams_II` (испытание `d_m6`, тёмная кампания), записи `*MAP Mansion_of_Dreams_II_Copy` **нет** (данные). Сам по себе этот факт тестовое назначение не доказывает.
- **Роль — вывод (вероятная):** рабочая/тестовая копия миссии `d_m6`. Основания: суффикс `_Copy` в имени файла, ресурсы оригинала, отсутствие в реестре кампании, таймер победы-сирота (см. ниже). Миссию кампании карте **не** приписываю.
- **Старт:** один `INFO_PLAYER_START` #474 (`-156,1664,-776`, углы `0,0,180`). Точек старта команд/коопа нет.
- **«Выходы»:** настоящего выхода с карты нет. `FUNC_USERPORTAL` #332 (`portal_1edm6`, `USERPORTAL 1`) — только отсечение видимости для клиента, не телепорт ([world.md](../../analysis/gameplay/world.md#порталы-userportal-и-func_userportal)). `INFO_INTERMISSION` #281 стоит без ссылок из сценариев (данные).
- **Цели:** в границах разбора явная цель победы недостижима (таймер `endep1` #416 ниоткуда не запускается). Поражение возможно: гибель героя и `fleezone` ×6 (#372–377, провал «побег» за 6 с, [game.md](../../analysis/gameplay/game.md#победа-и-поражение)). `DARKZONE` #629 ставит «тьму» для посоха.
- **Режим/сложность:** ни один объект карты не задаёт `SERVERFLAGS` (данные; проверено по JSON). Пустое значение = `0xFF`, всё появляется при любой сложности ([objects.md](../../analysis/gameplay/objects.md#флаги-и-физические-примитивы)). Дифференциации по сложности нет.

## Перепись

Всего объектов 632, после исключений 437. Исключены из разбора (по заданию): `light` 192, `prefab` 3; `template_flora` нет (0). Сохранённые классы (точные количества из выгрузки): worldspawn 1, worldsky 1, `engine_path` 89, **`trigger_ext` 55**, model 76, ext_model 23, `engine_rotate` 2, mergedsolid 6, dynamic 34, static 8, character 56, rpg 2, item 26, `info_player_start` 1, `info_intermission` 1, `func_userportal` 1, `hook_to_target` 2, fleezone 6, darkzone 1, areainfo 7, sound 39. Других семейств trigger (`trigger`, `trigger_message`, `trigger_damage`, `trigger_teleport` и т.д.) на карте нет — все 55 явных триггеров это `TRIGGER_EXT` напрямую (TemplateChain `TRIGGER_EXT`, без шаблонов).

NPC (56): 5 безымянных `AI_WRAITH_L0` #409–413 (зона `gh_ainf`, активны сразу) + 3 `brw_wr` #525–527 (активны сразу) + 3 `tbw_ra_ch` #417/#419/#420 (`WaitSpawn`, отправителя нет) + 45 `WaitSpawn` со сценариями (группы `spawnwrthc`, `cawa0/1/2_wr`, `strw_we`, `sewrat_wr`, `snc01–04_ch`, `new_sew*`, `ncgang_ch`, `zaleboss`, `bombman`, `dead_sent/sc`). Предметы (26): 10 зелий, факел #510, том #553, 10 монет, 2 изумруда, 2 сапфира.

Ссылки на свет/префабы/флору из сценариев ниже помечены как внешние к разбору; «сломанными» они не объявляются. Три `prefab` исключены целиком: цепи, уходящие в них, в границах разбора выглядят сиротами.

## Общие правила чтения каталога

Семантика — [objects.md](../../analysis/gameplay/objects.md#trigger_ext-1-810-на-уровнях), [world.md](../../analysis/gameplay/world.md#путь-и-его-время), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md#импульсы). Кратко для этой карты:

| Код | Параметры | Смысл здесь |
|---|---|---|
| `0x110` | P0 получателю | Play seq P0−1; 0 стоп |
| `0x111` | P0 приказ | Приказ ИИ/анимация |
| `0x30` | — | Удалить адресата |
| `0x31` | строка | Звук в точке |
| `0x100B` | P0 ≥ 0 | Появиться |
| `0x100C` | P0 номер | Реплика диалога |
| `0x1008/09` | — | Рольк вкл/выкл |
| `0x100D/0E` | 0/1 | Неуязвимость/под ИИ |
| `0x128` | P0 | Конец миссии |
| `0x12A` | мс | Затемнение |
| `0x1` | N | Пауза до импульса N |

У `0x110` отправитель — активатор, P1 — владелец записи; у остальных наоборот. Пустая цель — сам владелец; `$player/$activator/$game/$this` — спеццели, не отсутствующие объекты. `RESOURCEDATA N` — номер пути, не координата.

Умолчания класса `trigger_ext` (наследуются, если ключа нет): `INTERSECTIONFLAGS CHARACTER`, `TRIGGERFLAGS 0`, `DELAY 0` тиков, `HITPOINTS 5`. Ключи `ACTIVE`, `MODE`, `TARGET`, `WAIT` класс не использует (на карте их нет ни у одного триггера); `TARGETS/IMPULSE` тоже нигде нет — только скриптовые `MESSAGE/MESSAGE_INSTANT*`. Разрушаемых (`Destroyable`), `Random`, `MESSAGE_DELAYED/DAMAGED` на карте нет (данные по множествам ключей).

## Каталог trigger\* (все 55)

### A. Двери особняка

- **#43** `TRIGGER_EXT`, без имени. `ORIGIN -475 40 495`, `BSPMODELINDEX 2`. Касание: `Player`. Флаги/задержка по умолчанию (повторный). Шлёт `0x110;EDM6_RoofD;2;` → #42 (Play seq 1, крыша-дверь).
- **#44** `TRIGGER_EXT`, без имени. `ORIGIN -501 40 495`, `BSPMODELINDEX 3`. `Player`, повторный. Шлёт `0x110;EDM6_RoofD;1;` → #42 (Play seq 0). Пара к #43 с двух сторон проёма.
- **#52** `TRIGGER_EXT`, без имени. `ORIGIN -472 -172 264`, `BSPMODELINDEX 5`. `Player`, `DELAY -1` (одно срабатывание, объект остаётся). Шлёт `0x110;EDM6_Hatchet;1;` → #51.
- **#55** `TRIGGER_EXT`, без имени. `ORIGIN -552 121 508`, `BSPMODELINDEX 8`. `Player`, `DELAY -1`. Шлёт `0x110;EDM6_Closet;1;` → #53 и #54 (оба носят имя `EDM6_Closet`).
- **#333** `TRIGGER_EXT`, без имени. `ORIGIN -296 304 -360`, `BSPMODELINDEX 94`. `INTERSECTIONFLAGS` нет → default `CHARACTER` (из класса). Повторный. Шлёт `0x110;EDM6_BaseD;2;` → #56 (Play seq 1).
- **#334** `TRIGGER_EXT`, без имени. `ORIGIN -296 352 -360`, `BSPMODELINDEX 95`. Default `CHARACTER`, повторный. Шлёт `0x110;EDM6_BaseD;1;` → #56 (Play seq 0). Пара к #333.

### B. Ловушечный коридор

- **#126** `TRIGGER_EXT`, `TARGETNAME gonetr`. `ORIGIN -386 1200 -496`, `BSPMODELINDEX 23`. `Player`, `DELAY -1`. Шлёт `0x110;FaDoorT_1;1;` → #349 (`mergedsolid`; показывает безымянного ребёнка #352 и играет его seq 0).
- **#127** `TRIGGER_EXT`, `gonetr`. `ORIGIN -512 1326 -496`, `BSPMODELINDEX 24`. `Player`, `DELAY -1`. Шлёт `0x110;FaDoorT_2;1;` → #353 (+ ребёнок #356).
- **#129** `TRIGGER_EXT`, без имени. `ORIGIN -638 1200 -496`, `BSPMODELINDEX 26`. `Player`, `Once`, без `DELAY` → срабатывает и удаляется. Шлёт `0x110;MC_Door;1;` → #128.
- **#191** `TRIGGER_EXT`, `gonetr`. `ORIGIN -512 836 -468`, `BSPMODELINDEX 32`. `Player`, повторный (флагов/задержки нет). Шлёт `0x110;backtrap_ep;1;` → таймер #348 → `1;0x110;backtrap;1;` → #186 (+ дети-обломки #187/#188/#189).
- **#278** `TRIGGER_EXT`, `gonetr`. `ORIGIN -514 590 -472`, `BSPMODELINDEX 58`. `Player`, повторный. Шлёт `0x110;spike_1ep;1;` → #346 → `0.5;spike_1;1` → #253 (+ дети #255, #266).
- **#279** `TRIGGER_EXT`, `gonetr`. `ORIGIN -512 604 -472`, `BSPMODELINDEX 59`. `Player`, повторный. Шлёт `0x110;spike_2ep;1;` → #344 → `0.2;spike_2;1` → #108/#109/#110.
- **#280** `TRIGGER_EXT`, `gonetr`. `ORIGIN -514 626 -472`, `BSPMODELINDEX 60`. `Player`, повторный. Шлёт `0x110;spike_3ep;1;` → #345 → `0.5;spike_3;1` → #104/#105/#106/#107.
- **#282** `TRIGGER_EXT`, `gonetr`. `ORIGIN -514 746 -472`, `BSPMODELINDEX 61`. `Player`, повторный. Шлёт `0x110;spike_5;1;` → #112 **напрямую** (единственный шип без `_ep`-таймера; работает как обычный Play).
- **#283** `TRIGGER_EXT`, `gonetr`. `ORIGIN -514 710 -472`, `BSPMODELINDEX 62`. `Player`, повторный. Шлёт `0x110;spike_4ep;1;` → #347 → `0.5;spike_4;1` → #111/#113/#114.
- **#310** `TRIGGER_EXT`, `gonetr`. `ORIGIN -200 608 -416`, `BSPMODELINDEX 72`. `Player`, повторный. Шлёт `0x110;stairs1_ep;1;` → #335 → `0.5;Stairs_1;1` → #293/#331.
- **#311** `TRIGGER_EXT`, без имени (единственный stairs-триггер с `Once` и без имени). `ORIGIN -104 608 -408`, `BSPMODELINDEX 73`. `Player`, `Once`. Шлёт `0x110;stairs3_ep;1;` → #337 → `0;Stairs_3;1` → #309, #313 (`mergedsolid`), #316 (ребёнок #313).
- **#312** `TRIGGER_EXT`, `gonetr`. `ORIGIN -328 608 -432`, `BSPMODELINDEX 74`. `Player`, повторный. Шлёт `0x110;stairs5_ep;1;` → #339 → `0.5;Stairs_5;1` → #298/#328.
- **#341** `TRIGGER_EXT`, `gonetr`. `ORIGIN -392 608 -440`, `BSPMODELINDEX 96`. `Player`, повторный. Шлёт `0x110;stairs7_ep;1;` → #342 → `0.5;Stairs_7;1` → #296/#326.
- **#357** `TRIGGER_EXT`, `gonetr`. `ORIGIN -232 608 -420`, `BSPMODELINDEX 105`. `Player`, повторный. Шлёт `0x110;stairs2_ep;1;` → #336 → `0.7;Stairs_2;1` → #292/#330.
- **#358** `TRIGGER_EXT`, `gonetr`. `ORIGIN -296 608 -428`, `BSPMODELINDEX 106`. `Player`, повторный. Шлёт `0x110;stairs4_ep;1;` → #338 → `0.7;Stairs_4;1` → #294/#329.
- **#359** `TRIGGER_EXT`, `gonetr`. `ORIGIN -360 608 -436`, `BSPMODELINDEX 107`. `Player`, повторный. Шлёт `0x110;stairs6_ep;1;` → #340 → `0.7;Stairs_6;1` → #297/#327.
- **#360** `TRIGGER_EXT`, `gonetr`. `ORIGIN -424 608 -444`, `BSPMODELINDEX 108`. `Player`, повторный. Шлёт `0x110;stairs8_ep;1;` → #343 → `0.7;Stairs_8;1` → #295/#308.
- **#368** `TRIGGER_EXT`, без имени. `ORIGIN -752 1248 -528`, `BSPMODELINDEX 116`. `INTERSECTIONFLAGS Use` (после загрузки `USE|PLAYER`), `Once`, без `USE_RPGOBJECT` (подсказка `use_generic`). Шлёт `0x110;stoptr_ep;1;` → таймер #369: `0;spak_3;1` (рычаг), `0;0x30;gonetr;1` (удалить все 15 `gonetr`), `0;0x100b;tr_spawn;1` (адресат **не обнаружен**), `1;axestop;0` (стоп топоров).

### C. Канализация, засады, ключ-дверь

- **#497** `TRIGGER_EXT`, без имени. `ORIGIN -848 1440 -524`, `BSPMODELINDEX 127`. `Player`, `Once`. Шлёт `MESSAGE 0x100b;cawa2_wr;1;` → #499/#501 и `MESSAGE_INSTANT0 0x100b;dead_sent;0;` → #587 (скелет появляется мёртвым: `SpawnDead`).
- **#500** `TRIGGER_EXT`, без имени. `ORIGIN -848 1276 -524`, `BSPMODELINDEX 128`. `Player`, `Once`. Шлёт `0x100b;cawa0_wr;1;` → #529/#531.
- **#504** `TRIGGER_EXT`, без имени. `ORIGIN -896 1004 -520`, `BSPMODELINDEX 130`. `Player`, `Once`. Шлёт `0x100b;strw_we;1;` → #505/#506/#522.
- **#508** `TRIGGER_EXT`, `TARGETNAME segat_tri`. `ORIGIN -880 636 -588`, `BSPMODELINDEX 131`. `Use`, `Once`, `USE_RPGOBJECT pickup_key_rusty_zale` (ключ из `DROPITEM` босса #491; расходуется, `DONTDESTROY` нет). Шлёт `0x110;S_Door_1;1;` → #554/#555 (#554 при старте шлёт `0x30;sewd_ph` — удаляет блокер #509) и `0x100b;dead_sc;0;` → #588.
- **#513** `TRIGGER_EXT`, без имени. `ORIGIN -880 516 -562`, `BSPMODELINDEX 134`. `Player`, `Once`. Шлёт `0x100b;sewrat_wr;1;` → #511.
- **#514** `TRIGGER_EXT`, без имени. `ORIGIN -516 416 -654`, `BSPMODELINDEX 135`. `Player`, `Once`. Шлёт `0x100b;snc01_ch;1;` → #515/#516.
- **#518** `TRIGGER_EXT`, без имени. `ORIGIN -864 824 -744`, `BSPMODELINDEX 136`. `Player`, `Once`. Шлёт `0x110;snc02_ep;1;` → #519 → `0;snc02_ch;1` + звук → #520/#521/#532/#533/#534.
- **#523** `TRIGGER_EXT`, без имени. `ORIGIN -888 772 -372`, `BSPMODELINDEX 137`. `Player`, `DELAY -1`. Шлёт `0x100b;brw_wr;1;` → #525/#526/#527, которые **уже активны** (без `WaitSpawn`) — видимого эффекта, вероятно, нет.
- **#530** `TRIGGER_EXT`, без имени. `ORIGIN -848 1256 -372`, `BSPMODELINDEX 139`. `Player`, `DELAY -1`. Шлёт `0x100b;cawa1_wr;1;` → #495/#498/#502.
- **#535** `TRIGGER_EXT`, без имени. `ORIGIN -112 872 -740`, `BSPMODELINDEX 140`. `Player`, `Once`. Шлёт `0x100b;snc03_ch;1;` → #536.
- **#537** `TRIGGER_EXT`, без имени. `ORIGIN -112 600 -482`, `BSPMODELINDEX 141`. `Player`, `Once`. Шлёт `0x110;SewerH;1;` → #550 (при старте `0x30;phys_hatchet` удаляет блокер #361).
- **#538** `TRIGGER_EXT`, без имени. `ORIGIN -308 368 -360`, `BSPMODELINDEX 142`. `Player`, `Once`. Шлёт `MESSAGE_INSTANT1 0x100b;endportal;0;` (адресат **не обнаружен**) и `MESSAGE_INSTANT2 0x100b;bombman;0;` → #609. Нумерация с 1 (`INSTANT0` нет) — порядок отправки всё равно порядок ключей.
- **#545** `TRIGGER_EXT`, без имени. `ORIGIN -532 416 -924`, `BSPMODELINDEX 143`. `Player`, `Once`. Шлёт `0x100b;snc04_ch;1;` → #544.
- **#605** `TRIGGER_EXT`, `TARGETNAME hoppsan`. `ORIGIN -880 628 -574`, `BSPMODELINDEX 166`. `Player`, `DELAY 4` (тиковая перезарядка, ~4 с), без `Once` → повторяет, пока игрок внутри. Шлёт `0x100c;gatekea;2;` → #606 (`rpg`, `DIALOGUE dm06`), реплика 2. Имя `hoppsan` — мишень `0x30` из #607 (сирота).

### D. Звуки

- **#551** `TRIGGER_EXT`, без имени. `ORIGIN -664 1200 -498` (у `MC_Door`), `BSPMODELINDEX 149`. `Player`, `DELAY 3`, повторный. Шлёт себе `0x31;;0;rattledoor` (скрип двери).
- **#589** `TRIGGER_EXT`, без имени. `ORIGIN -768 924 -930`, `BSPMODELINDEX 157`. `Player+Character`, `DELAY 3`. Себе `0x31;;0;ft_water01a`.
- **#590** как #589. `ORIGIN -768 1124 -930`, `BSPMODELINDEX 158`.
- **#591** как #589. `ORIGIN -648 1308 -930`, `BSPMODELINDEX 159`.
- **#592** как #589. `ORIGIN -256 1264 -930`, `BSPMODELINDEX 160`.
- **#593** `TRIGGER_EXT`, без имени. `ORIGIN -556 704 -930`, `BSPMODELINDEX 161`. **Без** `INTERSECTIONFLAGS` → default `CHARACTER` (соседи — `Player+Character`), `DELAY 3`. Тот же звук воды.
- **#597** как #589. `ORIGIN -832 478 -930`, `BSPMODELINDEX 162`.
- **#598** как #589. `ORIGIN -644 416 -930`, `BSPMODELINDEX 163`.

### E. Нижняя канализация (new_sew)

- **#560** `TRIGGER_EXT`, без имени. `ORIGIN -768 1240 -740`, `BSPMODELINDEX 152`. `Player`, `Once`. Шлёт `0x100b;new_sew1;0;` → #559.
- **#562** `TRIGGER_EXT`, без имени. `ORIGIN -768 1012 -892`, `BSPMODELINDEX 153`. `Player`, `Once`. Шлёт `0x100b;new_sew0;0;` → #561; `0x31;;0;nc_special09a`; `0x100b;new_sew01;0;` → #584/#585; `0x100b;new_sew02;0;` → #583.
- **#568** `TRIGGER_EXT`, без имени. `ORIGIN -768 1020 -740`, `BSPMODELINDEX 154`. `Player`, `Once`. Шлёт `0x110;new_sewep;1;` → #569 → `0;new_sew2;0` → #570.
- **#572** `TRIGGER_EXT`, без имени. `ORIGIN -584 1296 -740`, `BSPMODELINDEX 155`. `Player`, `Once`. Шлёт `0x100b;new_sew3;0;` → #571/#573/#574/#575/#576 (пятеро).
- **#586** `TRIGGER_EXT`, без имени. `ORIGIN -536 1306 -900`, `BSPMODELINDEX 156`. `Player`, `Once`. Шлёт `0x100b;new_sew02;0;` → #583 (дубль #562) и `0x30;new_sew01;0;` (удалить #584/#585).

### F. Финал с бомбардиром

- **#602** `TRIGGER_EXT`, без имени. `ORIGIN -64 704 -224`, `BSPMODELINDEX 164`. `INTERSECTOBJECTS bombman` (только объект с этим именем, без учёта регистра; `INTERSECTIONFLAGS` нет — default; список имён отменяет USE-ветку), `Once`. Активатор — сам `bombman` #609. Шлёт `0x111;bombman;30;$player` (приказ 11: смотреть в точку прицеливания игрока) и `0x100b;playtri;0;` (будит #603).
- **#603** `TRIGGER_EXT`, `TARGETNAME playtri`. `ORIGIN -64 704 -228`, `BSPMODELINDEX 165`. `Player`, `Once+WaitSpawn` (спит до #602). Шлёт `0x100c;bombman;106;` (реплика 106).
- **#610** `TRIGGER_EXT`, без имени. `ORIGIN -296 68 -208`, `BSPMODELINDEX 167`. `Player`, `Once`. Шлёт `0x110;bombman_ep;1;` → таймлайн #608 (`0;0x111;bombman;3;` следовать; `0.5;…;30;$player` смотреть; `1;0x100c;…;105` реплика; `1.9;…;30;` смотреть на активатора; `2;…;0` отпустить) и `0x100b;ncgang_ch;0;` → шестеро #540/#541/#542/#611/#612/#613.

### G. Старт интро Зала

- **#627** `TRIGGER_EXT`, `TARGETNAME sttrigg`. `ORIGIN -432 1814 -568`, `BSPMODELINDEX 168`. `Player`, `Once+WaitSpawn`. Будится подборам тома #553 (`0x100b;sttrigg;0;`). Шлёт `0x110;zalefix;1;` → #626 (`0;0x12a;$game;150;` fade, `0.2;0x110;zb_steer;1;`) → ролик #480.

## Связанные объекты и сообщения

- **Дверные пути:** #42 `EDM6_RoofD` (путь 0, `AutoReset+AutoReverse`, 5 `TIMEDMESSAGE`-звуков), #51 `EDM6_Hatchet` (путь 1), #53/#54 `EDM6_Closet` (пути 2–3), #56 `EDM6_BaseD` (путь 4), #128 `MC_Door` (путь 16). Импульс 1/2 = Play seq 0/1.
- **Топоры `axestop`:** роторы #124/#125 (`AutoStart+NeverInterrupt`, без `Loop`) + путь #362 (`DAMAGE 100`, `Loop`) + звуковой #363 (`Loop`). Стоп из #369: для #124/#125 без `Loop` эффект стопа при `NeverInterrupt` под вопросом — не установлено, нужна runtime-проверка.
- **Рычаг `spak_3`:** `mergedsolid` #364 + ребёнок-путь #367 (`TARGETNAME spak`) + крюки #365/#366 (`hook_to_target`, дети #364, без имён — прячутся до импульса).
- **Лестницы `Stairs_*`:** пары «звуковой путь + бьющий путь (`DAMAGE 50`)», таймеры `stairs*_ep` (#335–#343) с задержками 0–0.7 с.
- **Ролик Зала:** #480 `zb_steer` (таймер 8.75 с: `0x1008` ролик вкл, `0x100E` игрок под ИИ, частицы, `zaleboss_ep`, fade 1000/−300, `0x1009` ролик выкл, `pl_pusher` толчок `0x111 … 14;5`, release), #481 `zb_cam` (`0x1008`, `JUMP 5,ZalleCam` → камера #614), #476 `zb_pl_ep` (игрок следует: `0x111 … 1;` + `54;2` idle speed), #475/#483/#496 частицы, #486 `spawnwrth` (на 3-й секунде будит `spawnwrthc`), #487 `zaleboss_ep` (спавн + реплика 185), #626 `zalefix`, #628 `pl_pusher`.
- **Босс #491** (`AI_SPECIAL_ZALE2`, шаблон [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg) `*Ai_Special_Zale2`: посох, 300 HP; на карте переопределено 250): `WaitSpawn`, `AI_ONSTART_IMMUNE 1` (снимается на 8-й секунде ролика), пауза, `ON_DIE 0x100b;segat_tri;1;`, `DROPITEM pickup_key_rusty_zale`.
- **Счётчик смертей `endbom` #601:** пять пауз `0;0x1;;1;` + `0.1;0x111;bombman;28;$this` (приказ 9: идти к позиции #601). Шесть `ON_DIE → endbom;1` от `ncgang_ch` открывают все пять пауз с запасом 1.
- **Диалоги:** #604 `pickt` (`DIALOGUE lm01`) ← факел #510 (`0x100c;pickt;52;` при подборе); #606 `gatekea` (`DIALOGUE dm06`) ← #605; реплики 105/106 ← `bombman`, 185 ← `zaleboss` (тексты реплик — вне разбора, диалоговые `.xrg` не приложены).
- **Ключевые предметы:** том #553 (`pickup_tomeofsouls`, у самых ног старта; `MSG_ONPICKUP 0x100b;sttrigg;0;`), ключ только из босса.

## Цепочки

1. **Старт → ролик → босс → ключ → дверь.** Подобрать том #553 → #627 `sttrigg` активен → войти в его зону → #626 (`zalefix`) → #480 (`zb_steer`: ролик, спавн `zaleboss`+4 `spawnwrthc`, реплика 185, на 8-й секунде свобода) → убить босса → ключ → `Use` у #508 → `S_Door_1` играет, блокер #509 удалён, скелет #588 появляется.
2. **Коридор ловушек → стоп.** Зоны `gonetr` (#126/#127/#191/#278–#283/#310/#312/#341/#357–#360) дёргают `_ep`-таймеры шипов/лестниц/дверей; `Use` у #368 → #369: рычаг `spak_3`, удаление всех 15 `gonetr`, спавн `tr_spawn` (нет объекта), стоп `axestop`.
3. **Двери особняка.** Пары #43/#44 (`RoofD` seq 1/0) и #333/#334 (`BaseD` seq 1/0), одиночки #52 (`Hatchet`), #55 (`Closet`), #129 (`MC_Door`, `Once`) + скрип #551 у `MC_Door`.
4. **Канализация.** `Once`-засады #497/#500/#504/#513/#514/#518/#530/#535/#545/#560/#562/#568/#572/#586 будят группы по ходу; #537 открывает `SewerH` (сносит блокер #361); #538 будит `bombman` (и шлёт в пустоту `endportal`); #605 каждые ~4 с крутит реплику `gatekea` 2.
5. **Финал бомбардира.** #610: таймлайн `bombman_ep` (следовать→смотреть→реплика 105→отпустить) + спавн банды → ранение #540 отпускает банду (`0x111 … 0`) → смерти банды открывают паузы #601 → `bombman` идёт к #601; заход `bombman` в #602 → взгляд на игрока + #603 → реплика 106 при входе игрока.
6. **Победа/поражение.** Победа `0x128;$game;1` сидит в #416 (`endep1`: частицы `endfv`, звук, `soulbook` — нет объекта) — отправителя у #416 в выгрузке нет: победа недостижима в границах разбора. Поражение: гибель / `fleezone` 6 с.

## Проблемы, особенности, ремейк

- **Данные:** сироты без отправителя — `endep1` #416, `zalekey_ep` #607, `grs_goblin1` #427, `spiralkey64` #404; адресаты без объектов — `tr_spawn`, `soulbook`, `endportal`; `WaitSpawn` без будильника — `tbw_ra_ch` ×3 (спят вечно в границах разбора). Всё по одному упоминанию в JSON; из исключённых префабов запуск возможен — граница разбора, не вердикт о сломанности.
- **Данные:** #508 без `WaitSpawn` → `ON_DIE → segat_tri` от босса только снимает отсутствующий бит (no-op по [objects.md](../../analysis/gameplay/objects.md#trigger_ext-1-810-на-уровнях) и `OnMessage/WaitSpawn` в [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs)). Ключевая цепочка при этом цела: ключ идёт через `DROPITEM`. Вывод: остаток несостоявшегося гейта.
- **Данные:** #523 будит уже активных `brw_wr`; #282 дёргает `spike_5` напрямую; #311 выделяется `Once`+безымянностью; #538 и #369 пропускают номера (`INSTANT0`, `TIMEDMESSAGE3`); `TIMEDSOUND0 "0.0: ev_event08b"` в #416 с двоеточием — эффект не установлен.
- **Данные:** #333/#334/#593 без `INTERSECTIONFLAGS` (default `CHARACTER`); #593 выбивается из водяной серии (`Player+Character` у соседей). Вывод: intended для игрока по расположению; строгость маски — не установлено.
- **Проверено по оригинальной функции (доки):** `DELAY -1` = один раз без удаления; `Once` без задержки = сработал и удалился; `0x1` = пауза до импульса; `USE` у #368/#508 включает подсказку/цепочку использования ([objects.md](../../analysis/gameplay/objects.md#trigger_ext-1-810-на-уровнях), [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), пауза в [Attach.cs](../../src/Reclave.Game.Server/Attach.cs)).
- **Ремейк:** существенных расхождений для этой карты не выявлено статическим чтением. Кейс Р15 (`USE_RPGOBJECT` без `USE`) на карте отсутствует — обе USE-цепочки (#368, #508) задают флаг явно. `DELAY -1`, `Once`, `WaitSpawn`, `INTERSECTOBJECTS`, `0x1`-паузы реализованы. Статический разбор runtime-паритет не доказывает.

## Сценарии проверки (предложены, не выполнены)

1. **Ключ-дверь.** Состояние: босс жив, дверь закрыта. Убить `zaleboss` → в инвентаре `pickup_key_rusty_zale` → `Use` у #508 → `S_Door_1` играет, #509 удалён (проход свободен), #588 лежит. Ожидается расход ключа.
2. **Интро.** Состояние: fresh start. Подобрать том у ног → войти в зону #627 → fade 150 мс, ролик ~8 с, спавн босса и 4 призраков, реплика 185, в конце толчок и свобода.
3. **Стоп ловушек.** Состояние: коридор пройден частично. `Use` у #368 → все `gonetr`-зоны молчат (удалены), рычаг `spak_3` сработал, топоры встали (поведение роторов #124/#125 — отдельный пункт наблюдения).
4. **Банда→бомбардир.** Состояние: #610 пройден. Перебить `ncgang_ch` → после 5-й смерти `bombman` идёт к точке #601. Проверить 6-ю смерть как запас.
5. **Диалог у двери.** Стоять в зоне #605 → реплика `gatekea` 2 каждые ~4 с; подтвердить, что `zalekey_ep` ниоткуда не приходит и триггер не удаляется.
6. **Победа недостижима.** Обойти карту: подтвердить отсутствие отправителя `endep1` и срабатывание провала в `fleezone` за ~6 с. Вода/скрип: зоны #589–#598 и #551 дают звуки с перезарядкой 3 с.

## Ссылки

Первичка: [Mansion_of_Dreams_II_Copy.json](../../analysis/work/muse-levels/worlds/Mansion_of_Dreams_II_Copy.json), [Mansion_of_Dreams_II_Copy-scenario.txt](../../analysis/work/muse-levels/worlds/Mansion_of_Dreams_II_Copy-scenario.txt), [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg), [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg) (`*Ai_Special_Zale2`), [Templates.xrg](../../analysis/work/muse-levels/registry/Templates.xrg), [TplChallenge.xrg](../../analysis/work/muse-levels/registry/TplChallenge.xrg). Семантика: [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md), [character.md](../../analysis/gameplay/character.md), [ai.md](../../analysis/gameplay/ai.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), [game.md](../../analysis/gameplay/game.md), [rpg.md](../../analysis/gameplay/rpg.md), [level-objects.md](../../analysis/formats/level-objects.md). Ремейк: [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs).
