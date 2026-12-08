# Sorceress (волшебница)

Маг дальнего боя тёмной стороны (`team 1`), ядро `Character`, личность Normal. Штатное оружие — посох `StaffFire` + кинжал + `item_staff_shield`. Живые NPC-варианты: `Ai_Sorceress_L0–L3`. `template_sorceress` и `Ai_Sorceress` — базовые шаблоны, не юниты. Игровые `player_sorceress(+A1–A3)` — управление игроком, автономного ИИ у них нет.

Общее ядро (такт, активация, восприятие, Survive/Explore/Engage, сообщения, ближний бой) — см. [nightcrawler](nightcrawler.md) и [ai.md](../../analysis/gameplay/ai.md), `ai-behaviours.md`. Ниже только данные и особенности Sorceress; самостоятельная проверка помечена [П], вывод — [В], неустановленное — [?].

## Варианты: кратко [П]

| Вариант | HP / мана | Посох (урон) | Флаги |
|---|---|---|---|
| L0 Novice | 70 / 300 | poison (25) | magicshield |
| L1 | 120 / 300 | lightning (40) | magicshield+summon |
| L2 Adept | 170 / 300 | darkness (45) | shockwave+magicshield+summon |
| L3 High | 340 / 300 | fire (65) | shockwave+magicshield+summon |

Источник: `Tpl_AICharacters.xrg:1939–2103`; урон/мана посохов — `RpgWeapons.xrg:1998–2237`.

### Ai_Sorceress (база)

Родитель `template_sorceress` → `template_char` → `character`. `AI_TYPE` Character — наследовано от `template_char` (`TplCharacters.xrg:32`); `AI_BEHAVIOUR`/`AI_PERSONALITY` не заданы → Survive/Normal по умолчанию [П]. Тактика общая для линейки: evade 5, charge 20, dodge 10, riposte 10, wait 10, taunt 0 (никогда), standfast 20, flank 20; прыжок 18, присед 19 [П].

### Ai_Sorceress_L0 — Sorceress Novice

HP 70, мана 300, `skill_magic 0.5`, `skill_dagger 1.0`. Посох poison: 25 `poison+blockable`, мана 15, перезарядка 0.3; кинжал short (10). `ai_skill 50`, `aimbonus 2`, `maxspeed 7.0`. Голова ×2 (+Sniper ×4). Модель `Sorceress` [П].

### Ai_Sorceress_L1

HP 120, `skill_magic 0.7`. Посох lightning: 40 `magic+blockable`, мана 30, перезарядка 0.8; кинжал long (20). `skill 60`, `aim 4`, `maxspeed 7.2`. Sniper по голове ×4. Модель `SorceressA1` [П].

### Ai_Sorceress_L2 — Sorceress Adept

HP 170, `skill_magic 1.0`. Посох darkness: 45, мана 30, перезарядка 0.7; кинжал curved (30). `skill 70`, `aim 8`, `maxspeed 7.4`. Sniper ×3. Модель `SorceressA2` [П]. Самый расставленный вариант: 8 инстансов.

### Ai_Sorceress_L3 — High Sorceress

HP 340, `skill_magic 1.5`. Посох fire: 65 `fire+blockable`, мана 30, перезарядка 1.0; кинжал poison (50). `skill 80`, `aim 10`, `maxspeed 7.6`. Sniper ×3. Модель `SorceressA3` [П]. На картах нет — только волны Survival (ниже).

### player_sorceress, A1–A3

Управление игроком [П]: staff poison + lightning2, dagger long, `manareg_delay 1`, флаги `shockwave+magicshield+summon+combo+switchweapon+alwaysblock+scriptmute`. A1–A3 меняют только модель и `skill_magic` 1.5/2.0/2.5 [П].

### Отсутствующие [П]

Ступеней выше L3, сюжетных и `Ch_sorceress` вариантов нет — поиск по `TplChallenge.xrg`, `TplVatar.xrg`, `RpgVatar.xrg`, `Sv.xrg`, `Templates.xrg`, `RpgAmmo.xrg` пуст.

## Что уникально у Sorceress

- Ни один NPC-вариант не имеет `switchweapon` [П]. По `ai.md` смена посоха на кинжал в клинче идёт только с этим флагом → она остаётся с посохом; ответ на сближение — волна `shockwave` (щит, враг ближе 150, мана 150–200) [В].
- Флаг `summon` у L1–L3 [П], но все штатные посохи — `rpgclass StaffFire` без ключа `SUMMON`; существ призывает только `StaffSummon` (`rpg.md`) → эффект флага не установлен, вероятно холостой [?].
- Магический щит: нужны ранение, `SKILL ≥ 25`, мана на 3 с (`ai.md`) — проходят все ступени [В]. Урон посохов фиксирован; масштабируется ли он `skill_magic` — открытый вопрос `rpg.md` [?].
- `AI_USERANGED` и `AI_MAXSHOOTINGRANGE` не заданы → выбор по дальности выключен, стрельба без предела; дальность `template_staff` 2048 [П].
- Защита от магии/призыва нулевая на всех бронях; физика режется до 0.7 на plate у L3 [П].

## Размещения (15 инстансов, все WaitSpawn) [П]

| Мир | Вариант | Имя | Поведение |
|---|---|---|---|
| Ark_Amar | L2 | asspat1_ch | Patrol |
| Ark_Moor_D | L0 | Socress2 | Hold |
| Ark_Moor_D | L0 | Soc2Dumy | Survive |
| Deserted_Temple | L0 | Reinforcement2 | Survive |
| Deserted_Temple | L0 | Soccen | Hold |
| Deserted_Temple | L0 | ReinforceGob1 | Survive |
| Divided_City | L1 ×2 | sorc1/2_ch | Survive |
| Kam-Zara | L2 ×7 | см. ниже | Patrol/Hold/Survive |

Подтверждено `worlds/sorceress.json` + census (имена, ключи, пути). Поведение Survive — умолчание там, где ключа нет.

### Ark_Amar: asspat1_ch (L2)

Patrol по `asspat1_ep` (путь есть, статус `engine_path`), `idlespeed 3`, `sightrange 600` (уже умолчания 1000), дроп `item_stone_sapphire`. Спавн: `TRIGGER_EXT` obj309 `0x100b;asspat1_ch;1` по игроку, Once [П].

### Ark_Moor_D: Socress2 + Soc2Dumy (L0)

- Socress2: Hold, `maxdistance 0`, `ONSTART_AGGRESSIVE` (импульс 36 — атака), skill/reasoning/sight/hearing = 100, override `ITEM0 weapon_staff_fire` — пушка L3 у L0 [П]. Сценарий: `SpawnOrder` шлёт `0x100b` (спавн) ей и поддержке; `SocWalker` — follow-1 + реплики 103, 159; триггер obj87 — реплика 162; `ON_DIE` предка bsup_e2 — реплика 151 [П]. Номера реплик `Dlg_Sorceress` не расшифрованы [?].
- Soc2Dumy: Survive, `NonPushable`, `ITEM0 weapon_staff_fire`, `speed/idle 9`. Путь `Soc2DumyEP`: follow-1, реплики 121/126, склейка-16, снова 1, затем `0x30` (удаление) [П].

### Deserted_Temple

- Reinforcement2 (L0): override `ITEM0 weapon_axe_short` — чужой топор вместо посоха; `sightrange 90` (почти слепая), `idle 5`, `speed 6` [П]. Путь `Explore3` шлёт ей follow-3; `Reinforcements2` — спавн (`0x100b`), затем fade `0x12a`, победа; `DumyDestruct` удаляет (`0x30`) [П].
- Soccen (L0, Hold): HP 85/85, `skill 30`, `sightrange 600`, `AI_FRIEND0/1 OrreVakten1/2`, `rank 40`, `ON_DIE`/`ON_ENEMY_SPOTTED` → `SoccenSnd` [П, census]. Спавн через `DruidRoomStart` (`0x100b`); `DieDamnIt` шлёт `0x111;Soccen;23` — по таблице приказов это прыжок, имя пути намекает на добивание: расхождение имени и кода, нужен рантайм [?].
- ReinforceGob1 (L0): без overrides; спавн `0x100b` от `BombManTrg` по игроку [П].

### Divided_City: sorc1/2_ch (L1)

Без overrides, Survive [П]. Появление обставлено путями `sorc1/2_fx1` (частицы, через 2.2 с `0x100b` — спавн) [П].

### Kam-Zara (7× L2)

- TGateRusher2: Patrol `TGateRusher2P`, HP override 60/60, дроп `item_potion_health` [П].
- m_soc_e1/e2: без overrides; рядом пути `m_soc_p1/p2` (связь по близости имён — слабая) [П].
- jump_soc01: HP 120 (max насл. 170); триггер obj1067 `0x110;jump_soc01_p;1` [П].
- 3k_ev2_e1: Hold `maxdist 20`, `sight 100`; `ON_INJURED` → `0x111;…;72;$activator` = Engage, но `$activator` в 64–95 не резолвится → Engage без цели (`ai-behaviours.md`); `ON_ENEMY_SPOTTED` → `0x110;3k_ev2_e1_s;1` [П/В].
- 3k_ev3_e1: `sight/hearing/reasoning 100`, `sightrange 1500`, `hearingrange 800`; `ON_INJURED` → импульс 0 (release) [П].
- StartSoc: `sightrange 500`, `rank 10`, `hearingrange 128`, `ACTIVATIONRANGE 1024` — ключ не действует (`Init` перетирает, `ai.md`) [П].

### Survival: l_c3_3 Hagastrom [П]

`Campaign.xrg:1155–1166`. Волна 3: `…+Ai_sorceress_L2` (1 шт); волна 4: `…+Ai_sorceress_L3+Ai_sorceress_L3` (2 шт). Механика общая (`game.md`; 0x111/98 Berserker + 0x111/42 `AI_AWARENESS=16000`). Других появлений L3 нет.

## Ремейк (статика)

- Поиск `sorceress` в `src/` — 0 совпадений: спецкода нет, поведение полностью дата-драйвен через общие `AiCore.*` [П]. Parity не объявляю: зависят общие обработчики `RANGED_MAGICSTAFF_*`, UseFlags без `switchweapon`, импульсы 0/1/3/16/23/72, `ON_INJURED` с `$activator`.
- Специфичных ошибок оригинала не найдено. Общие (выбор первого оружия, `ACTIVATIONRANGE`, `$activator` в 72) — см. `ai.md`/`nightcrawler.md`, не перепроверялись.

## Предложенные проверки (не запускались)

1. L0 vs игрок в клинче: посох не меняется на кинжал, при мане ≥150 и щите — волна. Исходное: Engage, дистанция <150.
2. L0 ранена, мана полна: поднимает магический щит (SKILL 50 ≥ 25). Триггер: урон игроку.
3. Socress2: спавн по `SpawnOrder`, сразу агрессивна (ONSTART_AGGRESSIVE), стреляет огнём (override). Триггер: `0x100b`.
4. Soc2DumyEP: follow → реплики → склейка-16 → удаление `0x30`. Триггер: `0x110;Soc2DumyEP;1`.
5. 3k_ev2_e1 ранена: уходит в Engage без цели (не преследует конкретного). Триггер: `ON_INJURED`.
6. Survival l_c3_3 волна 4: две L3 с Berserker + awareness 16000. Триггер: смерть волны 3.

## Ссылки

- Шаблоны: [Tpl_AICharacters.xrg](../../analysis/work/muse-units/registry/Tpl_AICharacters.xrg) (Ai_Sorceress, L0–L3); `TplCharacters.xrg:32` (`ai_type`), `:754–847` (`template_sorceress`, `player_sorceress+A1–A3`).
- Оружие: `RpgWeapons.xrg:1867–1897` (`template_staff`), `:1998–2041` (poison), `:2051–2090` (lightning), `:2100–2139` (darkness), `:2198–2237` (fire), `:262–372` (кинжалы).
- Кампания: `Campaign.xrg:1155–1166` (l_c3_3), `:1792–1808`, `:2779–2796` (набор Sorceress).
- Миры: [sorceress.json](../../analysis/work/muse-units/worlds/sorceress.json) (5 миров, 15 инстансов); [census-managed-current.json](../../analysis/work/ai/census-managed-current.json) (слитые ключи, `ai_type=Character`, поведения).
- Механизмы: [ai.md](../../analysis/gameplay/ai.md) (ключи ядра, выбор оружия, щит), `ai-behaviours.md` (импульсы 0/1/3/16/23/36/42/72, приказы, поведения 64–73), `objects.md` (коды 0x30/0x110/0x111/0x100b/0x100c/0x12a), `rpg.md` (StaffFire/SUMMON, урон, мана), `game.md` (Survival). Функции: `GC:0x100AD750` (OnImpulse), `GC:0x100AC7F0` (SetBehaviour), `GC:0x100AFF00` (0x111).

## Дополнение: динамические волны Survival

Дополнительная проверка первичных данных вызывающей стороной: `Campaign.xrg` → `challenges` → `SURVIVAL_ENEMIES`. Это динамическое появление; отсутствие статической расстановки в `OBJECTATTRIBS` его не исключает.

| Испытание | Мир | Волна: шаблон × количество |
|---|---|---|
| `l_c3_3` | `hagastrom` | 3: `Ai_sorceress_L2` ×1; 4: `Ai_sorceress_L3` ×2 |

После успешного создания каждого врага `GC:0x100437E5` шлёт `0x111/98` (личность **Berserker**) и `0x111/42` со строкой `16000` (**AI_AWARENESS=16000**, поле ядра +1056, `GC:0x100AD750`). Это переопределяет соответствующие настройки шаблона; HP, оружие и прочие данные берутся из названного шаблона.

Точка появления — свободная `info_player_start`: `GC:0x10040455` при параметре 0 сортирует сначала точки с TEAM=1, затем TEAM=0, далее прочие, внутри группы — дальше от первого игрока. TEAM точки не является новым TEAM самого юнита. `GC:0x10044025` опрашивает врагов сообщением `0x1002` и запускает следующую волну, когда текущая перебита.

Условия и команды проверены статически по оригинальным функциям вызывающей стороной; запуск Survival не проводился. Общая механика: [game.md](../../analysis/gameplay/game.md). Точные записи: [campaign-survival.json](../../analysis/work/muse-units/campaign-survival.json).
