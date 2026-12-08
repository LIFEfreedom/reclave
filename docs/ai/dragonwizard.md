# DragonWizard (драконий волшебник)

Специальный вариант волшебника из `TplChallenge.xrg` для боя с драконом в `The_Guardian.XW` (тёмная кампания, `d_m5`). CHARACTER `Wizard Apprentice`, модель `players\Wizard\Wizard` (`Wizard.xmd`), анимации `Anim_Wizard`, реплики `Dlg_Wizard` — те же, что у `Ai_Wizard_L0` (ключи `character`/`model` совпадают; связка через `template_wizard` — как у L0, см. [wizard.md](wizard.md)). Команда 0, только NPC: player-вариантов нет, в `Campaign.xrg` и Survival отсутствует (проверено сканом). В проверенной цепочке появления используется `Ai_DragonWizard_L0`; использование вариантов 2–4 не обнаружено (см. ниже).

Ядро/поведение/личность заданы только умолчаниями, как у L0: `AI_TYPE Character`, поведение Survive, личность Normal — явных ключей нет. Общее ядро (такт, активация, восприятие, Survive/Engage, ближний бой, сообщения) — см. [nightcrawler.md](nightcrawler.md) и [wizard.md](wizard.md); рельсы и оружие дракона — [dragon.md](dragon.md). Самостоятельно здесь проверены: шаблоны, отличия от L0, цепочка спавна в бинаре мира и код эмиттера.

## Варианты

Общая явная база всех четырёх (`TplChallenge.xrg`): `ai_skill 50`, `ai_aimbonus 1`, `ai_maxspeed 7.0`, `ai_useflags magicshield`, HP 70/70, мана 300/300, `skill_magic 0.5`, `skill_dagger 0.6`, `item0 weapon_staff_cold`, `item1 item_staff_shield`, `weapon_dagger_short`, team 0. Весов приёмов и ключей восприятия нет — как у L0 (см. [wizard.md](wizard.md)).

### Ai_DragonWizard_L0

Единственный вариант, появление которого найдено в проверенных данных. `AI_EVENT_ON_DIE0 "0x110;spawnc;1;"` — смерть перезапускает путь `spawnc`. Спавнится 4 эмиттерами Guardian.

### Ai_DragonWizard2_L0

Клон L0, кроме `ON_DIE0 "0x110;spawnc2;1;"`. Цель `spawnc2` и спавн-ссылки не найдены при регистронезависимом скане проверенных `.XW`. Это подтверждает отсутствие использования в этой выборке; произвольный динамический вызов не исключён.

### Ai_DragonWizard3_L0

Клон L0, кроме `ON_DIE0 "0x110;spawnc3;1;"`. Аналогично: `spawnc3` и использование шаблона не найдены в проверенной выборке.

### Ai_DragonWizard4_L0

Клон L0, кроме `ON_DIE0 "0x110;spawnc4;1;"`. Аналогично: `spawnc4` и использование шаблона не найдены в проверенной выборке.

## Отличия от Ai_Wizard_L0

| Ключ | L0 | DragonWizard |
|---|---|---|
| Защита, магия | 0.1 | 0.15 |
| Защита, ближний бой | 0 | 0 |
| Фактор Sniper | ×4 голова | нет Sniper |
| `ON_DIE0` | нет | `0x110;spawnc…;1` |

Зоны урона иначе совпадают: голова ×2, ноги ×0.25, руки ×0.5. Источник: `Tpl_AICharacters.xrg` (`Ai_Wizard_L0`) против `TplChallenge.xrg` (оба прочитаны построчно).

## Бой

Полностью как L0, см. [wizard.md](wizard.md); числа перепроверены по `RpgWeapons.xrg`: посох Cold — 15 урона cold+blockable, 5 маны, перезарядка 0.2 с, дальность 2048 (`template_staff`), `RANGED_MAGICSTAFF_COLD`; кинжал short — урон 10, стан 0.6. Флага `shockwave` нет — новы нет; `switchweapon` нет — держится посоха. Щит: флаг `magicshield` + ранение + SKILL ≥ 25 + 60 маны. Таунтов нет (`ai_tauntchance 0` по базе `Ai_Wizard`).

Восприятие — умолчания L0 (50/50/50, 1000/500, awareness 48, FOV 135). Враги — все, кроме команд 0 и −2; в Guardian игрок тёмный (враг), дракон — союзник (команда 0).

## Размещение: только The_Guardian.XW

Статических размещений (`CLASSNAME`) нет, записей census нет (динамический спавн), в `Campaign.xrg` нет. Подтверждены бинарным сканом 4 эмиттера `SPAWN ai_dragonwizard_l0` (`VELOCITY 12`):

| Эмиттер | Позиция | Огонь | Путь эффекта |
|---|---|---|---|
| wiz01_01 | 48,3848,384 | t+7.7 с | wizef01 |
| wiz01_02 | −48,3848,384 | t+27.7 с | wizef02 |
| wiz01_03 | 320,3152,384 | t+7.7 с | wizef03 |
| wiz01_04 | −320,3152,384 | t+27.7 с | wizef04 |

Цепочка (все строки подтверждены в бинаре): триггер `player_safe1` (Once) → `0x110;spa;1` → путь `spa` (0,3360,416) → дважды `0x110;spawnc;1` → путь `spawnc` (0,3440.6875,472, `AutoReset`) → `ep_start_event1–4` → `wizef01–04` (звук `stave_light04b`, `0x1012` вкл/выкл) → в t=7.7 с `0x110;wiz01_0X;1`. События 2/4 стартуют с задержкой 20 с — отсюда расщепление 2+2. У wizef03 подтверждён дым `wiz01_03smk` в t=7.5 с; остальные smk — по симметрии имён (не установлено).

## Цикл возрождения

Смерть каждого мага шлёт `0x110;spawnc;1` — перезапуск веера выше. Проверено по коду: `OnMessage` эмиттера (`GC:0x10065E20`, слот 25) на каждое `0x110` (272) вызывает `GC:0x10065A10` без защёлки; та спавнит `QUANTITY` (+332, умолчание 1, в мире не переопределено) копий `SPAWN`-шаблона. P0 как счётчик не используется (вывод по телу функции).

Событие смерти запрашивает повтор этой цепочки: при одном полностью завершившемся запуске ожидаются 4 мага (2 через ~8 с, 2 через ~28 с). Гарантированный прирост +4 при перекрывающихся смертях и бесконечный рост численности этим не доказаны. Рестарт уже идущего пути `spawnc`/`ep_start_event*` (повторный вход) по коду не проверен — не установлено; замысел (бесконечность vs недосмотр) — не установлено.

## Ремейк (только специфичное)

Дополнительная проверка текущего кода вызывающей стороной: [AiConfiguration.cs](../../src/Reclave.Game.Server/AI/AiConfiguration.cs) сохраняет `AI_EVENT_*`; [AiCore.cs](../../src/Reclave.Game.Server/AI/AiCore.cs) при смерти вызывает `ON_DIE`; [AiCore.Events.cs](../../src/Reclave.Game.Server/AI/AiCore.Events.cs) отправляет сообщения событий. [Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs) поддерживает `SPAWN`/`QUANTITY` и создание по импульсу. Поэтому отсутствие отдельного класса DragonWizard не доказывает отсутствие респавна: необходимые общие обработчики есть. Полная цепочка Guardian и повторные запуски путей в runtime не проверялись. Общий бой задаётся данными (см. [wizard.md](wizard.md)).

## Предложенные проверки (не запускались)

1. **Первый спавн.** Состояние: вход в `player_safe1`. Ожидание: через ~8 с 2 мага у (48/−48,3848,384), через ~28 с ещё 2 у (±320,3152,384).
2. **Респавн.** Состояние: первая цепочка спавна завершена, 4 мага живы. Триггер: убить одного. Ожидание: `spawnc` перезапущен, +4 мага тем же графиком.
3. **Бой.** Состояние: маг заспавнен, игрок в радиусе. Ожидание: бой Survive/Normal, обстрел Cold с 5 маны/выстрел, щит при ранении.
4. **Союзность.** Состояние: дракон атакует. Ожидание: маги не бьют дракона (команда 0), бьют игрока.
5. **Неиспользованные варианты.** Состояние: штатные данные проверенных уровней. Ожидание: ссылки на `Ai_DragonWizard2/3/4_L0` и цели `spawnc2/3/4` не найдены; это не запрет на явное создание шаблона.
6. **Без триггера.** Состояние: `player_safe1` не задет. Ожидание: магов нет, `spa`/`spawnc` не стартовали.

## Ссылки

- Шаблоны: `TplChallenge.xrg` → `Ai_DragonWizard*_L0` (строки 465–619); сравнение — `Tpl_AICharacters.xrg` → `Ai_Wizard`, `Ai_Wizard_L0`; родители — `TplCharacters.xrg` → `template_wizard`, `template_char`. Копии: [registry](../../analysis/work/muse-units/registry/).
- Оружие: `RpgWeapons.xrg` → `template_staff` (1867), `weapon_staff_cold` (1945), `weapon_dagger_short` (262).
- Мир: `Sbz1/Worlds/The_Guardian.XW` — эмиттеры `wiz01_01–04`, пути `spa`, `spawnc`, `ep_start_event1–4`, `wizef01–04`, триггер `player_safe1`.
- Код: [GameClasses.dll.c](../../analysis/work/ida/GameClasses.dll.c) — `GC:0x10065E20` (эмиттер `OnMessage`), `GC:0x10065A10` (спавн); слоты — [vtables](../../analysis/work/ida/GameClasses.dll.vtables.tsv), `OnMessage` = слот 25 ([objects.md](../../analysis/gameplay/objects.md)).
- Механика: [nightcrawler.md](nightcrawler.md) (ядро), [wizard.md](wizard.md) (бой/числа), [dragon.md](dragon.md) (сцена Guardian), [ai.md](../../analysis/gameplay/ai.md) (`0x110` IMPULSE), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (пуск путей).
- Ремейк: обработчики событий в [AiCore.Events.cs](../../src/Reclave.Game.Server/AI/AiCore.Events.cs), смерти в [AiCore.cs](../../src/Reclave.Game.Server/AI/AiCore.cs), спавна в [Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs); границы — [stage-5-4](../../docs/plans/stage-5-4-ai-core.md), [stage-5-5](../../docs/plans/stage-5-5-ai-combat-script.md).

## Статус проверки

- Подтверждено данными/кодом: 4 шаблона и их единственное различие; отсутствие в census/stage55/Campaign/Survival/других мирах; эмиттеры, координаты и вся цепочка `player_safe1→spa→spawnc→ep_start_event→wizef→эмиттер`; повторный огонь эмиттера и QUANTITY=1.
- Вывод: ядро/личность/веса равны L0 (та же форма шаблона); P0 не счётчик; четыре мага при завершении одной цепочки спавна; щит/посох/кинжал как у L0.
- Не установлено: рестарт идущего пути при повторном `0x110`; smk-эффекты 01/02/04; замысел бесконечного респавна; разрыв `spa2` (`attpos_3`) к этой цепочке не относится.
