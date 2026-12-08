# Lich (лич)

Тёмный маг-призыватель команды 1: дальний бой посохом рока (`StaffSummon`), магический щит, ударная волна, призыв теневого скелета; в ближнем бою — кинжал. Все пять назначенных шаблонов (`Ai_Lich`, `Ai_Lich_L0–L3`) — только NPC под ИИ; управление игроком — отдельные шаблоны `player_lich`, `player_lichA1–A3` (NPC_AI нет, автономного ИИ не назначать). `template_lich`, `template_char` — базовые шаблоны, не живые юниты. Challenge- и Vatar-вариантов нет: поиск «lich» в `TplChallenge.xrg`, `TplVatar.xrg`, `RpgAmmo.xrg` — 0 (подтверждено).

Модели: `players\Lich\Lich` (база, L0), `LichA1/A2/A3` (L1–L3). Свои списки есть: `Anim_Lich`, `Dlg_Lich` (файлы `Sbz1/Anim/Anim_Lich.xrg`, `Sbz1/Dialogues/Dlg_Lich.xrg` существуют в установленной игре, подтверждено). Ключ `CHARACTER`: `Lich` / `Lesser Lich` / `Lich` / `Greater Lich` / `Arch Lich`. Мана видна (`show_mana 1`).

## Варианты

### Сводка: родители и ИИ

| Вариант | Родитель | AI_TYPE | Поведение |
|---|---|---|---|
| Ai_Lich | template_lich | Character (насл.) | Survive (умолч.) |
| L0 | ai_lich | Character (насл.) | Survive (умолч.) |
| L1 | ai_lich | Character (насл.) | Survive (умолч.) |
| L2 | ai_lich | Character (насл.) | Survive (умолч.) |
| L3 | ai_lich | Character (насл.) | Survive (умолч.) |

Источник: `Tpl_AICharacters.xrg` блоки `Ai_Lich*`. `AI_TYPE Character` — явный ключ `template_char` (`TplCharacters.xrg`); `ai_behaviour`/`ai_personality` нигде в цепочке нет → Survive/Normal по умолчанию (подтверждено census: расставленные личи — `CHARACTER`, Normal). Команда: 1 (явно в `template_lich` и L0–L3; база наследует).

### Сводка: прочность и оружие

| Вариант | HP / мана | Посох + кинжал | MaxSpeed |
|---|---|---|---|
| L0 | 90 / 300 | item_staff_doom (?) + 10 | 7.0 |
| L1 | 140 / 300 | doom + long 20 | 7.25 |
| L2 | 190 / 300 | doom + curved 30 | 7.5 |
| L3 | 380 / 400 | doom + poison 50 | 7.75 |

### Ai_Lich (база)

Не боевой вариант сам по себе: задаёт всей линейке веса приёмов `charge 15`, `dodge 5`, `riposte 25`, `wait 10`, `tauntchance 0`, `standfast 25`, `flank 20`; `ai_evadespeed 5`, `speed_jump 18`, `phys_height_crouch 20`; `skill_magic 0.5`, `skill_summon 1.0`, `skill_dagger 1.0`; `ai_useflags shockwave+magicshield+summon`. Единственное живое использование базы — `SL_ch` в `Iellon_Outpost_D` (см. размещения).

### Ai_Lich_L0

HP 90. `skill_magic 0.3`, `summon 0.7`, `ai_skill 50`, `aimbonus 2`, `useflags magicshield+summon`. Квирк данных: `item0 item_staff_doom` — такого шаблона нет ни в одном локальном реестре (поиск — 0; вывод: опечатка вместо `weapon_staff_doom`, в бою остаётся кинжал short 10 + щит; реакция движка на неизвестный ключ — не установлено). В мирах выборки не расставлен, в волнах Survival отсутствует — только данные.

### Ai_Lich_L1

HP 140. `skill_magic 0.5`, `summon 1.0`, `ai_skill 60`, `aimbonus 4`, `useflags magicshield+summon`. Посох рока + long 20. В мирах выборки не расставлен; встречается только в Survival `l_c3_1`.

### Ai_Lich_L2

HP 190. `skill_magic 0.7`, `ai_skill 70`, `aimbonus 8`, `useflags shockwave+magicshield+summon`. Посох рока + curved 30. Только Survival `l_c3_2`.

### Ai_Lich_L3

HP 380, мана 400. `skill_magic 1.0`, `ai_skill 80`, `aimbonus 10`, полный `useflags`. Посох рока + poison 50 (`poison+blockable`, `attach_poison`). Единственный вариант с расстановками в мирах (27 шт.) + Survival `l_c3_3`.

### player_lich, player_lichA1–A3

Управление игроком (`TplCharacters.xrg`, NPC_AI нет). Посохи `staff_doom` + `staff_darkness2`, кинжал curved; `skill_summon 1.0/1.5/2.0/2.5` по ступеням брони; `manareg_delay 1`; полные `useflags` (+`combo+switchweapon+alwaysblock+scriptmute`). Открывается наградой `character:lich` за `d_m9` (`Campaign.xrg`), стартовый набор — `item_staff_shield`, доступен `weapon_staff_doom` с `d_m10`.

Защита (все уровни, явно): DF skin 1.0, голова ×2, ноги ×0.25, руки ×0.5, прочее 0; Sniper по голове ×4 (L0/L1), ×3 (L2/L3). PF растёт: ближний 0/0.3/0.5/0.7, Cold/Poison/Magic/Summon 0.05/0.1/0.2/0.3. В L0/L1 группа записана как `Cold+Posion+...` (опечатка; эффект на разбор — не установлено).

## Общее поведение и числа юнита

Механизмы ядра — из [nightcrawler](nightcrawler.md), [assembly](assembly.md) и `analysis/gameplay`; ниже только числа лича и переходы. Точечно подтверждено: враг `GC:0x100A2C40`, союзник `GC:0x100A2D50` ([ai.md](../../analysis/gameplay/ai.md)); таблица импульсов ([ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md)).

- **Появление.** У всех 28 расстановок `FLAGS WaitSpawn`; пробуждение сообщением `0x100B` (`GC:0x101462A0`), неактивный пропускает тик. `SPAWN_ANIM`/эффектов в шаблонах нет.
- **Пауза.** `AI_ONSTART_PAUSE 1` у `SL_ch`, `lch1_ch`, `zlch_ch1` (импульс 2, `GC:0x100AD750`: поведение не вызывается, восприятие работает); снятие — импульс 0 / смена поведения / следование. Плюс `AI_ONSTART_IMMUNE 1` у тех же (неуязвимость со старта).
- **Активация/LOD.** `AI_ACTIVATIONTIME 20` (насл.); радиус пробуждения `max(awareness, sight, hearing, 1024)` = 1024; урон будит. LOD общий. Vatar-личи с `AI_AWARENESS 2048` автозамечают в 2048 после релиза.
- **Восприятие.** Умолчания 50/50/50, дальности 1000/500, awareness 48. Оверрайды: `InHoLichFlyer2` 100/100, слух 600, FOV 220; `InHoLichFlyer3` слух 800, FOV 200 (FOV в градусах, шире умолч. 135 — подтверждено данными).
- **Отношение.** Команда 1: враги — все, кроме 1 и −2 (`GC:0x100A2C40`). Ранг 255 (умолч.), кроме `WaterLich` 70. `SL_ch` — команда −2 (мирные): врагов нет; будучи ранен, станет −3 и шлёт `0x6014` (`0x121`, общее).
- **Каркас такта.** Survive-рутина (блуждание, `GC:0x1007FA80`) → SPOTTED-враг → бой по личности Normal → потеря цели → расследование шума → рутина. Переоценка цели каждые 10 тактов (`GC:0x10079FD0`). Токены: дальний бой без токена, погоня — общий пул 3 на мир.
- **Условие → действие → выход.** Враг замечен → Engage дальняя ветка (стой и стреляй) → враг вне дальности → погоня → дистанция закрыта → огонь. Ранен + `magicshield` + SKILL ≥ 25 + мана на 3 с → щит (`SHIELD_MAGIC`; все уровни годны: SKILL 50+, мана 300+, расход 4/0.2 с). Щит поднят + враг ближе 150 + `shockwave` + мана 50 → волна → перезарядка 1.5 с. Удержание призыва 0.6 с + мана 150 + `summon` → скелет (макс. 1, 20 с) → перезарядка 2 с. Таунтов нет (`tauntchance 0`). Уклонение/блок/отступление — общие; берсерк (Survival) не блокирует и не уклоняется.
- **Уникальное.** Призыватель на `StaffSummon` (единственный штатный пользователь посоха рока среди NPC); NPC-флаги без `switchweapon` → смена посох↔кинжал по дистанции не ожидается (вывод из ключей; оригинал точечно не перепроверялся).

## Оружие и способности

`RpgWeapons.xrg`: `weapon_staff_doom` (`StaffSummon`, `RANGED_MAGICSTAFF_SPIRIT`, дальность 2048 насл. `template_staff`). Атака: снаряд `WraithSpirit` + `WraithRelease`, мана 50, перезарядка 0.3; `attack_damage` у посоха нет — урон задаёт снаряд (не установлено, определения нет в локальных реестрах). Щит `DoomShield`, волна `DoomShockwave` (мана 50, перезарядка 1.5). Призыв: `AI_Skeleton_Summon`, порог удержания 0.6 с, мана 150, перезарядка 2.0, stall 3.5, задержка 3.5 (синхрон с анимацией), место 50–150 от кастера, отступ от стен 30. Анимации `template_staff`: cast `animlist:209`, summon `:211`, shockwave `:216`, shield `:217`. Скелет (`Ai_Skeleton_Summon`): поведение Follow, HP 300, молот + щит тени, скорость 8, ground-эффект `SkeletonSpawn2`.

Исключение: `Lichy` (Ark #350) несёт `weapon_staff_darkness` (`StaffFire`, урон 45 `magic+blockable`, мана 30, перезарядка 0.7, волна 150) — единственный оверрайд оружия. Кинжалы: урон 10/20/30/50 (`stab+blockable`, у L3 яд), `melee_numbasic 7`, комбо ×3; веса приёмов — базовые (см. выше), отдельных босс-фаз у типа нет.

## Размещения и сценарии

28 инстансов в 6 мирах (`analysis/work/muse-units/worlds/lich.json`; цепочка шаблонов — первичное доказательство, имена — вторичное). Все L3, кроме одного базового.

- **Ark_Moor_L (9×L3).** `InHoLichFlyer3/2` (Survive, слух/FOV-оверрайды, `ON_DIE → be5_s/be4_s`, дроп зелья); `Lichy` (щит-флаг, посох тьмы); `Lichy2/Lichy3` (Hold, `MAXDISTANCE 32`, `SPEED_FORWARD 5`, `ON_DIE → Lich*DieEP`); `Lichy4/5` (`ON_DIE → DorTrgSpawn2`); `LichUnspawn` (Hold 8, `ON_INJURED → LichDishCtrl;2`); `MetaBackLich` (только `shockwave`, `ON_DIE → KuggisTrgSpawn;2`). `USEFLAGS 0` у Flyer2 — все приёмы посоха выключены (вывод). `LichMetaWrat` из census — ядро Wraith, не лич (исключён по CoreType).
- **Kam-Zara (5×L3).** `master_lich` (`AI_ONSTART_AGGRESSIVE 1`, `ON_DIE → zale_end` — сценарный якорь); `InHoLichFlyer` (Patrol — единственный патруль типа); `InHoLichFlyer2` (`ON_DIE → tele_spawn`); `WaterLich` (ранг 70); `LichStone01` (Hold, скорость 7).
- **Sanctuary (4×L3).** Ритуальная группа: `lch1_ch`, `zlch_ch1` (пауза+иммунитет; `ON_INJURED → zlch_start`); `zlch_ch2` (`ON_SPAWN 0x111;zlch_ch2;11;$player` — импульс 11 «сделать врагом», точный объект — не установлено; `ON_DIE → zlch_end`); `camera_fm` — лич по CLASSNAME, имя указывает на маркер камеры (роль не установлена, степень доказательства — только цепочка).
- **Underworld_I (2×L3).** `lich01` (`AI_ONENEMYSPOTTED_RELEASE 1`, `AI_IDLESPEED 3`); `Skel004_2` без оверрайдов.
- **Vatar (7×L3).** Все `TEAM 1`, `AI_AWARENESS 2048`; `spawn_s4` (`ON_DIE → spawn_5/spawn_6`); `SkelU5v/SkelU6v` (`ON_DIE → SkelFxU57_tv`). Имена `Skel*` скелетные, но CLASSNAME лич — доказательство по цепочке.
- **Iellon_Outpost_D (1×база).** `SL_ch`: `AI_LICH`, команда −2, `WaitSpawn+NonPushable`, пауза+иммунитет, пустой `RPGOBJECT` (безоружен) — статист катсцены (вывод).
- **Survival (Hagastrom, `Campaign.xrg` `l_c3_1/2/3`, лимит 60 с).** L1: волна 4 (`lich_L1` + 2×`Ch_bombardier_L3`). L2: волна 2 (2×бомбардир + лич), волна 3 (+2×ассасин), волна 4 (2×Ch-бомбардир + лич + берсерк). L3: волна 1–2 (2×Ch-бомбардир + лич [+ берсерк]). Волна создаётся `GC:0x100437E5`, опрос `GC:0x10044025`; каждый враг получает 0x111/98 (Berserker) и 0x111/42 = 16000 (осведомлённость: P0 41–54 — «ранг, осведомлённость, …», т.е. 42 = awareness, подтверждено таблицей импульсов). Следствие (вывод): в Survival личи не поднимают щит, призыв доступен.

## Ремейк и странности оригинала

Только специфичное для лича (статика, runtime не проверялся). Общее — [nightcrawler](nightcrawler.md), [assembly](assembly.md), планы stage-5-4/5-5; Р15: ошибки чиним, дизайн храним.

- В `src/` нет лич-специфичного кода: поиск «Lich» по `*.cs` (без `bin/obj`) — 0; поведение собирается общим ядром из данных.
- Наблюдение (статика): ремейк разрешает волну только при `ClassName == "stafffire"` ([AiCore.Combat.cs](../../src/Reclave.Game.Server/AI/AiCore.Combat.cs):140-142), а посох лича — `StaffSummon`; по статике волна лича в ремейке мертва, хотя в оригинале у посоха есть `shockwave`-ключи. Паритет не проверен, требует runtime-проверки.
- Призыв в ремейке: `staffsummon` + мана ≥ 100 ([AiWeapon.cs](../../src/Reclave.Game.Server/AI/AiWeapon.cs):159-161) против `summon_manacost 150` оригинала — расхождение порога (общий код, задевает лича напрямую).
- Кандидаты в ошибки оригинала: `item0 item_staff_doom` у L0 (шаблона нет в реестрах); `Posion` в PF L0/L1; дубль `*model` в `template_lich` (второй — `sorceress`, NPC не задет — у всех явные модели). Эффекты на движок — не установлены.

## Проверочные сценарии (предложенные, не запускались)

1. Исходно: L3 Survive, игрок в зрении. Триггер: SPOTTED. Ожидается: Engage, стоит и стреляет `WraithSpirit`; вне дальности — погоня без кайта.
2. Исходно: раненый L3, мана ≥ 60. Триггер: враг атакует. Ожидается: подъём `DoomShield`; при враге ближе 150 — волна, перезарядка 1.5 с.
3. Исходно: L3, мана 300. Триггер: бой, удержание 0.6 с. Ожидается: призыв 1 скелета на 50–150, длительность 20 с, скелет в Follow; повторный призыв не раньше перезарядки 2 с.
4. Исходно: `Lichy2` (Hold 32). Триггер: враг за 32 от точки. Ожидается: преследование в пределах 32, возврат.
5. Исходно: `SL_ch` (команда −2, пауза). Триггер: удар игрока. Ожидается: команда −3, сигнал `0x6014`.
6. Исходно: волна Survival с личом. Триггер: спавн волны. Ожидается: личность Berserker, awareness 16000, щита нет, призыв работает.

## Ссылки

- Данные: `Tpl_AICharacters.xrg` `Ai_Lich` (2105), `Ai_Lich_L0` (2133), `L1` (2172), `L2` (2211), `L3` (2250), `Ai_Skeleton_Summon` (5079); `TplCharacters.xrg` `template_char` (1), `template_lich` (849), `player_lich*` (892–931); `RpgWeapons.xrg` `template_staff` (1867), `weapon_staff_darkness` (2100), `weapon_staff_doom` (2321), кинжалы (short/long/curved/poison); `Campaign.xrg` слоты (339), Survival (1136–1166), награда `d_m10` (894), экипировка (2005, 3008).
- Размещения: `analysis/work/muse-units/worlds/lich.json` (28 шт., 6 миров); сводка — `analysis/work/ai/census-managed-current.json` (`Worlds[].Ai`, `Templates`).
- Механизмы: [nightcrawler](nightcrawler.md) (ядро Character, восприятие, токены), [assembly](assembly.md) (щит/волна посоха, берсерк), [ai.md](../../analysis/gameplay/ai.md) (команды `GC:0x100A2C40`, чувства `GC:0x100A8E60`), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (импульсы `GC:0x100AD750`, приказные слоты), [rpg.md](../../analysis/gameplay/rpg.md) (посохи `GC:0x100BDAE0`, `StaffSummon` `GC:0x100C1B30`), Survival `GC:0x100437E5`/`GC:0x10044025`.
- Ремейк (статика): [AiConfiguration.cs](../../src/Reclave.Game.Server/AI/AiConfiguration.cs) (флаги, умолчания), [AiCore.Combat.cs](../../src/Reclave.Game.Server/AI/AiCore.Combat.cs) (щит/волна), [AiWeapon.cs](../../src/Reclave.Game.Server/AI/AiWeapon.cs) (призыв).

## Дополнение: динамические волны Survival

Дополнительная проверка первичных данных вызывающей стороной: `Campaign.xrg` → `challenges` → `SURVIVAL_ENEMIES`. Это динамическое появление; отсутствие статической расстановки в `OBJECTATTRIBS` его не исключает.

| Испытание | Мир | Волна: шаблон × количество |
|---|---|---|
| `l_c3_1` | `hagastrom` | 4: `Ai_lich_L1` ×1 |
| `l_c3_2` | `hagastrom` | 2: `Ai_lich_L2` ×1; 3: `Ai_lich_L2` ×1; 4: `Ai_lich_L2` ×1 |
| `l_c3_3` | `hagastrom` | 1: `Ai_lich_L3` ×1; 2: `Ai_lich_L3` ×1 |

После успешного создания каждого врага `GC:0x100437E5` шлёт `0x111/98` (личность **Berserker**) и `0x111/42` со строкой `16000` (**AI_AWARENESS=16000**, поле ядра +1056, `GC:0x100AD750`). Это переопределяет соответствующие настройки шаблона; HP, оружие и прочие данные берутся из названного шаблона.

Точка появления — свободная `info_player_start`: `GC:0x10040455` при параметре 0 сортирует сначала точки с TEAM=1, затем TEAM=0, далее прочие, внутри группы — дальше от первого игрока. TEAM точки не является новым TEAM самого юнита. `GC:0x10044025` опрашивает врагов сообщением `0x1002` и запускает следующую волну, когда текущая перебита.

Условия и команды проверены статически по оригинальным функциям вызывающей стороной; запуск Survival не проводился. Общая механика: [game.md](../../analysis/gameplay/game.md). Точные записи: [campaign-survival.json](../../analysis/work/muse-units/campaign-survival.json).
