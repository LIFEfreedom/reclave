# Wizard (волшебник)

Светлый маг дальнего боя, команда 0. Все живые варианты — NPC под ИИ; игровых вариантов с автономным ИИ нет: `player_wizard`, `player_wizardA1–A3` (`TplCharacters.xrg`) ключа `NPC_AI` не имеют — это управление игроком, их движение/бой здесь не разбираются. `Ai_Wizard` — базовый шаблон (не живой юнит), `template_wizard`/`template_char` — родители. `Ai_DragonWizard*_L0` (`TplChallenge.xrg`) — отдельный тип, см. `dragonwizard.md`.

Модели — `Models\Players\Wizard`: `Wizard.xmd` (L0), `WizardA1/2/3.xmd` (L1–L3), имена совпадают с ключами `model` ступеней. Анимации — `Anim/Anim_Wizard.xrg`, реплики — `Dialogues/Dlg_Wizard.xrg`: боль 25–26, смерть 27–30, атака 40–41, idle/detect/spot/charge/surprised 60–63/66 (64–65 отсутствуют).

## Варианты

Ядро у всех: `AI_TYPE Character` (наследовано от `template_char`), поведение Survive (ключа `ai_behaviour` нет — умолчание, подтверждено census), личность Normal (ключа нет — умолчание). Веса приёмов общие: charge 20, dodge/riposte/wait 10, standfast 5, flank 20, taunt 0; `ai_evadespeed 5`.

### Прочность и посохи

| Вариант | HP | Посох | Выстрел |
|---|---|---|---|
| L0 | 70 | cold, 15 cold | 5 маны, 0.2 с |
| L1 | 120 | lightning, 40 magic | 30 маны, 0.8 с |
| L2 | 170 | mind, 55 magic | 50 маны, 0.4 с |
| L3 | 340 | fire, 65 fire | 30 маны, 1.0 с |

Источник: `Tpl_AICharacters.xrg` (`Ai_Wizard*`), `RpgWeapons.xrg` (`weapon_staff_*`, `template_staff`: дальность 2048). Мана 300 у всех. Запас выстрелов из полной маны без регена: 60/10/6/10 (арифметика — вывод).

### Навыки и флаги ИИ

| Вариант | skill/aim | useflags | Скорость |
|---|---|---|---|
| L0 | 50/1 | magicshield | 7.0 |
| L1 | 60/3 | magicshield+summon | 7.2 |
| L2 | 70/6 | shockwave+magicshield | 7.4 |
| L3 | 80/10 | shockwave+magicshield | 7.6 |

`skill_magic` 0.5/0.7/1.0/1.5; кинжал short 10 / long 20 / curved 30/30 при `skill_dagger` 0.6/0.7/0.8/1.0. Защита (магия/ближний бой): L0 0.1/0, L1 0.2/0.3, L2 0.3/0.5, L3 0.4/0.7. Голова ×2, ноги ×0.25, руки ×0.5; Sniper ×4 (L0/L1), ×3 (L2/L3).

Три особенности данных (подтверждено шаблонами, эффект — вывод): L1 несёт `summon`, но его посох — `StaffFire` без ключей `SUMMON`, то есть флаг без эффекта; L3 не экипирует `item1 item_staff_shield` явно (предмет есть из базы `template_char`); ни у одной ступени нет `switchweapon` — автопереключения на кинжал в упор не будет.

## Общее поведение и числа юнита

Каркас такта, активация/LOD, токены погони и ближнего боя, восприятие, выбор цели, застревание — общие, см. [nightcrawler.md](nightcrawler.md) и [ai.md](../../analysis/gameplay/ai.md); поведение Survive/Engage, личности, пауза и следование — [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md). Самостоятельно здесь проверены только числа и ключи волшебника.

- Восприятие — умолчания 50/50/50, дальности 1000/500, awareness 48, FOV 135. Исключения: `Mines_of_Ungard` — `AI_SIGHTRANGE` 400/800, `AI_HEARINGRANGE` 400, `AI_IDLESPEED` 3.
- Команда 0: враги — все, кроме команд 0 и −2 (`GC:0x100A2C40`, из общего разбора). Во всех боевых размещениях игрок — тёмная сторона, то есть враг.
- Появление — `0x100B` (`GC:0x101462A0`); `WaitSpawn` стоит везде, кроме Guardian и Csl02.
- `AI_ONSTART_PAUSE` — импульс 2 (стоит, поведение не вызывается); снимается импульсом 0, в т.ч. через `AI_ONENEMYSPOTTED_RELEASE` у обоих инстансов Mines.
- `AI_ONSTART_IMMUNE` — неуязвимость (байт +932); снятие `0x100D` с P0 0 подтверждено точечно: `GC:0x10152EE0`, case 4109.

## Бой: посох и магия

- Волна (`shockwave`) — только L2/L3 по флагу, стоимость 175/200 при мане 300; оригинал бьёт ею при поднятом щите ближе 150 ([ai.md](../../analysis/gameplay/ai.md)). L0/L1 волны не имеют.
- Магический щит — нужен флаг `magicshield` (есть у всех), ранение, SKILL ≥ 25 и мана на 3 с щита (60 маны при 4/0.2 с). Блока кнопкой щита и `alwaysblock` нет.
- Призыва у NPC-волшебника нет: `summon` L1 не к чему применить (см. выше); стоимость призыва 150 маны относится к посохам `StaffSummon`.
- Регенерация маны посоха 4/0.1/3.0 плюс регенерация `Char`; складываются ли — не выяснено ([rpg.md](../../analysis/gameplay/rpg.md)). Множитель `skill_magic` к урону посоха — вывод по аналогии с ближним боем, точечно не проверен.
- Запасной кинжал: зона 24/64 (`DAGGER`, `GC:0x10093140`), бросок с шансом SKILL²/10⁴. Без `switchweapon` ИИ держится посоха.
- Уклонение и приёмы — общие, веса выше; таунтов нет (`ai_tauntchance 0`).

## Сценарные импульсы у размещений

- 15 со строкой 1/0 — призрак вкл/выкл: импульс шлёт персонажу `0x1039`, case 4153 (`GC:0x10152EE0`) ставит/снимает бит `0x10000000` по P0 — проверено точечно.
- 16 — приклейка матрицей к пути (режим 8); 1 — «морковка» (режим 0); 0 — релиз.
- 5 `Gameplay\magic:1/0` (Mansion) — замещающая анимация по имени; объекта с таким именем в `Anim_Wizard.xrg` нет — что именно играет, не установлено.
- 29 `$player` (Guardian `wiz7`) — приказ смотреть на игрока. `0x100C;…;167` (Mansion) — реплика 167 (`ge_wizard128`).

## Места в уровнях и сценарии

Присутствие — по `TemplateChain` (сильная степень); стартовые триггеры части путей в выборку не попали (не установлено).

- **Csl02.xw** (1 шт.): базовый `Ai_Wizard` с `AI_ONSTART_PAUSE`, без оружия в шаблоне (нет `item0`/кинжала). Вывод: актёр ролика; слабая степень.
- **Iellon_Outpost_D.XW** (6 шт.): L2 `JS_wiz4_ch` + пять L1, все `WaitSpawn`. Спавн — партикловыми путями `JS_wiz*_fx1`/`JS_halwiz_p1` (`0x100B` на 2–5 с). L2 роняет серебряный ключ, один L1 — зелье лечения. Смерть трёх L1 шлёт `0x110;JS_rofar_wi2` (адресат вне выборки). Кто стартует fx-пути — не установлено.
- **Mansion_of_Dreams_I.XW** (1 шт.): L3 `wizard01_ch`, `WaitSpawn`+пауза+иммунитет. Ранение стартует `wizard01_ep` (реплика 167, анимации magic:1/0, follow), смерть — `keylock_ep` (замок/ключ). Путь спавна `wizard01_sp`; его стартер — вне выборки.
- **Mines_of_Ungard.XW** (2 шт.): L3 `arch1_ch`/`brgpt_ch1` на carrot-путях (спавн + импульс 1). Заметив врага: сносит свой путь (`0x30`) и снимается с паузы (релиз + `ONENEMYSPOTTED_RELEASE`); ранение — импульс 0 себе. Стартеры путей — вне выборки.
- **The_Guardian.XW** (8 шт.): L1 `wiz1–wiz8`, живут с загрузки: пауза + иммунитет + призрак (`ON_SPAWN` → 15;1), приклеены к путям `hover1–5` (импульс 16). Разрушаемые триггеры (50 HP) по уничтожении игроком шлют: снос hover-пути, призрак 15;0, релиз 0, снятие иммунитета `0x100D` — волшебник вступает в бой. `wiz7` дополнительно смотрит на игрока (29).
- **Выживание** (`Campaign.xrg`, проверено списками волн): `d_c1_3` Tolvfors, волна 3 — 2×`Ai_Knight_L2`+`Ai_Wizard_L0`, волна 4 — `Ai_Wizard_L1`+`Ai_Wizard_L2`+`Ai_Knight_L3`+`Ai_Boarrider_L2`; `d_c3_3` Lexe, волна 4 — 2×`Ch_Knight_L3`+`Ch_boarrider_L3`+2×`Ai_wizard_L3`. Волновые импульсы (Berserker + `AI_AWARENESS=16000`) — общие, см. [game.md](../../analysis/gameplay/game.md).

## Отличия ремейка и ошибки оригинала

Статический вывод, runtime не запускался.

- Своего кода волшебника в ремейке нет (поиск `wizard` в `AI/`, `Characters/`, `CharacterObject.cs` — 0); поведение задаётся данными. Проверка на волшебнике не проводилась.
- Флаги `AI_USEFLAGS` разбираются полностью (`AiConfiguration.cs`); условие магического щита статически сходится с оригиналом: `ShieldManaCost×60/DrawDelay` в тиках даёт те же 60 маны (`AiCore.Combat.cs:117`, `RpgObjects.cs:825`). Shockwave требует поднятого блока — похоже на оригинал («при щите»), runtime-паритет не проверен.
- Посох MIND (`RANGED_MAGICSTAFF_MIND`) в ремейке падает в общий класс 20 (`AiWeaponRules.cs:29`); в оригинале отдельного MIND-обработчика тоже нет ([ai.md](../../analysis/gameplay/ai.md)) — расхождения не видно.
- Общие механизмы Р15 (выбор оружия, DETECTED, токены) — см. [nightcrawler.md](nightcrawler.md), здесь не перепроверялись.

## Предложенные проверки (не запускались)

1. **Guardian-релиз.** Состояние: `wiz1` висит на `hover1` (призрак, иммунитет). Триггер: разбить триггер 518. Ожидание: путь снесён, призрак снят, иммунитет снят, импульс 0 — волшебник ведёт бой Survive/Normal.
2. **Иммунитет.** Состояние: `wiz2` до релиза. Триггер: урон. Ожидание: урона нет (байт +932), после `0x100D;0` — нормальный урон.
3. **Mines-детект.** Состояние: `arch1_ch` на пути. Триггер: попасть в его зрение (400). Ожидание: путь `arch1_ep` уничтожен, пауза снята, бой.
4. **Mansion-смерть.** Состояние: `wizard01_ch` заспавнен. Триггер: убить. Ожидание: старт `keylock_ep`; ранение до этого — реплика 167.
5. **Волна Tolvfors.** Состояние: Survival `d_c1_3`, волна 3 зачищена. Триггер: таймер. Ожидание: спавн `Ai_Wizard_L1`+`Ai_Wizard_L2` с личностью Berserker и awareness 16000.
6. **Щит L3.** Состояние: L3 ранен, мана ≥ 60. Триггер: бой в щите, враг ближе 150. Ожидание: возможен shockwave (200 маны); у L1 при тех же условиях — только щит, волны нет.

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg` → `Ai_Wizard`, `Ai_Wizard_L0–L3`; родители `TplCharacters.xrg` → `template_wizard`, `template_char`; player — `player_wizard*`; Challenge — `TplChallenge.xrg` → `Ai_DragonWizard*_L0`. Локальные копии: [registry](../../analysis/work/muse-units/registry/).
- Оружие: `RpgWeapons.xrg` → `template_staff`, `weapon_staff_cold/lightning/mind/fire`, `weapon_dagger_short/long/curved`; щит — `item_staff_shield` (`StaffSecondary`).
- Кампания: `Campaign.xrg` → `d_c1_3` (Tolvfors), `d_c3_3` (Lexe), слоты `*wizard`.
- Расстановки: [wizard.json](../../analysis/work/muse-units/worlds/wizard.json); слияние ключей: [census-managed-current.json](../../analysis/work/ai/census-managed-current.json) → `Templates`, `Worlds[].Ai`.
- Механика: [nightcrawler.md](nightcrawler.md) (общее ядро), [ai.md](../../analysis/gameplay/ai.md) (useflags, MagicStaff, щит), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (блок, импульсы 0/1/5/15/16/29), [character.md](../../analysis/gameplay/character.md) (спавн/смерть), [rpg.md](../../analysis/gameplay/rpg.md) (посохи), [objects.md](../../analysis/gameplay/objects.md) (`0x30`/`0x100B`/`0x100C`).
- Точечно проверено в [ida](../../analysis/work/ida/): `GC:0x10152EE0` case 4109 (`0x100D`, иммунитет) и case 4153 (`0x1039`, призрак); остальное — из разборов `analysis/gameplay/`.
- Оригинал (не копировать): `Sbz1/Models/Players/Wizard/` (4 `.xmd`), `Sbz1/Anim/Anim_Wizard.xrg`, `Sbz1/Dialogues/Dlg_Wizard.xrg`.
- Ремейк: [AiCore.Combat.cs](../../src/Reclave.Game.Server/AI/AiCore.Combat.cs), [AiWeaponRules.cs](../../src/Reclave.Game.Server/AI/AiWeaponRules.cs), [AiConfiguration.cs](../../src/Reclave.Game.Server/AI/AiConfiguration.cs); границы: [stage-5-4-ai-core.md](../../docs/plans/stage-5-4-ai-core.md), [stage-5-5-ai-combat-script.md](../../docs/plans/stage-5-5-ai-combat-script.md).

## Дополнение: динамические волны Survival

Дополнительная проверка первичных данных вызывающей стороной: `Campaign.xrg` → `challenges` → `SURVIVAL_ENEMIES`. Это динамическое появление; отсутствие статической расстановки в `OBJECTATTRIBS` его не исключает.

| Испытание | Мир | Волна: шаблон × количество |
|---|---|---|
| `d_c1_3` | `tolvfors` | 3: `Ai_Wizard_L0` ×1; 4: `Ai_Wizard_L1` ×1; 4: `Ai_Wizard_L2` ×1 |
| `d_c3_3` | `lexe` | 4: `Ai_wizard_L3` ×2 |

После успешного создания каждого врага `GC:0x100437E5` шлёт `0x111/98` (личность **Berserker**) и `0x111/42` со строкой `16000` (**AI_AWARENESS=16000**, поле ядра +1056, `GC:0x100AD750`). Это переопределяет соответствующие настройки шаблона; HP, оружие и прочие данные берутся из названного шаблона.

Точка появления — свободная `info_player_start`: `GC:0x10040455` при параметре 0 сортирует сначала точки с TEAM=1, затем TEAM=0, далее прочие, внутри группы — дальше от первого игрока. TEAM точки не является новым TEAM самого юнита. `GC:0x10044025` опрашивает врагов сообщением `0x1002` и запускает следующую волну, когда текущая перебита.

Условия и команды проверены статически по оригинальным функциям вызывающей стороной; запуск Survival не проводился. Общая механика: [game.md](../../analysis/gameplay/game.md). Точные записи: [campaign-survival.json](../../analysis/work/muse-units/campaign-survival.json).
