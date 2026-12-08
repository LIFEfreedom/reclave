# AncestorWarrior — воин предков

Светлая пехота ближнего боя (команда 0), восемь ступеней L0–L7. В кампании
встречается только как NPC: в `ancestors.XW` (светлая миссия l_m8) — союзная
стража и два врага арены, в `Ark_Moor_D.XW` (тёмная миссия d_m3) — противники
игрока. Особого ядра, босс-поведения и заклинаний нет.

Легенда пометок: [П] — подтверждено оригинальными данными/функцией,
[В] — вывод из проверенного, [Н] — не установлено.

## Цепочка шаблонов

`Ai_AncestorWarrior_L0…L7 → Ai_AncestorWarrior → template_char → character` [П].
Базовый `Ai_AncestorWarrior` в статической переписи не размещён: все 61 объект миров идут через
ступени `_L0…_L7` [П]. Отдельных
Challenge/Vatar/player-вариантов нет: поиск по всему реестру Steam находит
только эти шаблоны; `Ai_Special_AncestorHead` — другой тип, здесь не
разбирается [П].

Общее из базы `Ai_AncestorWarrior` (явно): диалог `Dlg_Ancestor`, анимации
`Anim_Guard`, прыжок 18, `ai_evadespeed 5`, веса `charge 25 / dodge 5 /
riposte 10 / wait 2 / tauntchance 5 / standfast 25 / flank 15` [П].
`AI_TYPE`, `AI_BEHAVIOUR`, `AI_PERSONALITY` в шаблоне отсутствуют — действуют
наследованные/умолчания (см. ниже) [П]. `phys_height_crouch 23` против 16 у
`template_char` [П]. Защита бронёй ниже базовой (cloth вплоть до 0.0–0.1
против 0.2), а конечности уязвимее (ноги 0.50 против 0.25) [П].

Модели идут в обратном порядке: L0 — `Warrior8`, …, L7 — `Warrior1` [П].
Имена `CHARACTER` (читает кампания, не персонаж): L0–L2 Ancestor Footman,
L3–L4 Ancestor Legionnare (орфография оригинала), L5 Ancestor Elite,
L6 Ancestors Centurion, L7 Ancestor Commander [П].

## Ступени L0–L7

Обзор (все ключи явные в шаблоне ступени, кроме оговорённых):

| Ступень | HP / skill | Оружие | Скорость |
|---|---|---|---|
| L0 | 50 / 10 | кинжал | 7.1, шаг 8 |
| L1 | 65 / 20 | кинжал | 6.0 |
| L2 | 85 / 30 | меч + кинжал | 7.2 |
| L3 | 100 / 40 | меч + кинжал | 7.3 |
| L4 | 125 / 50 | меч + кинжал | 7.4 |
| L5 | 150 / 60 | меч + кинжал | 7.5 |
| L6 | 175 / 70 | меч + кинжал | 7.6 |
| L7 | 200 / 80 | меч + кинжал | 7.7 |

### L0 — Footman, Warrior8

HP 50. `ITEM0 weapon_dagger_ancient` плюс голый ключ `*weapon_dagger_ancient`
(даёт второй кинжал по правилу префиксов `WEAPON_/ITEM_`) [П/В].
Навыки: dagger 1.0, остальные 0.25 [П]. `ai_skill 10`, `ai_maxspeed 7.1`,
`speed_forward` нет — действует 8 от `template_char` (единственная ступень
без своего шага) [П]. `ai_useflags alwaysblock+switchweapon` [П].
`ai_hitratio` закомментирован — действует 100 [П].

### L1 — Footman, Warrior7

HP 65. Вооружение как L0 [П]. Навыки 0.4, `ai_skill 20` [П].
`ai_maxspeed 6.0`, `speed_forward 6.0` — самая медленная ступень [П].

### L2 — Footman, Warrior6

HP 85. `ITEM0 weapon_sword_shortancient` (урон 20) + голый dagger_ancient
в запас [П]. Навыки 0.5, `ai_skill 30`, скорости 7.2 [П].

### L3 — Legionnare, Warrior5

HP 100. Вооружение как L2 [П]. Навыки 0.6, `ai_skill 40`, скорости 7.3 [П].

### L4 — Legionnare, Warrior4

HP 125. Вооружение как L2 [П]. Навыки 0.7, `ai_skill 50`, скорости 7.4 [П].

### L5 — Elite, Warrior3

HP 150. `ITEM0 weapon_sword_ancient` (урон 30) + dagger [П]. Голый ключ
`*item_shield_scutum_r` ссылается на несуществующий шаблон: во всём реестре
Steam есть только `item_shield_ancient/ancient2` (модели `ancientscutum_b/r`)
[П]. По коду создания RPG-объекта такое имя даёт инертный базовый объект
с записью в консоль, не щит — блока щитом у шаблонного L5 нет [В].
Навыки 0.8, `ai_skill 60`, скорости 7.5 [П].

### L6 — Centurion, Warrior2

HP 175. Меч + кинжал + `*item_shield_scutum_b` — та же висячая ссылка,
щита нет [П/В]. Навыки 0.9, `ai_skill 70`, скорости 7.6 [П].

### L7 — Commander, Warrior1

HP 200. Меч + кинжал + `*item_shield_scutum_r` — висячая, щита нет [П/В].
Навыки 1.0, `ai_skill 80`, скорости 7.7 [П].

## Ядро ИИ: тип, поведение, личность

- `AI_TYPE Character` — явно в `template_char`; фабрика ядер такое значение
  не меняет, ядро базовое `CAI_Core` [П].
- `AI_BEHAVIOUR` в шаблонах нет — умолчание Survive; Hold ставят объекты
  уровней [П]. Итог переписи: Hold 26, Survive 35 из 61 [П].
- `AI_PERSONALITY` в шаблонах нет — умолчание Normal; явно задано: Normal
  у Gladiator, Berserker у 10 объектов Ark_Moor_D [П].
- `AI_RANK`: default 255; `40` у AmsCatGenny и AmsWG1 — ранг ниже
  окружающих, т.е. в Survive такой юнит охотнее идёт за союзником [В].
- Команда: `team 0` явно в каждой ступени; `TEAM=1` только у Gladiator
  и Grunt [П]. Игрок светлой кампании — 0, тёмной — 1 [В].

## Активация, LOD, пауза, появление

- Спящий NPC не тикает; пробуждение — живой игрок ближе
  `max(AWARENESS, SIGHTRANGE, HEARINGRANGE, 1024)`, т.е. обычно 1024 [П].
- Ключи `AI_ACTIVATIONRANGE` (1024/800/512/256 у 13 объектов) **не действуют**:
  `Init` перезаписывает радиус после разбора ключей [П].
- `AI_ACTIVATIONTIME 20` (400 тактов) — из `template_char` [П].
- Детализация 0–3 по сумме стоимостей; цена такта 10 в ближнем бою,
  5 с дальним оружием; токены: 3 погони, 3 места ближнего боя [П].
- `WaitSpawn` у 48 из 61: появление по `0x100B` [П]. Без флага (13 стражей
  ancestors) — активны сразу [П]. `SpawnDead+KeepBody` — один труп
  Anc_Guard08 с `FORCEANIM Gameplay\diverse_animation:19` [П].
- `AI_ONSTART_PAUSE` (offerkille): импульс 2, стоит без поведения, восприятие
  и события работают [П]. Снимается импульсом 0 по скрипту [П].
- `AI_ONSTART_IMMUNE` (AmsW1, AmsWG1): шлёт себе `0x100D;1` при разборе
  ключей; снятие только явным `0x100D;0` — оба объекта делают это по
  `ON_ENEMY_SPOTTED` [П].
- `AI_ONSTART_AGGRESSIVE` (AmsWSwo, AmsWBow, AmsWG2a, headGuard): импульс 36 —
  приказ «атаковать любого замеченного в досягаемости, не двигаясь» [П].
- `AI_ONENEMYSPOTTED_RELEASE` (Anc_Guard06, AmsW1, AmsWG1, AmsWG2): при первом
  замеченном враге — импульс 0 себе (сброс блока + активация 2) [П].

## Восприятие и отношения

Умолчания ядра: `AWARENESS 48`, зрение 1000, слух 500, `FOV 135`, острота
и рассуждение 50; реакция 4 такта [П]. Оверрайды: `SIGHTRANGE 600/300/1`,
`HEARINGRANGE 256/50/1/0`, `AWARENESS 8` и `FOV 90` у bsup_e2, 100/100/100
у Gladiator и Grunt [П]. GasRunner со зрением/слухом 1 слепоглух, замечает
только уроном, касанием (awareness 48) или тревогой [В].

Память SPOTTED до 100 тактов; тревога `0x6002` союзникам; урон даёт сразу
DETECTED+HOSTILE+ATTACKING и детализацию 3 [П]. Враг команды 0 — все, кроме
своих и −2; друзья — своя команда плюс `AI_FRIEND*` (треугольник
AmsWS1↔AmsWS2c↔AmsWBow, пара TopCirkleAms2→TopCirkleAms,
TopCirkleman→AmsBridgeGuar) [П].

## Выбор цели и переходы

Цель Engage — ближайший замеченный враг, переоценка каждые 10 тактов, если
оружие не достаёт; ранг не учитывается [П]. `AI_TARGET` у юнита не
используется, баг принудительной цели его не касается [П].

- Нет врага → рутина (Hold/Survive); расследование шума — Explore
  подповедением с терпением личности [П].
- Враг замечен → Engage (Normal/Berserker); личность Passive/Coward/Sneaker
  у юнита не встречается [П].
- Дальнее оружие в руках: в досягаемости — стой и стреляй; нет — погоня [П].
- Ближнее оружие: нужен токен ближнего боя + токен погони; без них — WAIT
  (раненый — STANDFAST), со `switchweapon` — смена оружия [П].
- Ранен в окне 10 тактов и цель достаёт мечом — DODGE (кроме Berserker:
  у него приём выбирается как обычно, уклонения нет) [П].
- LOD ≤ 1: мирные стоят, Engage держит STANDFAST; LOD 0 — поведение не
  вызывается [П].
- Выход из боя: врагов не видно → `ON_AREA_SECURE`, возврат к рутине;
  Hold возвращается на пост, если отошёл дальше 32 [П].

## Движение

Вне боя предел скорости — `speed_forward` ступени (L0: 8, L1: 6.0 … L7: 7.7);
в бою — `AI_MAXSPEED` [П]. `AI_IDLESPEED` по умолчанию равен скорости
персонажа; оверрайды 4/6/7/9 (9 — GasRunner) [П]. `AI_EVADESPEED 5` [П].
Прыжок 18 — выше базовых 15; CHARGE прыгает к цели выше на 32–64 [П].

Hold: пост — своя позиция на сетке; `AI_MAXDISTANCE` 128/32/8/0; `0` —
«турель» (downstairs1a/b/c); без ключей воюет где угодно [П].
Поводок: задержка 20+r·40, возврат на пост с p=0.1 за такт; на время
удержания у субповедения снят `switchweapon` [П]. Survive: блуждание
Wander 400/200, дрейф курса, взгляд; FollowCheck — за игроком своей команды
(при ранге 255) [П]. Patrol/Lead/Follow/пути — у юнита нет, кроме сценарного
следования за `engine_path` (см. сценарии) [П]. Особенностей застревания
у типа нет — общий механизм `MoveTo`/`MoveTowards` [Н — не искалось
точечно, отличий в данных нет].

## Бой

Досягаемость: кинжал max 64 / min 24, меч/топор/молот 88/48 (+ полширины
цели); рейтинг в зоне — с вероятностью SKILL²/10⁴ [П]. Приёмы:
CHARGE/FLANK/RIPOSTE/STANDFAST/DODGE/WAIT из весов шаблона (charge 25
и standfast 25 высокие, dodge 5 низкий, wait 2) × множитель личности
с переполнением байта; переоценка раз в `max(1, 50−f/2)` тактов [П].
Без токена приём не исполняется [П].

- Блок: `alwaysblock` у всех ступеней — блок каждый такт в погоне; обычный
  блок — если враг атакует (Normal) [П]. Щит нужен экипированный с
  `canblock`; шаблонные L5–L7 его не имеют (scutum-пустышки), рабочие щиты
  дают только оверрайды уровней [П/В]. Berserker не блокирует никогда [П].
- Уклонение: от мечников — отталкивание 1/d² шагом `2·скорость+17`, назад —
  со скоростью 5; от стрелков — щит или шаг 48 вбок [П].
- Таунт: WAIT, дальше 100, раз в 10 тактов с шансом 5/200 — редко [П].
  Реплик 64/65 в `Dlg_Ancestor.xrg` нет — дразнилка, видимо, беззвучна [В].
  Реплика безделья 60 тоже отсутствует [П].
- Отступления нет: Avoid/Escape/Ambush не используются [П].
- Стрельба: точности копятся, `HITRATIO` default 100, у AmsWSwo/AmsWBow 75
  (25% нарочных промахов) [П]; упреждения нет [П]. Арбалет: `RANGED_CROSSBOW`,
  нужны болты (`needammo`); лук headGuard/AmsCatSnipps — стрелы в комплекте
  [П]. Арбалетчики с `ITEM1=shield/pickup` — без боезапаса: дальний бой
  недоступен, откат на кинжал из голого ключа шаблона [В].
- `AI_USERANGED` нигде не задан — автовыбор по дистанции выключен [П].

## Оружие, щиты, боеприпасы, окна ударов

Штатное: dagger_ancient (20, stab, стан 1.6с — долго), sword_shortancient
(20, slash), sword_ancient (30, slash) [П]. Оверрайды: polearm (40, pierce),
maul (90!), dagger_short (10), repeating/light/dwarven crossbow
(55/35/40), short/burst bow [П]. Щиты оверрайдов: ancient/ancient2
(зона 180, стан 0.5/атакующему 1.3), buckler [П]. Боезапас: болты 120,
стрелы burst 40 / fire 60 — только у bsup_e1, AmsCatSnipps, headGuard [П].
`ITEM1=pickup` (5 объектов) — generic-объект класса pickup, не боеприпас [В].

Окна ударов — общие melee: выбор удара по движению (NUMBASIC 7), открытие
событием 1, закрытие 2, 11 лучей заметания, не более одного персонажа за
взмах; на третьем ударе комбо снимается Blockable [П]. Анимации ударов —
`animlist:N` шаблонов оружия через `Anim_Guard` [П]. Комбо-множители дробные
превращаются в 1 (`__ftol2`), `MELEE_NUMCOMBOS` код не читает [П].

## Урон, смерть, исчезновение

Общий порядок `10151000`: waitspawn/мёртвые иммунны; огонь по своим — 0 урона
(ИИ всё равно получает `0x12C`); таблицы `DAMAGE_FACTOR`/`PROTECTION_FACTOR`
шаблона; блок; `PHYS_IMMUNE`; оглушение NPC в `wait` [П]. Смерть: `DROPITEM`
на +16z (coin, potion_health, болты/стрелы, у GasRunner — pickup_gascanister)
[П]; труп без `keepbody` удаляется через 400 тактов [П]. Призыв, таймеры
жизни, `AI_IMMORTAL`, `AI_DESTROYTIMER` — не используются [П]. Мана 300
унаследована, трат нет [П].

## Места в уровнях и сценарии

Доказательство размещения — прямое: цепочка `TemplateChain` + узел `Node`
объекта мира [П]. Степень ниже — только там, где триггер вне shown-списка
команд `0x111` (помечено).

### ancestors.XW — 18 объектов (светлая миссия l_m8)

| Объект | Ступень | Роль |
|---|---|---|
| Anc_Guard01/02 | L0 | стража, Hold 128 |
| Anc_Guard03–08 | L4/L7 | посты Hold |
| Gladiator, Grunt | L7, L0 | враги арены |
| GasRunner | L0 | курьер с канистрой |
| Reporter, PoorThing | L4, L0 | спавн по скрипту |
| BaloGuard | L7 | страж с алебардой |
| 2 безымянных | L7 | Hold 300/128 |

- Anc_Guard01/02 (L0, HP 120/130, skill 50): Hold, `SIGHTRANGE 600`,
  maxdist 128; пути `Anc_Guard01EP/02EP` шлют импульс 30 `$player/0` —
  взгляды на игрока в катсцене [П].
- Anc_Guard03 (L4): `ON_SPAWN` импульс 30 себе без строки — приказ взгляда
  с пустой целью (эффект сомнителен) [П/В].
- Anc_Guard04 (L7, HP 90, щит ancient2): `ON_SPAWN` 30 `$player` — блок
  активен, поведение стоит до импульса 0; `ArenaChallange` повторяет 30 [П].
- Anc_Guard06 (L4, щит ancient, HP 150): то же + `ONENEMYSPOTTED_RELEASE`;
  пути `Gladren1`, `NiceDone` дёргают взгляд [П].
- Gladiator (L7, HP 600, polearm+ancient2, TEAM 1, Normal явно, 100/100/100):
  `GruntEP/GladiatorEP/Gladiator2EP` — следование (1/3) и сброс (0);
  `ON_INJURED` — импульс 0 себе; `ON_DIE` — `0x110 Pickups3EP 2` [П].
- Grunt (L0, HP 450/420, maul 90, TEAM 1, SKILL 80!) — мини-босс; скрипт
  зеркален Gladiator [П].
- GasRunner: `GasRunnerEP` — следование (1), затем урон 200 себе (импульс 7)
  → смерть → канистра + `0x110 SnipaWulfCtrl 1` [П].
- BaloGuard: `ON_DIE 0x30 Infomercal` — уничтожить объект; `BaloGuardEP` —
  следование (1) [П].
- ReporterEP — следование Reporter (1) [П]. Спавнер PoorThing — 0x100B вне
  списка команд, не установлен [Н].
- Безымянные L7 (234/235): Hold, sight 300, maxdist 128 [П].
- Труп L4 (457): `SpawnDead+KeepBody` + `FORCEANIM diverse_animation:19` [П].

### Ark_Moor_D.XW — 43 объекта (тёмная миссия d_m3)

Все — враги тёмного игрока; все `WaitSpawn` [П]. L1 — один (downstairs2d),
L4/L7 отсутствуют [П].

- offerkille (L2): пауза с рождения; `ON_INJURED → offerkille_s` — следование
  (3), сброс (0) [П].
- bsup_e1 (L3, SKILL 5): repeating crossbow + 120 болтов — самый меткий
  арбалет в худших руках [П]. bsup_e2 (L6, HP 10!): глух (hearing 0),
  `ON_DIE → 0x100C Socress2 151` — реплика 151 [П].
- AmsBridgeGuar (L2, crossbow, Hold): `ON_SPAWN → 0x100B TopCirkleman 0` —
  появление союзника; `useflags alwaysblock` без `switchweapon` — смена
  оружия недоступна [П/В].
- AmsW1/AmsWG1: неуязвимы со спавна, снимают по первому замеченному врагу
  (`0x100D;0` + RELEASE) [П].
- downstairs-группа: Hold-турели (maxdist 0/8/32), timed-импульсы 22 (присед)
  и 64 (Survive) по лестничным путям stair*; downstairs1 управляет
  появлением волн через `ON_SPAWN/ON_INJURED/ON_DIE` [П].
- downstairs2d (L1): `ITEM1=pickup`, `alwaysblock` без смены; ранен →
  Survive (64) + присед (22) [П].
- firstpol/BlomDuckare/downstairs2a/2b: импульс 22 на спавне (сидят);
  BlomDuckare ранен → 22 + 24 (следующее оружие) [П].
- balon_e* (6 объектов): пути `balon_p*` — импульс 16 (приклеивание катсцены),
  затем 0 и толчок 14 (20–25) — десант с аэростата [В]. Триггеры `balon_e2s*`
  отпускают по `ON_ENEMY_SPOTTED` [П].
- headGuard (L6, burst bow + fire 60, `USEFLAGS 0` — ни блока, ни смены!):
  `head_p2` — приклеивание (16), сброс (0); агрессивен со старта [П].
- AmsWSwo (L5, Hold 128, HITRATIO 75, агрессивен): скрипт-качели
  follow(1)/release(0) по `AmsWSwo_p` [П].

## Отличия ремейка (статика, runtime не проверялся)

Проверено чтением `src/Reclave.Game.Server/AI/` и `Rpg/`; поведение в
запуске не наблюдалось [П-статика].

1. Scutum-щиты: ремейк чинит висячие ссылки (`scutum_b→ancient`,
   `scutum_r→ancient2`) — L5–L7 получают рабочие щиты и блок, в оригинале
   там инертные объекты [П]. Сохранённая странность наоборот: оригинал
   слабее.
2. Р15: начальное оружие — лучший скор (дальнее предпочитается), в оригинале
   баг индекса — первое выданное [П]. Для арбалетчиков Ark_Moor_D ремейк
   ближе к замыслу; у меченосцев с кинжалом разницы нет (первый и так меч).
3. Р15: смена оружия — по рейтингу годности, в оригинале — минимальный
   ITEMTYPE [П].
4. Р15: `AI_ACTIVATIONRANGE` учитывается — объекты с 512/256/800 просыпаются
   позже, чем в оригинале [П]. При 1024 разницы нет.
5. Таунт: ремейк дразнит в WAIT раз в 100 тактов безусловно; оригинал —
   раз в 10 тактов с шансом 5/200 и только дальше 100. Юнит в ремейке
   дразнит ~в 4 раза чаще (но реплик всё равно нет — см. 7) [П-статика].
6. Удержание Hold: ремейк стоит/целится/блокирует; оригинал ещё снимает
   `switchweapon` на такт удержания — в ремейке этого нет [П-статика, мелочь].
7. Сохранено: отсутствие реплик 60/64/65 в `Dlg_Ancestor.xrg` — тишина
   безделья и дразнилок в обоих [П].
8. `ONENEMYSPOTTED_RELEASE`: ремейк делает ClearScript без Wake(2) из
   импульса 0 — для этого юнита ненаблюдаемо (пауза и RELEASE нигде не
   совмещены) [П-статика].
9. Ветка дальнего боя: ремейк считает «держат в ближнем бою» как d<150
   фикс.; оригинал — слот 26 по досягаемости оружия врага [В, средняя
   уверенность — слот 26 точечно не перепроверялся].
10. `AI_BEHAVIOUR Lead` ремейк принимает, оригинал теряет — юнит Lead не
    использует [П].

Ошибки оригинала, бьющие по юниту: scutum-пустышки (п.1), мёртвый
`AI_ACTIVATIONRANGE` (п.4), баг начального оружия (п.2 — арбалетчики без
патронов держат арбалет до первой смены) [П]. Подтверждённых особенностей
дизайна, требующих сохранения: веса приёмов, alwaysblock, слепота GasRunner,
HP 10 у bsup_e2, SKILL 5 у bsup_e1 [П].

## Проверочные сценарии (предложенные, не запускались)

1. L5 без оверрайда: заспавнить шаблонного L5, атаковать спереди. Ожидание
   (оригинал): блок щитом невозможен, урон проходит; (ремейк): блок есть.
2. Anc_Guard01: игрок входит в 128 от поста. Ожидание: Hold отпускает
   субповедение в пределах поводка; уход дальше 128 — срыв и возврат.
3. downstairs1a: обстрел издали. Ожидание: турель (maxdist 0) стоит,
   Berserker не уклоняется и не блокирует.
4. GasRunner: путь + урон 200. Ожидание: смерть, `pickup_gascanister` на
   +16z, `0x110 SnipaWulfCtrl 1`.
5. AmsW1: урон до обнаружения. Ожидание: 0 урона (0x100D); после спота —
   урон идёт, неуязвимость снята.
6. bsup_e2: убийство. Ожидание: Socress2 произносит реплику 151.
7. Gladiator vs Grunt (оба TEAM 1): урон друг другу — 0, но `0x12C`
   обработке идёт (союзники) [В].
8. Таунт L4 в WAIT дальше 100: подсчитать дразнилки за 4000 тактов —
   оригинал ~10, ремейк ~40 (беззвучных) [В].

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg`: `Ai_AncestorWarrior` (строки ~4121–4154),
  `Ai_AncestorWarrior_L0…L7` (~4156–4356); родитель
  `TplCharacters.xrg`: `template_char` (1–73). Локальные копии:
  [Tpl_AICharacters](../../analysis/work/muse-units/registry/Tpl_AICharacters.xrg),
  [TplCharacters](../../analysis/work/muse-units/registry/TplCharacters.xrg).
- Оружие: `RpgWeapons.xrg`: `weapon_dagger_ancient` (383),
  `weapon_sword_shortancient` (722), `weapon_sword_ancient` (743),
  `template_weapon_dagger/crossbow` (40/206), арбалеты/луки (1531–1794):
  [RpgWeapons](../../analysis/work/muse-units/registry/RpgWeapons.xrg).
  Щиты: Steam `RpgItems.xrg`: `template_item_shield_core` (27),
  `item_shield_ancient/ancient2` (239/255). Боеприпасы:
  [RpgAmmo](../../analysis/work/muse-units/registry/RpgAmmo.xrg).
  Сервер: Steam `Sv.xrg`: `ai_numpursuits 3`, `ai_nummelee 2`.
- Диалог: Steam `Dialogues/Dlg_Ancestor.xrg` (реплики 61/62/63/66,
  сюжетные 100–124); анимации: Steam `Anim/Anim_Guard.xrg`.
- Кампания: Steam `Campaign.xrg`: `*map Ancestors` (l_m8, светлая),
  `*map Ark_Moor_D` (d_m3, тёмная).
- Объекты миров: [ancestorwarrior.json](../../analysis/work/muse-units/worlds/ancestorwarrior.json)
  (ancestors.XW 18, Ark_Moor_D.XW 43); census:
  [census-managed-current.json](../../analysis/work/ai/census-managed-current.json)
  (Worlds: ancestors.XW 60 AI, Ark_Moor_D.XW 51 AI); команды:
  [stage55-census-managed-delivery.json](../../analysis/work/ai/stage55/stage55-census-managed-delivery.json).
- Механика: [ai.md](../../analysis/gameplay/ai.md) (ядро, слоты, восприятие,
  оружие, экономия), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md)
  (Survive/Hold/Engage/личности/импульсы), [character.md](../../analysis/gameplay/character.md)
  (ключи, урон/смерть/появление), [rpg.md](../../analysis/gameplay/rpg.md)
  (выдача предметов, урон, щиты), [objects.md](../../analysis/gameplay/objects.md)
  (0x110/0x30/0x100B), [sounds.md](../../analysis/gameplay/sounds.md) (0x100C).
- Функции (точечно сверены Hold целиком и хвост разбора ключей):
  GC:0x1007D880 Hold, GC:0x1007FA80 Survive, GC:0x1007A9A0 Engage,
  GC:0x100B02E0 разбор ключей (ONSTART_*), GC:0x100A9800 Init,
  GC:0x100AD750 импульсы, GC:0x100B4740 OnRefresh, GC:0x100AC1B0 урон,
  GC:0x100D0940 создание RPG-объекта, GC:0x101462A0 появление,
  GC:0x1014FC80 смерть, GW:0x100AF000 поиск по имени.
- Ремейк: [AiCore.Behaviours.cs](../../src/Reclave.Game.Server/AI/AiCore.Behaviours.cs)
  (Hold/Survive), [AiCore.Combat.cs](../../src/Reclave.Game.Server/AI/AiCore.Combat.cs)
  (Engage/приёмы), [AiCombatRules.cs](../../src/Reclave.Game.Server/AI/AiCombatRules.cs)
  (веса), [AiCore.Impulses.cs](../../src/Reclave.Game.Server/AI/AiCore.Impulses.cs),
  [AiCore.Events.cs](../../src/Reclave.Game.Server/AI/AiCore.Events.cs),
  [AiCore.Weapons.cs](../../src/Reclave.Game.Server/AI/AiCore.Weapons.cs) +
  [AiWeaponRules.cs](../../src/Reclave.Game.Server/AI/AiWeaponRules.cs),
  [AiCore.cs](../../src/Reclave.Game.Server/AI/AiCore.cs) (активация/LOD),
  [AiConfiguration.cs](../../src/Reclave.Game.Server/AI/AiConfiguration.cs) (Р15),
  [RpgObjects.cs](../../src/Reclave.Game.Server/Rpg/RpgObjects.cs) (scutum-маппинг),
  [AiCore.Voice.cs](../../src/Reclave.Game.Server/AI/AiCore.Voice.cs) (таунт).
  Границы: docs/plans/stage-5-4-ai-core.md, stage-5-5-ai-combat-script.md.

## Статус

Не устанавливалось и требует отдельной работы: поведение `pickup`-объекта
в инвентаре 1 оригинала при блоке/экипировке; точный спавнер PoorThing
(0x100B); направление/эффект `ON_SPAWN` 30 без строки у Anc_Guard03;
наличие фолбэка отсутствующих реплик диалога. Остальное — по ссылкам выше.

Полные имена назначенных вариантов этого разбора: `Ai_AncestorWarrior`, `Ai_AncestorWarrior_L0`, `Ai_AncestorWarrior_L1`, `Ai_AncestorWarrior_L2`, `Ai_AncestorWarrior_L3`, `Ai_AncestorWarrior_L4`, `Ai_AncestorWarrior_L5`, `Ai_AncestorWarrior_L6`, `Ai_AncestorWarrior_L7`.
