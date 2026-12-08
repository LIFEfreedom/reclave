# Knight — рыцарь (сторона света, team 0)

Статус: первичные шаблоны и размещения проверены по данным оригинала; общее ядро — из [nightcrawler.md](./nightcrawler.md) и `analysis/gameplay/ai*.md` (самостоятельно не перепроверялось).

Тяжёлый ближний боец людей. Все варианты — NPC (`AI_TYPE Character`, унаследовано от `template_char`); управления игроком у шаблонов `Ai_Knight*` нет. Игрок-рыцарь — отдельные `player_paladin*` (не разбираются, кроме отличия).

## Цепочка шаблонов

`Ai_Knight_L*` → `Ai_Knight` → `template_paladin` → `template_char` → `character`. Подтверждено `TemplateChain` в `knight.json` и `*classname` в реестрах.

Наследовано: модель-физика паладина (ширина 13, высота 32, присед 25, шаг 23.5), `Anim_Paladin`, `Dlg_Knight`, `team 0`, `ai_type Character`, `speed_forward/up 8`, `AI_ACTIVATIONTIME 20`. `Ai_Knight` меняет `speed_jump 15→18`.

`AI_BEHAVIOUR` нигде в шаблонах не задан → везде default **Survive**; `AI_PERSONALITY` не задан → default **Normal** (дефолты — из `ai-behaviours.md`, не перепроверялись).

## Варианты

### Ai_Knight — база, не живой юнит

`CHARACTER Knight`, модель `players\Knight\Knight`, HP 100, оружия нет (только скиллы 0.5). Тактвеса базы: dodge 2, riposte 20, wait 5, taunt 15, standfast 10, flank 10, charge 30. Размещений нет.

### Ai_Knight_L0 «Squire»

Модель `players\Knight\Knight`. Оружие: `item0 weapon_sword_lightshort` (урон 20) + `weapon_dagger_short` (10). HP 100, скиллы 0.5. `ai_skill 20`, `aimbonus 1`, `maxspeed 6.5`, `evade 5`, `useflags switchweapon`.

### Ai_Knight_L1 «Armsman»

Модель `...\Knighta1`. `weapon_sword_long` (40) + `weapon_dagger_short` (10). HP 150, скиллы 0.7. `ai_skill 50`, `aimbonus 3`, `maxspeed 6.75`.

### Ai_Knight_L2 «Knight»

Модель `...\Knighta2`. `weapon_sword_dwarven` (70) + `weapon_dagger_long` (20). HP 200, скиллы 0.85. `ai_skill 70`, `aimbonus 6`, `maxspeed 7.0`.

### Ai_Knight_L3 «Champion»

Модель `...\Knighta3`. `weapon_sword_warrior` (200) + `weapon_dagger_long` (20) + `item_shield_kite`. HP 400, скиллы 1.0. `ai_skill 90`, `aimbonus 10`, `maxspeed 7.5`.

### Ai_Knight_Commander «Commander Ehrick»

Модель `players\Knight\CaptainEric`. `weapon_sword_warrior` (200) + `item_shield_magic`, кинжала нет. HP 500, sword 1.3, остальное 1.0. `ai_skill 90`, `aimbonus 10`, `maxspeed 9`, `evade 9`. Единственное размещение — `the_great_wall.xw` #438.

### Ch_Knight_L3 «Champion» (Challenge)

Родитель `ai_knight`. `weapon_sword_fire` (300, fire+blockable) + `weapon_crossbow_heavy` (65, pierce) + kite. HP 200, скиллы 1.0, `ai_useranged 160`, `ai_skill 50`, `maxspeed 8`. В managed-мирах размещений не найдено (поиск по `analysis/work/ai` и `worlds` — 0). Вероятно мультиплеер/Challenge-режим.

## Скорости и навыки

| Вариант | HP | skill/aim | maxspeed |
|---|---|---|---|
| L0 | 100 | 0.5 / 1 | 6.5 |
| L1 | 150 | 0.7 / 3 | 6.75 |
| L2 | 200 | 0.85 / 6 | 7.0 |
| L3 | 400 | 1.0 / 10 | 7.5 |
| Commander | 500 | 1.3 / 10 | 9 |
| Ch_L3 | 200 | 1.0 / 10 | 8 |

## Тактические веса

| Вариант | dodge/riposte | wait/taunt | stand/flank |
|---|---|---|---|
| L0 | 2 / 20 | 5 / 20 | 25 / 10 |
| L1 | 10 / 20 | 3 / 25 | 15 / 10 |
| L2 | 10 / 15 | 0 / 15 | 10 / 20 |
| L3 | 15 / 5 | 0 / 5 | 5 / 30 |
| Commander | 15 / 5 | 0 / 5 | 5 / 30 |

`charge 30`, `evade 5` (Commander 9) у всех. Семантика весов и дефолт 10 — из `analysis/gameplay/ai.md` (строки 302–317, 352–354): самостоятельно не проверены.

## Поведение: общее и уникальное

Общее (из nightcrawler.md, без перепроверки): активация/WaitSpawn/`AI_ACTIVATIONTIME`, пауза `AI_ONSTART_PAUSE`, релиз `AI_ONENEMYSPOTTED_RELEASE`, восприятие (sight/hearing/FOV/LOS `GC:0x100A8E60`), Survive `GC:0x1007FA80` / Engage `GC:0x1007A9A0` / Explore `GC:0x1007C2D0`, спавн `0x100B` (`GC:0x101462A0`), ближний бой, Explore-токены, выбор оружия, DETECTED. У рыцаря нет своих функций ИИ: поиск по `GameClasses.dll.funcs.tsv` по knight/paladin — 0 совпадений.

Уникальное для юнита (по данным):

- Чистый мечник: `useflags switchweapon`, `ai_useranged` только у Ch_L3. Дистанция, LOS, блок/уклонение — общим ядром.
- Профиль L0 трусливо-стойкий (standfast 25, dodge 2), L3/Commander — фланговый агрессор (flank 30, wait 0, riposte 5). Вывод из весов, runtime не проверен.
- Ли world-override: `AI_PERSONALITY Berserker` у GatePal01, RushPal1/4, Knit1, BridgeBackup; `Hold` у DoorGuard1, DeadKnit1, Pal6; `Patrol` у 6 стражей; `AI_ONSTART_AGGRESSIVE` у Pal2, PalSupport1, BridgeBackup.
- Глухие статисты моста (`brdg_chs`, Mines #442–448): sight/hearing/FOV/awareness = 5 — скриптовые куклы до `0x30;brdg_chs;1`.
- Спящий `knslp_ch` (Mines #518): `AI_ONSTART_PAUSE`, `AI_USEFLAGS switchweapon+scriptmute`, будится `knslp_ep2`.
- Труп #238 (Iellon_Outpost): `SpawnDead` + `FORCEANIM Gameplay\diverse_animation:19` — декорация, не боец.

## Размещения (41 инстанс, 8 миров; класс подтверждён TemplateChain)

- **Celadia_Village_D**: L1 `sewknig_ch` (эскорт-путь `sewknig_ep`), L1 `mrcesc1_ch` (дроп coin, смерть → `rescogr_wt`), L0 `ogreguard` (sight 450/hear 300, триггер #366 будит).
- **Csl01/Csl02** (тестовые): по одному L0 с `AI_ONSTART_PAUSE`.
- **Iellon_Outpost_D**: труп L3 #238; L0 `JS_rofar_ch6` (ключ rusty); L2 `GatePal01` (Berserker, друзья-лучники, skill понижен до 20); L3 `endpal_ch` (сапфир, открывает двери).
- **Mines_of_Ungard** (15× L3): лифтовая тройка (`elevat_k1/k2/e`, взаимные FRIEND и `AI_ONSTART_IMMUNE`); вагонеточная сцена (`creng1/2_ch`, скриптовое убийство через `paldeader`); мост (`brdg_*`, глухие куклы + гонцы с `AI_IDLESPEED 7.5–7.9`); засадный `ambknght` (триггер `ambknght_tr`).
- **the_great_wall** (6× L3 + Commander): патрули `PatroPally1`/`KeyPatrol`, `DoorGuard1` (Hold, hear 128), rush-четвёрка `RushPal*` (Berserker, каскадный спавн `Defenders`), `PalSupport1` (агрессивный), **Commander** (смерть → `GoingDownEP`, дроп рубин; речь через `CommanderEP`: `0x111;Commander;3` → `0`).
- **Wilderness_I** (3× L2, все Patrol): `Paladin01` (MODEL override `Players\Paladin\PaladinA2` — путь вне `players\Knight`, эффект не установлен), `Knight008`, `Knight003`. Триггеры включают/выключают патрули.
- **Wilderness_II** (5× L2 + 2× L3): агрессивный `Pal2`, `DeadKnit1` (Hold, MAXDISTANCE 1, убивается скриптом `DoorBomb`), `Pal3` (immune, анимации diverse_animation:10/11), `Knit1` (Berserker Patrol), `Pal6` (Hold за дверью на wooden key), `TelleKnit2`, `BridgeBackup` (Berserker, агрессивный).
- Слабые совпадения по имени (класс не `AI_KNIGHT*`, не считать): `Knight001` = `AI_ENGINEER_L0`, `Pal1/Paladin02/03` — вероятно `AI_PALADIN_*` (отдельный тип, не разбирается), `dieknight`/`JS_Fallpal` — класс не установлен.

## Оружие и защита

Мечи `template_weapon_sword`: урон 20/40/70/200/300(fire), `impactforce` 5/7/9/14/15, `animtimescale` 0.91–1.0. Кинжалы: 10/20, стан 0.6/0.7. Арбалет Ch_L3: дальность 2048, перезарядка 0.8, разброс 0.01. Щиты kite/magic: определений нет в локальных копиях (`RpgItems.xrg` отсутствует в registry) — **не установлено**. Броня растёт по ступеням: melee-protection 0.1/0.3/0.5/0.7; голова ×2, снайпер ×4 (L2/L3 ×3), ноги ×0.25, руки ×0.5.

## Ошибки оригинала и ремейк

- `damage_factor_arms` у L0 и Commander содержит `Sniper+Sniper+...` (дубль; у L1–L3 одиночный). Наблюдение по данным; влияние не проверено.
- Поиск по `src/Reclave.Game.Server/AI/` и `src/Reclave.Game/Characters/` по knight — 0 совпадений: спецкода рыцаря в ремейке нет, только общее ядро. Статический вывод; runtime-проверки не было (запуски запрещены). Общие Р15/DETECTED/Explore — см. nightcrawler.md.

## Предложенные проверки (не запускались)

1. L0 vs L3 дуэль: L3 должен фланкировать и не ждать (flank 30/wait 0), L0 — стоять (standfast 25). Исходное: два NPC team 0 vs team 1; триггер: взаимное обнаружение; ожидание: разные рисунки боя.
2. `brdg_chs`: NPC не реагирует на игрока до `0x30;brdg_chs;1` (sight/hearing 5).
3. `ambknght`: спавн только после входа игрока в `ambknght_tr`.
4. Commander: смерть → `GoingDownEP` + дроп `item_stone_ruby`.
5. `knslp_ch`: спит до `knslp_ep2`, скриптовые реплики заглушены (scriptmute).
6. Ch_L3 (если доступен режим): на дистанции ≤160 переключается на арбалет.

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg` `Ai_Knight` (строки 1–30), L0 (33), L1 (81), L2 (129), L3 (177), Commander (226); `TplCharacters.xrg` `template_char` (1), `template_paladin` (91), `player_paladin*` (154–184); `TplChallenge.xrg` `Ch_Knight_L3` (426); `RpgWeapons.xrg` мечи (445, 491, 537, 632, 655), кинжалы (262, 286), арбалет (1754).
- Миры: [knight.json](../../analysis/work/muse-units/worlds/knight.json) (8 миров, 41 инстанс); census [census-managed-current.json](../../analysis/work/ai/census-managed-current.json) (CHARACTER/SURVIVE/PATROL/HOLD); команды [stage55-census-managed-delivery.json](../../analysis/work/ai/stage55/stage55-census-managed-delivery.json).
- Общее ядро: `./nightcrawler.md` (адреса `GC:0x1007FA80`, `GC:0x1007A9A0`, `GC:0x1007C2D0`, `GC:0x100A8E60`, `GC:0x101462A0` — цитаты, не перепроверены); [ai.md](../../analysis/gameplay/ai.md) (строки 146–154, 302–317, 352–354), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (дефолты Survive/Normal, Berserker).
- Ремейк: [AI](../../src/Reclave.Game.Server/AI/), [Characters](../../src/Reclave.Game/Characters/) (совпадений knight нет).

## Дополнение: динамические волны Survival

Дополнительная проверка первичных данных вызывающей стороной: `Campaign.xrg` → `challenges` → `SURVIVAL_ENEMIES`. Это динамическое появление; отсутствие статической расстановки в `OBJECTATTRIBS` его не исключает.

| Испытание | Мир | Волна: шаблон × количество |
|---|---|---|
| `d_c1_2` | `tolvfors` | 4: `Ai_Knight_L0` ×1; 6: `Ai_Knight_L3` ×1 |
| `d_c1_3` | `tolvfors` | 3: `Ai_Knight_L2` ×2; 4: `Ai_Knight_L3` ×1 |
| `d_c3_3` | `lexe` | 2: `Ch_Knight_L3` ×1; 3: `Ch_Knight_L3` ×2; 4: `Ch_Knight_L3` ×2 |

После успешного создания каждого врага `GC:0x100437E5` шлёт `0x111/98` (личность **Berserker**) и `0x111/42` со строкой `16000` (**AI_AWARENESS=16000**, поле ядра +1056, `GC:0x100AD750`). Это переопределяет соответствующие настройки шаблона; HP, оружие и прочие данные берутся из названного шаблона.

Точка появления — свободная `info_player_start`: `GC:0x10040455` при параметре 0 сортирует сначала точки с TEAM=1, затем TEAM=0, далее прочие, внутри группы — дальше от первого игрока. TEAM точки не является новым TEAM самого юнита. `GC:0x10044025` опрашивает врагов сообщением `0x1002` и запускает следующую волну, когда текущая перебита.

Условия и команды проверены статически по оригинальным функциям вызывающей стороной; запуск Survival не проводился. Общая механика: [game.md](../../analysis/gameplay/game.md). Точные записи: [campaign-survival.json](../../analysis/work/muse-units/campaign-survival.json).
