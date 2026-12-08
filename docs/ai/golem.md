# Golem (земляной голем)

Медленный молотобоец-компаньон, команда −1 (монстры) по шаблону.
Живой юнит в игре — только призыв друида `Ai_Golem_Summon` через
`weapon_staff_spirit`. Расстановок нет ни у одного варианта ни в одном
из 148 миров: поиск по census дал 0, `golem.json` пуст (сильная степень).
`Ai_Golem` — базовый шаблон, `Ai_Golem_L0` не расставлен и ниоткуда
не призывается. `player_Golem` — игровой вариант без NPC_AI, только
управление игроком. Challenge/Vatar-вариантов нет (поиск отрицательный).

Модель — `Models\Players\Golem\Golem.xmd` (файл подтвержден в игре).
Список анимаций — `Anim_Default` (явно во всех шаблонах); файл
`Anim_Golem.xrg` существует, но шаблоны его не используют.
Реплики — `Dialogues\Dlg_Golem.xrg` (файл существует).

## Варианты

### Сводка: родители и ИИ

| Вариант | Родитель | Ядро / поведение |
|---|---|---|
| Ai_Golem | template_char | Character (насл.) / follow |
| L0 | Ai_Golem | Character (насл.) / follow |
| Summon | ai_golem | Character (насл.) / follow |
| player | template_char | нет (игрок) |

Источник: `Tpl_AICharacters.xrg` (~5128–5237), `TplCharacters.xrg` (~1182);
слияние подтверждено census → `Templates` (Behaviour: follow у всех трёх).

### Сводка: прочность и оружие

| Вариант | HP | ai_skill | Оружие | Урон |
|---|---|---|---|---|
| Ai_Golem | 300 | 60 | hammer_golem | 70 |
| L0 | 300 (насл.) | 80 | hammer_golem (насл.) | 70 |
| Summon | 300 (насл.) | 80 | hammer_golem (насл.) | 70 |
| player | 350 | — | hammer_golem2 | 250 |

Урон = `DAMAGE × skill_hammer` (1.0), тип `crush+blockable`.

### Ai_Golem

База линейки. Команда −1, HP 300. Скорости: бег 4, `max/evade 4/4`,
прыжок 18. Рост 32 (выше умолчания 28), присед 22. Веса приёмов:
`charge 20`, `standfast 5`, `dodge/riposte/wait/flank 0`, `taunt 0`.
`useflags switchweapon` (насл., эффекта нет — оружие одно). Личности
нет → Normal. Ранг 255 (умолчание). Спавн: `animlist:245`, `gol_aichar`,
`EarthGolemSpawnEffect`; таймаут: `gol_aichar`, `EarthGolemTimeoutEffect`.
Смерть: `deatheffect_golem`, `attach_hit_golem`, анимации из `template_char`.

### Ai_Golem_L0

Отличие от базы — только `ai_skill 80`. Остальные явные ключи дублируют
базу (follow, maxspeed/evade 4, speed_forward 4, spawn_sound). Закомментирован
`ai_hitratio 40`. В игре не встречается (вывод: достижим лишь читом/отладкой).

### Ai_Golem_Summon

Живой вариант, призывается посохом друида. Отличия от базы: `ai_skill 80`,
явно продублированы веса, плюс `*awareness 400` — мёртвый ключ (см. ниже).

Квирк данных (подтверждено кодом): парсер ядра `GC:0x100B02E0` сравнивает
имя ключа только со строкой `AI_AWARENESS` (`GC:0x10005BEA` → `strcmp`,
`GC:0x1000499A`); голого `AWARENESS` нет в строках DLL. Поэтому
`*awareness 400` игнорируется, effective awareness — 48 (умолчание).
Та же строка скопирована в `Ai_Skeleton_Summon`.

### player_Golem

NPC_AI нет — это управление игроком, автономного ИИ не разбирать.
Команда 0, HP 350, молот golem2 (250, impact 40, timescale 1.3),
скорость 6. PF Magic+Summon 0.5 (у ИИ-вариантов 0.4). Где выбирается —
не установлено (в `TplChallenge.xrg` его нет).

## Общее поведение (движок) и числа юнита

Общее ядро — из [ai.md](../../analysis/gameplay/ai.md) и
[ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), самостоятельно
проверены только ключи и шаблоны этого юнита.

- **Активация.** Радиус пробуждения `max(48, 1000, 500, 1024)` = 1024.
  Призванный появляется рядом с кастером и активен сразу (вывод; точное
  состояние активации при призыве — не установлено). LOD/токены — общие.
- **Восприятие.** Всё по умолчанию: sight/hearing 50/50, дальности
  1000/500, FOV 135, awareness 48 (см. квирк). `AI_REACTION` — умолчание.
- **Отношение.** Шаблон −1: враги — все, кроме −1. Но призванный компаньон
  обязан получить команду кастера, иначе атаковал бы призывателя (вывод;
  назначение команды в `StaffSummon GC:0x100C27F0`/`GC:0x100C29E0`
  не разобрано — открытый вопрос 3 в rpg.md).
- **Follow** (`GC:0x1007D140`). Ведущего нет → раз в 10 тактов ближайший
  годный ≤ 200; d ≤ 100 — стоять, курс покоя = взгляд ведущего; скорость
  эшелонами от idle; `MoveTo(Snap(ведущий, 8, 0))`. `AI_LEADER` нет
  (forced = 0) → годен старше рангом или игрок; ранг 255 → только игрок
  своей команды. Следствие (вывод): за друидом-игроком ходит; голем,
  призванный NPC-друидом, годного ведущего не находит → стоит и дерётся
  через личность, не следует.
- **Бой (Normal → Engage).** Случайно выбираются только CHARGE (20/25)
  и STANDFAST (5/25); DODGE/RIPOSTE/WAIT/FLANK — лишь вынужденные
  (нет токена, ранение, LOD). Таунт 0 → насмешек нет. Щита нет → блока
  нет. Уклонение — слот 45, общее. Переоценка приёма при skill 80 чаще,
  чем при 60 (общая формула).
- **Застревание/путь.** Своих антистаков нет, всё общее (ai-navigation.md).

## Призыв (StaffSummon)

- Оружие `weapon_staff_spirit` (`StaffSummon`, `RANGED_MAGICSTAFF_SPIRIT`):
  `*summon AI_Golem_Summon`. Носят `player_druid` и `Ai_Druid_L0–L3`;
  `weapon_staff_spirit2` наследует призыв.
- Каст: мана 150, перезарядка 2.0, stall/delay 3.5 (синхрон с анимацией),
  точка в 50–150 от кастера, отступ от стен 30, порог удержания 0.6.
- Компаньон: живёт 20 с (`summon_compisduration`), макс. 1
  (`summon_maxcompisar`). По истечении — timeout_sound/effect шаблона.
- Условия ИИ-друида — из [druid.md](druid.md), сверены там с функциями:
  флаг `summon`, рейтинг атаки < 100, мана ≥ порога, дистанция < 300.

## Бой, урон, смерть

- **Молот.** `MELEE_HAMMER` (HandlerClass 4, stage55). Зона ИИ: max +88 /
  min +48 от полуширины цели; в зоне — бросок `SKILL²/10⁴` (0.36 при 60,
  0.64 при 80). Комбо 7 базовых / 3 (насл. template). Звуки `gol_atksml01`,
  `imp_magic`; impactforce 25 (40 у golem2); timescale 1.15 (1.3).
- **Входящий.** DF 1.0/1.0/0.25/0.5 (skin/head/legs/arms) по стихиям+снайперу,
  1.0 по физике; PF 0.5 всё, 0.4 Magic+Summon. Итог — около половины урона.
  Формула `F = DF·(1−min PF)` (`GC:0x1014CF30`).
- **Смерть.** Анимации из `template_char`, `deatheffect_golem`, труп 400
  тиков (`keepbody` нет) — общее правило. `ON_DIE` у голема нет.

## Места в уровнях и сценарии

Расстановок нет (см. выше). Сценарных импульсов, триггеров и путей для
голема нет. Единственный путь в игру — призыв друидом; L0 и базовый
шаблон в игре не встречаются (вывод).

## Отличия ремейка, ошибки оригинала, Р15

Статический вывод, рантайм не запускался.

- **Своего кода голема в `src/` нет** (поиск — только комментарий про
  `Anim_Golem` в `AnimationList.cs`: файл-стаб называет сам себя, движок
  обрывает цикл; шаблоны используют `Anim_Default`, их это не касается).
  Follow и StaffSummon в ремейке есть как общие механизмы
  (`AiCore.Behaviours.cs`, `RpgObjects.cs`, `CharacterObject.cs`) —
  parity на големе не проверялся.
- **Мёртвый `*awareness 400`.** Оригинал игнорирует; ремейк должен
  игнорировать тоже (не «чинить» значением 400), иначе изменится
  восприятие. Решение Р15 для этого ключа не зафиксировано — отметить.
- **Общие Р15** (выбор оружия, DETECTED, Explore-токены): см.
  [nightcrawler.md](nightcrawler.md), не перепроверялись. Для
  однооружейного голема выбор оружия эффекта не даёт.
- **Сохранить как дизайн:** team −1 шаблона, веса 20/5/0…, таймаут 20 с,
  PF 0.4/0.5, скорость 4, модель/диалог/эффекты.
- **Квирки данных (не чинить молча):** `*classname ai_golem` строчными
  (работает — сравнение без учёта регистра); избыточный `spawn_sound`
  в L0; закомментированный `ai_hitratio 40`.

## Предложенные проверки (не запускались)

1. **Призыв игроком.** Друид, мана ≥ 150, место в 50–150. Каст.
   Ожидание: через ~3.5 с голем Summon, следует за игроком, на d ≤ 100
   стоит и смотрит курсом игрока.
2. **Таймаут.** Призванный голем живёт 20 с. Ожидание: исчезает с
   `EarthGolemTimeoutEffect` + `gol_aichar`, без трупа.
3. **Awareness.** Враг вне LOS на 100 ед. Ожидание: не замечает
   (48, не 400); ближе 48 — замечает без глаз и ушей.
4. **Команда.** Призванный рядом с призывателем и его врагом. Ожидание:
   призывателя не трогает, бьёт врага через Normal → Engage.
5. **Молот.** Удар по цели: 70 crush до таблиц жертвы, блокируется щитом;
   частота ударов в зоне выше, чем у skill 60 (0.64 против 0.36).
6. **NPC-друид.** Голем призван ИИ-друидом без игрока рядом. Ожидание:
   ведущего нет (ранг 255) — стоит/дерётся на месте, не следует.

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg` → `Ai_Golem` (~5128), `Ai_Golem_L0`
  (~5187), `Ai_Golem_Summon` (~5210); `TplCharacters.xrg` →
  `template_char`, `player_Golem` (~1182), `player_druid` (~320).
  Копии: [registry](../../analysis/work/muse-units/registry/).
- Оружие: `RpgWeapons.xrg` → `weapon_hammer_golem` (70),
  `weapon_hammer_golem2` (250), `template_weapon_hammer` (MELEE_HAMMER),
  `weapon_staff_spirit` (`*summon AI_Golem_Summon`, ~2296); носят
  `Ai_Druid_L0–L3`.
- Census: [census](../../analysis/work/ai/census-managed-current.json) →
  `Templates` (3 голема, Behaviour follow), 0 размещений в `Worlds`;
  [golem.json](../../analysis/work/muse-units/worlds/golem.json) пуст;
  stage55 — только записи `MELEE_HAMMER`.
- Механика: [ai.md](../../analysis/gameplay/ai.md) (ядро, восприятие),
  [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (Follow,
  Engage), [rpg.md](../../analysis/gameplay/rpg.md) (StaffSummon, вопрос 3),
  призыв со стороны друида — [druid.md](druid.md).
- Функции: `GC:0x100B02E0` разбор ключей, `GC:0x10005BEA` сравнение,
  `GC:0x1000499A` strcmp, `GC:0x1007D140` Follow, `GC:0x1007A9A0` Engage,
  `GC:0x10093140` Melee-рейтинг, `GC:0x100C27F0`/`GC:0x100C29E0`
  StaffSummon (не разобраны). Остальные адреса — из разборов gameplay.
- Оригинал: `Sbz1/Models/Players/Golem/Golem.xmd`,
  `Sbz1/Dialogues/Dlg_Golem.xrg`, `Sbz1/Anim/Anim_Default.xrg`
  (`Anim_Golem.xrg` шаблонами не используется).
- Ремейк: [AiCore.Behaviours.cs](../../src/Reclave.Game.Server/AI/AiCore.Behaviours.cs),
  [RpgObjects.cs](../../src/Reclave.Game.Server/Rpg/RpgObjects.cs),
  [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs),
  [AnimationList.cs](../../src/Reclave.Formats/Animations/AnimationList.cs);
  планы [stage-5-4](../../docs/plans/stage-5-4-ai-core.md),
  [stage-5-5](../../docs/plans/stage-5-5-ai-combat-script.md).
