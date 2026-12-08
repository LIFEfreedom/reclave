# Boarrider — хафлинг-всадник на кабане

Пеший боец ближнего боя светлой стороны (команда 0): топор + кинжал, с L3 — щит. Штатное ядро Character, поведение по умолчанию Survive, личность по умолчанию Normal; своего ядра, оружия и заклинаний нет. Живые NPC: базовый `Ai_Boarrider` (2 инстанса в 2 мирах) и Challenge-варианты; ступени L0–L3 в мирах не расставлены. Игрок: `player_boarrider` (+A1–A3) — управления ИИ у него нет. `template_boarrider`/`template_char` — чистые базы, не юниты. Отдельный тип `Ai_Boar*` (кабан, `template_boar`, 0 расстановок) сюда не входит.

Модель `players\Boarrider\Boarrider` (+A1/A2/A3 по ступеням), файлы `BoarRider*.xmd` и `Boar*.xmd` в той же папке; анимации `Anim_Boarrider` (+`BoarRider.xsa`), диалог `Dlg_Boarrider` (боль 25–26, смерть 27–30, атака 40–41, служебные 61/62/66, реплики 100+). CHARACTER: Halfling (база, L0), Scout (L1), Lookout (L2), Watcher (L3, Ch_L3) — в копиях registry это только строковые ярлыки, стат-блоков CHARACTER нет (подтверждено поиском).

## Варианты

### Родители и ИИ

| Вариант | Родитель | Тип / поведение / личность | Команда |
|---|---|---|---|
| Ai_Boarrider | template_boarrider | Character насл. / Survive умолч. / Normal умолч. | 0 насл. |
| L0–L3 | Ai_Boarrider | как база (ключей нет) | 0 явно |
| Ch_Halfling_1/1b | Ai_Boarrider | Character насл. / Survive явно / Normal умолч. | 0 явно |
| Ch_Boarrider_L3 | Ai_Boarrider | как база (ключей нет) | 0 явно |
| player_boarrider | template_boarrider | нет (управление игроком) | 0 насл. |

Источник: `Tpl_AICharacters.xrg`, `TplChallenge.xrg`, `TplCharacters.xrg`; слияние — `census-managed-current.json` → `Templates` (везде CoreType Character, Behaviour Survive).

### Прочность и оружие

| Вариант | HP | Оружие (урон) | Скорость / ai_skill |
|---|---|---|---|
| База | н/у (350 при слиянии) | нет | 6 / 50 умолч. |
| L0 | 50 | топор 50 + кинжал 10 | 6 / 5 |
| L1 | 100 | топор 60 + кинжал 10 | 6.5 / 30 |
| L2 | 150 | топор 90 + кинжал 20 | 7 / 50 |
| L3 | 300 | топор 100 + кинжал 20 + щит | 7.5 / 80 |
| Ch_Halfling | 60 | нет | 7 / 1 |
| Ch_L3 | 140 | топор 360 маг. + арбалет + щит | 7.5 / 80 |
| player | н/у (350 при слиянии) | топор 90 + арбалет + щит | 11 (игрок) |

Оговорка о слиянии: вложенный `rpgobject` базы и player-варианта не задаёт HP; 350 от `template_char` действует только при поключевом слиянии блоков, а правило слияния не установлено (та же оговорка, что в `dragon.md`). Аналогично скилл кинжала L0–L3 (0.5 от базы) и урон ниже — при слиянии.

- **База.** Прыжок 18, присед 18, evade 5, подъём 8 (насл.). Веса: charge 20, dodge 10, riposte 20, wait 5, taunt 5, standfast 20, flank 20. Единственный расставленный шаблон линейки.
- **L0.** Та же модель; taunt 10 (максимум линейки); melee-защита 0 на любой броне. Не расставлен.
- **L1.** Модель A1; melee-защита 0.2. Не расставлен.
- **L2.** Модель A2; melee-защита 0.4; снайпер по голове ×3 (у L0/L1 ×4). Не расставлен.
- **L3.** Модель A3; melee-защита 0.6; единственный со щитом (`item_shield_buckler`, статов щитов в копиях registry нет). Не расставлен.
- **Ch_Halfling_1/1b.** Survive явно, скорость 7, `ON_SPAWN` — импульс 20 с вектором (1,0,0), снос через 15 с, `ON_DIE` — награда 10 игроку (`0x1014`). Оружия нет.
- **Ch_Boarrider_L3.** `weapon_axe_magic` (360, magic+blockable) + `weapon_crossbow_heavy` + `item_shield_magic`; `ai_useranged 160` (семантика — общий механизм, см. `ai.md`); свои таблицы урона на старом наборе типов.
- **player_boarrider (+A1–A3).** Ключей ИИ нет — управление игроком; скорости 11/8/15; `useflags shockwave+magicshield+summon+combo+switchweapon+alwaysblock+scriptmute`. В `TplVatar.xrg`/`RpgVatar.xrg` не найден (поиск — 0): как выдаётся в игре, не установлено.

## Поведение: общее ядро и числа юнита

Механизмы — из [nightcrawler.md](nightcrawler.md) и `analysis/gameplay/`; оригинальные функции под этот юнит точечно не перечитывались (своего кода у него нет), кроме сверки данных ниже.

- **Появление/пауза.** Оба инстанса живут с загрузки (WaitSpawn нет), оба стартуют на паузе: Csl02 — `AI_ONSTART_PAUSE 1`, hall_eng2 — `AI_IMPULSE0 2` (импульс 2 = приказ хода с нулём, поведение не вызывается). Снятие: импульс 0 / 64–95 / следование.
- **Активация/LOD.** Числа по умолчанию: радиус `max(48,1000,500,1024)=1024`, `AI_ACTIVATIONTIME 20` (насл.). Состояния, гашение, LOD — общие.
- **Восприятие.** Ключей нет: 50/50/50, дальности 1000/500, FOV 135, awareness 48 (значения умолчанию — из nightcrawler.md). Сценарий `unlock_ep` сужает зрение/слух до 200/200 (импульсы 43/53) — вывод: чтобы не отвлекался.
- **Отношения.** Команда 0: враги — все, кроме 0 и −2. Ранг по умолчанию 255: следование только за игроком своей команды.
- **Поведения.** Survive по умолчанию (блуждание); у hall_eng2 — Patrol с путём, в сценарии — Lead (импульс 74). Бой — через Normal: Engage; отхода в Avoid нет (это умеет только Sneaker). Приёмы: все шесть возможны (все веса ненулевые); standfast падает к L3 (20→5). Переоценка приёма по SKILL (общая формула). Токены погони/боя 3/3 — общие. Застревание — общее, своих антистаков нет.
- **Атака.** Дальности ИИ: топор max +88 / min +48, кинжал +64/+24; в зоне — бросок SKILL²/10⁴: база 0.25, L0 0.0025, L1 0.09, L2 0.25, L3 0.64. Урон `DAMAGE × скилл`: L0 20/5, L1 36/5, L2 72/10, L3 90/10 (при слиянии). Оба живых инстанса безоружны — их урон по умолчанию не установлен. Комбо: 7 базовых ударов по движению; `MELEE_NUMCOMBOS` мёртв, множители в оружии закомментированы; 3-й удар снимает Blockable + спецэффект; один взмах — одно существо, повтор через 10 тиков. Оглушение: топор — default, кинжалы 0.6/0.7.
- **Блок/уклонение/таунт.** Блок — только L3 (щит; рейтинг 100 при собственном wait 0 и blockable-оружии врага). Уклонение — общее (Normal умеет). Таунт в WAIT с шансом 3–10.
- **Входящий урон.** L0–L3: голова ×2 стихии / ×4(×3) снайпер, ноги ×0.25, руки ×0.5; melee-защита 0/0.2/0.4/0.6 плоско; Magic/Summon 0; стрелковое по броне 0–0.5. База наследует таблицы `template_boarrider`.
- **Смерть.** `DEATHANIMS` насл., реплика 27, труп 400 тиков (ключа keepbody в цепочке нет), сообщение `0x12B`. `ON_DIE` — только hall_eng2 (снос `unlock_ep`) и Challenge (награда/сброс).

## Места в уровнях и сценарии

- **Csl02.xw, объект 39** (сильная степень: TemplateChain). Безымянный статист на вечной паузе (снять некому: имени нет, выборка RelatedByName пуста; урон паузу не снимает — вывод по механике). Состав карты по census: Zale, QueenAnim, Ass01–06, Soldier — катсценовая массовка (вывод).
- **Divided_City.XW, объект 989 `hall_eng2`** (сильная степень: TemplateChain + census). Patrol + путь `hall_eng2_ep`, пауза, NonPushable. Цепочка: `break_door` стартует `hall_eng2_ep` (кто стартует сам `break_door` — вне выборки); путь в t=0 шлёт импульс 0 (релиз) и в t=1.5 реплику 100 «Iiiiae!»; `unlock_ep` ведёт (follow, анимация `gameplay\elm_5:13`, Lead 74) и озвучивает реплики 111 («Ca iiie! Anou a?oaie ioou.») и 102 («Ca iiie!»); триггер `unlock_trg` (Once, пересечение с hall_eng2) стартует `unlock_trg_ep`: анимация `gameplay\elm_5:0`, реплика 148 («Oiii.»), звуки двери, снос `doorlocked1`, `0x110;e5door6`, реплика 130 («Nianeai!»). Все 5 реплик сверены с `Dlg_Boarrider.xrg`. Параллельно `hall_orc2_ep` ведёт сцену орка со ссылкой на hall_eng2 (детали орка — не этот юнит).
- **Вывод (средняя степень):** hall_eng2 — сапёр, открывающий дверь `e5door6`; смерть до конца цепочки ломает её через снос `unlock_ep`. Не установлено: ассеты `gameplay\elm_5:*` (папки Gameplay в Sbz1 нет — видимо, ресурсы мира), роль строки `gno_special05a` при `0x100C`, цель `0x100B;unlock_trg` (триггер 1096 безымянный), объекты `e5door6`/`doorlocked1`.
- **L0–L3 не расставлены ни в одном из 148 миров** (сильная степень: `world-summary.json` + поиск по `worlds/*.json` — 0).

## Отличия ремейка и ошибки оригинала

Статический вывод, рантайм не запускался; наличие функции ≠ parity.

- **Ремейк структурно готов, кода юнита нет.** Поиск `Boarrider` по `src/` — 0; в планах stage-5-4/5-5 не упоминается. Поведение задаётся данными через `AiCore.Behaviours/Combat/Impulses/Scripts/Voice/Weapons`. Проверка на юните не проводилась.
- **Слияние `rpgobject` (нужно решение парсера).** От него зависят HP живых инстансов и скилл кинжала L0–L3. Подтверждено данными; правило не установлено.
- **Опечатка данных (подтверждена):** `template_boarrider` → `protection_factor_cloth`: `Magic+Summon=0.2. Slash+...` — точка вместо запятой. Влияет на базовые инстансы и player-вариант; эффект в оригинале не установлен. Не чинить молча.
- **Общие баги с точечным эффектом:** усечение `BLOCK_STUNATTACKERDURATION` касается L3 (единственный со щитом); усечение комбо-множителей и `HITRADIUS` эффекта не дают (множители закомментированы, ключей радиуса нет); `PROTECTION_FACTOR_OTHER` эффекта не даёт (DF other=0).
- **Общие Р15** (токены, DETECTED, принудительная цель, выбор оружия) — см. nightcrawler.md; не перепроверялись. Точечно не проверялись: GC-функции (не читались), unarmed-урон по умолчанию, содержимое `Anim_Boarrider.xrg`, Challenge-наборы типов урона в парсере ремейка.

## Предложенные проверки (не запускались)

1. **Csl02, вечная пауза.** Инстанс 39, игрок рядом, урон рядом. Ожидание: стоит на паузе весь уровень (релиз некому слать).
2. **Релиз hall_eng2.** Старт `break_door`. Ожидание: `hall_eng2_ep` в t=0 снимает паузу (импульс 0), в t=1.5 — реплика 100.
3. **Сужение восприятия.** Ход `unlock_ep`. Ожидание: зрение/слух 200/200, реплики 111 и 102, ведение Lead по пути.
4. **Дверная цепочка.** hall_eng2 входит в `unlock_trg`. Ожидание: реплика 148, звуки двери, снос `doorlocked1`, `0x110;e5door6`, реплика 130.
5. **Смерть ломает сценарий.** Убить hall_eng2 до триггера. Ожидание: `unlock_ep` уничтожен (`0x30`), дверь не открывается.
6. **Блок L3.** Заспавнить L3 против melee-врага. Ожидание: блок щитом при wait 0 (единственный блокирующий в линейке); длительность стана — по фиксу опечатки Р15.
7. **Атака L0.** Заспавнить L0. Ожидание: почти не бьёт (шанс 0.25% при SKILL 5), урон топора 20.

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg` → `Ai_Boarrider` (+L0–L3); `TplCharacters.xrg` → `template_boarrider`, `template_char`, `player_boarrider(+A1–A3)`; `TplChallenge.xrg` → `Ch_Halfling_1/1b`, `Ch_Boarrider_L3`. Локальные копии: [registry](../../analysis/work/muse-units/registry/).
- Оружие: `RpgWeapons.xrg` → `template_weapon_axe/dagger`, `weapon_axe_short/pike/battle/war/magic` (50/60/90/100/360), `weapon_dagger_short/long` (10/20).
- Расстановки: [boarrider.json](../../analysis/work/muse-units/worlds/boarrider.json) (2 мира, 2 инстанса); слияние: [census-managed-current.json](../../analysis/work/ai/census-managed-current.json) → `Templates`/`Worlds`; покрытие: [world-summary.json](../../analysis/work/muse-units/world-summary.json) (148 миров).
- Механика (без точечной перепроверки): [nightcrawler.md](nightcrawler.md) (ядро Character, восприятие, токены, личности, урон), [dragon.md](dragon.md) (оговорка о слиянии rpgobject), [ai.md](../../analysis/gameplay/ai.md) (дальности MELEE_AXE/DAGGER, щит, события), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (импульсы, Patrol/Lead/Survive), [character.md](../../analysis/gameplay/character.md) (пауза, смерть), [rpg.md](../../analysis/gameplay/rpg.md) (комбо, стан, Р15), [objects.md](../../analysis/gameplay/objects.md) (`0x100C` — реплика, `0x30` — снос), [sounds.md](../../analysis/gameplay/sounds.md) (реплики ИИ).
- Оригинал (установленная игра): `Sbz1/Models/Players/Boarrider/` (`BoarRider*.xmd`, `Boar*.xmd`), `Sbz1/Anim/Anim_Boarrider.xrg`, `Sbz1/Dialogues/Dlg_Boarrider.xrg` (строки 100/102/111/130/148 сверены).
- Ремейк: [AI/](../../src/Reclave.Game.Server/AI/) (`AiCore.Behaviours.cs`, `AiCore.Combat.cs`, `AiCore.Impulses.cs`, `AiCore.Weapons.cs` и др.); границы: [stage-5-4-ai-core.md](../../docs/plans/stage-5-4-ai-core.md), [stage-5-5-ai-combat-script.md](../../docs/plans/stage-5-5-ai-combat-script.md).

Полные имена назначенных вариантов этого разбора: `Ai_Boarrider`, `Ai_Boarrider_L0`, `Ai_Boarrider_L1`, `Ai_Boarrider_L2`, `Ai_Boarrider_L3`.

## Дополнение: динамические волны Survival

Дополнительная проверка первичных данных вызывающей стороной: `Campaign.xrg` → `challenges` → `SURVIVAL_ENEMIES`. Это динамическое появление; отсутствие статической расстановки в `OBJECTATTRIBS` его не исключает.

| Испытание | Мир | Волна: шаблон × количество |
|---|---|---|
| `d_c1_1` | `tolvfors` | 1: `Ai_Boarrider_L0` ×1; 2: `Ai_Boarrider_L1` ×1; 3: `Ai_Boarrider_L2` ×1; 4: `Ai_Boarrider_L3` ×1 |
| `d_c1_2` | `tolvfors` | 1: `Ai_Boarrider_L1` ×1; 2: `Ai_Boarrider_L3` ×1 |
| `d_c1_3` | `tolvfors` | 1: `Ai_Boarrider_L1` ×1; 4: `Ai_Boarrider_L2` ×1 |
| `d_c3_1` | `lexe` | 1: `Ai_boarrider_L1` ×2; 2: `Ai_boarrider_L2` ×1; 3: `Ai_boarrider_L2` ×1; 4: `Ai_boarrider_L3` ×1 |
| `d_c3_2` | `lexe` | 2: `Ai_boarrider_L2` ×2; 4: `Ch_boarrider_L3` ×2 |
| `d_c3_3` | `lexe` | 1: `Ch_boarrider_L3` ×2; 2: `Ch_boarrider_L3` ×2; 3: `Ch_boarrider_L3` ×1; 4: `Ch_boarrider_L3` ×1 |

После успешного создания каждого врага `GC:0x100437E5` шлёт `0x111/98` (личность **Berserker**) и `0x111/42` со строкой `16000` (**AI_AWARENESS=16000**, поле ядра +1056, `GC:0x100AD750`). Это переопределяет соответствующие настройки шаблона; HP, оружие и прочие данные берутся из названного шаблона.

Точка появления — свободная `info_player_start`: `GC:0x10040455` при параметре 0 сортирует сначала точки с TEAM=1, затем TEAM=0, далее прочие, внутри группы — дальше от первого игрока. TEAM точки не является новым TEAM самого юнита. `GC:0x10044025` опрашивает врагов сообщением `0x1002` и запускает следующую волну, когда текущая перебита.

Условия и команды проверены статически по оригинальным функциям вызывающей стороной; запуск Survival не проводился. Общая механика: [game.md](../../analysis/gameplay/game.md). Точные записи: [campaign-survival.json](../../analysis/work/muse-units/campaign-survival.json).
