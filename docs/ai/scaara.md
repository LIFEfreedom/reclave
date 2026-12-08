# Scaara (скаара, FrogMan)

Лягушкоподобный воин-«головорез» с трезубцем, команда 1 (тёмная сторона). Единственный назначенный шаблон — `Ai_Scaara_L0`; ступеней L1+, сюжетных, Challenge- и player-вариантов нет (подтверждено поиском по `Tpl_AICharacters.xrg`, `TplChallenge.xrg`, `TplVatar.xrg`, `RpgVatar.xrg` — других упоминаний Scaara/FrogMan нет). Только NPC; базовые `template_char`/`character` — не юниты.

Реальная модель — `players\FrogMan\FrogMan` (`Sbz1/Models/Players/FrogMan/FrogMan.xmd`, файл существует). CHARACTER `Scaara Warrior` (значение ключа `*character`; отдельного CHARACTER-блока в локальных registry-копиях нет — только эта ссылка). Анимации `Anim_FrogMan` (`Sbz1/Anim/Anim_Frogman.xrg`), реплики `Dlg_Scaara` (`Sbz1/Dialogues/Dlg_Scaara.xrg`). Все 9 размещений — миссия `Sanctuary` (светлая кампания `l_m9`, игрок командой 0) → скаара враждебна игроку. В `Campaign.xrg` упоминаний Scaara нет (подтверждено) → в волнах Survival её нет; других статических OBJECTATTRIBS-размещений перепись не обнаружила. Динамические сценарии вне проверенной выборки этим не исключены.

## Варианты

| Шаблон | Родитель | AI_TYPE | AI_BEHAVIOUR | AI_PERSONALITY | team | HP | Оружие |
|---|---|---|---|---|---|---|---|
| `Ai_Scaara_L0` | `template_char` | Character (наслед.) | Survive (default, ключа нет — подтверждено census) | Normal (default; у 4 инстансов Berserker оверрайдом) | 1, явно | 200/200, явно | `weapon_axe_trident`, явно |

Источник: `Tpl_AICharacters.xrg` (`*Ai_Scaara_L0`, строки ~5239–5286 локальной копии); слияние подтверждено `census-managed-current.json` → `Templates` (`CoreType Character`, `Behaviour Survive`, 13 ключей) и 9 записями `SURVIVE/CHARACTER` мира `Sanctuary.XW`.

Явные числа шаблона: `speed_jump 18` (родитель 15); `ai_charge 20`, `ai_dodge/riposte/wait/standfast 0`, `ai_flank 25`, `ai_tauntchance 0`, `ai_skill 50`; навыки dagger/sword/axe/hammer/crossbow/bow 1.0 (`skill_unarmed` отсутствует — fallback не установлен); `damage_effect attach_blood_frogman` (родитель `attach_blood_small03`). Всё остальное ИИ — наследованное/default: `ai_useflags switchweapon` и `AI_ACTIVATIONTIME 20` от `template_char`; скорости ИИ default (скорость персонажа или 8 → 8); зрение/слух/рассудок и дальности — умолчания движка (набор из готового разбора [nightcrawler.md](nightcrawler.md): 50/50/50, 1000/500, awareness 48, FOV 135 — самостоятельно не перепроверялось). Физика наследованная: 13/28, swim 41, crouch 16, stepsize 23.5.

Защита — явная и необычная (подтверждено данными): `damage_factor_*` повторяют родителя (голова ×2 стихий, ×4 снайпер; ноги ×0.25; руки ×0.5), а `protection_factor_*` 0.5/0.4/0.2/0.6 стоят на ВСЕХ бронях включая skin — врождённые 60% против Slash/Crush/Hack/Stab/Unarmed, 50% против стихий/взрыва/Special, 40% яд, 20% магия/призыв. Итог входящего: `F = DF·(1−min PF)` (общий код `GC:0x1014CF30`, см. [rpg.md](../../analysis/gameplay/rpg.md)).

## Общее поведение и числа юнита (движок — по готовым разборам)

- **Появление.** Все 9 инстансов `FLAGS WaitSpawn`; живут только после `0x100B` (`GC:0x101462A0`). Пути thug1/thug2 шлют P0=1, пути scahra/fstdsca/swimfrog — P0=0: оба будят, различие не установлено (открытый вопрос из [nightcrawler.md](nightcrawler.md); здесь просто зафиксировано оба варианта в данных). До спавна урона нет (общее).
- **Активация/LOD/токены.** Общие: радиус `max(awareness, sight, hearing, 1024)` = 1024; урон и импульс 0 будят (→2); токены погони 3 и ближнего боя 3 на мир (`Sv.xrg`: `ai_numpursuits 3`, `ai_nummelee 2`+1). Своих ключей нет.
- **Восприятие/отношение/цель.** Общие (база знаний, SPOTTED с задержкой `AI_REACTION`, память; команда 1 → враги все, кроме 1 и −2, `GC:0x100A2C40`; цель — ближайший замеченный чужой, переоценка каждые 10 тактов). Ранг default 255.
- **Survive** (`GC:0x1007FA80`) — у всех 9: блуждание Wander, скорость `min(AI_IDLESPEED, speed)`; thug1/thug2 идут 3/4 (оверрайд), остальные — default 8. Бой — через личность (`CreateCombat`, слот 8).
- **Личности.** Berserker (thug1_ch, thug5_ch ×2, fstdsca_ch, `GC:0x1009E0F0`): всегда Engage, без уклонений/блока. Normal (остальные 5, default): Engage через Normal; блока фактически нет — явного щита у скаары нет (слияние вложенного `rpgobject` с `template_char`, где есть `item_staff_shield`/стрелы/болты, не проверено — см. ту же оговорку в [dragon.md](dragon.md)).
- **Приёмы.** Веса 20/25/0/0/0: случайно только CHARGE и FLANK; WAIT/DODGE/RIPOSTE/STANDFAST — лишь вынужденные. Переоценка при SKILL 50 — каждые ~12 тактов (формула из готового разбора). Таунтов нет (`ai_tauntchance 0`, реплики 63–66 в `Dlg_Scaara` вообще пустые — подтверждено чтением файла).
- **Следование/патруль.** Поведения Patrol нет; движение по путям — сценарным follow (режим 0 «морковка», импульс 1; режим 2, импульс 8 — у swimfrog), возврат к поведению — импульсом 0. Застревание — общее, своих антистаков нет.

## Бой, урон, смерть

- **Трезубец** (`RpgWeapons.xrg` → `weapon_axe_trident`, класс `template_weapon_axe` → `template_weapon_melee`): `damage 80, pierce+blockable`, `impactforce 6`, `animtimescale 1.0` (поверх 0.88 топора). Наследовано: `skill axe`, `ai_type MELEE_AXE`, 7 базовых ударов (`melee_attack0–6 animlist:96–111`), `range 256`, комбо-множители 1.0/1.5/2.0 (код приводит к целому: 1/1/2), стан 0.5, звуки `mel_swing04`/`IMP_FSH`/`IMP_GRND02`.
- **Мёртвые ключи (подтверждено точечно):** `*maxnumbasic 1`/`*maxnumcombox 1` трезубца строк в DLL не имеют (`GameClasses.dll.strings.tsv`: совпадений 0; `MELEE_NUMBASIC` есть) → не читаются, действует `melee_numbasic 7`. Кандидат под Р15 (ошибка данных, не дизайн).
- **Урон:** 80 × комбо × 1.0 = 80 первыми ударами (`GC:0x100D3390`); третий удар комбо снимает Blockable и создаёт `SPAWN_SPECIAL` (общий код, [rpg.md](../../analysis/gameplay/rpg.md)). Заметание — 11 лучей, окно по событиям анимации (общее; окна FrogMan-кадров не разобраны — несущественно для ИИ: бросок идёт по тикам).
- **Досягаемость ИИ** (`MELEE_AXE`, `GC:0x10093140`, из [ai.md](../../analysis/gameplay/ai.md)): max = полширины цели + 88, min = + 48; в зоне — бросок с `SKILL²/10⁴` = 0.25 при SKILL 50.
- **Входящий урон/смерть** — общие (`DEATHANIMS` наследованы, реплики боли 25–26, смерти 27–30, труп 400 тиков, `0x12B`); `ON_DIE`/`ON_INJURED` у инстансов нет. Призыва/самолечения/фаз нет — не босс.
- **Анимации** (`Anim_Frogman.xrg`, подтверждено чтением): только `Axe_*` (стойка/ходьба/бег/блоки/атаки 12–16 + Drink 167); `Equip_*` пустые, `Stun_*` закомментированы, `DeflectFront block:2`.

## Места в уровнях и сценарии (Sanctuary.XW)

Присутствие — сильная степень (цепочки `ai_scaara_l0 → template_char → character`). Связки по именам — средняя; стартеры одноразовых путей в выборку не попали (не установлено, кроме swimfrog-цепочки).

| # | TARGETNAME | ORIGIN | Оверрайды |
|---|---|---|---|
| 585 | thug1_ch | −1296,576,−1968 | Berserker, idlespeed 3, ONENEMYSPOTTED_RELEASE 1, EVENT_ON_ENEMY_SPOTTED `0x30;thug1_ep;0;` |
| 592 | wtrsca_ch | −1228,−456,−1845 | ONSPAWN_PUSH 25 |
| 600 | thug2_ch | −136,−220,−1636 | idlespeed 4, ONENEMYSPOTTED_RELEASE 1 |
| 601 | thug3_ch | −1233,444,−1865 | ONSPAWN_PUSH 25 |
| 604 | thug5_ch | −1052,−336,−2356 | Berserker |
| 608 | thug5_ch | −821,−178,−2392 | Berserker, ONSPAWN_PUSH 28 (имя делит с 604 — сообщения бьют обоих) |
| 645 | scahra_ch | 172,−168,−1631 | ONENEMYSPOTTED_RELEASE 1 (опечатка `scahra` консистентна с путём) |
| 649 | fstdsca_ch | −1140,−512,−2370 | Berserker, ONENEMYSPOTTED_RELEASE 1 |
| 712 | swimfrog | −240,296,−1824 | нет (Normal, кинематографичный пловец) |

- **thug1_ep** (586, `GamePhysics+Loop`): t=0 follow-режим 0 (импульс 1) + спавн. Засада с обрывом: заметив врага, thug1 шлёт себе импульс 0 (релиз+активация) и уничтожает свой путь (`0x30`) → Survive→Berserker-Engage. Точный эффект уничтожения объекта пути на активный follow-блок — не установлен (вывод: обрыв преследования).
- **thug2_ep** (599): t=0 спавн + t=0.01 follow 1; **thug2_tri** ×2 (602/603, Player-триггеры, имя общее): спавнят thug3_ch и обоих thug5_ch. **wtrsca_p** (591, путь-частицы): t=0.2 спавн wtrsca_ch. **scahra_ep** (644): t=0 спавн P0=0 + t=0.01 follow 1.
- **fstdsca_ep** (648): t=0 спавн P0=0, t=0.01 follow 1, t=0.6 релиз (0) + `11;$player` (сделать ближайшего игрока врагом — форсированная враждебность, [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md)).
- **swimfrog-киноролик** (полная цепочка, сильная степень): `camera_4` (689) в t=3.5 стартует `frog_cam`, в t=14 — `swimfrog_ep` (713) + `swimfrogbub` (частицы 846), `JUMP 14,camera_5`. Путь: t=0 спавн P0=0, t=0.1 follow-режим 2 (импульс 8: стоп, пуск объекта, прыжок, без гравитации) + замещающая анимация `SwimTest:0` (импульс 5; `Sbz1/Anim/SwimTest.xsa` существует — подтверждено), звуки `ft_uwater01a` + `fm_special03a`, t=4 уничтожение `0x30`. Итого: 4-секундный проплыв и удаление.
- `ONSPAWN_PUSH 25/28` — толчок вперёд на спавне (импульс 14, [ai.md](../../analysis/gameplay/ai.md)); у wtrsca/thug3/thug5(608).

## Отличия ремейка, ошибки оригинала, Р15

Статический вывод (рантайм не запускался; наличие функции ≠ parity).

- **Ремейк структурно готов, своего кода скаары нет.** Поиск `(?i)scaara` по `AI/` и `Characters/` — 0; поведение задаётся данными (Survive/Berserker/Normal, MELEE_AXE — общие). Проверка на скааре не проводилась.
- **Мёртвые `maxnumbasic/maxnumcombox`** (выше): в ремейке обработчиков тоже нет (поиск `maxnumbasic|melee_numbasic|NumBasic` по `src/Reclave.Game` — 0) — совпадает случайно, не паритет.
- **Общие Р15** (выбор оружия, DETECTED, Explore-токены, HITRADIUS и т.п.) — см. [nightcrawler.md](nightcrawler.md) и [dragon.md](dragon.md); здесь не перепроверялись. Для однопушечной скаары эффект нулевой, кроме общей памяти DETECTED.
- **Квирки данных (не чинить молча):** двойной `*dialogue Dlg_Scaara` в шаблоне; два `thug5_ch`; два `thug2_tri`; `scahra`/`fstdsca` (имена согласованы с путями — работает); закомментированные `//*ai_hitratio 20`, `//*Stun_*`; смешанные P0 0/1 у `0x100B`.

## Предложенные проверки (не запускались)

1. **Засада thug1.** Игрок входит в зону пути thug1_ep → спавн, follow по Loop-пути → при SPOTTED путь уничтожен, импульс 0 себе → Berserker-Engage трезубцем.
2. **Парные триггеры.** Вход в `thug2_tri` → спавн thug3_ch (толчок 25) и обоих thug5_ch (один с толчком 28) → оба Berserker идут в бой.
3. **Форсированная вражда.** Старт `fstdsca_ep` → в t=0.6 релиз follow + `11;$player` → атака ближайшего игрока без ожидания SPOTTED.
4. **Проплыв.** `camera_4` t=14 → спавн swimfrog, follow-режим 2 + `SwimTest:0`, звуки воды → в t=4 удаление `0x30`, без боя.
5. **Трезубец.** Удар по игроку в зоне +88 → урон 80 × таблицы жертвы (pierce+blockable, щит блокирует); третий удар комбо — без Blockable со спецэффектом.
6. **Живучесть.** Входящий Slash 100 по корпусу → 100×(1−0.6)=40 до DF; Sniper в голову → ×4/×(1−0.5).
7. **WaitSpawn.** Урон по площади до `0x100B` → урона нет (общее правило).

## Ссылки

- Шаблон: `Tpl_AICharacters.xrg` → `Ai_Scaara_L0` (строки ~5239–5286 локальной копии), родитель `TplCharacters.xrg` → `template_char` (строки 1–74); оружие `RpgWeapons.xrg` → `weapon_axe_trident` (~1071–1091), `template_weapon_axe`, `template_weapon_melee`; игрок-команда 0: `template_paladin/archer/druid/wizard/engineer/boarrider`; миссия `Campaign.xrg` → `l_m9 Sanctuary` (~669–683), Scaara в `Campaign.xrg` отсутствует. Локальные копии: [registry](../../analysis/work/muse-units/registry/).
- Расстановки: [scaara.json](../../analysis/work/muse-units/worlds/scaara.json) (Sanctuary.XW, объекты 585–846); слияние ключей: [census-managed-current.json](../../analysis/work/ai/census-managed-current.json) → `Templates` (`Ai_Scaara_L0`) и `Worlds` (`Sanctuary.XW`, 9 записей).
- Механика (готовые разборы, здесь не перепроверялись): [ai.md](../../analysis/gameplay/ai.md) (ядро, восприятие, MELEE-рейтинг `GC:0x10093140`, `AI_ONSPAWN_PUSH`), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (Survive `GC:0x1007FA80`, Berserker `GC:0x1009E0F0`, follow-режимы, импульсы 0/1/5/8/11), [character.md](../../analysis/gameplay/character.md) (появление `0x100B` `GC:0x101462A0`), [rpg.md](../../analysis/gameplay/rpg.md) (урон `GC:0x100D3390`, комбо, `MELEE_NUMBASIC`), [objects.md](../../analysis/gameplay/objects.md) (`0x30/0x110/0x111`). Точечно проверено здесь: отсутствие `maxnumbasic` в [strings.tsv](../../analysis/work/ida/GameClasses.dll.strings.tsv).
- Оригинал (установленная игра, не копировать): `Sbz1/Models/Players/FrogMan/FrogMan.xmd`, `Sbz1/Dialogues/Dlg_Scaara.xrg`, `Sbz1/Anim/Anim_Frogman.xrg`, `Sbz1/Anim/SwimTest.xsa`.
- Ремейк: `src/Reclave.Game.Server/AI/` (поиск scaara — 0), `src/Reclave.Game/Characters/`; границы: [stage-5-4-ai-core.md](../../docs/plans/stage-5-4-ai-core.md), [stage-5-5-ai-combat-script.md](../../docs/plans/stage-5-5-ai-combat-script.md).

Легенда: «подтверждено» — оригинальные данные/функция/файл; «вывод» — следствие без прямого теста; «не установлено» — проверить не удалось. Общие механизмы взяты из указанных разборов и явно помечены; самостоятельная проверка — матрица шаблона, census-записи, размещения Sanctuary, трезубец, диалоги/анимации, отсутствие в Campaign/Survival/ремейке.
