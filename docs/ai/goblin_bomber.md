# Goblin_Bomber — гоблин-бомбист (Challenge-юнит)

Challenge-вариант на классе `ai_wolfrider`: CHARACTER `Goblin Bomber`, модель базового волчьего всадника, команда 1. Единственный назначенный шаблон — `Ai_Bomb_Goblin` (`TplChallenge.xrg:2–30`). В мирах не расставлен (0/0); его роль в `Naglagard.XW` (испытание `l_c2`) исполняет инстанс на базе `Ai_Wolfrider_L0` с мировыми оверрайдами. Имя «Bomber» — сценарная роль (идти к `bomb_target`), а не оружие: бомб у шаблона нет, только короткий топор. Базовые `template_char` / `template_wolfrider` / `Ai_Wolfrider` — базы, не юниты. Управления игроком у типа нет (`player_wolfrider` — другой тип, см. `wolfrider.md`).

Полные имена назначенных вариантов: Ai_Bomb_Goblin.

## Варианты

| Вариант | Родитель | Тип / поведение / личность | Команда |
|---|---|---|---|
| Ai_Bomb_Goblin | ai_wolfrider | Character насл. / Patrol явно / Normal умолч. | 1 явно |

Цепочка: `Ai_Bomb_Goblin` → `Ai_Wolfrider` (`Tpl_AICharacters.xrg:2575–2604`) → `template_wolfrider` (`TplCharacters.xrg:1009–1046`) → `template_char` (`:1–73`) → `character`. `AI_TYPE`/`AI_PERSONALITY` в цепочке отсутствуют — подтверждено поиском по registry (только `ai_type Character` у `template_char:32`); личность Normal по умолчанию — по `wolfrider.md`/`nightcrawler.md`.

| Вариант | HP | Оружие | Скорости / skill |
|---|---|---|---|
| Ai_Bomb_Goblin | 50 / 50 явно | топор 50 | 6 / 1 |

- Оружие (подтверждено): `weapon_axe_short` (`RpgWeapons.xrg:860–881`): урон 50, `impactforce` 8, `animtimescale` 0.89, `ai_type MELEE_AXE` (`:203`). Тот же топор, что у L1. `skill_axe` в `rpgobject` шаблона нет (только `item0` + HP) — урон `50 × skill_axe`: 25 при поключевом слиянии с `Ai_Wolfrider` (0.5), иначе не установлен (правило слияния `rpgobject` не установлено — см. `wolfrider.md`).
- Скорости (подтверждено): `SPEED_FORWARD` 6, `AI_IDLESPEED` 6 явно (дефолт 8); прыжок 18, присед 18 (насл. `Ai_Wolfrider`). `ai_maxspeed` и `ai_aimbonus` в цепочке отсутствуют — не установлено.
- Тактические веса (насл. `Ai_Wolfrider`, явно там): charge 20, dodge 10, riposte 20, wait 5, taunt 35, standfast 20, flank 20, evade 4; `ai_useflags switchweapon` (насл. `template_char`). `ai_skill` 1 явно — минимальный из всех гоблинов.
- Восприятие (явно): `SIGHTRANGE/AWARENESS/HEARINGRANGE/FOV` 4000, `SIGHT/HEARING` 100.
- Прочность (насл. `template_wolfrider`; `Ai_Wolfrider` таблицы не переопределяет): голова ×2 стихии / снайпер ×4, ноги ×0.25, руки ×0.5; melee-защита кожи 0. Опечатка `protection_factor_cloth` (`Magic+Summon=0.2. Slash…`) подтверждена чтением `TplCharacters.xrg:1041`; подробно — `wolfrider.md`.
- Анимации `Anim_Wolfrider`, диалог `Dlg_Wolfrider`, модель `players\\wolfrider\\wolfrider` (базовая, как L0) — наследование.

Смежные, но НЕ варианты типа (не разбираются): `Ai_Bomb_Ogre` (тип `berserk_bomber`), `Ch_Ogre_1/1b` (см. `berserker.md`), `GobBomber01/02` в Divided_City — инстансы `Ai_Wolfrider_L1/L2` (см. `wolfrider.md`), ступени L0–L3 и `player_wolfrider` (см. `wolfrider.md`).

## Поведение: общее ядро и числа юнита

Общее ядро Character/Survive/Engage/Patrol/Hold, сообщения и ближний бой — из `nightcrawler.md` и `analysis/gameplay/`; точечно перечитаны только приказ 28/29, Patrol и коды событий этого юнита.

- **Появление/пауза.** Общий порядок WaitSpawn + `0x100B` (см. `nightcrawler.md`); `AI_ACTIVATIONTIME` 20 насл. В Naglagard инстанс стартует с `WaitSpawn` (census). Своей `ONSTART_PAUSE` у шаблона нет.
- **Активация.** Радиус по общему правилу (см. `nightcrawler.md`); дальности зрения/слуха 4000 явно — замечает почти всё на арене (вывод).
- **ON_SPAWN → приказ 28.** `0x111;;28;bomb_target` себе: приказ хода (слот 9): `MoveTo(Snap(позиция bomb_target, 10, 1), скорость, 0)`, конец ближе 8; застревание обрабатывается; занимает слот хода, поведение на это время не вызывается (`ai-behaviours.md`, `GC:0x100AD750` — по указанному исследованию).
- **Patrol.** `AI_PATH bomb_target` (`engine_path` — `PathStatus` в census). Механика Patrol (`GC:0x1007E970`, по `ai-behaviours.md`): первый такт — пуск пути (`0x110` P0=1); идёт за точкой со скоростью `min(IDLESPEED=6, скорость пути)`; отстал (>32) — догоняет через `MoveTo`; в бою — стоп пути. Нет пути → стой и дерись (Hold).
- **Восприятие/отношения/цель.** Команда 1: враги — все, кроме 1 и −2 (`GC:0x100A2C40`, по `wolfrider.md`). Дальности 4000/100. Выбор цели в бою — общий Engage (ближайший замеченный чужой).
- **Переходы (сводка).** Спавн → приказ 28 (идти к `bomb_target`) → по прибытии Patrol вдоль пути → заметил врага → бой (топор) с остановкой пути → враг потерян → назад к пути (общее Patrol/Engage; детали боя — см. `nightcrawler.md`).
- **Атака.** Бросок попадания `SKILL²/10⁴` (по `wolfrider.md`/`ai.md`, `GC:0x10093140`): при skill 1 — 0.01%: практически никогда не попадает (вывод). Дальности топора общие (+88/+48). Комбо/окна — общие, не проверялись.
- **Блок/уклонение/таунт.** Щита нет — блока нет (по `wolfrider.md` блок только со щитом). Уклонение/рипост — общие (Normal, веса 10/20). Таунт 35 — высокий (как L0).
- **Отступление.** Своих Escape-триггеров нет; общее поведение.
- **ON_DIE.** `0x110;em_gob;1` — импульс объекту `em_gob` (класс объекта в доступных данных не виден — не установлено; по `wolfrider.md` эмиттер на месте, средняя); `0x1014;$player;10` — +10 золота с потолком уровня (подтверждено: `game.md`, `character.md`; достаётся ближайшему к убитому — `multiplayer.md`).
- **Что уникально.** Только набор ключей: Patrol + `bomb_target` + приказ 28 + 4000-е восприятие + события `em_gob`/награда. Своего ядра, оружия, заклинаний нет.

## Места в уровнях и сценарии

- **Naglagard.XW, `goblin` (−128, 3056, −112)** — сильная степень по ключам: `PATROL`, `Path bomb_target`, `ON_DIE em_gob`, `ON_SPAWN 28`, 4000-е, sight/hearing 100 — всё совпадает с шаблоном. Но `ai_skill` 5, `ai_aimbonus` 1, `ai_maxspeed` 7.2, `AI_IDLESPEED` 7 — точно значения `Ai_Wolfrider_L0` против 1/—/—/6 у `Ai_Bomb_Goblin`. Вывод (средне-высокая): подрыв идёт через L0 + мировые оверрайды; `Ai_Bomb_Goblin` — неиспользуемый дубль (согласуется с `wolfrider.md`, world-summary 0/0).
- **Испытание `l_c2`** (`Campaign.xrg:1109–1124`): `Mission` в Naglagard за инженера, `noequip 1`, `neverfail 1`, `enemycount 1`, `forcemaxgold 1000`. Survival-волн с юнитом нет: слово `Goblin` в `Campaign.xrg` отсутствует (подтверждено поиском); импульс 42 к юниту не применяется.
- **Команды Naglagard (14, delivery):** `LookNMove` шлёт активатору взгляд-29 на `bomb_target` + сырой ход-20 `1,0,0`; `trig1/trig2` (+безымянный триггер и `Explode4`) — `0x111;$activator;7;1000`, т.е. 1000 урона активатору (импульс 7 — урон себе, `ai-behaviours.md`); `ep_cs1` — захват/освобождение игрока (`0x100E`) и импульс 34 игроку (применить предмет, `ai-behaviours.md`).
- **Реконструкция цикла (вывод, средняя):** гоблин идёт к `bomb_target`; гибель (мины/бомбы инженера) даёт +10 золота и через `em_gob` выпускает следующего; цель — золото до потолка 1000 без провала. Полный контур (кто снимает WaitSpawn, класс `em_gob`, предмет импульса 34) — не установлен.
- **Divided_City `GobBomber01/02`** — не этот тип: инстансы L1/L2 (`skill` 10/50, `aim` 3/6) с `Hold`, `MAXDISTANCE` 0, `Berserker`, `FRIEND`-парой и `ON_DIE → BoGobRem01/02` (census; детали — `wolfrider.md`).

## Отличия ремейка и ошибки оригинала

Статический вывод; рантайм не запускался (запрещён). Наличие общей функции ≠ parity.

- Кода юнита в ремейке нет (поиск `Bomb_Goblin|BombGoblin` по `src/` — 0); `TplChallenge` в `src/` не упоминается. Общие `Patrol` (`AI/AiCore.Behaviours.cs`), `DispatchImpulse` (`AI/AiCore.Impulses.cs`), `Patrol = 65` (`AI/AiConfiguration.cs`) существуют — поддержка приказа 28 и `AI_PATH` на этом юните не проверялась.
- Специфичных ошибок оригинала, кроме наследованной опечатки `protection_factor_cloth`, не обнаружено. `AI_FOV 4000` выглядит аномально (дефолт 135 по `wolfrider.md`), но семантика FOV для этого значения не установлена — кандидатура на проверку, не объявленная ошибка.
- Общие Р15/токены/DETECTED/выбор оружия — см. `nightcrawler.md`; не перепроверялись.

## Предложенные проверки (не запускались)

1. **Приказ 28.** Заспавнить шаблон в тестовой сцене с `bomb_target`. Ожидание: идёт точно к позиции объекта, останавливается ближе 8, затем Patrol.
2. **Patrol-цикл.** `bomb_target` как путь. Ожидание: пуск пути, движение со скоростью ≤6, догон при отставании >32.
3. **Бой.** Подвести врага. Ожидание: стоп пути, атака топором с попаданием ~0.01%, урон 50×skill (25 при слиянии).
4. **Смерть.** Убить. Ожидание: `0x110;em_gob;1` + `0x1014;$player;10` ближайшему игроку.
5. **Naglagard.** Пройти `l_c2`. Ожидание: `goblin` стартует из WaitSpawn, идёт к `bomb_target`; триггеры бьют по 1000.
6. **Дубль.** Сравнить `Ai_Bomb_Goblin` и L0+оверрайды Naglagard. Ожидание: отличие только в skill (1 vs 5) и idle-скорости (6 vs 7).

## Ссылки

- Шаблон: `TplChallenge.xrg:2–30` (`Ai_Bomb_Goblin`); сосед `Ai_Bomb_Ogre :32+`; копии: [registry](../../analysis/work/muse-units/registry/).
- Родители: `Tpl_AICharacters.xrg:2575–2604` (`Ai_Wolfrider`), `:2606–2650` (L0, отличия инстанса); `TplCharacters.xrg:1–73` (`template_char`), `:1009–1046` (`template_wolfrider`).
- Оружие: `RpgWeapons.xrg:860–881` (`weapon_axe_short`), `:203` (`MELEE_AXE`); контраст — бомбы `:2540–2580` (не у юнита).
- Кампания: `Campaign.xrg:1109–1124` (`l_c2`); отсутствие в волнах — поиском по файлу.
- Расстановки: [census-managed-current.json](../../analysis/work/ai/census-managed-current.json) (`Naglagard.XW` → `Ai[0]`); команды: [stage55-census-managed-delivery.json](../../analysis/work/ai/stage55/stage55-census-managed-delivery.json) (`Templates` 2, `Commands` 14); покрытие: [world-summary.json](../../analysis/work/muse-units/world-summary.json) (`goblin_bomber` 0/0); состав: [roster.json](../../analysis/work/muse-units/roster.json).
- Механика (без повторного аудита): [nightcrawler.md](nightcrawler.md) (ядро), [wolfrider.md](wolfrider.md) (базовый тип, дубль, GobBomber), [berserker.md](berserker.md) (`Ai_Bomb_Ogre`), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (Patrol, приказы 28/29, импульсы 7/20/34), [objects.md](../../analysis/gameplay/objects.md) (`0x110`/`0x111`), [game.md](../../analysis/gameplay/game.md) (`0x1014`, Survival), [multiplayer.md](../../analysis/gameplay/multiplayer.md) (награда ближайшему).
- Ремейк: [AI/](../../src/Reclave.Game.Server/AI/) (`AiCore.Behaviours.cs`, `AiCore.Impulses.cs`, `AiConfiguration.cs`); границы: [stage-5-4-ai-core.md](../../docs/plans/stage-5-4-ai-core.md), [stage-5-5-ai-combat-script.md](../../docs/plans/stage-5-5-ai-combat-script.md).
