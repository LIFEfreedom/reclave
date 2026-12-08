# Assassin (ассасин)

Стрелок тёмной стороны (команда 1): арбалеты на L0–L1, луки на L2–L3, в ближнем бою — кинжал. Все живые варианты — NPC под общим ядром Character; собственных функций и строк в `GameClasses.dll` нет (поиск по `funcs.tsv`/`strings.tsv` — 0). Игровые варианты `player_assassin`, `player_assassinA1–A3` — управление игроком, ключей ИИ у них нет. В `TplChallenge.xrg`, `TplVatar.xrg`, `RpgVatar.xrg` ассасина нет (поиск — 0). Базовые `template_assassin` и `Ai_Assassin` — не юниты: прямых инстансов в мирах нет.

Модели `players\assassin\Assassin[A1/A2/A3].xmd` (файлы есть в `Sbz1/Models/Players/assassin/`), анимации `Anim_Assassin`, реплики `Dlg_Assassin`. CHARACTER-имена: `Assassin`, `Assassin Sneaker`, `Assassin Stalker`, `Assassin Elite`.

## Варианты

| Вариант | Родитель | team | HP |
|---|---|---|---|
| `Ai_Assassin` (база) | `template_assassin` | 1, насл. | — |
| `Ai_Assassin_L0` | `ai_assassin` | 1, явно | 60 |
| `Ai_Assassin_L1` | `ai_assassin` | 1, явно | 90 |
| `Ai_Assassin_L2` | `ai_assassin` | 1, явно | 160 |
| `Ai_Assassin_L3` | `ai_assassin` | 1, явно | 320 |

Общие ключи ИИ (все ступени): `AI_TYPE Character` (насл. от `template_char`), `AI_BEHAVIOUR` — default Survive, `AI_PERSONALITY` — default Normal, `ai_useflags switchweapon`, веса `charge 25`, `dodge/riposte 15`, `wait 5`, `tauntchance 15`, `standfast/flank 25`. Скорости: `speed_forward 8` (насл.), `speed_jump 18`, присед-бокс 19, `ai_evadespeed 5`.

| Вариант | Дальнее | Ближнее | Патроны |
|---|---|---|---|
| L0 | dwarven 40, дальн. 1024 | кинжал 10 | болты 120, насл. |
| L1 | heavy 65, дальн. 2048 | длин. 20 | болты 120, насл. |
| L2 | лук 70 | изогнутый 30 | стрелы burst 120, насл. |
| L3 | снайперский 150 | изогнутый 30 | стрелы burst 120, насл. |

Патроны и щит посоха наследуются из `rpgobject` блока `template_char` (`item_bolt_normal_120`, `item_arrow_burst_120`, `item_staff_shield`): вложенные блоки шаблонов сливаются поключно (`CopyDir`, `MSystem:0x100A9230`; ремейк повторяет в `TemplateLibrary.cs`). Поэтому безоружных ассасинов в данных нет. Следствие: штатный L2/L3 стреляет в burst-режиме (70/150), снайперский режим — только при явных `item_arrow_sniper_*`.

| Вариант | skill | aimbonus | maxspeed |
|---|---|---|---|
| L0 | 50 | 2 (0.10/такт) | 7.0 |
| L1 | 70 | 4 (0.20/такт) | 7.25 |
| L2 | 80 | 8 (0.40/такт) | 7.5 |
| L3 | 90 | 10 (0.50/такт) | 7.75 |

Навыки (лук/арбалет/кинжал/меч): L0 0.7/1.0/0.7/0.5, L1 1.0/1.2/0.8/0.7, L2 1.25/1.35/1.0/0.85, L3 1.5/1.5/1.5/1.0. `ai_hitratio` в шаблонах закомментирован → default 100; на уровнях 10/80/100. Переоценка приёма по формуле ядра: раз в ~12/4/2/1 тактов (вывод).

Входящий урон (явно в каждой ступени): голова ×2 по стихиям, Sniper ×4 (L0/L1) и ×3 (L2/L3); ноги ×0.25, руки ×0.5; защита от меча 0/0.3/0.5/0.7 по ступеням, от Magic/Summon — 0 всегда.

## Общее поведение и числа юнита

Механизмы ядра — из `nightcrawler.md` и `analysis/gameplay/ai.md`; ниже только числа ассасина.

- **Появление.** `WaitSpawn` у 28 из 33; с загрузки живут `1stWaveAssy1/2/3`, `gls_ass_ch`, `start_sniper` (подтверждено census: `Flags:""`). Спавн — `0x100B` (`GC:0x101462A0`), урон до него блокируется флагом.
- **Активация/LOD/токены.** Общие: радиус 1024, `AI_ACTIVATIONTIME 20` (насл.), погонь 3 и ближних 3 на мир (`Sv.xrg`). Ассасин-стрелок без токена погони стоит (WAIT).
- **Восприятие.** Default 50/50/50, дальности 1000/500, FOV 135; оверрайды: зрение 90–1280, слух 128–600. Враги команды 1 — все, кроме 1 и −2 (`GC:0x100A2C40`). Цель — ближайший замеченный враг, переоценка раз в 10 тактов.
- **Каркас такта.** Бой → расследование → рутина; терпение Normal 25–100, Berserker 0–49.

## Поведения и личности

По `assassin.json` (33 инстанса): Hold 11, Patrol 6, Survive по умолчанию 16. Личности: Berserker явно 5 (`Amb_gob`, `BenchAssy`, `OrcSpiralGu`, `BoxSassin`, `ab_e1`), Normal явно 4 (патрули `Ark_Amar`), остальные 24 — Normal по умолчанию.

- **Hold.** Поводки: 0 («турель», `start_sniper`), 8, 16, 48, 64, 256; без ключа — свободный бой и возврат. На время боя снимается `switchweapon` при `maxdist ≠ −1`.
- **Patrol.** Скорости 3–6, пути `engine_path`. `Leader2` (`Deserted_Temple`) без `AI_PATH` — идёт за объектом 0 (общий квирк, `ai-behaviours.md`).
- **Приёмы.** Все шесть весов ненулевые: CHARGE/FLANK/STANDFAST 25, DODGE/RIPOSTE 15, WAIT 5 — ближний бой разнообразнее, чем у ползуна.
- **Таунт** — шанс 15/200 раз в 10 тактов, но реплики 64 в `Dlg_Assassin` нет (есть 61/62/63/66) → насмешка немая (вывод). Реплики: боль 25/26, смерть 27, атака 40/41.
- **Блок** — нет: щита не выдан никому, `alwaysblock` отсутствует. **Застревание** — общее (обход, сброс раз в 100 тактов).

## Бой

- **Дальний.** Обработчики `BOW`/`CROSSBOW`, баллистика g 1.2 (`GC:0x10096870`), стрелы по приоритету SNIPER > EXPLOSIVE > FIRE > BURST. Точность копится со SKILL, `AIMBONUS` по неподвижной цели, выстрел режет её вдвое; `100−HITRATIO` % — нарочный промах. Упреждения нет. Арбалетчики L0/L1 бьют мгновенными болтами (`projectile_bolt_instant`); снаряды снайперских стрел в локальных копиях реестра отсутствуют — не установлено.
- **Агрессивный стенд.** `ab_e2` (`AI_ONSTART_AGGRESSIVE`) — приказ 23: стреляет не двигаясь, пока путь `ab_p2` на 9-й секунде не переведёт его в Hold (импульс 69).
- **Смена оружия.** Появление — первое годное (дальнее). Без токена ближнего боя оригинал берёт наименьший тип — кинжал (9) или меч (0) — и ждёт в WAIT; `Р15` (ядро 3) оставляет лук. Преследование с кинжалом → взять дальнее; держат в клинче → взять ближнее.
- **Ближний.** Кинжал: зона +64/+24 от полуширины цели; меч +88/+48. Бросок удара с вероятностью SKILL²/10⁴ (0.25 у L0, 0.81 у L3). Комбо кинжала/меча 3 удара, окно по событиям анимаций; третий удар снимает `Blockable`.
- **Смерть.** Общая (`GC:0x1014FC80`): реплика 27, `DROPITEM` (зелья, стрелы/болты, монеты у 14 инстансов), труп 400 тиков, `0x12B`. События в данных: `ON_DIE`/`ON_INJURED`/`ON_ENEMY_SPOTTED`/`ON_SPAWN` (присед 22 у `BoxSassin`).
- **Анимации.** Полный ряд стоек кинжала/меча/арбалета включая присед; `*Bow_Stand*`/`Walk`/`Run` закомментированы (остались `Crouch_Fwd/Bwd`, `Jump`) — механика замещения не установлена. Заголовок файла — `*ANIMLIST Anim_Default`, привязка имени не установлена.

## Места в уровнях

Присутствие — по `TemplateChain` (сильная степень). Связки — по именам (средняя); адресаты вне выборки — не установлено.

- **Ark_Amar (8×L2).** Снайперы `desnip_ch`, `asspat2/3_ch`, `new_entry3` (`bow_sniper` + `sniper_60` → урон 150 типом sniper); патрули `ppatas1/2_ch` на штатном burst-луке; `brlgob1_ch` (HP 100, `crossbow_heavy`, спавн путём с follow-8 и звуком `ge_assassin124`); `Amb_gob` (Berserker, засада). Спавн — одноразовыми Player-триггерами `0x100B`.
- **Ark_Moor_L (15×L3).** Дуэлянты `be_e1/e2` (лук + мечи, сцены `be_e1_a/e2_a`); живая с загрузки тройка `1stWaveAssy1–3` (Hold 48/8, `MAXSHOOTINGRANGE 1400`); `AutoAssy` (патруль, `SKILL 100` + `HITRATIO 10` — 90% нарочных промахов); `AssoMeVapen` (сцена смены оружия `AssoWeapswap` по ранению); `BenchAssy` (`SKILL 15`, присед по ранению); `2ndFloMirGu2` — чисто ближний (ITEM0-меч заменил лук); `AddonAssy1/2`, `stair_e1`, `a_pilar_top`, `HD2_E1`, `OrcSpiralGu`.
- **Deserted_Temple (5×L0 + L2).** Пара `ab_e1/e2` (засада: стенд-турель + перевод в Hold); `AssyOnTree` (арбалет + короткий меч); `BoxSassin` (L2, присед из засады-ящика, `HITRATIO 100`); `Leader2` (патруль без пути); `ReinfAssy` (подкрепление).
- **Divided_City (4×L1).** `gls_ass_ch` (жив с загрузки, пауза `AI_IMPULSE0 2`, релиз при виде врага); `sup_micke1ass`; пара `start_sniper` — ассасин И бомбардировщик на одном имени (умирают вместе от импульса 7 сцены `event_karra`); `assnip2_ch` — L1 в шкуре L0 (`MODEL Players\Assassin\Assassin`, `SKILL 60`).

## Ремейк, ошибки оригинала, Р15

Статический вывод, рантайм не запускался.

- **Ремейк структурно готов.** Личности, точность/`HitRatio`, баллистика лука, `SwitchWeapon` — общие файлы `AI/`; кода ассасина нет (поиск по `src/` — 0). Parity не проверен.
- **Ядро 3 (чинится Р15) — главный пункт ассасина.** Оригинал без токена меняет лук на кинжал и ждёт; ремейк держит дальнее и стреляет. Бой станет заметно плотнее.
- **Ядро 2 (чинится).** На появление не влияет (дальнее и так первое). **RPG-комбо (чинится):** дробные множители 1.5→1 ослабляли 2-й удар кинжала/меча в оригинале.
- **Без эффекта для юнита:** принудительная цель (импульсы 112–117 не используются), `HITRADIUS` (оружие не безоружное), токен Explore (ассasin не Explore).
- **Сохранённые странности:** нет упреждения; `AI_NUMMELEE+1`; немой таунт; наследованные 120 стрел/болтов и щит посоха у каждого; `MODEL`-подмена `assnip2_ch`; общее имя `start_sniper` на двоих.

## Предложенные проверки (не запускались)

1. **Наследованные патроны.** Состояние: `ppatas1_ch` без оверрайда. Триггер: игрок в зоне видимости. Ожидание: огонь burst-стрелами (70), а не кинжал.
2. **Приоритет снайпера.** Состояние: `desnip_ch` (burst + sniper). Триггер: бой. Ожидание: сначала снайперские выстрелы (150, тип sniper), после расхода — fallback на burst (вывод).
3. **Р15-переключение.** Состояние: ассасин в Engage без токена ближнего боя. Триггер: 5+ тактов боя. Ожидание: оригинал — кинжал + WAIT, ремейк — продолжает стрелять.
4. **Турель ab_e2.** Состояние: игрок перед засадой. Триггер: старт `ab_p2`. Ожидание: стоит и стреляет (приказ 23), на 9-й секунде — Hold.
5. **Общее имя.** Состояние: сцена `event_karra`. Триггер: t=7.3 (импульс 7). Ожидание: гибнут оба `start_sniper` — ассасин и бомбардировщик.
6. **Присед BoxSassin.** Состояние: игрок у `PushBoxTrg`. Триггер: войти. Ожидание: спавн, защёлка приседа (22), Hold с `maxdist 16`, `HITRATIO 100`.

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg` → `Ai_Assassin`, `Ai_Assassin_L0–L3`; `TplCharacters.xrg` → `template_assassin`, `template_char`, `player_assassin[A1–A3]`. Копии: [registry](../../analysis/work/muse-units/registry/).
- Оружие/патроны: `RpgWeapons.xrg` → `weapon_crossbow_dwarven/heavy/magic`, `weapon_bow_long/sniper`, `weapon_dagger_short/long/curved`, `template_weapon_bow/crossbow/dagger/melee/sword`; `RpgAmmo.xrg` → `template_bolt_normal`, `template_arrow_sniper/burst/fire`, `item_*_60/120`.
- Расстановки: [assassin.json](../../analysis/work/muse-units/worlds/assassin.json) (4 мира, 33 инстанса); слияние ключей: [census-managed-current.json](../../analysis/work/ai/census-managed-current.json).
- Механика: [ai.md](../../analysis/gameplay/ai.md) (ядро, точность, выбор оружия, команды), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (Survive/Hold/Patrol/Engage, личности, импульсы), [rpg.md](../../analysis/gameplay/rpg.md) (лук/арбалет, расход, ближний бой), [character.md](../../analysis/gameplay/character.md) (появление/смерть), [sounds.md](../../analysis/gameplay/sounds.md) (реплики 60–66); рельсы дракона — `dragon.md` (неприменимо, у ассасина нет особых ядер).
- Функции: `GC:0x100A2C40` команды, `GC:0x10093140` рейтинг ближнего, `GC:0x10096870` баллистика, `GC:0x10090B80` точность, `GC:0x100922D0` смена оружия, `GC:0x100AD750` импульсы, `GC:0x101462A0` появление, `GC:0x1014FC80` смерть, `GC:0x100D3390` урон, `GW:0x100B68E0` создание. Слияние блоков: `MSystem:0x100A9230`.
- Оригинал (не копировать): `Sbz1/Models/Players/assassin/`, `Sbz1/Anim/Anim_Assassin.xrg`, `Sbz1/Dialogues/Dlg_Assassin.xrg`.
- Ремейк: [AiCore.Combat.cs](../../src/Reclave.Game.Server/AI/AiCore.Combat.cs), `AiWeapon.cs`, `AiWeaponRules.cs`, `AiCore.Weapons.cs`, `AiConfiguration.cs`; [TemplateLibrary.cs](../../src/Reclave.Formats/Registry/TemplateLibrary.cs); решения: [architecture.md](../../docs/architecture.md) (Р15, п. 6), [stage-5-4-ai-core.md](../../docs/plans/stage-5-4-ai-core.md), [stage-5-5-ai-combat-script.md](../../docs/plans/stage-5-5-ai-combat-script.md).

## Дополнение: динамические волны Survival

Дополнительная проверка первичных данных вызывающей стороной: `Campaign.xrg` → `challenges` → `SURVIVAL_ENEMIES`. Это динамическое появление; отсутствие статической расстановки в `OBJECTATTRIBS` его не исключает.

| Испытание | Мир | Волна: шаблон × количество |
|---|---|---|
| `l_c1_1` | `forbiddenatgard` | 5: `Ai_assassin_L1` ×1 |
| `l_c1_2` | `forbiddenatgard` | 3: `Ai_assassin_L0` ×2; 5: `Ai_assassin_L0` ×1; 5: `Ai_assassin_L1` ×1 |
| `l_c1_3` | `forbiddenatgard` | 2: `Ai_assassin_L1` ×2; 3: `Ai_assassin_L1` ×1; 5: `Ai_assassin_L2` ×1; 6: `Ai_assassin_L2` ×2 |
| `l_c3_1` | `hagastrom` | 2: `Ai_assassin_L1` ×1; 3: `Ai_assassin_L1` ×1 |
| `l_c3_2` | `hagastrom` | 1: `Ai_assassin_L2` ×1; 3: `Ai_assassin_L2` ×2 |

После успешного создания каждого врага `GC:0x100437E5` шлёт `0x111/98` (личность **Berserker**) и `0x111/42` со строкой `16000` (**AI_AWARENESS=16000**, поле ядра +1056, `GC:0x100AD750`). Это переопределяет соответствующие настройки шаблона; HP, оружие и прочие данные берутся из названного шаблона.

Точка появления — свободная `info_player_start`: `GC:0x10040455` при параметре 0 сортирует сначала точки с TEAM=1, затем TEAM=0, далее прочие, внутри группы — дальше от первого игрока. TEAM точки не является новым TEAM самого юнита. `GC:0x10044025` опрашивает врагов сообщением `0x1002` и запускает следующую волну, когда текущая перебита.

Условия и команды проверены статически по оригинальным функциям вызывающей стороной; запуск Survival не проводился. Общая механика: [game.md](../../analysis/gameplay/game.md). Точные записи: [campaign-survival.json](../../analysis/work/muse-units/campaign-survival.json).
