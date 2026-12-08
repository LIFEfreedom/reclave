# Huntress — эльфийская лучница (NPC дальнего боя)

Обычный стрелковый NPC: лук/арбалет на дистанции, кинжал вблизи. Своих функций ядра, особых рельсов/оружия, заклинаний и фаз босса нет — весь ИИ строится на общем ядре Character (см. [nightcrawler.md](nightcrawler.md) и [archer.md](archer.md)). От Archer отличается только данными: модель, CHARACTER, диалог и лестница оружия.

Легенда пометок: «подтверждено» — самостоятельная проверка первичных данных; «по готовому разбору» — общий механизм из указанного исследования; «вывод» / «не установлено» — соответственно.

- Модели (подтверждено): `players\Huntress\Huntress` (base, L0), `players\huntress\HuntressA1/A2/A3` (L1/L2/L3). CHARACTER: `Huntress`, `Elven Huntress`, `Elven Marksman`, `Elven Elite Archer`, `Elven Elite Huntress`. Анимации `Anim_Archer` (наслед.), диалог `Dlg_Huntress` (явно везде).
- Цепочки (подтверждены TemplateChain в huntress.json и census): `Ai_Huntress_L0–L3 → ai_archer → template_char → character`. L-варианты НЕ наследуют `Ai_Huntress`: веса и taunt у них от `Ai_Archer`.
- `Ai_Huntress` (base) → `template_archer`: базовый шаблон, живьём только 2 постановки в Csl01/Csl02. Не считать строевым юнитом.
- NPC: все `Ai_Huntress*`, `template_sniper`, `Ch_Sniper*`, `Ch_Huntress_*` (team 0). Игрок: `player_archer*` — ключей NPC_AI нет, только движение/камера/инвентарь.

## Варианты: родители и ядро

| Вариант | Родитель | AI_TYPE | Поведение |
|---|---|---|---|
| Ai_Huntress | template_archer | Character (наслед.) | Survive (default) |
| Ai_Huntress_L0 | ai_archer | Character (наслед.) | Survive (default) |
| Ai_Huntress_L1 | ai_archer | Character (наслед.) | Survive (default) |
| Ai_Huntress_L2 | ai_archer | Character (наслед.) | Survive (default) |
| Ai_Huntress_L3 | ai_archer | Character (наслед.) | Survive (default) |
| template_sniper | ai_archer | Character (наслед.) | Engage (явно) |
| Ch_Huntress_1/1b | ai_archer | Character (наслед.) | Survive (явно) |
| player_archer, A1–A3 | template_archer | нет | игрок, ИИ нет |

- Team 0: явно в L0–L3, template_sniper, Ch_*; наслед. в base от template_archer (подтверждено).
- AI_TYPE Character наслед. от template_char; Survive — default ядра (слот 66, GC:0x100A6D70 — по готовому разбору; census подтверждает Behaviour Survive у всех Ai_Huntress*).
- AI_PERSONALITY в шаблонах не задан → default (Normal — вывод по ai-behaviours.md); явно Berserker только в 2 постановках Wilderness_II.

## Варианты: живучесть и оружие

| Вариант | HP | Дальний бой | Ближний |
|---|---|---|---|
| base | 60 | нет в шаблоне | нет |
| L0 | 60 | short bow 50/50 | short dagger 10 |
| L1 | 90 | dwarven crossbow 40 | long dagger 20 |
| L2 | 160 | burst bow 100/100 | curved dagger 30 |
| L3 | 320 | sniper bow 150/150 | curved dagger 30 |

- Урон × skill (арифметика моя, формула DAMAGE×skill — по готовому разбору archer.md): L0 35/35, L1 40, L2 125/125, L3 225/225; кинжалы 7/20/37.5/45. Типы pierce/sniper+blockable.
- Арбалет L1: дальность 1024, магазин 2, перезарядка 0.7 (подтверждено). Перезарядки луков burst/sniper: L0 0.25/1, L2 0.15/0.85, L3 0.1/0.7.
- Дальность луков: в template_weapon_bow два ключа *range (8192, затем 1024) — эффективный не установлен, предположительно 1024 (вывод).
- Боеприпасы: burst/sniper-режимы с флагом needammo; штатно 120 стрел + 120 болтов от template_char (наследование rpgobject — по готовому разбору archer.md, слияние блоков мной не перепроверялось).
- Заклинаний, посохов, призыва нет: useflags только switchweapon везде (подтверждено). Ch_Huntress_1/1b без оружия (skill 1, DESTROYTIMER 15, SPEED_FORWARD 9/8). template_sniper: crossbow_special (дальность 4096, разброс 0, перезарядка 3, магазин 1000), hidewhendead, skill 40, aim 20.

## Варианты: точность, скорость, защита

| Вариант | ai_skill | ai_aimbonus | ai_maxspeed |
|---|---|---|---|
| L0 | 50 | 2 | 6.75 |
| L1 | 70 | 5 | 7.0 |
| L2 | 80 | 8 | 7.5 |
| L3 | 90 | 10 | 7.75 |

- Base: ai_skill/aim/maxspeed не заданы ни в нём, ни в родителях → default кода (не установлено). ai_hitratio закомментирован во всех L → default (100 — по archer.md).
- Веса L0–L3 от Ai_Archer (подтверждено census): charge 25, dodge/riposte 15, wait/standfast 5, flank 25, taunt 10, evade 5. Base: taunt 5 (своё). Прыжок 18; присед 21 (L) / 19 (base).
- Скорость: speed_forward 8 наслед. от template_char (оверрайды 6 в Wilderness_II, 8–9 в Ch_*); IDLESPEED 3–7.8 в постановках.
- Защита по ступеням (подтверждено): огонь 0/0.1/0.2/0.3, рубящий 0/0.3/0.5/0.7; голова ×2, снайпер в голову ×4 (L0/L1) / ×3 (L2/L3).

## Общее поведение (только ссылки, без повторного аудита)

- Ядро, восприятие, память, сообщения, ближний бой, застревание, LOD, активация: см. [nightcrawler.md](nightcrawler.md); луки и выбор оружия: [archer.md](archer.md) (конструктор лука GC:0x100941D0 — из готового разбора).
- Поведения (адреса — из готового разбора ai-behaviours.md): Survive GC:0x1007FA20, Hold GC:0x1007DF10, Patrol GC:0x1007F100, Follow GC:0x1007D610, Engage GC:0x1007B940.
- Восприятие по умолчанию 50/50/50, дальности 1000/500, FOV 135 (по archer.md); оверрайды — в постановках ниже.
- Своих функций в GameClasses нет: поиск Huntress/Archer в GameClasses.dll.funcs.tsv совпадений не дал (самостоятельно проверено).

## Переходы «условие → действие → выход» (специфика постановок)

- WaitSpawn + 0x100B от триггера/пути → спавн → поведение по AI_BEHAVIOUR (релиз 0x100B — по ai.md, GC:0x101462A0).
- ONSTART_PAUSE (+ONENEMYSPOTTED_RELEASE) → пауза до обнаружения → бой (Csl01/02, Iellon_Dungeon, канализация Celadia).
- ONENEMYSPOTTED → 0x30 на свой патрульный путь → остановка петли → бой (Mines hunt1–3; семантика 0x30 по контексту — вывод).
- ON_INJURED/ON_SPAWN → импульс 0/22 (сброс скрипта / смена стойки ToggleStance — вывод по ремейку AiCore.Impulses.cs, в оригинальной функции не проверено).
- HP 0 → стандартные deathanims template_char + DROPITEM (стрелы/зелья); death_effect/hidewhendead только у template_sniper.
- Ключей AI_FRIEND/AI_ENEMY ни в шаблонах, ни в 32 постановках нет (подтверждено); сценарно — засадный противник (вывод из Once-триггеров).

## Размещения: 32 постановки в 9 мирах (CLASSNAME точное — доказательство сильное)

- Celadia_Village_D (5): пара L1 stsew/stsew1_ch2 (WaitSpawn, релиз путями stsew_ep2); vh_arch L0 Hold sight 500 maxdist 0 + fire-стрелы (триггер DELAY −1); два Hold с burst-стрелами (maxdist 52 у одного).
- Csl01/Csl02 (1+1): base Ai_Huntress, ONSTART_PAUSE (назначение миров — не установлено, предположительно кат-сцены).
- Iellon_Dungeon (1): endhunt L2, ONSTART_PAUSE; путь exittrigger шлёт 0x100c 108/106 (анимации — вывод) — финальная сценка.
- Iellon_Outpost_D (7): группа JS_* — Hold/снайперы (sight 800 у JS_snip1), IMPULSE0 22, события ON_DIE/ON_INJURED, фоновая bckg_hunt1 (Once+WaitSpawn).
- Iellon_Outpost_L (1): StartArc L2 Follow, SKILL/HITRATIO 100; пути LS1/LS2 (0x100c 164–167, 0x100d — семантика 0x100d не установлена).
- Mines_of_Ungard (9): засадная группа brdg_chs (восприятие 5/5/5/5, релиз путём brdg_ep); петли hunt1–4 с остановкой по обнаружению; brdg_ch1/ch3.
- Wilderness_I (3): патрули Arch01/Archer002 (Loop-пути, awareness 100); huntz Hold с импульсом 22 на спавн/ранение.
- Wilderness_II (4): Arch1 ONSTART_AGGRESSIVE + EP-скрипт (импульсы 1→22→98→0; 98 — смена личности, вывод по ремейку); Arch4 патруль (hearing 128); Arch03 Berserker (ACTIVATIONRANGE 1024); BridgeArch Hold Berserker (awareness 16, события на BridgeArchEP).
- RPGOBJECT '' в 6 постановках (очистка инвентаря? — не установлено).

## Ремейк (статика; runtime не проверялся — сборки/тесты запрещены задачей)

- Huntress/Archer-специфичного кода нет: поиск в src/Reclave.Game.Server/AI/, CharacterObject.cs, Characters/ пуст → generic AiCore. Юнит-специфичных расхождений и ошибок оригинала не обнаружено.
- Импульс 22 = ToggleStance, 96–100 = SetPersonality, 0 = ClearScript — по ремейку (AiCore.Impulses.cs); для оригинала это вывод.
- Общие P15/DETECTED/Explore-токены — см. [nightcrawler.md](nightcrawler.md), здесь не повторяются.

## Предложенные проверки (не запускались)

1. Засада brdg_chs (Mines): исходное — L3 WaitSpawn, восприятие 5; триггер — вагон-сценарий доходит до brdg_ep; ожидаемое — релиз 0x100B и атака группы.
2. Снайпер vh_arch (Celadia): исходное — L0 Hold maxdist 0; триггер — игрок в зоне триггера; ожидаемое — огонь с точки без преследования, дроп fire-стрел.
3. Патруль→бой (Wilderness_I Arch01): исходное — патруль по Loop-пути; триггер — игрок в sight; ожидаемое — срыв пути, бой, вблизи — кинжал (switchweapon).
4. Пауза до обнаружения (Celadia stsew): исходное — L1 ONSTART_PAUSE+ONENEMYSPOTTED_RELEASE; триггер — первое обнаружение; ожидаемое — снятие паузы и атака.
5. Скрипт Arch1 (Wilderness_II): исходное — ONSTART_AGGRESSIVE + EP; триггер — запуск Arch1EP; ожидаемое — импульсы 1/22/98/0, затем свободный бой.
6. Follow StartArc (Iellon_Outpost_L): исходное — L2 Follow SKILL 100; триггер — пути LS1/LS2; ожидаемое — следование и анимации 164–167 (0x100d уточнить при runtime).

## Источники

- Registry (файл :: шаблон): Tpl_AICharacters.xrg :: Ai_Huntress, Ai_Huntress_L0–L3, Ai_Archer; TplCharacters.xrg :: template_archer, template_char, player_archer*; TplChallenge.xrg :: template_sniper, Ch_Sniper1/2, Ch_Huntress_1/1b; RpgWeapons.xrg :: template_weapon_bow, weapon_bow_short/burst/sniper, weapon_crossbow_dwarven/special, weapon_dagger_*; RpgAmmo.xrg :: item_arrow_*.
- Локальные копии: ../../analysis/work/muse-units/registry/, постановки ../../analysis/work/muse-units/worlds/huntress.json, census ../../analysis/work/ai/census-managed-current.json (Templates → Behaviour Survive).
- Готовые разборы: [nightcrawler.md](nightcrawler.md), [archer.md](archer.md), ../../analysis/gameplay/ai.md, ../../analysis/gameplay/ai-behaviours.md, ../../analysis/gameplay/ai-navigation.md, ../../analysis/gameplay/character.md, ../../analysis/gameplay/rpg.md.
- Ремейк: ../../src/Reclave.Game.Server/AI/AiCore.Impulses.cs; поиск Huntress/Archer в ../../src/Reclave.Game.Server/AI/ и ../../src/Reclave.Game.Server/CharacterObject.cs — пуст.
- IDA: ../../analysis/work/ida/GameClasses.dll.funcs.tsv (поиск Huntress/Archer — пусто).

## Дополнение: динамические волны Survival

Дополнительная проверка первичных данных вызывающей стороной: `Campaign.xrg` → `challenges` → `SURVIVAL_ENEMIES`. Это динамическое появление; отсутствие статической расстановки в `OBJECTATTRIBS` его не исключает.

| Испытание | Мир | Волна: шаблон × количество |
|---|---|---|
| `d_c1_1` | `tolvfors` | 5: `Ai_Huntress_L0` ×2 |
| `d_c1_2` | `tolvfors` | 3: `Ai_Huntress_L1` ×2; 5: `Ai_Huntress_L2` ×2 |
| `d_c1_3` | `tolvfors` | 2: `Ai_Huntress_L1` ×2 |
| `d_c3_1` | `lexe` | 2: `Ai_huntress_L2` ×2; 3: `Ai_huntress_L2` ×2 |
| `d_c3_2` | `lexe` | 1: `Ai_huntress_L2` ×1; 2: `Ai_huntress_L2` ×1; 3: `Ai_huntress_L2` ×2 |
| `d_c3_3` | `lexe` | 3: `Ai_huntress_L3` ×1 |

После успешного создания каждого врага `GC:0x100437E5` шлёт `0x111/98` (личность **Berserker**) и `0x111/42` со строкой `16000` (**AI_AWARENESS=16000**, поле ядра +1056, `GC:0x100AD750`). Это переопределяет соответствующие настройки шаблона; HP, оружие и прочие данные берутся из названного шаблона.

Точка появления — свободная `info_player_start`: `GC:0x10040455` при параметре 0 сортирует сначала точки с TEAM=1, затем TEAM=0, далее прочие, внутри группы — дальше от первого игрока. TEAM точки не является новым TEAM самого юнита. `GC:0x10044025` опрашивает врагов сообщением `0x1002` и запускает следующую волну, когда текущая перебита.

Условия и команды проверены статически по оригинальным функциям вызывающей стороной; запуск Survival не проводился. Общая механика: [game.md](../../analysis/gameplay/game.md). Точные записи: [campaign-survival.json](../../analysis/work/muse-units/campaign-survival.json).
