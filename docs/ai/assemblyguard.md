# AssemblyGuard (страж Ассамблеи)

Тяжёлый мечник-страж со щитом, команда 0 (светлая сторона). Единственный живой вариант — только NPC под ИИ; player- и Challenge-вариантов нет: поиск `AssemblyGuard` по `TplChallenge.xrg`, `TplVatar.xrg`, `TplCharacters.xrg` — 0 совпадений (подтверждено поиском). `template_paladin` и `template_char` — базовые шаблоны, не юниты.

Модель — `Models\Players\AssemblyMember\Assembly2` (`Assembly2.xmd` подтверждён в установленной игре; `Assembly.xmd` — у Assembly Member, это другой тип). Своего списка анимаций нет — наследуется `Anim_Paladin` от `template_paladin` (в `Anim/` нет `Anim_Assembly*`; `Anim_Guard.xrg` принадлежит `Ai_AncestorWarrior`). Реплики — `Dialogues\Dlg_Wizard.xrg`: боль 25–26 (`m6_painsml/med`), смерть 27–30 (`m6_death`), атака 40–41, idle/detect/spot/charge/surprised 60–63/66; слотов taunt 64 и afraid 65 в этом диалоге нет.

Граница с типом Assembly: `Ai_Assembly_Act` тоже имеет `CHARACTER "Assembly Guard"`, но это безоружный актёр катсцен (`item_none`, модель `Assembly`, родитель `template_wizard`) — разбирается в документе Assembly, здесь не рассматривается.

## Вариант

Один назначенный шаблон (подтверждено данными + census `Templates`):

| Вариант | Родитель | AI_TYPE | Поведение | Личность | Team | HP | Оружие |
|---|---|---|---|---|---|---|---|
| `Ai_AssemblyGuard_L0` | `template_paladin` | Character (насл. `template_char`) | Survive (умолч., ключа нет) | Normal (умолч., ключа нет) | 0 | 500 | `weapon_sword_assembly` 50 + `item_shield_assembly` |

Источник: `Tpl_AICharacters.xrg:4658–4701`; слияние подтверждено `census-managed-current.json` → `Templates` (`CoreType: Character`, `Behaviour: Survive`, в `Keys` нет `ai_behaviour`/`ai_personality`).

Числа шаблона (явные): `skill_sword 1.0`; скорости `speed_forward/ai_evadespeed/ai_maxspeed 9`, `speed_jump 18`; веса `charge 30`, `dodge 10`, `riposte 20`, `wait 0`, `standfast 30`, `flank 30`, `tauntchance 0`; `ai_useflags combo` (заменяет `switchweapon` от `template_char` — важно, см. ниже). Остальные навыки (`dagger/axe/hammer/crossbow 1.0`) наследуются от `template_paladin`, но при одном оружии не влияют (вывод). Наследованная коллизия: ширина 13, высота 32, присед 25 (`template_paladin`), `phys_stepsize 23.5` (не действует — движение пишет 12.5, общее).

Умолчания ядра (взяты из общего исследования, не переопределяются): `ai_skill 50`, зрение/слух/рассудок 50/50/50, дальности 1000/500, awareness 48, `AI_ACTIVATIONTIME 20` (насл.). Значение `AI_IDLESPEED` по умолчанию — не установлено.

Защита (явная, отличается от паладина): урон skin ×1, head ×2 (Sniper ×4!), legs ×1, arms ×1 — конечности уязвимее паладинских (0.25/0.5); защита 0.5 от всего физического и 0.2 от Magic/Summon на любой броне, включая голую кожу. Формула `F = DF·(1−min PF)` (`GC:0x1014CF30`). Урон меча = 50 × 1.0 = 50 до таблиц жертвы, тип `slash+blockable`.

## Общее поведение (движок) и числа юнита

Общее — из [nightcrawler.md](nightcrawler.md) и `analysis/gameplay/`; ниже только числа и отклонения стража.

- **Появление.** Все 8 инстансов — `FLAGS WaitSpawn`; спавн сообщением `0x100B` (`GC:0x101462A0`). P0 0 (6 шт.) и 1 (roofgrd ×2) оба будят; различие для персонажей — не установлено. Неактивный NPC пропускает тик и неуязвим (`GC:0x10151000`).
- **Активация/LOD.** Радиус пробуждения `max(awareness, sight, hearing, 1024)` = 1024 у всех, включая `ass_int_ch` с `AI_AWARENESS 640` (пол 1024 выше — ключ радиус не меняет, подтверждено формулой; влияние 640 на проверки осведомлённости — по общей механике). Состояния 0–4, токены погони 3 / ближнего боя 3 (`Sv.xrg`: `ai_numpursuits 3`, `ai_nummelee 2` + 1). Урон будит.
- **Восприятие/память.** Общее: SPOTTED с задержкой `AI_REACTION`, память 100 тактов, FOV 135, LOS (`GC:0x100A8E60`). Числа юнита — умолчания 50/50/50.
- **Отношение.** Команда 0: враги — все, кроме своей команды и −2; союзники — только команда 0 (`GC:0x100A2C40`, таблица сверена стендом). То есть страж воюет с тёмными (1), монстрами (−1) и −3/−4. Ранг по умолчанию 255: FollowCheck ведёт только за игроком своей команды.
- **Цель.** Engage: ближайший замеченный персонаж другой команды, переоценка каждые 10 тактов (`GC:0x10079FD0`).
- **Каркас мирного такта.** Бой → расследование → своя логика; шум: таймер `+1100·(4/5/6)`, поворот к шуму (шанс `REASONING²/5000` = 50% при 50), звук DETECT, подведение Explore на `5·(терпение+20)` тактов. Терпение Normal: 25–100.

## Поведения и личность у этого юнита

- **Survive** (`GC:0x1007FA80`) — 7 из 8 инстансов (по умолчанию). Блуждание Wander 400/200 (`GC:0x1007F320`), скорость `min(AI_IDLESPEED, speed)`; у roofgrd ×2 `AI_IDLESPEED 5` явно. Бой — через личность (`CreateCombat`, слот 8).
- **Patrol** (`GC:0x1007E970`) — только `ass_int_ch` (явно, + `AI_AWARENESS 640`). Ключа `AI_PATH` у него нет → путём становится объект с индексом 0 (гипотеза: worldspawn), страж идёт к началу его координат. Квирк подтверждён: этот инстанс назван в `ai-behaviours.md` среди четырёх таких Patrol. Скорость — `AI_IDLESPEED` по умолчанию (не установлено).
- **Normal** (`GC:0x1009DE30`) — все 8 (у 6 по умолчанию, у roofgrd ×2 явно). При замеченном враге — Engage; блок — «если враг атакует и 10 тактов не блокировал»; терпение 25–100.
- **Приёмы.** Веса 30/10/20/0/30/30: случайно выбираются CHARGE, DODGE, RIPOSTE, STANDFEST, FLANK; WAIT — лишь вынужденный (нет токена, LOD). Переоценка при SKILL 50 — каждые ~12 тактов (`max(1, 50−f/2)`, `f = 2s−s²/100 = 75`). Бонус текущему приёму (CHARGE ×10, WAIT/STANDFEST ×1.5, остальным ×3).
- **Блок.** Щит есть (`item_shield_assembly`: `block_area 140`, стан себе 0.14 с, атакующему 1.0 с, звук `imp_sld2`), чужое блокируемое оружие — условие рейтинга 100 (`GC:0x1008FF40`). Normal со щитом блокирует штатно; `alwaysblock` нет (только `combo`), так что блока каждый такт в погоне нет. Слот 54 («щит»: блок и подход) — только импульсом 116, на уровнях не используется.
- **Комбо.** `ai_useflags combo` без `switchweapon`: ИИ удерживает атаку для комбо-серии меча (3 комбо, `melee_numbasic 7`); механика удержания подтверждена использованием флага в ремейке и описанием `ai.md`, точный оригинал тайминга — не перепроверялся точечно. Переключения оружия (`switchweapon`: Engage без токена, погоня → дальнее) у стража нет — при одном мече эффект нулевой (вывод). Ошибка выбора оружия «тип-как-индекс» («Ядро 2/3») на однопушечного стража не влияет.
- **Таунт.** `ai_tauntchance 0` → случайных насмешек нет; в `Dlg_Wizard` и слота 64 нет.
- **Застревание.** Своих антистаков нет; общее: обход в погоне, Wander заново при непостроении пути.

## Бой, урон, смерть

- **Атака.** Меч `MELEE_SWORD` (`GC:0x10093140`): max = полширины цели + 88, min = + 48; в зоне — бросок с вероятностью `SKILL²/10⁴` = 0.25 при SKILL 50. Удары `melee_attack0–10` из `Anim_Paladin`, комбо до 3; `animtimescale 1.1` (на 10% быстрее базового темпа). Эффекты `hiteffect_assembly` / `_special`. Упреждения цели нет (общее).
- **Входящий урон.** Таблицы выше; оглушение в `wait`, реплики боли 25/26, смерть 27–30. Успешный блок даёт ИИ `0x6015` (общее).
- **Смерть** (`GC:0x1014FC80`): анимация из `DEATHANIMS` (насл.), труп удаляется через 400 тиков (`keepbody` нет). `DROPITEM` создаёт pickup на +16 по z (`rpg.md`, слот 30 + `0x2002`): рубин ×1, сапфиры ×5, ключ `pickup_key_rusty_zale` ×1 (`ass_end_ch`), у `ass_int_ch` дропа нет. `ON_DIE`/`ON_INJURED` у инстансов нет.
- **Призыв/фазы.** Нет. Босс-механики, `AI_IMPULSE*`, принудительных приёмов 112–117 — нет.

## Места в уровнях и сценарии

Присутствие подтверждено цепочками шаблонов (`TemplateChain`) — сильная степень. Все 8 — `Celenheim.XW`, других миров с этим типом в census нет. Связки триггеров подтверждены прямым чтением `Celenheim.XW` — сильная степень.

- **roofgrd_ch / roofgrd_ch2** (крыша, 113/219): пути `roofgrd_ep` / `roofgrd_ep2` — спавн (`0x100B` P0=1) + follow-режим 0 (`0x111` P0=1) через 0.1 с; релиза нет — следование держится, пока путь не кончится/исчезнет. Оба пути стартует один Player-триггер (`0x110` P0=1 обоим, `DELAY −1`, без `Once` — многоразовый, вывод; точное значение `DELAY −1` — не установлено). Квирк данных: у `roofgrd_ch2` ключ `AI_PATH roofgrd_ep` (чужой путь), а спавнит его `roofgrd_ep2`; для Survive `AI_PATH` маршрут не задаёт (его читает Patrol), так что ключ ни на что не влияет (вывод). Оба — `AI_ONENEMYSPOTTED_RELEASE 1`: заметив врага, шлют себе импульс 0 (сброс блока + активация).
- **stora_a** (160): путь `stora_ep` — спавн (P0=0) + открыть `edm15_door06` (`0x110` P0=2) + follow-режим 1 (`0x111` P0=3, без управления путём) через 0.1 с, затем режим 0 (`P0=1`) через 1 с. Старт — два Player-триггера (`0x110;stora_ep;1`). Дроп — сапфир.
- **ent_ass1 / ent_ass2** (299/300): пути `ent_ep_1/2` — спавн + follow (`P0=1`, 0.1 с) + релиз (`P0=0`, 1 с): короткая проходка, затем свободный Survive. Старт — один `Once` Player-триггер на оба пути. `ONENEMYSPOTTED_RELEASE` нет — единственные без него.
- **ass_int_ch / ass_tow** (307/308): путь `ass_int_ep` спавнит обоих разом (P0=0). Старт — `Once` Player-триггер. `ass_int_ch` — Patrol без пути (квирк, см. выше) + `AWARENESS 640`, без дропа. `ass_tow` — `AI_ONSTART_PAUSE 1`: стоит в паузе (восприятие работает, поведение нет), пока импульс 0 не снимет её — в т.ч. через собственный `ONENEMYSPOTTED_RELEASE` при виде врага.
- **ass_end_ch** (309, ключевой): путь `ass_end` — спавн + открыть `edm15_door05` + follow (0.7 с) + спавн `ass_endph` (STATIC с `WAITSPAWN`, 1.2 с — вывод: заглушка прохода) + релиз (1.7 с). Старт — `Once` Player-триггер. Дроп — `pickup_key_rusty_zale`; рядом Use-триггер требует ключ `pickup_key_rust…` (строка обрезана при чтении бинарника — средняя степень, что это тот же ключ), открывает `edm15_door05` и сносит `ass_endph` (`0x30`). То есть страж — привратник: его ключ открывает дверь 05.

## Отличия ремейка, ошибки оригинала, Р15

Статический вывод (рантайм не запускался; наличие функции ≠ parity).

- **Ремейк структурно готов, своего кода стража нет.** Поиск `AssemblyGuard` по `src/` — 0; поведение задаётся данными. Есть: `AiUseFlags.Combo` ([AiConfiguration.cs](../../src/Reclave.Game.Server/AI/AiConfiguration.cs):7), удержание атаки при `Combo` ([AiWeapon.cs](../../src/Reclave.Game.Server/AI/AiWeapon.cs):110–112), `Patrol` ([AiCore.Behaviours.cs](../../src/Reclave.Game.Server/AI/AiCore.Behaviours.cs)), блок/щит и все 5 личностей (общие). Проверка на страже не проводилась.
- **Ошибки оригинала, чинимые Р15 (общие, влияют штатно).** Память DETECTED (бит `0x10` вместо `0x80`, «Ядро 6»); переключение невидимой принудительной цели («Поведения 7»); `PHYS_STEPSIZE` 23.5 не действует; `HITRADIUS`/`HITRADUIS` — стража не касается (меч, не кулаки). Выбор оружия «тип-как-индекс» — эффект нулевой (одно оружие).
- **Сохранённые странности дизайна.** Реплики волшебника (`Dlg_Wizard`) у мечника; голова ×2/Sniper ×4 при конечностях ×1; встроенная защита 0.5/0.2 без брони; 500 HP у рядового стража; `wait 0` (WAIT только вынужденный); `combo` без `switchweapon`.
- **Квирки данных (не чинить молча).** Patrol без пути (`ass_int_ch` → к объекту 0); `AI_PATH roofgrd_ep` у Survive-стражей, у `ch2` — чужой; P0 0/1 в `0x100B` без установленного различия; `AWARENESS 640` ниже пола пробуждения 1024; многоразовые триггеры `roofgrd`/`stora` (`DELAY −1`, без `Once`).

## Предложенные проверки (не запускались)

1. **Привратник.** Состояние: игрок у `Once`-триггера `ass_end`. Триггер: войти. Ожидание: спавн `ass_end_ch`, дверь 05 открывается, follow 0.7 с, `ass_endph` появляется (1.2 с), релиз (1.7 с); после убийства — дроп `pickup_key_rusty_zale`, Use-триггер с ключом открывает дверь 05 и сносит `ass_endph`.
2. **Пауза ass_tow.** Состояние: страж заспавнен путём, игрок вне видимости. Триггер: показаться. Ожидание: пауза (`ONSTART_PAUSE`) — стоит до первого замеченного врага, затем `ONENEMYSPOTTED_RELEASE` → импульс 0 → Survive/Engage.
3. **Patrol в никуда.** Состояние: `ass_int_ch` заспавнен, врагов нет. Триггер: свободный такт. Ожидание: идёт к объекту индекса 0 (начало координат worldspawn — гипотеза), смотрит по его оси X; в бою — стоп пути, точка догона.
4. **Комбо меча.** Состояние: страж в CHARGE в зоне min…max. Триггер: бросок 0.25 прошёл. Ожидание: серия до 3 ударов с темпом 1.1×, урон 50 до таблиц жертвы, тип `slash+blockable` — блокируется щитом игрока.
5. **Блок щитом.** Состояние: игрок бьёт блокируемым оружием, страж 10+ тактов не блокировал. Триггер: замах игрока. Ожидание: блок (`block_area 140`, `imp_sld2`), стан атакующего 1.0 с; ИИ получает `0x6015`.
6. **Команда 0.** Состояние: рядом страж и NPC тёмных/монстр. Триггер: взаимная видимость. Ожидание: страж атакует всех не-team-0 (кроме −2); урон по мирному −2 переводит того в −3.
7. **Многоразовый roofgrd.** Состояние: игрок повторно входит в триггер крыши. Триггер: вход. Ожидание (вывод): путям снова шлётся пуск; уже активные стражи получают follow заново — поведение оригинала зафиксировать, не «чинить».

## Ссылки

- Шаблон: `Tpl_AICharacters.xrg` → `Ai_AssemblyGuard_L0` (:4658–4701); родители в `TplCharacters.xrg` → `template_paladin` (:91), `template_char` (:1). Локальные копии: [registry](../../analysis/work/muse-units/registry/). Оригинал: `Sbz1/registry/Tpl_AICharacters.xrg`, `Sbz1/registry/RpgItems.xrg` → `item_shield_assembly` (:177).
- Оружие: `RpgWeapons.xrg` → `weapon_sword_assembly` (50, `slash+blockable`, `animtimescale 1.1`), `template_weapon_sword` (7 базовых + 3 комбо, `ai_type MELEE_SWORD`); щит: `block_area 140`, стан 0.14/1.0.
- Расстановки: [assemblyguard.json](../../analysis/work/muse-units/worlds/assemblyguard.json) (8 инстансов `Celenheim.XW`, TemplateChain+пути); слияние: [census-managed-current.json](../../analysis/work/ai/census-managed-current.json) → `Templates` (`Ai_AssemblyGuard_L0`: Survive/Character) и `Worlds` → `Celenheim.XW` → `Ai` (7×SURVIVE, `ass_int_ch` PATROL). Триггеры старта путей проверены прямым чтением `Sbz1/Worlds/Celenheim.XW` (не копировать в документ).
- Механика: [ai.md](../../analysis/gameplay/ai.md) (ядро, команды `GC:0x100A2C40`, восприятие, оружие `MELEE_SWORD` max+88/min+48, события, `DROPITEM`), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (Survive `GC:0x1007FA80`, Patrol `GC:0x1007E970`, Normal `GC:0x1009DE30`, импульсы `0x111` P0 0/1/2/3, `AI_ONSTART_PAUSE`), [character.md](../../analysis/gameplay/character.md) (появление `0x100B` `GC:0x101462A0`, смерть), [rpg.md](../../analysis/gameplay/rpg.md) (урон, блок, `DROPITEM`+16z), [nightcrawler.md](nightcrawler.md) (общее ядро, токены, LOD, Р15).
- Оригинал (не копировать): `Sbz1/Models/Players/AssemblyMember/Assembly2.xmd`, `Sbz1/Dialogues/Dlg_Wizard.xrg`, `Sbz1/Anim/Anim_Paladin.xrg`.
- Ремейк: [AiConfiguration.cs](../../src/Reclave.Game.Server/AI/AiConfiguration.cs), [AiWeapon.cs](../../src/Reclave.Game.Server/AI/AiWeapon.cs), [AiCore.Behaviours.cs](../../src/Reclave.Game.Server/AI/AiCore.Behaviours.cs), [AiCore.Combat.cs](../../src/Reclave.Game.Server/AI/AiCore.Combat.cs); границы: [stage-5-4-ai-core.md](../../docs/plans/stage-5-4-ai-core.md), [stage-5-5-ai-combat-script.md](../../docs/plans/stage-5-5-ai-combat-script.md).
