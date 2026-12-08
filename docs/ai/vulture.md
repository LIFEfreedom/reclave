# Vulture (стервятник)

Астральный летающий монстр команды −1 на **ядре и поведении Wraith** (пикировщик). Живых вариантов два (L0/L1), оба только NPC; сюжетных, Challenge- и player-вариантов нет. Расстановок в игре нет: 0 инстансов в 148 мирах managed-переписи, 0 в нативной, 0 в `Campaign.xrg`/волнах Survival (см. «Места»). Базовый `Ai_Vulture` — родительский шаблон (`template_char`), не юнит, но в отличие от базы DragonBat он **задействован**: от него наследуются L0/L1 и оба `Ai_DragonBat_L*`.

Модели — `players\vulture\astralvulture` (L0, «Astral Vulture») и `players\vulture\vulture` (L1, «Vulture»), анимации — `Anim_Vulture`, реплики — `Dlg_Vulture` (явно в обоих), шлейф `vulturetrail` — только у L0. Отдельной записи в `TplCharacters.xrg` нет (поиск — 0): характеристики заданы инлайн-блоком `rpgobject char`.

Общее ядро/восприятие/сообщения — из [nightcrawler.md](nightcrawler.md), автомат полёта/пикирования/самоликвидации Wraith — из [dragonbat.md](dragonbat.md) (там же точечно проверены дефолты счётчика камикадзе). Здесь самостоятельно проверены: первичные шаблоны, цепочка наследования, резолвленные ключи census, отсутствие расстановок/волн и отличия именно этого юнита. Общий код Wraith повторно не аудировался.

## Варианты

Родитель задаётся `*classname` (регистронезависимо): у L0/L1 — `ai_vulture`, т.е. `Ai_Vulture_L* → Ai_Vulture → template_char → character` (подтверждено реестром; тот же механизм разобран в [dragonbat.md](dragonbat.md)). `AI_PERSONALITY` отсутствует во всей цепочке (ключ нигде не задан).

| Вариант | Родитель | AI-тип / поведение | Awareness |
|---|---|---|---|
| Ai_Vulture (база) | template_char | Vulture / Vulture, явно | 400 |
| L0 | Ai_Vulture | Wraith / Wraith, явно | 400 |
| L1 | Ai_Vulture | Wraith / Wraith, явно | 0 |

| Вариант | HP | Оружие | Скорость |
|---|---|---|---|
| База | — (шаблон) | — | 7 / 7 |
| L0 | 10 | weapon_wraith | 7 / 7, насл. |
| L1 | 10 | weapon_wraith | 7 / 7, насл. |

Наследованные тактические веса (одинаковы у L0/L1, резолв census): `evade 8`, `charge 20`, `flank 10`, `dodge/riposte/wait/standfast/taunt 0`, `ACTIVATIONTIME 20`, idle-звук 5/50, `useflags switchweapon`. Источник блоков: `Tpl_AICharacters.xrg`: `Ai_Vulture` (:3271–3307), L0 (:3309–3335), L1 (:3337–3358).

Значения `ai_type/ai_behaviour Vulture` у базы ядро не меняют: фабрика ядер (`GC:0x100A7980`) пересоздаёт ядро только для `WRAITH/ZURANA/VATAR/DURZU/DURZUSPAWN/DRAGON` ([ai.md](../../analysis/gameplay/ai.md#где-живёт-ии)); в `GameClasses.dll` нет ни функций, ни строк `Vulture` (собственный поиск по funcs/strings — 0; есть только `CAI_*_Wraith`). Живые L0/L1 явно ставят Wraith, поэтому мёртвое значение базы на них не влияет.

### L0 против L1 (все отличия, подтверждено блоками)

- Имя/вид: «Astral Vulture» + `astralvulture` против «Vulture» + `vulture`.
- L0: `ai_awareness 400`, `model1 vulturetrail`, `damageeffect_wraith` / `deatheffect_wraith`, `hidewhendead 1`.
- L1: `ai_awareness 0`, без `model1`, без damage/death-эффектов и без `hidewhendead` (труп не прячется; визуальный итог смерти вне ключей — не установлен).
- Прочность, оружие, скорости, веса — одинаковы; ступени — не шкала силы.
- Отличие от sibling-линейки: `Ai_DragonBat_L1`, в отличие от `Ai_Vulture_L1`, эффекты и `hidewhendead 1` имеет (подтверждено блоком :3430–3455).

## Поведение: общее (ядро Wraith) и числа юнита

Общее — из [dragonbat.md](dragonbat.md#поведение-общее-ядро-wraith-и-числа-юнита), [ai.md](../../analysis/gameplay/ai.md#боссы) и [ai-navigation.md](../../analysis/gameplay/ai-navigation.md#летающие), без перепроверки; ниже только числа и следствия для Vulture.

- **Полёт-призрак.** Наследовано от базы: бокс 20/20/20/8, `flyer + ghost + nogravity`, `no_shadow`, трение 0.8, шаг 23.5. Сквозь стены, поворот — дефолт `AI_MAXTURN` 225°/с (ключ отсутствует).
- **Восприятие.** L0 замечает цель в радиусе 400, только если та атакует, стоит или бежит (> 4 ед./такт); медленно идущий невидим (`GC:0x100860E0`). **L1 с awareness 0 сам не замечает никого** (вывод из условия радиуса). Радиус пробуждения всё равно ≥ 1024 (формула `Init`).
- **Бой: пикирование сквозь цель.** Бродит в `AI_AREA` и пикирует; урон — сферой `weapon_wraith` (magic 10, радиус 8, перезарядка 1) при касании. Ключ `AI_AREA` обязателен для Wraith, но в шаблонах отсутствует — задавался бы расстановкой; расстановок нет.
- **Камикадзе — ОТКЛЮЧЁН отсутствием ключей.** Ключей `AI_WRAITHTIMER/AI_WRAITHATTACKS` в шаблонах Vulture нет (подтверждено блоками и резолвом census); следствие по проверенному в [dragonbat.md](dragonbat.md) коду (`GC:0x10086200`, дефолты −1 в `GC:0x10085AC0`): условие `attacks > 0` ложно всегда, юнит не умирает после ударов. Замысел — не установлен.
- **Команда −1** (наследуется; в L0/L1 ключа `team` нет): враги — все, кроме −1. Переопределений `TEAM` нет (нечего переопределять — 0 инстансов).
- **Активация/LOD/пауза/WaitSpawn/сообщения/таунт** — общие механизмы, см. [nightcrawler.md](nightcrawler.md); специфики и расстановочных overrides у юнита нет.

## Оружие и эффекты

`weapon_wraith` (`RpgWeapons.xrg:3822`, блок): класс `spheredamage`, `damagetype magic`, `damage 10`, `force 5`, `hitradius 8`, `reloadtime 1`, `ai_type MELEE_WRAITH`, звук `Wra_atksml01`. Механика касания — из [rpg.md](../../analysis/gameplay/rpg.md) (`wait = RELOADTIME`, `GC:0x100C7420`). Своих факторов урона/защиты у юнита нет — действуют дефолты `template_char` (`TplCharacters.xrg:39-49`); `*sound` пуст (явно), `spawn_sound` нет.

Не путать: `VultureSpirit`/`VultureRelease` в `RpgWeapons.xrg:2294-2296` — это атака/снаряд посоха `weapon_staff_spirit` (призыв там — `AI_Golem_Summon`), а не призыв NPC-стервятника. Связи посоха с `Ai_Vulture_*` в данных нет.

## Места, триггеры, сценарии

Не найдены нигде. `worlds/vulture.json` пуст (`[]`); полный перебор 148 миров managed-переписи — 0 упоминаний `Vulture` в `Worlds`; нативная перепись — 0 `Ai_Vulture`; `Campaign.xrg` (включая все `survival_enemies`) — 0. Степень доказательства: сильная (исчерпывающий перебор_worlds_ и волн), ограничена мирами в `Sbz1/Worlds` на момент снятия и тем, что скриптовые спавны по имени шаблона вне census не исключены полностью — но ни одной ссылки на `Ai_Vulture_*` вне `Tpl_AICharacters.xrg` поиск по реестру не дал. Настоящие Wraith стоят в `Mansion_of_Dreams_I/II`, `Zuranas_Mansion`, `Deserted_Temple`, `Ark_Moor_L` ([ai.md](../../analysis/gameplay/ai.md#боссы)) — там `Ai_Wraith_L*`, не Vulture.

## Ремейк и ошибки оригинала (только специфичное)

- **Ремейк структурно не готов (ожидаемо).** Поиск по `src/` кода Vulture не дал; есть только enum `Wraith = 75` ([AiConfiguration.cs](../../src/Reclave.Game.Server/AI/AiConfiguration.cs)) и маппинг `WRAITH => 7` ([AiWeaponRules.cs](../../src/Reclave.Game.Server/AI/AiWeaponRules.cs)). Ядро Wraith и его бой план относит к 5.8 ([stage-5-5-ai-combat-script.md](../../docs/plans/stage-5-5-ai-combat-script.md)). Наличие enum/map ≠ parity. Статический вывод.
- **L1 без эффектов смерти и `hidewhendead`.** Подтверждено данными; у sibling `Ai_DragonBat_L1` эти ключи есть. Баг копипасты или замысел («обычный» стервятник оставляет труп, астральный — нет) — не установлено; вердикт по Р15 не принят.
- **`ai_type Vulture` у базы — мёртвое значение, но база жива как родитель.** В отличие от `Ai_DragonBat` (наследников нет), `Ai_Vulture` реально питает 4 шаблона (Vulture L0/L1, DragonBat L0/L1): скорости 7, физика, команда, веса. Исправлять нечего; фиксируется как факт.
- Общие Р15 (выбор оружия, DETECTED, Explore-токены) — см. [nightcrawler.md](nightcrawler.md); здесь не перепроверялись.

## Предложенные проверки (не запускались)

1. **Пикирование L0.** Спавн `Ai_Vulture_L0` с `AI_AREA`, игрок бежит в радиусе 400 → замечает и пикирует сквозь цель; касание — 10 magic, повтор не раньше перезарядки 1.
2. **Нет самоликвидации.** L0 после попаданий продолжает бой (ключей счётчика нет); контроль: `Ai_Wraith_L0` умирает на последнем такте перезарядки, примерно через 1 с (attacks 1, timer 0.01; уточнение 5.8 в [wraith.md](wraith.md)).
3. **L1 слеп.** `Ai_Vulture_L1`, игрок бежит/стоит в радиусе 400 → реакции нет (awareness 0); после получения урона просыпается общей механикой.
4. **Медленный шаг невидим.** Игрок медленно идёт мимо активного L0 → обнаружения нет (порог > 4 ед./такт, `GC:0x100860E0`).
5. **Сквозь стену.** L0 летит к цели напрямую сквозь геометрию (ghost), без обхода.
6. **Шлейф и смерть.** У L0 виден `vulturetrail` и труп прячется (`hidewhendead`); у L1 шлейфа нет, эффекты смерти отсутствуют.

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg`: `Ai_Vulture` (:3271–3307), L0 (:3309–3335), L1 (:3337–3358), sibling `Ai_DragonBat_L1` (:3430–3455); `RpgWeapons.xrg:3822` (`weapon_wraith`), `:2294-2296` (`VultureSpirit`, посох); `TplCharacters.xrg:39-49` (дефолты `template_char`).
- Переписи: `analysis/work/ai/census-managed-current.json → Templates` (резолв ключей), `→ Worlds` (0 инстансов из 148); `census-native-current.json` (0); `analysis/work/muse-units/worlds/vulture.json` (`[]`); `Campaign.xrg` (`survival_enemies`, 0).
- Код: фабрика ядер `GC:0x100A7980`, счётчик камикадзе `GC:0x10086200`, дефолты `GC:0x10085AC0`, детект `GC:0x100860E0`, сфера урона `GC:0x100C7420`; vtable `GC:0x101ABF5C`; реестра строк/функций `Vulture` — 0 (`GameClasses.dll.strings.tsv` / `.funcs.tsv`).
- Общие разборы: [dragonbat.md](dragonbat.md), [nightcrawler.md](nightcrawler.md), [ai.md](../../analysis/gameplay/ai.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), [ai-navigation.md](../../analysis/gameplay/ai-navigation.md), [rpg.md](../../analysis/gameplay/rpg.md).

Легенда: «подтверждено» — оригинальный шаблон/перепись/декомпилят; «вывод» — следствие из них; «не установлено» — данных нет.
