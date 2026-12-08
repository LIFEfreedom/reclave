# Bombardier (орк-бомбардир)

Орк команды 1, штатный стрелок-рукопашник. Все живые варианты — только NPC
под ИИ; `player_bombardier*` — управление игроком (NPC_AI нет, автономного
ИИ не назначать). Challenge-вариант есть, в покрытых мирах не расставлен.
`template_bombardier` и `template_char` — базовые шаблоны, не юниты.

Модели — `Models\Players\Orc`: `bombardier.xmd` (L0), `bombardierA1/2/3`
(L1–L3), `OrcGhost.xmd` (призрак), `bombardierFade.xmd`. Свои списки:
`Anim/Anim_Bombardier.xrg`, `Dialogues/Dlg_Bombardier.xrg` (боль 25–26,
смерть 27–30, атака 40–41, ИИ 60–66, строчные 100+ с TEXT).

Ядро ИИ — общее Character (своих функций нет: в экспортах IDA имён
bombardier/ai_bombardier нет — проверено поиском). Общее поведение —
из [nightcrawler.md](nightcrawler.md) и `analysis/gameplay/`; ниже только
числа и сценарии юнита.

## Варианты

### Родители и ИИ

| Вариант | Родитель | AI_TYPE | Поведение |
|---|---|---|---|
| Ai_Bombardier | template_bombardier | Character (насл.) | Survive (умолч.) |
| L0–L3 | ai_bombardier (натив.) | Character (насл.) | Survive (умолч.) |
| Act | ai_bombardier (натив.) | Character (насл.) | Survive (умолч.) |
| Ghost | ai_bombardier (натив.) | Character (насл.) | Survive (умолч.) |
| Torch | ai_bombardier (натив.) | Character (насл.) | Survive (умолч.) |
| Ch_L3 | ai_bombardier (натив.) | Character (насл.) | Survive (умолч.) |

Слияние подтверждено `census-managed-current.json` → `Templates`
(CoreType Character, Behaviour Survive у всех 8). Личности в шаблонах
нет (умолч. Normal); Berserker/Normal — только ключи уровней.
Важно: L-линейка НЕ наследует `Ai_Bombardier` (цепочка
`ai_bombardier→template_bombardier→template_char`), поэтому прыжок 18
и присед 18 базы ей не достаются (у неё 15/16).

### Прочность и оружие

| Вариант | HP | ITEM0 | Урон × навык |
|---|---|---|---|
| Base | 80 | — | — |
| L0 | 80 | short sword, 20 | 10 (×0.5) |
| L1 | 130 | morningstar, 60 | 30 (×0.5) |
| L2 | 180 | falchion, 90 | 81 (×0.9) |
| L3 | 360 | chaos, 160 | 128 (×0.8) |
| Act | 80 | item_none | — |
| Ghost | 180 | war hammer, 50 | 35 (×0.7) |
| Torch | 80 | torch | не уст. |
| Ch_L3 | 140 | heavymorningstar, 220 | 220 (×1.0) |

Кинжалы: L0/L1 short (10), L2/L3 long (20), навык по умолч. 1.0. Щиты:
L3 chaos, Ghost round, Ch_L3 round (статы — в `RpgItems.xrg`, копий нет).
Урон = `DAMAGE × skill` (общее правило, [nightcrawler.md](nightcrawler.md)).

### Детали вариантов

- **Ai_Bombardier.** База-родственник, не родитель L-линейки. HP 80,
  прыжок 18, `evade 5`, веса L0, без оружия. Живёт один раз — трупом
  `hngorc_ch` (`Iellon_Dungeon` 568). `ai_skill`/`maxspeed` нет →
  умолч. 50/8 (вывод).
- **L0 (Apprentice).** HP 80, `skill 10`, `aimbonus 1`, `maxspeed 7.0`,
  веса 25/5/15/2/25/25/15. 35 расстановок.
- **L1 (Bombardier).** HP 130, `skill 40`, `aim 3`, `7.4`, веса
  …/20/20/15. 41 расстановка.
- **L2 (Deathcrafter).** HP 180, `skill 60`, `aim 6`, `7.5`, веса
  25/10/10/2/15/15/20. Самый массовый: 54 расстановки.
- **L3 (Destructor).** HP 360, `skill 80`, `aim 10`, `7.6`, веса
  30/10/10/0/10/10/25, щит chaos. 25 расстановок.
- **Act.** Безоружный актёр ролика (`Csd02` DeadOrc, анима
  `Cutscenes\CSD_2_bombardier`). Веса/skill — умолч. слияния.
- **Ghost.** Статы L2 (HP 180, `skill 60`, `7.4`), модель OrcGhost,
  молот+щит+топор. Как шаблон не расставлен (поиск по `worlds/*.json`
  — 0); призрак сделан оверрайдом MODEL (`Wilderness_II` 268).
- **Torch.** HP 80, `skill 1`, `7.0`, все навыки 1.0. Не расставлен;
  роль факельщика — оверрайдом ITEM0 (`Ark_Amar` 1180).
- **Ch_L3.** HP 140, тяж. моргенштерн + тяж. арбалет + щит,
  `skill 50`, `aim 10`, `7.6`, `ai_useranged 160` — единственный
  бомбардир с порогом смены оружия. Не расставлен в покрытых мирах.
- **player_bombardier(+A1–A3).** Управление игроком: тяж. моргенштерн
  + тяж. арбалет + `weapon_bomb_normal` (10 шт) + щит thorn.

## Поведение: общее ядро и числа юнита

- **Появление.** `WaitSpawn` у 136 из 157; без него — 21 (патрули,
  `fuse_bomb_ch`, трупы). Пробуждение — `0x100B`, P0 0 и 1 оба будят
  (подтверждено: `gunner_1` будят единицей). `AI_ACTIVATIONTIME 20`.
- **Восприятие.** Умолч. 50/50/50, дальности 1000/500, awareness 48
  (общее). Оверрайды: зрение 90 (`Reinforcement1`) — 1400 (сentry
  `3k_ev3_e2`), слух 48–900, awareness 32 ×1. Формулы — общие.
- **Отношение.** Команда 1: враги — все, кроме 1 и −2. Исключения:
  `Ur-Annon` ×7 — TEAM 0 (свои игроку); `barr_ch` — TEAM −2 (труп).
- **Поведения (157 шт.):** умолч. (Survive) 91, Hold 31, Patrol 18,
  Survive явно 8, Engage 6, Explore 3. Личности: Berserker 54,
  Normal явно 6, остальные Normal по умолч. Berserker — всегда в лоб,
  без уклонений/блока; Avoid ни у кого (Sneaker нет).
- **Приёмы.** Веса CHARGE/FLANK высокие у всех; WAIT/DODGE/RIPOSTE/
  STANDFAST — вынужденные. Таунт ненулевой (25→10): случайные насмешки
  в WAIT есть (реплики 64/65) — отличие от ползуна.
- **Блок.** Щиты есть у L3/Ghost/Ch и в оверрайдах (round/buckler/
  brute) + `switchweapon` везде → Normal блокируют; Berserker — нет.
- **Дальний бой.** В шаблонах L-линейки арбалета нет; ~25 инстансов
  получают его оверрайдом (light 35, dwarven 40, repeating 55,
  heavy 65; дальности 1024/1024/512/2048). Болты обычно приложены
  (`item_bolt_normal_20/40/60`); 4 арбалетчика без болтов — не
  установлено, бьёт ли (слияние `template_char` даёт 120 болтов —
  вывод, строго не проверено). Учитывают ли болты навык — вопрос
  открыт в `rpg.md`. Выбор оружия — общий баг (тип-как-индекс):
  смешанная выкладка держит почти всегда первое выданное.
- **Бомбы.** У ИИ — один случай (`Outland` 384: `weapon_bomb_elm5gob`,
  150 шт + меч). Механика `ThresholdSummon` (бросок 512, анимации
  226/230/243) — общая; кидает ли ИИ — не установлено.
- **Застревание/смерть.** Общие; труп 400 тиков, `KeepBody` ×6.
  `ON_DIE`: счётчики (`en_counter`, `ep_stop_tower2`), ворота
  (`end_gate`), триггеры (`cpc_b_odm`, `JB_outtrig`, `arrow_tr`).

## Места и сценарии

Присутствие — по `TemplateChain` (сильно); связки — по именам (средне).

- **ancestors (9).** Две `orc3` (смерть → путь `orc3_2Rise` → присед
  `orc3_2`; спот → смена поведения кодом 64 — код не расшифрован),
  `orc3_2` (L3), `Bomba1` (арбалет без болтов), труп `Dead`.
- **Ark_Amar (14, все L2).** Пауза+релиз (`ONENEMYSPOTTED_RELEASE`),
  факельщик `bmbcs1_ch`, патруль `patbom1_ch` (триггер 890), пара
  `cpc_b*` со счётчиком смертей.
- **Ark_Moor_D (5).** `CamperOrc` (Hold, `skill 100`, повтор. арбалет):
  путь `BlowThaCampCtr` будит и через 3 с даёт урон 500 себе —
  scripted-подрыв. Трое одноимённых `DoorBackholder` (трупы у двери,
  урон 500 по сценарию) + живой безоружный.
- **Ark_Moor_L (5, L3).** `sleeping_orc` (двойная пауза), `doorg`
  (спот → релиз себе), `BenchKicker`, `CrazyBomber`.
- **Celadia (13).** Спящие (`AI_IMPULSE0 2`), пара `Flens_ch1/2`
  (спавн→follow→релиз за 0.6 с), `orcpat_ch` без WaitSpawn;
  `barr_ch` — мёртвый декор команды −2.
- **Csd02 (1).** `DeadOrc` (Act): полнотелая анима ролика `0x1017`.
- **Deserted_Temple (9).** `Reinforcement1` (зрение 90!) делит имя с
  всадником: отряд из 4 будят/ведут/сносят путями. Тройка
  `OrreVakten` (взаимные друзья + звуки тревоги).
- **Divided_City (13).** `start_sniper` (Hold, `maxdistance 0`,
  арбалет+болты), `orc_lure_ch` (спот → релиз гоблина), пара
  `Rush_orcs01` на одном имени, `sleeping_orc`.
- **Iellon_Dungeon (4).** L0 `ATO_ch1–3` (модели A1/A2 при статах L0)
  и труп `hngorc_ch` (базовый шаблон; будится триггером 606).
- **Iellon_Outpost_D (3).** `orc1/orc2` (HP 5!): путь ставит убийство
  `deadman1` (импульсы 33+7); их смерть останавливает `tower2`.
- **Iellon_Outpost_L (16).** `StairPal01/02` (Engage+Berserker, ранг 40,
  друзья-лучники; пути: спавн→follow 4 с→бой), тройка `IngateAT`
  (счётчик `en_counter`), `towerboss` (`skill 1`, смерть будит триггер).
- **Kam-Zara (33).** `3KojeOrc` (Hold, `skill 90`, `hitratio 8`, спот →
  крик `3KojeSkrik`), часовой `3k_ev3_e2` (зрение 1400/слух 900),
  `last_e1/e2` + `StartUpOrc` с мёртвым `AI_TARGET $player` (цель не
  задаёт — подтверждено общим разбором), патрули замка, цепочки
  релизов `efterk1_*`.
- **Mansion_of_Dreams_II (+копия).** `bombman` (L3 Berserker, пауза):
  путь ведёт (follow), смотрит на игрока (30), говорит 105/106,
  отпускает; триггер по прибытии + `playtri`. Чистый актёр.
- **Outland (21).** Единственная бомба (`b_e2`), связки
  арбалет+меч ×4, снайпер `orch_sniper01` (Normal, арбалет без болтов),
  `FighterOrc` (Hold, HP 60 оверрайдом, иммун на старте).
- **Ur-Annon (7, TEAM 0).** Союзники: `svikare_*` (смерть → ворота),
  `gunner_1/2` (друзья, Hold, смерть → снос `arrow_tr`), `fegis`
  (HP 500), пара `backup_b*`.
- **Wilderness (1).** `Bombamannen` (OrcGhost, Hold, `maxdist 4`):
  спавн → присед (22), путь: follow, реплики 102/103, удар (33).
- **Sanctuary (1).** Спящий `slp_bom_ch` (пауза).

## Ремейк, ошибки оригинала, Р15

Статический вывод (рантайм не запускался).

- **Кода юнита нет.** Поиск `Bombardier` по `src/` — 0; поведение
  задаётся данными через общий `AiCore.*`. Проверка не проводилась.
- **Выбор оружия (баг, чинится Р15).** Бомбардир — главный носитель
  смешанных выкладок (~25): оригинал держит первое выданное, ремейк
  возьмёт дальнее — поведение заметно изменится. Детали — в `ai.md`.
- **`AI_TARGET $player` (квирк данных).** ×3 у юнита; цель не задаёт
  (общий разбор). Сохранять как есть; не «чинить» выдачей цели.
- **Безоружные (`Ark_Moor_D`).** Дерутся `weapon_unarmed` → действует
  баг `HITRADUIS` (бокс всегда 8). Ремейк читает `HITRADIUS`.
- **Арбалеты без болтов ×4, бомба ×1.** Эффект в оригинале —
  не установлен (нужна проверка выдачи/расхода).
- **Одноимённые инстансы** (`orc3`, `DoorBackholder`, `Rush_orcs01`,
  `Reinforcement1`+всадник): сообщения бьют всех носителей — общее
  правило доставки, сохранять.

## Предложенные проверки (не запускались)

1. **CamperOrc.** У триггера пути. Ожидание: спавн, через 3 с урон 500
   себе, смерть; Hold+`maxdistance 0` до того.
2. **3KojeOrc.** Показаться на 600. Ожидание: Hold, выстрел из повт.
   арбалета (`hitratio 8`), старт `3KojeSkrik`.
3. **bombman.** Войти в триггер 610. Ожидание: follow→взгляд→реплики
   105/106→релиз; дальше Survive+Berserker.
4. **Смешанная выкладка.** `bang_e3` (арбалет+меч, Hold). Ожидание:
   оригинал держит первое выданное, ремейк — по новым правилам.
5. **Арбалет без болтов.** `Bomba1`. Ожидание: установить, стреляет ли
   (слияние болтов) или только рукопашная.
6. **Бомба.** `b_e2` в бою. Ожидание: установить, кидает ли ИИ бомбы.
7. **StairPal01.** Триггер `StLeftPal`. Ожидание: спавн, снос триггера,
   follow 4 с, затем Engage+Berserker с друзьями.
8. **Союзники Ur-Annon.** Бой рядом с `gunner_1`. Ожидание: TEAM 0 не
   трогает игрока; смерть сносит `arrow_tr`.

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg` → `Ai_Bombardier[_L0–L3|_Act|_Ghost|`,
  `Ai_special_Bombardier_Torch]`; `TplCharacters.xrg` →
  `template_bombardier`, `player_bombardier[+A1–A3]`, `template_char`;
  `TplChallenge.xrg` → `Ch_Bombardier_L3`. Копии:
  [registry](../../analysis/work/muse-units/registry/).
- Оружие: `RpgWeapons.xrg` → `template_weapon_bomb` (RANGED_BOMB,
  дальность 512), `weapon_bomb_normal/elm5gob`, `template_weapon_crossbow`
  и 4 арбалета, 9 ед. рукопашной; `RpgAmmo.xrg` → `item_bolt_normal_*`.
- Расстановки: [bombardier.json](../../analysis/work/muse-units/worlds/bombardier.json)
  (19 миров, 157 инстансов); слияние:
  [census](../../analysis/work/ai/census-managed-current.json) → `Templates`.
- Механика: [nightcrawler.md](nightcrawler.md) (ядро Character),
  [ai.md](../../analysis/gameplay/ai.md) (оружие, USERANGED, цели),
  [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (приказы
  28–30, импульсы 0/7/22/33/64, follow, пауза), [rpg.md](../../analysis/gameplay/rpg.md)
  (бомбы, болты, урон), [objects.md](../../analysis/gameplay/objects.md)
  (`0x100B/0x100C/0x111`, доставка по имени),
  [character.md](../../analysis/gameplay/character.md) (появление/смерть).
- Оригинал (не копировать): `Sbz1/Models/Players/Orc/` (xmd),
  `Sbz1/Anim/Anim_Bombardier.xrg`, `Sbz1/Dialogues/Dlg_Bombardier.xrg`.
- Ремейк: [AI](../../src/Reclave.Game.Server/AI/) (`AiCore.*`,
  совпадений Bombardier — 0); границы:
  [stage-5-4](../../docs/plans/stage-5-4-ai-core.md),
  [stage-5-5](../../docs/plans/stage-5-5-ai-combat-script.md).

Полные имена назначенных вариантов этого разбора: `Ai_Bombardier`, `Ai_Bombardier_L0`, `Ai_Bombardier_L1`, `Ai_Bombardier_L2`, `Ai_Bombardier_L3`, `Ai_Bombardier_Act`, `Ai_Bombardier_Ghost`, `Ai_special_Bombardier_Torch`.

## Дополнение: динамические волны Survival

Дополнительная проверка первичных данных вызывающей стороной: `Campaign.xrg` → `challenges` → `SURVIVAL_ENEMIES`. Это динамическое появление; отсутствие статической расстановки в `OBJECTATTRIBS` его не исключает.

| Испытание | Мир | Волна: шаблон × количество |
|---|---|---|
| `l_c1_2` | `forbiddenatgard` | 4: `Ai_bombardier_L0` ×1; 6: `Ai_bombardier_L1` ×1 |
| `l_c1_3` | `forbiddenatgard` | 3: `Ai_bombardier_L0` ×1; 4: `Ai_bombardier_L1` ×2; 5: `Ai_bombardier_L2` ×1 |
| `l_c3_1` | `hagastrom` | 1: `Ai_bombardier_L1` ×2; 2: `Ai_bombardier_L1` ×1; 3: `Ai_bombardier_L1` ×2; 4: `Ch_bombardier_L3` ×2 |
| `l_c3_2` | `hagastrom` | 1: `Ai_bombardier_L2` ×1; 2: `Ai_bombardier_L2` ×2; 3: `Ai_bombardier_L2` ×1; 4: `Ch_bombardier_L3` ×2 |
| `l_c3_3` | `hagastrom` | 1: `Ch_bombardier_L3` ×2; 2: `Ch_bombardier_L3` ×2; 3: `Ch_bombardier_L3` ×2; 4: `Ch_bombardier_L3` ×2 |

После успешного создания каждого врага `GC:0x100437E5` шлёт `0x111/98` (личность **Berserker**) и `0x111/42` со строкой `16000` (**AI_AWARENESS=16000**, поле ядра +1056, `GC:0x100AD750`). Это переопределяет соответствующие настройки шаблона; HP, оружие и прочие данные берутся из названного шаблона.

Точка появления — свободная `info_player_start`: `GC:0x10040455` при параметре 0 сортирует сначала точки с TEAM=1, затем TEAM=0, далее прочие, внутри группы — дальше от первого игрока. TEAM точки не является новым TEAM самого юнита. `GC:0x10044025` опрашивает врагов сообщением `0x1002` и запускает следующую волну, когда текущая перебита.

Условия и команды проверены статически по оригинальным функциям вызывающей стороной; запуск Survival не проводился. Общая механика: [game.md](../../analysis/gameplay/game.md). Точные записи: [campaign-survival.json](../../analysis/work/muse-units/campaign-survival.json).
