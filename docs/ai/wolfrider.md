# Wolfrider — гоблин-всадник на волке

Пехотинец тёмной стороны (команда 1): топор или моргенштерн + кинжал, с L3 — щит; в мирах часто перевооружён арбалетом в снайпера. Штатное ядро Character, поведение по умолчанию Survive, личность по умолчанию Normal; своего ядра, оружия и заклинаний нет. Живые NPC: L0–L3 (127 инстансов в 10 мирах) + база Ai_Wolfrider (1 инстанс). Игрок: player_wolfrider (+A1–A3) — ключей ИИ нет, управление игроком. template_wolfrider и template_char — чистые базы, не юниты. Ai_Bomb_Goblin (TplChallenge) — вариант на классе ai_wolfrider, в мирах не расставлен (0/0). Отдельный тип Ai_Wolf* (волк, template_wolf) сюда не входит, он тоже не расставлен (0/0).

Модель `players\wolfrider\wolfrider` (+A1/A2/A3 по ступеням): файлы `WolfRider*.xmd`; отдельные `Wolf*.xmd` — модели Ai_Wolf*. Всадник и волк — единая модель; спешивания в данных нет (связь общего `trigger_mount` с волком не установлена — вывод). Анимации `Anim_Wolfrider` и диалог `Dlg_Wolfrider` наследуются от template_wolfrider. Диалог (сверено по Sbz1-файлу): боль 25–26, смерть 27–30, атака 40–41, служебные 60–66 (idle/detect/spot/charge/taunt/taunt3/surprised), сценарные 100–112 и 120–141. CHARACTER: Goblin (база), Snotling (L0), Goblin (L1), Goblin Warrior (L2), Goblin Fanatic (L3) — ярлыки, стат-эффект не установлен.

## Варианты

### Родители и ИИ

| Вариант | Родитель | Тип / поведение / личность | Команда |
|---|---|---|---|
| Ai_Wolfrider | template_wolfrider | Character насл. / Survive умолч. / Normal умолч. | 1 насл. |
| L0–L3 | Ai_Wolfrider | как база (ключей нет) | 1 явно |
| Ai_Bomb_Goblin | ai_wolfrider | Character насл. / Patrol явно / Normal умолч. | 1 явно |
| player_wolfrider | template_wolfrider | нет (управление игроком) | 1 насл. |

Источник: `Tpl_AICharacters.xrg:2575–2789`, `TplChallenge.xrg:2–30`, `TplCharacters.xrg:1009–1083`; слияние — `census-managed-current.json` → `Templates` (везде CoreType Character, Behaviour Survive, `ai_type` Character, `ACTIVATIONTIME` 20).

### Прочность и оружие

| Вариант | HP | Оружие (урон) | Скорость / skill |
|---|---|---|---|
| База | 50 | нет | 6 / 50 (умолч.) |
| L0 | 50 | топор 30 + кинжал 10 | 7.2 / 5 |
| L1 | 100 | топор 50 + кинжал 10 | 7.3 / 10 |
| L2 | 150 | моргенштерн 60 + кинжал 20 | 7.4 / 50 |
| L3 | 300 | топор 100 + кинжал 20 + щит | 7.5 / 80 |
| Bomb_Goblin | 50 | топор 50 | 6 / 1 |
| player | н/у (350 при слиянии) | топор 100 + щит + тяж. арбалет | 11 (игрок) |

Оговорка о слиянии — как в `boarrider.md`/`dragon.md`: правило слияния вложенного `rpgobject` не установлено; HP player (350 от template_char) и `skill_unarmed` 0.5 у L-ступеней действуют только при поключевом слиянии. Ключа `skill_dagger` нет во всей цепочке — множитель урона кинжала не установлен. Умолчания базы (6/50) — по `nightcrawler.md`/`boarrider.md`.

- **База.** Прыжок 18, присед 18, evade 4. Веса: charge 20, dodge 10, riposte 20, wait 5, taunt 35, standfast 20, flank 20. Единственный живой инстанс — пленник `capturedw` (Ark_Amar).
- **L0.** Snotling; taunt 35 (максимум); melee-защита 0; aimbonus 1. Самый массовый: 49 инстансов.
- **L1.** Модель A1; riposte 15, taunt 30; защита 0.2; aimbonus 3. 35 инстансов.
- **L2.** Модель A2; charge 25, riposte 10, standfast 15, taunt 25; защита 0.4; снайпер по голове ×3 (у L0/L1 ×4); aimbonus 6. 32 инстанса.
- **L3.** Модель A3; charge 30, dodge/riposte 5, taunt 20; защита 0.6; единственный со щитом (`item_shield_brute`, статов щитов в копиях registry нет); aimbonus 10. 10 инстансов.
- **Ai_Bomb_Goblin.** Patrol по `bomb_target`, скорости 6, восприятие 4000/4000/100/100, ON_SPAWN — приказ 28 (MoveTo), ON_DIE — `0x110;em_gob;1` + награда `0x1014`. Не расставлен (world-summary 0/0); Naglagard повторяет его ключами на L0.
- **player_wolfrider (+A1–A3).** Ключей ИИ нет; скорости 11/8/15, swim 39; `useflags shockwave+magicshield+summon+combo+switchweapon+alwaysblock+scriptmute`. В `TplVatar`/`RpgVatar` не найден (поиск — 0). Тёмный персонаж кампании с `d_m5` (`Campaign.xrg:818`).

## Поведение: общее ядро и числа юнита

Механизмы — из [nightcrawler.md](nightcrawler.md) и `analysis/gameplay/`; оригинальные функции под этот юнит точечно не перечитывались (своего кода у него нет).

- **Появление/пауза.** WaitSpawn + `0x100B` — общий порядок; часть живёт с загрузки, часть стартует на паузе (`ONSTART_PAUSE` ×10, `IM0 2` ×6) — снимается импульсом 0/64–95/следованием. `ONENEMYSPOTTED_RELEASE` ×18 — самороспуск при виде врага.
- **Активация/LOD.** Радиус `max(48,1000,500,1024)=1024`, `ACTIVATIONTIME` 20 (насл.). Исключения: TunnelGob (awareness 8), BD6 (зрение/слух 1 — слепой ведомый), снайперы (до 3000), бомбист (4000).
- **Восприятие.** По умолчанию 50/50/50, дальности 1000/500, FOV 135, awareness 48. Оверрайды `SIGHTRANGE` ×30, `HEARINGRANGE` ×28 — по мирам.
- **Отношения.** Команда 1: враги — все, кроме 1 и −2 (`GC:0x100A2C40`). `capturedw` — TEAM 0 (дружественный статист). Ранг 255 по умолчанию; Wride1 — 10, StairGob01 — 70.
- **Поведения.** Явно: Hold 40, Patrol 9, Follow/Explore/Engage/Survive по 1; без ключа — Survive (74). Hold держит `MAXDISTANCE` (0/16/32/64/128/256), Patrol идёт по `engine_path`.
- **Личности.** В шаблонах нет (Normal). Поставлено 44: Berserker 41 (всегда Engage, без уклонений/блока), Sneaker 1 (`gobby2` — умеет Avoid), Normal 2 (StairArc). Остальные 83 — Normal по умолчанию.
- **Приёмы.** Все шесть возможны (все веса ненулевые); к L3 сдвиг в charge (20→30), падение riposte/dodge/taunt. Переоценка по SKILL (общая формула).
- **Атака melee.** Дальности ИИ: топор/моргенштерн max +88/min +48, кинжал +64/+24; бросок `SKILL²/10⁴`: L0 0.25%, L1 1%, L2 25%, L3 64% (`ai.md`, `GC:0x10093140`). Урон `DAMAGE×скилл`: L0 15, L1 30, L2 42, L3 90; кинжал — множитель не установлен. Комбо/стан/окна — общие, точечно не проверялись.
- **Дальний бой.** В шаблонах арбалета нет; 41 инстанс перевооружён (light 35, dwarven 40, repeating 55; перезарядка 1.25/0.7/0.5, магазин 1/2/8). Смена melee/ranged через `switchweapon` — общая. JFA — луки (fire/burst стрелы), GobBomber — бомбы (огонь-удержание, импульс 33).
- **Блок/уклонение/таунт.** Блок — только L3 (щит; механика общая). Уклонение — общее (Berserker не уклоняется). Таунт в WAIT 20–35 — высокий (ср.: nightcrawler 0, boarrider 3–10).
- **Входящий урон.** Голова ×2 стихии, снайпер ×4/×3; ноги ×0.25, руки ×0.5; melee-защита 0/0.2/0.4/0.6 плоско по ступеням; Magic/Summon 0. Таблицы шаблона, формула — `nightcrawler.md`.
- **Смерть.** `DEATHANIMS` насл., реплика 27, труп 400 тиков (`keepbody` нет), `0x12B`. `ON_DIE` ×23 — триггеры сцен.

## Места в уровнях и сценарии

Покрытие сильное: 127 инстансов в 10 мирах (`world-summary.json`); присутствие — по TemplateChain, связки — по именам (средняя степень).

- **ancestors.XW** (21: L2×13, L3×8). Позиционная оборона: Hold + арбалеты, Berserker ×3, Sneaker ×1. WolfSnippa: ранен → AxSwap → импульс 24 (смена оружия). SnipaWulf-трио: старт в приседе (22), смерти считает SnipaWulfCtrl (64/22). Flyer1–3: спавн-призрак (15), releaser'ы вешают follow-8 и отпускают. BD6 — слепой Follow за BoatOgre; Wride1 — Explore-рейдер (спавн AncaCtrl, t=29). 2 инстанса без TARGETNAME (квирк).
- **Ark_Amar.XW** (10: L0×9 + база). Засада pslg (пауза, FRIEND-сетка, EP-анимации `elm_5:10/11`). `capturedw` — база: TEAM 0, без оружия, immune+pause; клеточная история (реплики 120–141, финал — приказ 30, взгляд на $player). `fishcut_ch` — катсценный полёт (ghost 15, follow-8, fade `0x12A`).
- **Celadia_Village_L.XW** (14). H1_stgob: старт на паузе, EP-побудка 1/8/0. emic/Torg: эмиттерные спавны, смерти → `Mack_WT_ep`. Сцена smed (друг-бомбардир). e3-пара: EP шлёт 11;$player (сделать врагом). BG_emit-пара: старт в приседе, смерти → Mackendfol/MLP. `wolf_am` — засада с самороспуском.
- **Deserted_Temple.XW** (11). BridgeGuard2: Hold-32, агрессивный, меткий (100); ранен → EP (1/24/0). GobPatrol01 — кольцевой Patrol. Reinforcement1 — подкрепление (follow-3, снос DumyDestruct). BoxerWulf/CoinerGuard/AfterWulf — триггерные спавны.
- **Divided_City.XW** (22). Приманка gob_4/5/6 + orc_lure: FRIEND-сетка, пауза, Survive-тропа. Катапульта: JumpDummy (HP 1, дистанции 0) → CatPoltDestr сносит Fakepult; PultBackBirther выпускает Patrol-пару NoJump. CannonFeeder: immune Hold; CannonNull снимает неуязвимость (`0x100D`) и палит. `kf_gobemit`: EP ранит его (7/20). GobBomber01/02: пути BombsAway (follow-3, выбор 24, огонь 33 каждые 5 с, Survive 64). WindoGobEmi — вылет из окна (ghost вкл/выкл). BarrelGob01/02 — Hold→Patrol (65), смерти → NoBarrels. Два пути с именем Downer01 (сообщение — обоим).
- **Iellon_Dungeon.XW** (10, все L0). `window_gob` — Engage со зрением 300 (вылет в окно). wolraid-пара: пауза, перекрёстные FRIEND; EP шлёт атаку-приказ 112 на ELM1_Guard. pg-drink/dance/slpgob — 5-HP статисты со звуковыми таймлайнами (смерть гасит таймлайн `0x30`). ELM1_Sgob01 — Hold→Patrol (65).
- **Iellon_Outpost_L.XW** (17). StairArc01/02 — Normal-арбалетчики (пара друзей, Hold-64). `bk_e2` — самороспуск (себе 0/64). WndFlyer2 — вылет из окна (follow-8, Hold 69). `ar_e3` — L3 с repeating (MODEL другим регистром; спавн и снос через 3 с). JEA/JFA-финал: луки, смерти → `win_game`, триггер шлёт 11;$activator. `Jbck_wolf` ×2 на одном имени.
- **Mansion_of_Dreams_I.XW** (1). `goblin_ch` (L1, пауза, дроп `pickup_key_rusty`): смерть → `0x100B;spawwe;1` (спавн при смерти!). EP3: реплики 108–112, `0x100B;nihgta;0`, отпирание двери. `grs_goblin1–6` — реплики 100–106.
- **Naglagard.XW** (1). `goblin` (L0, Patrol `bomb_target`) — ключами повторяет Ai_Bomb_Goblin (em_gob, спавн-28, 4000-е, sight 100; скорость 7 против 6). Эмиттер `em_gob` на месте. Вывод (средняя): подрыв идёт через L0+оверрайды, шаблон Ai_Bomb_Goblin — неиспользуемый дубль.
- **Outland_Wastes.XW** (20). StoneBlower-расчёты: Hold-64, EP на спот/ранение (22/1/8/24/64), добивание 7/30. Засадная цепочка со звуками 03a/04a/08a/09a. pickcoin/deft: ранен → 24 (смена оружия); deft_e5 — зрение/слух 2000. firegoblin-тройка — агрессивные. HouseOrcBoRus (heavy) / HouseWolfBow (`USEFLAGS` 0!) — домовые стрелки.

## Survival-волны

`Campaign.xrg:1075/1090/1105` + `campaign-survival.json` → wolfrider. После создания каждого врага — `0x111/98` (Berserker) и `0x111/42` (AI_AWARENESS=16000); опрос `0x1002`, точка — свободная `info_player_start` (проверено вызывающей стороной; общее — `game.md`).

| Испытание | Мир | Волны с вольфрайдером |
|---|---|---|
| l_c1_1 | forbiddenatgard | 1: L0×1; 2: L1×1; 3: L2×1; 4: L3×1 |
| l_c1_2 | forbiddenatgard | 1: L1×1; 2: L1×2 |
| l_c1_3 | forbiddenatgard | 1: L1×2 |

## Отличия ремейка и ошибки оригинала

Статический вывод, рантайм не запускался; наличие функции ≠ parity.

- Кода юнита в ремейке нет (поиск wolfrider по `src/` — 0); поведение задаётся данными через `AiCore.Behaviours/Combat/Impulses/Scripts/Voice/Weapons`. Проверка на юните не проводилась.
- Опечатка данных (подтверждена): template_wolfrider → `protection_factor_cloth`: `Magic+Summon=0.2. Slash+…` — точка вместо запятой (та же, что у boarrider). Касается базы и player (L-ступени таблицы переопределяют). Не чинить молча.
- Слияние `rpgobject` (нужно решение парсера): HP player, `skill_unarmed` L-ступеней, урон кинжала (ключа нет нигде). Подтверждено данными.
- Общие Р15 (токены, DETECTED, принудительная цель, выбор оружия) — см. `nightcrawler.md`; не перепроверялись. Точечно не проверялись: GC-функции, unarmed-урон по умолчанию, окна `Anim_Wolfrider`, статы щитов (шаблонов нет в копиях).
- Квирки данных: дубль Downer01; дубль `Jbck_wolf`; 2 безымянных в ancestors; MODEL другим регистром (`ar_e3`); Naglagard-дубль Bomb_Goblin.

## Предложенные проверки (не запускались)

1. **AxSwap.** WolfSnippa (ancestors) под уроном. Ожидание: ON_INJURED→AxSwap→импульс 24 — смена арбалета на топор.
2. **SnipaWulfCtrl.** Убить SnipaWulf1/2/Masta. Ожидание: каждая смерть шлёт `0x110;SnipaWulfCtrl;1`; путь отвечает 64/22.
3. **Клетка.** Подойти к `capturedw` (Ark_Amar). Ожидание: история wolfcapep/story1–4, реплики 120–141, финал — приказ 30 на $player.
4. **Бомбисты.** Старт BombsAway (Divided_City). Ожидание: GobBomber идёт по пути, импульс 33 держит огонь каждые 5 с, ON_DIE → BoGobRem.
5. **Подрыв.** Naglagard, goblin дошёл до `bomb_target`. Ожидание: Patrol-приказ 28; смерть → `em_gob` (`0x110`).
6. **Финал JFA.** Убить JFA_ch1/ch2 (Iellon_Outpost). Ожидание: `0x110;win_game;1`; до этого — луки с fire/burst.
7. **L0-бросок.** L0 в melee-зоне. Ожидание: удар с шансом 0.25% (SKILL 5), урон топора 15.

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg` → Ai_Wolfrider (+L0–L3, строки 2575–2789); `TplCharacters.xrg` → template_wolfrider, player_wolfrider(+A1–A3); `TplChallenge.xrg` → Ai_Bomb_Goblin. Копии: [registry](../../analysis/work/muse-units/registry/).
- Оружие: `RpgWeapons.xrg` → `weapon_axe_bearded/short/war` (30/50/100), `weapon_hammer_morningstar` (60), `weapon_dagger_short/long` (10/20), `weapon_crossbow_light/dwarven/repeating` (35/40/55), `weapon_bow_short`, `weapon_bomb_elm5gob`.
- Кампания: `Campaign.xrg` (волны 1075/1090/1105; награда d_m5:818; слоты 313; наборы 1829/2820); волны: [campaign-survival.json](../../analysis/work/muse-units/campaign-survival.json).
- Расстановки: [wolfrider.json](../../analysis/work/muse-units/worlds/wolfrider.json) (10 миров, 127 инстансов); слияние: [census-managed-current.json](../../analysis/work/ai/census-managed-current.json) → `Templates`; покрытие: [world-summary.json](../../analysis/work/muse-units/world-summary.json).
- Механика (без точечной перепроверки): [nightcrawler.md](nightcrawler.md) (ядро, восприятие, токены, личности, урон), [boarrider.md](boarrider.md) (зеркальный юнит, слияние), [ai.md](../../analysis/gameplay/ai.md) (дальности, оружие), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (импульсы, приказы), [objects.md](../../analysis/gameplay/objects.md) (коды `0x30/0x31/0x100B/0x100C/0x110/0x111`), [character.md](../../analysis/gameplay/character.md) (`0x100D`, смерть), [game.md](../../analysis/gameplay/game.md) (Survival).
- Оригинал (установленная игра): `Sbz1/Models/Players/wolfrider/` (`WolfRider*.xmd`, `Wolf*.xmd`), `Sbz1/Anim/Anim_Wolfrider.xrg`, `Sbz1/Dialogues/Dlg_Wolfrider.xrg` (25–30, 40–41, 60–66, 100–112, 120–141 сверены).
- Ремейк: [AI/](../../src/Reclave.Game.Server/AI/); границы: [stage-5-4-ai-core.md](../../docs/plans/stage-5-4-ai-core.md), [stage-5-5-ai-combat-script.md](../../docs/plans/stage-5-5-ai-combat-script.md).

Полные имена назначенных вариантов: Ai_Wolfrider, Ai_Wolfrider_L0, Ai_Wolfrider_L1, Ai_Wolfrider_L2, Ai_Wolfrider_L3.

## Дополнение: динамические волны Survival

Дополнительная проверка первичных данных вызывающей стороной: `Campaign.xrg` → `challenges` → `SURVIVAL_ENEMIES`. Это динамическое появление; отсутствие статической расстановки в `OBJECTATTRIBS` его не исключает.

| Испытание | Мир | Волна: шаблон × количество |
|---|---|---|
| `l_c1_1` | `forbiddenatgard` | 1: `Ai_wolfrider_L0` ×1; 2: `Ai_wolfrider_L1` ×1; 3: `Ai_wolfrider_L2` ×1; 4: `Ai_wolfrider_L3` ×1 |
| `l_c1_2` | `forbiddenatgard` | 1: `Ai_wolfrider_L1` ×1; 2: `Ai_wolfrider_L1` ×2 |
| `l_c1_3` | `forbiddenatgard` | 1: `Ai_wolfrider_L1` ×2 |

После успешного создания каждого врага `GC:0x100437E5` шлёт `0x111/98` (личность **Berserker**) и `0x111/42` со строкой `16000` (**AI_AWARENESS=16000**, поле ядра +1056, `GC:0x100AD750`). Это переопределяет соответствующие настройки шаблона; HP, оружие и прочие данные берутся из названного шаблона.

Точка появления — свободная `info_player_start`: `GC:0x10040455` при параметре 0 сортирует сначала точки с TEAM=1, затем TEAM=0, далее прочие, внутри группы — дальше от первого игрока. TEAM точки не является новым TEAM самого юнита. `GC:0x10044025` опрашивает врагов сообщением `0x1002` и запускает следующую волну, когда текущая перебита.

Условия и команды проверены статически по оригинальным функциям вызывающей стороной; запуск Survival не проводился. Общая механика: [game.md](../../analysis/gameplay/game.md). Точные записи: [campaign-survival.json](../../analysis/work/muse-units/campaign-survival.json).
