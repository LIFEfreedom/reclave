# Paladin (паладин)

Светлый боец-гуманоид, команда 0. Все живые варианты — NPC под ИИ; игровой вариант — управление игроком без автономного ИИ. Challenge-вариантов нет: в `TplChallenge.xrg` упоминаний нет (подтверждено поиском). Волн Survival с паладином нет: ни одна из 12 строк `survival_enemies` в `Campaign.xrg` не содержит `Ai_Paladin` (подтверждено перебором).

Модели ИИ-линейки — `players\paladin\paladin` (L0), `paladina1` (L1/L1_Act), `paladina2` (L2), `paladina3` (L3). CHARACTER: Footman/Soldier/Paladin/Templar по ступеням. Реплики ИИ-линейки — `Dlg_Paladin` (явно в `Ai_Paladin`); своего `animlist` у ИИ-линейки нет → анимации по умолчанию `template_char` (точный набор не установлен). Не путать с `template_paladin` (`TplCharacters.xrg`): это общий родитель людей (модель `players\knight\knight`, `Anim_Paladin`, `Dlg_Knight`), от него наследуются также `Ai_Knight`, `Ai_AssemblyGuard_L0`, `player_paladin*`, `player_vatar`, `player_mondelore` — отдельные типы, здесь не разбираются.

## Варианты

Источник: `Tpl_AICharacters.xrg`, блоки `Ai_Paladin*` (строки ~2791–2990); слияние ключей подтверждено `census-managed-current.json` (ключи `Paladin02`: веса из базы + `ai_skill 90` ступени).

### Сводка: родители и ИИ

| Вариант | Родитель (chain) | AI_TYPE | Behaviour | Personality | Team |
|---|---|---|---|---|---|
| Ai_Paladin (база) | template_char | Character (default) | Survive (default) | Normal (default) | — (нет ключа) |
| L0 | Ai_Paladin | Character (default) | Survive (default) | Normal (default) | 0 (явно) |
| L1 | Ai_Paladin | Character (default) | Survive (default) | Normal (default) | 0 (явно) |
| L1_Act | Ai_Paladin | Character (default) | Survive (default) | Normal (default) | 0 (явно) |
| L2 | Ai_Paladin | Character (default) | Survive (default) | Normal (default) | 0 (явно) |
| L3 | Ai_Paladin | Character (default) | Survive (default) | Normal (default) | 0 (явно) |
| player_paladin(+A1/A2/A3) | template_paladin | нет (игрок) | нет (игрок) | нет (игрок) | 0 (насл.) |

Ни один шаблон не задаёт `AI_TYPE`/`AI_BEHAVIOUR`/`AI_PERSONALITY`: ядро базовое (`Character` ядро не меняет, [ai.md](../../analysis/gameplay/ai.md#классы)), поведение Survive, личность Normal — всё умолчания движка.

### Сводка: прочность, оружие, скорости

| Вариант | HP | Оружие (урон) | skills | skill/aim/maxspeed | useflags |
|---|---|---|---|---|---|
| L0 | 100 | lightshort 20 + dagger_short 10 | 0.5, без dagger | 10 / 1 / 6.5 | switchweapon |
| L1 | 150 | broad 30 + dagger_short 10 | 0.7, в т.ч. dagger | 50 / 3 / 7.0 | switchweapon |
| L1_Act | не уст. (пустой rpgobject) | нет | нет | defaults (50/1/8) | нет (0) |
| L2 | 200 | dwarven 70 + dagger_long 20 | 0.85, без dagger | 70 / 6 / 7.5 | switchweapon |
| L3 | 400 | bastard 140 + dagger_long 20 + shield_kite | 1.0 | 90 / 10 / 8.0 | switchweapon |
| База (стант) | не уст. | нет | 1.0 (меч/топор/молот/лук/арбалет) | defaults | нет (0) |

Урон — `RpgWeapons.xrg`. Защита от Slash/Crush/Hack/Stab/Unarmed растёт по ступеням: 0.1/0.3/0.5/0.7; голова ×2 стихии, Sniper ×4 (L0/L1) / ×3 (L2/L3); ноги ×0.25, руки ×0.5.

Тактические веса (все из базы `Ai_Paladin`, наследуются всеми ступенями): `charge 30`, `dodge 2`, `riposte 20`, `wait 5`, `tauntchance 10`, `standfast 15`, `flank 10`, `evadespeed 5`. Квирк данных (подтверждено): в блоке два набора весов, действует второй. `player_paladin`: sword_warrior 200 + crossbow_heavy 65 + shield_kite, `ai_useflags shockwave+magicshield+summon+combo+switchweapon+alwaysblock+scriptmute` — NPC-ключей нет, это управление игроком.

## Общее поведение и числа юнита

Ядро, восприятие, токены, ближний бой — общие, проверены в [nightcrawler.md](nightcrawler.md) и [ai.md](../../analysis/gameplay/ai.md); здесь только числа паладина и его отклонения.

- **Появление.** 40 из 47 инстансов — `FLAGS WaitSpawn`, спавн сообщением `0x100B` (`GC:0x101462A0`); P0 0 и 1 оба будят. 7 трупов — `SpawnDead+KeepBody` (+`NonPushable` в `Iellon_Outpost_L`) с `FORCEANIM Gameplay\diverse_animation:16/19`. Живущих с загрузки без WaitSpawn нет.
- **Пауза.** `AI_ONSTART_PAUSE` у 6: `ELM1_Guard`, `dedpal_ch`, `deadman1`, `JS_Fallpal`, `DeadPal1`, `Soldier` (Csl02). Снятие — импульс 0 (в т.ч. `AI_ONENEMYSPOTTED_RELEASE`, стоит у ~20 инстансов), follow-приказы, импульсы 64–95. `DeadPal1` дополнительно слепоглух (sight/hearing/awareness 1) и Hold с `AI_MAXDISTANCE 1` — живая статуя.
- **Восприятие.** Умолчания 50/50/50, дальности 1000/500, awareness 48 ([ai.md](../../analysis/gameplay/ai.md#ключи-ядра)). Исключения: `ELM1_Guard` (sight/hearing 200/150, skill/reasoning/sight/hearing 1, hitratio 1 — учебная жертва), `GatePal02` (sight 600/hearing 300), `Pal1` (sight 350/hearing 250, awareness 128), `DoorPally` (hearing 250, `AI_RANK 70`, `AI_ACTIVATIONRANGE 1024` — ключ не действует, см. ai.md), `IngateDF01` (sight 512, skill/reasoning 10, hitratio 5).
- **Отношение.** Команда 0: враги — все, кроме 0 (и −2); союзники — светлые и игрок. `GatePal02` дублирует `TEAM 0` явно. Дружба ключами: `bk_e6→bk_e2`, арбалетчики/рыцари ворот ↔ `GatePal02`.
- **Цель и бой.** Engage через личность: Normal — пороги удара 40–60, блок щитом если враг атакует и 10 тактов не блокировал; Berserker (4 инстанса: `GatePal02`, `Pally1`, `RushPal2`, `Pal1`) — всегда Engage, без уклонений и блока; Coward (`deadman1` + `AI_BEHAVIOUR Avoid`) — Avoid и постоянный блок. Щит есть только у L3 (и у игрока). Таунт: шанс 10 — редкие насмешки в WAIT при d > 100. Переоценка цели каждые 10 тактов (`GC:0x10079FD0`).
- **Поведения по уровням.** Patrol: `fh_pat`-охранник (L1, Celadia), `PalPatroller1` (L3), `Paladin02/03`, `Knight002` (Wilderness_I). Hold: `macgrd_ch` (maxdist 256), `GettnSnipPal`, `DeadPal1` (maxdist 1). Avoid: `deadman1` (единственный Avoid из 1 по всем 148 мирам — этот). Остальные — Survive по умолчанию. `AI_IDLESPEED` 3–4 (у `Pal1` 7, `RushPal2` 6), `SPEED_FORWARD 6` у части, у `deadman1` 3.5.
- **Оружие.** Только L1-патруль Celadia (261) — стрелок: оверрайд `ITEM0 weapon_crossbow_light` (урон 35, дальность 1024, перезарядка 1.25) + `ITEM1 broad`; выбор по слоту 80 `GC:0x10095140`, `switchweapon` разрешён. Остальные — меч (+dagger_long/short как `*weapon_` без индекса — запасное). Безоружные по оверрайду: `ELM1_Guard`, `dedpal_ch`, `deadman1` (`item_none`). Боеприпасов болтов ни у кого не выдано (расход не установлен).
- **Урон/смерть.** Формула `F = DF·(1−min PF)` (`GC:0x1014CF30`); оглушение в `wait`, реплики боли. Смерть `GC:0x1014FC80`; труп без `keepbody` удаляется через 400 тиков. `ON_DIE` шлют: `deadman1`→`ep_orc1_1/ep_orc2_1`, `JS_rofar_ch2/ch4`→`JS_rofar_wi1`, `Pal1`→`Pal2EP`, `RushPal2`→`Defenders`. Призыва/фаз/боссов у типа нет.
- **Застревание.** Своих антистаков нет; общее: обход в погоне, Patrol догоняет точку (`0x110` P0 0/1 пути каждый такт).

## Места в уровнях и сценарии (47 инстансов, 8 миров)

Присутствие — по `TemplateChain` (сильная степень); связки триггеров — по именам (средняя). Коды: `0x100B` спавн, `0x100C` реплика, `0x100D` неуязвимость, `0x110` импульс пути/двери, `0x111` импульс ИИ (таблица — [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md#импульсы)), `0x30` удалить, `0x31` звук, `0x5001` телепорт.

- **Celadia_Village_D** (10: L0×6, L1×3, L2×1). Штатные спавн+follow+release: путь шлёт `0x100B`, follow (1/3, у `jmp_pal_ch` — 8 «везти»), release 0 через 0.2–0.6 с. Особое: `fh_pat`-охранник — Patrol с арбалетом + `ON_INJURED→0x111;;11;$player` (раненый делает игрока врагом); `mftrg_ch` — `ON_ENEMY_SPOTTED→0x30;mftrg_ep;0` (заметив врага, сносит свой путь); `macgrd_ch` — Hold 256, спавн в катсцене `mack2` (реплики 158/161 `ds02_06`); `rolorpa` (L0) делит TARGETNAME с `AI_ENGINEER_L0` — триггер `mrc_hnt_tr` спавнит обоих (доставка всем носителям имени; квирк данных).
- **Csl02** (1: L1_Act `Soldier`). Роликовый статист: пауза, путь `Soldier01` — реплика 115 `csl02_05` + звон брони; путь `SoldierPort` — призрак (15;1), телепорт `0x5001`, release, снятие призрака. Пустой rpgobject безвреден: не воюет.
- **Iellon_Dungeon** (5: L0×3, L1×2). `ELM1_Guard` (1 HP, безоружен, чувства ~1, пауза) — учебная жертва: путь `ELM1_Scene02` (release, реплика 122, анимация `summon_test:1` импульсом 5, колесо+ворота), а путь `wolraid2_ep` натравливает на него волка (импульсы 11 и 112 CHARGE с `ELM1_Guard`). `dieknight` (L1, HP 2): триггер спавнит, `ON_SPAWN→0x111;dieknight;7;100` — умирает сам + толчок 15. `dedpal_ch`/`dedpall`/безымянный — трупы (`SpawnDead+KeepBody`, `diverse:16/19`); `dedpall` спавнится триггером вместе с лужей крови.
- **Iellon_Outpost_D** (8: L2×6, L3×2). `deadman1` (L2, безоружен, HP 5, Avoid+Coward, скорость 3.5, пауза, scriptmute) — сценарная жертва: путь `ep_deadman` (release + анимация `Main\Default:2`), путь `ep_orc1_0` добивает (`0x111;deadman1;7;100` + кровь), `ON_DIE` запускает `ep_orc1_1/ep_orc2_1`. `orc_killer1` (L2)/`orc_killer4` (L3, Normal, sight 800) — волны против орков по таймеру `ep_orc_killers`; башенные триггеры бьют орков (`;7;30`), когда убийцы внутри. `GatePal02` (L2 Berserker) + рыцарь `GatePal01` + арбалетчики — стража ворот со взаимными `AI_FRIEND`. `JS_rofar_ch2/ch4` — спавн+follow, `ON_DIE`→`JS_rofar_wi1`. `bckg_pal` — триггер `Once`.
- **Iellon_Outpost_L** (8: L0×3, L1×3, база×2). `bk_e6` (L0, HP 20): `ON_ENEMY_SPOTTED→0x111;bk_e6;31;bk_e7` — приказ 12 «целиться и ударить» по `bk_e7`. `IngateDF01` (L1, HP 20, Normal, `combo+switchweapon`) — гарнизон ворот; пути шлют ему импульс 64 (= Survive) и поджигают (`fire_p_starter`). 4 трупа `SpawnDead+KeepBody+NonPushable`. Два станта на **базовом** `AI_PALADIN`: `JS_Fallpal` (пауза, `ON_SPAWN` звук `ai_knight03b`) падает с неба — триггер пересечения добивает (`;7;500` + кровь + `land_hard02d`); `pallofly` (HP 1/10, immune, толчок 42) — путь `J_backbl_ep`: спавн, тряска камеры `0x1011`, снятие неуязвимости, добивание (`;7;50`).
- **the_great_wall** (7: L1×1, L2×1, L3×5). `Pally1` (L1 Berserker+aggressive): `ON_INJURED→0x111;Pally1;0` (сброс блока при ранении). `GettnSnipPal` (L3 Hold) — спавн триггером/ключом `pickup_key_silver`. `DoorPally` (L3, ранг 70). `RushPal2` (L2 Berserker): `ON_SPAWN→0x111;RushPal2;20;1,0,0` (сырой вектор хода), `ON_DIE→Defenders`; путь `Defenders` (AutoStart) спавнит RushPal1–5. `PalPatroller1` (L3 Patrol), `Coinman1`/`MoreAgain` (L3) — спавн по подбору монеты (`MSG_ONPICKUP→путь`).
- **Wilderness_I** (4: L2×2, L3×2). `Paladin02` (L3! Patrol, но `MODEL PaladinA2` — внешность L2, квирк) и `Paladin03` (L2 Patrol); триггер спавнит их P0 0 и одновременно `Paladin01` P0 1 — но `Paladin01` это `AI_KNIGHT_L2` (см. knight.json), не наш юнит. `Knight002` — наоборот наш L2 (Patrol, `ITEM0 lightshort`) под рыцарским именем. `runzer_ch` (L3) — спавн+release.
- **Wilderness_II** (4: L2×4). `Pal1` (Berserker+aggressive): путь `Pal1EP` (follow 3, импульс 65 `PalHolding` = Patrol на объекте `PalHolding` — существование объекта не установлено, звук `co_paladin014`, release), `ON_DIE→Pal2EP`. `DeadPal1` — статуя (Hold 1, чувства 1, HP 10), спавн путём-взрывателем. `Pal4` (immune, HP 80): путь проигрывает `diverse:10→:11` (импульс 5), снимает неуязвимость, release. `Pal5` — спавн+follow+release по `Once`-триггеру.

## Отличия ремейка, ошибки оригинала, Р15

Статический вывод (рантайм не запускался; наличие функции ≠ parity). Общие Р15 (выбор оружия, DETECTED, Explore-токены, принудительная цель) — см. [nightcrawler.md](nightcrawler.md#отличия-ремейка-ошибки-оригинала-р15), не перепроверялись.

- **Ремейк специфики паладина не содержит.** Поиск по `src/` — 0 совпадений в ИИ/персонажах (`AI/`, `CharacterObject.cs`, `Characters/`, RPG); единственные упоминания — `DefaultCharacter = "Player_Paladin"` ([GameObject.cs](../../src/Reclave.Game.Server/GameObject.cs)) и пример `--model Player_Paladin` ([DesktopOptions.cs](../../src/Reclave.Desktop/DesktopOptions.cs)). Поведение задаётся данными через общее ядро; проверка на паладине не проводилась.
- **Ошибки оригинала, специфичные для юнита, не обнаружены.** Найдены только квирки данных (сохранять как есть, не чинить молча): двойные веса в `Ai_Paladin` (действует второй набор); общее имя `rolorpa` у паладина и инженера; `MODEL PaladinA2` у L3 `Paladin02`; два живых станта на базовом `AI_PALADIN`; пустой `L1_Act` (HP/оружие — умолчания движка, точные значения не установлены).

## Предложенные проверки (не запускались)

1. **Патруль с арбалетом (Celadia 261).** Состояние: игрок в 500 ед. Триггер: заметить игрока. Ожидание: стрельба из `crossbow_light` (35, прицел со scatter 0.005), при ранении — `ON_INJURED→11;$player`, игрок враг; вблизи — переход на broad через `switchweapon`.
2. **deadman1 (Outpost_D).** Состояние: путь `ep_deadman` стартован. Триггер: таймлайн `ep_orc1_0`. Ожидание: release+анимация, поведение Avoid (бежит от DETECTED-врагов, блок всегда), добивание `;7;100`, `ON_DIE` стартует `ep_orc1_1/ep_orc2_1`.
3. **JS_Fallpal (Outpost_L 646).** Состояние: игрок у триггера 649. Триггер: войти. Ожидание: спавн базового `AI_PALADIN` в воздухе, падение, при пересечении триггера 647 — урон 500, кровь, звук приземления.
4. **pallofly (Outpost_L 661).** Состояние: путь `J_backbl_ep` стартован. Триггер: t=1 с. Ожидание: толчок 42 при спавне, тряска камеры игрока, снятие immune (`0x100D` P0 0), смерть от `;7;50`.
5. **Csl02 Soldier.** Состояние: ролик идёт. Триггер: путь `SoldierPort`. Ожидание: призрак+телепорт к порту+release; реплика 115 `csl02_05` с `Soldier01`.
6. **rolorpa (Celadia).** Состояние: игрок у `mrc_hnt_tr`. Триггер: войти. Ожидание: спавнятся ОБА — `AI_PALADIN_L0` (385) и `AI_ENGINEER_L0` (386).

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg` → `Ai_Paladin` (~L2791), `Ai_Paladin_L0/L1/L1_Act/L2/L3`; `TplCharacters.xrg` → `template_paladin` (L91), `player_paladin*` (L154–185). Локальные копии: [registry](../../analysis/work/muse-units/registry/). Оружие: `RpgWeapons.xrg` → `weapon_sword_lightshort/broad/dwarven/bastard/warrior/mordessa`, `weapon_dagger_short/long`, `weapon_crossbow_light/heavy`.
- Расстановки: [paladin.json](../../analysis/work/muse-units/worlds/paladin.json) (8 миров, TemplateChain+триггеры); слияние: [census-managed-current.json](../../analysis/work/ai/census-managed-current.json); кампания/волны: `Campaign.xrg` (12 `survival_enemies`, паладина нет; `defaultcharacter paladin`).
- Механика (ранее проверено, ссылки): [ai.md](../../analysis/gameplay/ai.md) (ядро `GC:0x100A9800`, ключи, восприятие, `GC:0x101462A0` появление), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (Survive/Hold/Patrol/Avoid/Engage, личности, импульсы `0x111`, приказы), [character.md](../../analysis/gameplay/character.md) (`0x100B/0x100C/0x100D/0x5001/0x1017`, смерть `GC:0x1014FC80`), [objects.md](../../analysis/gameplay/objects.md) (`0x110/0x30/0x31`), [rpg.md](../../analysis/gameplay/rpg.md) (урон `GC:0x1014CF30`), общий разбор NPC: [nightcrawler.md](nightcrawler.md).
- Проверено самостоятельно по первичным данным: матрица 6 шаблонов, отсутствие в Survival, все 47 инстансов и их оверрайды, сценарные связки выше. Общее ядро/восприятие/бой — взято из указанных исследований, повторный аудит не проводился.

Полные имена назначенных вариантов этого разбора: `Ai_Paladin`, `Ai_Paladin_L0`, `Ai_Paladin_L1`, `Ai_Paladin_L1_Act`, `Ai_Paladin_L2`, `Ai_Paladin_L3`.
