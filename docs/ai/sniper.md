# Sniper (снайпер)

Челлендж-тир тёмной кампании: светлый стрелок (команда 0), мишень для игрока. Только NPC под ИИ; player-вариантов типа нет. Живые юниты — `Ch_Sniper1–6` в `Highvalley.XW` (миссия `d_c2`); `template_sniper` — их общий базовый шаблон, сам не размещён. Модель `players\\Huntress\\Huntress`, CHARACTER `Elven Huntress`, реплики `Dlg_Huntress`, анимации `Anim_Archer` (унаследованы от лучника — тот же паттерн, что у линеек `Ai_Huntress_L*`, не баг снайпера).

Цепочка (подтверждено чтением шаблонов): `Ch_SniperN` → `template_sniper` (`TplChallenge.xrg`) → `ai_archer` = `Ai_Archer` (`Tpl_AICharacters.xrg:274`) → `template_char` (`TplCharacters.xrg:1`) → `character`. Ветка `template_archer`/`player_archer` к снайперу не относится.

## Варианты

| Вариант | Родитель | AI_TYPE | Поведение |
|---|---|---|---|
| template_sniper | ai_archer | Character (насл.) | Engage (явно) |
| Ch_Sniper1–6 | template_sniper | Character (насл.) | Engage (насл.) |

Личности нет нигде в цепочке → Normal (умолчание по ai.md). Подтверждено отсутствием ключей.

| Вариант | HP / команда | Оружие | skill / aimbonus |
|---|---|---|---|
| template_sniper | 60 / 0 | special crossbow | 40 / 20 (явно) |
| Ch_Sniper1–6 | 60 / 0 (насл.) | то же (насл.) | то же (насл.) |

Различия `Ch_Sniper1–6` — только имя и индексы событий (подтверждено `TplChallenge.xrg:90–150`): `targetname "sniperN"`, `ON_SPAWN0 "0x110;doorN;1"`, `ON_SPAWN1 "0x110;ep_sniperN;1"`, `ON_DIE0 "0x110;ep_start_sN;1"`, `ON_DIE1 "0x1014;$player;10"`.

Общее всех семерых (наследуется, подтверждено чтением родителей):

- скорости: бег 8 (`template_char`), прыжок 18, присед 21 (`Ai_Archer`); `ai_maxspeed`/`ai_idlespeed` не заданы → 8 (умолчание — скорость персонажа); `ai_evadespeed` 5;
- веса приёмов (`Ai_Archer`): charge 25, flank 25, dodge/riposte 15, wait/standfast 5, tauntchance 10;
- `ai_useflags switchweapon` (`template_char`); `HITRATIO` действует 100 (намерение 40 закомментировано);
- восприятие шаблона: `AWARENESS 2000`, `SIGHT 2000` (явно), остальное — умолчания (sightrange 1000, hearing 50/500, FOV 135);
- `AI_ONSTART_PAUSE 1` (явно); `death_effect deatheffect_challenge`, `hidewhendead 1` (явно);
- защита/урон — базовые `template_char` (голова ×2 в т.ч. снайперским): ступенчатых override'ов `Ai_Archer_L*` (×4/×3) у снайпера нет.

## Поведение: общее ядро и уникальное

Общее ядро (персонаж/активация/восприятие/Engage/сообщения) — из [nightcrawler.md](./nightcrawler.md) и [archer.md](./archer.md); ниже только числа и отличия снайпера. Самостоятельно по оригиналу проверены: цепочка шаблонов, сценарий Highvalley, импульсы 36/48.

- Активация: радиус `max(2000, 1000, 500, 1024)` = 2000; `ACTIVATIONTIME 20` (насл.). LOD/детализация и токены — общие, см. nightcrawler.md. Статических размещений нет, `WaitSpawn` неприменим; появление — динамический спавн эмиттерами.
- Пауза: `ONSTART_PAUSE` = импульс 2 при разборе ключей — стоит, поведение не вызывается, восприятие работает (ai-behaviours.md). Сценарий паузу не снимает (нет импульса 0/`RELEASE`) → всю жизнь турель.
- Восприятие: в радиусе 2000 — автозамечание (осведомлённость, `GC:0x100A2810`); бросок зрения с `SIGHT 2000` при d ≤ 2000 заведомо проходит (вывод по формуле `100·SIGHT²/d²…`, `GC:0x100A8E60`). Атака идёт приказом 23 и от восприятия не зависит.
- Отношения: команда 0 → враги все, кроме 0 и −2 (ai.md). Цель шаблона — ближайший замеченный чужой, переоценка каждые 10 тактов (`GC:0x10079FD0`); в сценарии цель жёстко `$player` (приказ 23).
- Переходы (подтверждено шаблоном + строками Highvalley.XW):
  - спавн → `0x110` на `doorN` (открыть) и `ep_sniperN` (старт пути); пауза уже стоит;
  - +1 с → импульс 36 → приказ 23 «бить `$player`, не двигаясь», бессрочно;
  - +2 с → импульс 48 → `SKILL` = 100 (вывод: 48-й код таблицы 41–54; 42-й подтверждён вызывающей стороной);
  - ранение → общие `DETECTED+HOSTILE+ATTACKING`, приказ 23 не прерывается;
  - смерть → `0x110` на `ep_start_sN` (рестарт линии) + `0x1014` игроку 10 золота.
- Движение/преследование/патруль: на практике отсутствуют (пауза). Запасной вариант шаблона — обычный Engage (`GC:0x1007A9A0`): погоня слотом 48, приёмы по весам; Hold/Patrol/Follow снайперу не назначались. Застревание — общий механизм, неприменимо.

## Бой

- Дальний: `weapon_crossbow_special` (`RpgWeapons.xrg:1814`): дальность 4096, разброс 0, перезарядка 3 с, урон 40 `pierce+blockable`, магазин 1000, `ai_type RANGED_CROSSBOW`. Урон выстрела 40 × `skill_crossbow` 1.0 = 40 (формула `DAMAGE × skill` — archer.md/rpg.md).
- Боеприпасы: болты из `template_char` (`item_bolt_normal_120`) — вывод о слиянии `rpgobject` (как в archer.md); без них стрельба невозможна (`needammo`), а сценарий требует огня — косвенное подтверждение.
- Точность копится (`GC:0x10090B80`); `aimbonus` 20 = 1.0 за такт по неподвижной цели (совпадает с умолчанием ядра; у линеек L0–L3 ниже: 0.1–0.5). `HITRATIO` 100 → нарочных промахов нет. LOS на выстрел и учёт дальности 4096 — не установлено (как у лучника).
- Ближний: оружия нет; при удержании в клинче `switchweapon` переключать не на что → уклонение/стойка (вывод из общего механизма). Щита нет → блока нет. Уклонение — общее (слот 45); Normal уклоняется. Таунт практически недостижим (пауза). Отступления нет (Normal → Engage, не Avoid).
- Анимации — общие арбалетные (`template_weapon_crossbow`: stance 168, attack 182–189, reload 190–192, equip 231). Окон, специфичных для снайпера, нет.

## Сценарий и места (Highvalley)

Единственное подтверждённое место — тир в `Sbz1/Worlds/Highvalley.XW` (миссия `d_c2`, игрок — bombardier; `Campaign.xrg`). Доказательство сильное: строки бинаря мира (~31001–31099).

- 6 линий; на линии N: `ch_sniperN` (спавн), `ep_sniperN` (путь/эмиттер), `ep_start_sN` (стартер с таймлайном), `doorN`, `em_sniperN` (путь с импульсами 36/48). `MESSAGEPIPE` типа Random раздаёт старт по `ep_start_s1–6`.
- Таймлайн `ep_start_sN`: 0 с — `0x5000` на pipe2; 0.05 с — `0x110` на `em_sniperN`; 1.5 с — `0x110` на `doorN`; 3 с — стоп pipe2. Значения `0x5000`/`0x1` — не установлено (управление путями, вне объёма).
- Огненные позиции (`ep_sniperN ORIGIN`, подтверждено): 1: −256,504,368; 2: −180,660,404; 3: −36,818,546; 4: 109,898,370; 5: 167,662,360; 6: 276,351,296.
- Особенности линий (наблюдение): `em_sniper1` — `TRIGGER_EXT Once` → `start_pipe1`; `ep_start_s2` записан как `PREFAB_BALLISTA_LOCKED` (смысл не установлен).
- В `Campaign.xrg` волн `SURVIVAL_ENEMIES` со снайпером нет (проверено скриптом: 0 упоминаний `template_sniper`/`Ch_Sniper`); в census 148 миров размещений нет, `worlds/sniper.json` пуст (`[]`).
- Ложные двойники (только похожие имена, не тип): `start_sniper` ×2 (`Divided_City.XW`, Hold-турели), `wolfsniper_01` (Survive+Berserker), `orch_sniper01` (Hold+Normal) в `Outland_Wastes.XW` — другие ключи/поведения, без цепочки `template_sniper`.

## Урон и смерть

- Входящий — базовый `template_char` (см. варианты выше). Формула общая (rpg.md), не перепроверялась.
- Смерть (`GC:0x1014FC80`, общее): `DEATH_EFFECT deatheffect_challenge`, тело скрыто (`HIDEWHENDEAD` → не рисуется, noclip без гравитации), удаление через 400 тиков, `0x12B`, реплика 27. `DROPITEM` нет → лута нет. `DESTROYTIMER`/`LIFETIMER`/`IMMORTAL` нет.
- Призыва/исчезновения/фаз босса нет.

## Ремейк (только статика, runtime не запускался)

- Своего кода снайпера нет (поиск по `AI/` — только несвязанная строка `sniperammo` в `AiWeapon.cs:146`, класс боеприпасов лука). Паритет не объявляется.
- Общий код покрывает ключи снайпера статически: `Engage` (`AiConfiguration.cs`), `ONSTART_PAUSE` → `PauseScript` (`AiCore.Events.cs:49`), импульсы 36 (`AggressiveScript`) и 41–54 вкл. 48→`AI_SKILL` (`AiCore.Impulses.cs:20,87`), `Awareness`/`SightRange`, `HideWhenDead` (`CharacterObject.cs`). Порядок 41–54 совпадает с оригиналом (42 = `AI_AWARENESS`), подтверждено чтением обоих источников.
- Ошибок оригинала, специфичных для снайпера, не обнаружено; странности (`SIGHT 2000`, закомментированный `hitratio`) — сохранённый дизайн (Р15), см. archer.md. Общие темы (DETECTED-бит, Explore-токены, баг «тип как индекс») не перепроверялись.

## Предложенные проверки (не запускались)

1. Старт линии: триггер `ep_start_sN` → через 1.5 с дверь N открыта, снайпер заспавнен и стоит (пауза).
2. Огонь: через ~1 с после старта снайпер бьёт только игрока, не сходя с места (приказ 23).
3. Урон: выстрел по игроку без брони ≈ 40, темп ≈ 1 выстрел/3 с.
4. Смерть снайпера: линия рестартует (`ep_start_sN`), игрок получает 10 золота, трупа нет.
5. Ранение без смерти: снайпер продолжает бить игрока, не двигается и не меняет цель.
6. Случайность: повторные старты выбирают разные линии (MESSAGEPIPE Random).

## Ссылки

- Шаблоны: `TplChallenge.xrg` → `template_sniper` (:62–88), `Ch_Sniper1–6` (:90–150); `Tpl_AICharacters.xrg` → `Ai_Archer` (:274–305); `TplCharacters.xrg` → `template_char` (:1–73). Копии: [registry](../../analysis/work/muse-units/registry/).
- Оружие: `RpgWeapons.xrg` → `template_weapon_crossbow` (:206–245), `weapon_crossbow_special` (:1814–1833).
- Сценарий: `Sbz1/Worlds/Highvalley.XW` (строки ~31001–31099: `ch/ep/em_sniperN`, `ep_start_sN`, `doorN`, `MESSAGEPIPE`); миссия `d_c2` в `Campaign.xrg` (волн со снайпером нет — проверено скриптом).
- Census: [census](../../analysis/work/ai/census-managed-current.json) (0 размещений; 4 ложных тёзки); [sniper.json](../../analysis/work/muse-units/worlds/sniper.json) (`[]`).
- Механика: [ai.md](../../analysis/gameplay/ai.md) (ядро, восприятие, оружие, события), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (Engage, пауза, импульсы 36/41–54), [character.md](../../analysis/gameplay/character.md) (смерть), [nightcrawler.md](./nightcrawler.md) (общее ядро), [archer.md](./archer.md) (линейка лучника, слияние боепитания).
- Функции: `GC:0x1007A9A0` Engage, `GC:0x10079FD0`/`GC:0x1007A130` выбор цели, `GC:0x100AD750` импульсы, `GC:0x100A2810` осведомлённость, `GC:0x100A8E60` зрение, `GC:0x10090B80` точность, `GC:0x101462A0` появление, `GC:0x1014FC80` смерть.
- Ремейк: [AiConfiguration.cs](../../src/Reclave.Game.Server/AI/AiConfiguration.cs), [AiCore.Impulses.cs](../../src/Reclave.Game.Server/AI/AiCore.Impulses.cs), [AiCore.Events.cs](../../src/Reclave.Game.Server/AI/AiCore.Events.cs), [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs).

Легенда: «подтверждено» — прочитано в данных/функции/бинаре; «вывод» — следствие без прямого теста; «не установлено» — проверить не удалось.

Полные имена назначенных вариантов этого разбора: `template_sniper`, `Ch_Sniper1`, `Ch_Sniper2`, `Ch_Sniper3`, `Ch_Sniper4`, `Ch_Sniper5`, `Ch_Sniper6`.
