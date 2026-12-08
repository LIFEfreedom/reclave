# Jasindra (принцесса Jasindra)

Сюжетный персонаж Светлых, команда 0. Единственный назначенный
вариант — `Ai_Special_Jasindra`; Challenge/player-вариантов нет
(поиск `jas` по всему registry — только он и `pickup_jasindra`).
`pickup_jasindra` (`Templates.xrg:1337`) — отдельный шаблон предмета
(`item`, триггер 32×32×16), не живой юнит; его расстановка не
проверялась. Базовые `template_char`/`character` — не юниты.
Все 4 инстанса в 4 мирах — NPC под обычным ядром `Character`;
отдельных C++-классов, босс-рельс и уникального оружия-ИИ нет.
Автономной боевой роли нет: везде сценарная актриса, в одном
мире — стоящий статист под Hold 0.

Модель — `players\PrincessJasindra\Princess`: один `Princess.xmd`
(Sbz1/Models/Players/PrincessJasindra). `CHARACTER` —
«Princess Jasindra». Своего списка анимаций нет — `Anim_Default`
по наследству. Реплики — `Dialogues/Dlg_Jasindra.xrg` (UTF-16,
прочитано из установки Steam): боль 25–26, смерть 27–30,
атака 40–41, слоты 61/62/63/66 пустые (60/64/65 отсутствуют),
сюжет 100–132. Что играет на detect/spot/taunt при пустых
слотах — не установлено (та же оговорка, что в ayndirel.md).

## Вариант

| Вариант | Родитель | AI_TYPE | AI_BEHAVIOUR | AI_PERSONALITY |
|---|---|---|---|---|
| Ai_Special_Jasindra | template_char | Character (насл.) | Survive (default, ключа нет) | Normal (default, ключа нет) |

Слияние подтверждено census → Templates: поведение Survive,
ровно 7 AI-ключей (5 наследованных + `ai_evadespeed` +
`ai_skill`). Команда 0 (явно). HP 75/75 (явно), `item0/item1`
`item_none` — безоружна. Скорости 8/8/15 (насл.),
`ai_evadespeed` 5, `ai_skill` 50 (явно). `tauntchance` не задан —
20 по умолчанию (взято из ayndirel.md без перепроверки);
веса приёмов не заданы — все 10 (умолч., см. ai.md).
Бокс 13/28/41 (насл.), присед 19 (явно, вместо 16).
`ACTIVATIONTIME` 20, idle-интервалы 5/50, флаги только
`switchweapon` (насл.). Урон/броня — наследованные от
`template_char` (тело ×1.0, голова ×2.0, ноги ×0.25, руки ×0.5,
защита кожи 0). Мана/скиллы вложенного `rpgobject`: сливается
ли блок с `template_char` поключёво — не установлено (та же
оговорка, что в ancestorhead.md/ayndirel.md).

Диалог (декодировка CP1251-моджибейка — вывод): 100 «Разве это
не тот вчерашний мятежник?!» (`csl01_02`), 101/103/104/106 —
пустые TEXT+SOUND (только челюсть по `0x100C`), 109 «Отпустите!»
(`ls15_03`), 115–120 бытовые (`gen_jasindra001–006`), 127 «Не смей
так поступать!» (`ge_jasindra127`), 128–130 «Ты вообще знаешь,
кто я такая? Я принцесса…!».

## Общее поведение и числа юнита

Ядро — обычный Character: появление `0x100B`, активация/LOD,
токены, восприятие, база знаний, расследование — всё общее,
см. nightcrawler.md (беру оттуда без перепроверки). Единичное:

- Команда 0: враги — все, кроме 0 и −2 (`GC:0x100A2C40`, см. ai.md).
- Шаблон без `AI_BEHAVIOUR` → Survive; один инстанс перекрывает
  на Hold 0 (стоит в точке поста).
- Личность шаблона Normal; инстанс Jassy — Coward: боевое
  поведение Avoid (`GC:0x1009DEF0`), уклоняется всегда,
  блокирует всегда, когда может, терпение 0–75 (пороги удара
  1–50, выстрела 1–100). Один из двух Coward на все 148 миров
  (второй — `deadman1`, Avoid, Iellon_Outpost_D).
- Зрение/слух 1000/500, FOV 135, awareness 48 — умолчания
  (числа взяты из nightcrawler.md без перепроверки).
- `AI_ONSTART_PAUSE` — импульс 2 при разборе ключей: стоит,
  поведение не вызывается, восприятие и события работают;
  снимают импульс 0 / 64–95 / следование (`GC:0x100AD750`).
- `AI_ONSTART_IMMUNE` — неуязвимость (`PHYS_IMMUNE`, снимается
  только `0x100D=0`). Срабатывает ли `ON_INJURED`, пока урон
  обнулён иммунитетом, — не установлено (в character.md шаги
  `GC:0x10151000` отправку `0x12C` ядру при нулевом уроне не
  описывают).

## Размещённые инстансы

Все четыре подтверждены прямо цепочками шаблонов
(`ai_special_jasindra → template_char → character`) в мирах.

### Ark_Moor_L.XW 664 «FallingPrincess» — падающее видение

`WaitSpawn`, без AI-ключей → Survive/Normal. Спавн высоко:
−1, 836, 490.75. Таймлайн `DFXTel1` (779): t=0 `0x100B`
(появление) + звуки `forc_mord08a`, `f1_misery01`, t=1 `0x30`
DESTROY. Триггер `LooseTrg` (694, `INTERSECTOBJECTS
FallingPrincess`): касание → `0x128;$game;0` — провал миссии
(P0=0, см. game.md). Вывод: падение в зону = провал; кто
запускает `DFXTel1` и форма объёма BSP 218 — не установлено
(вне охвата выборки по подстроке имени).

### Csl01.XW 47 «JasAnim» — актриса катсцены

`AI_ONSTART_PAUSE`, позиция 663,−416,−256. Только скрипты:
`0x1017` полнотелая `Cutscenes\CSL_01_princess:0` со сдвигом
8000 мс (путь `Master`, 45) и реплики `0x100C` 100–107 (путь
`Jasindra`, 49; первая с `csl01_02`). Боя нет (пауза +
безоружна). Звуковые пути `Jasfoley`/`Assem01-02` — контекст.

### Vatar.XW 265 «jas» — пленница на X

`FORCEANIM Cutscenes\Druid_on_X:3` (полнотелая, перезапускается
каждый тик, `GC:0x10139C00`), `NonPushable`, `AI_ONSTART_PAUSE` +
`AI_ONSTART_IMMUNE`, позиция 0,484,100. `ON_SPAWN0`: `0x111`
P0=15 себе — «призрак» (`0x1039`, `PHYS_GHOST 0x10000000`);
`ON_SPAWN1`: `0x110 jas_sp` → путь `jas_sp` (267) шлёт `0x111`
P0=16 — следование режимом 8: приклейка (матрица персонажа :=
матрица объекта каждый тик, `GW:0x100A9C00`) — катсцены.
Путь `cam_vat2` (268): `0x100C` реплика 109 «Отпустите!», стоны
`f6_painmed`, затемнение `0x12A`. Боя нет.

### Wilderness_II.XW 262 «Jassy» — статист у двери

`WaitSpawn+NonPushable`; Hold, `AI_MAXDISTANCE` 0 (стоит);
Coward (→Avoid в бою); `AI_ONSTART_IMMUNE`; HP-override 20
(только `ATTRIB_HEALTH`; слияние max — не установлено);
`ON_INJURED` → `0x110 JasminCtrl`; позиция 90,160,−255.

- Путь `DoorBomb` (259): t=2 `0x100B Jassy` (появление) +
  взрыв двери; t=2.1 `0x111` P0=5 — замещающая анимация
  `Gameplay\DM8JassindraLoop:0` (цикл съёживания — вывод
  из имени).
- Триггер (491, `Once`) → путь `Jassytalk1` (490): `0x100C`
  реплика 127 «Не смей так поступать!» при подходе игрока.
- Путь `JasminCtrl` (501, по ранению): `0x111` P0=5
  `Gameplay\DM8JassindraSmashed:0` + P0=15 призрак +
  `0x100B triggetjas`.
- Путь `tele_endep` (507): `0x30` — удаление Jassy,
  `0x100C` линия 5 по `cha_jas`, звук `ev_event01`.
- Открыто: иммунитет нигде в связанных объектах не снимается
  (`0x100D` на Jassy нет) — срабатывает ли вообще цепочка
  `ON_INJURED`, зависит от неустановленного выше условия.

## Ремейк

Специфичного кода нет (поиск Jasindra/Princess в `src` — 0;
только чтение, runtime не запускался). Всё покрывается общим
кодом — статика, не проверено в движении: Hold +
`AI_MAXDISTANCE` (`AiCore.Behaviours.cs`), Coward→Avoid и
всегда-блок (`AiCombatRules.cs`, `AiCore.Combat.cs`),
`AI_ONSTART_PAUSE/_IMMUNE` (`AiCore.Events.cs`), `FORCEANIM`
(`CharacterObject.cs`). Ошибок оригинала, специфичных для
юнита, не обнаружено. Общее (Р15, токены, DETECTED) —
см. nightcrawler.md.

## Проверки (предложенные, не запускались)

1. Csl01: `JasAnim` на паузе играет `CSL_01_princess` и реплики
   100–107, не атакует и не двигается.
2. Vatar: `jas` после спавна — призрак + приклейка к `jas_sp`,
   держит `Druid_on_X:3`; реплика 109 по таймлайну.
3. Wilderness: `DoorBomb` → Jassy появляется (Hold 0, иммунна),
   играет `DM8JassindraLoop`; подход игрока → реплика 127.
4. Jassy под иммунитетом получает удар → проверить, уходит ли
   `0x110 JasminCtrl` (разрешает открытый вопрос).
5. `JasminCtrl` → `DM8JassindraSmashed` + призрак + спавн
   `triggetjas`; `tele_endep` удаляет Jassy `0x30`.
6. Ark_Moor: спавн `FallingPrincess` → падение; касание объёма
   `LooseTrg` → провал миссии; иначе удаление на t=1.
7. Coward-бой (если снять паузу/иммунитет): Avoid вместо Engage,
   уклонения всегда, блока без щита нет.

## Источники

- Шаблоны: `Tpl_AICharacters.xrg` (`*Ai_Special_Jasindra`:3943),
  родитель `TplCharacters.xrg` (`*template_char`:1), предмет
  `Templates.xrg` (`*pickup_jasindra`:1337).
- Данные Steam (имена файлов): `Sbz1/Dialogues/Dlg_Jasindra.xrg`,
  `Sbz1/Models/Players/PrincessJasindra/Princess.xmd`.
- Миры: ../../analysis/work/muse-units/worlds/jasindra.json
  (Ark_Moor_L 664 + 694/779; Csl01 47 + 45/49; Vatar 265 +
  267/268; Wilderness_II 262 + 259/490/491/501/507); census
  ../../analysis/work/ai/census-managed-current.json → Worlds/Ai
  (4 инстанса) и Templates (1 шаблон, Survive).
- Функции: `GC:0x100AD750` (импульсы), `GC:0x1009DEF0` (Avoid),
  `GC:0x1009EE90` (StartFollow), `GW:0x100A9C00` (приклейка),
  `GC:0x10139C00` (FORCEANIM), `GC:0x10151000` (урон),
  `GC:0x100A2C40` (враг/команды); сообщения `0x110/0x111/0x128/
  0x30/0x31/0x100B/0x100C/0x100D/0x1017` — см.
  ../../analysis/gameplay/objects.md, character.md, ai.md,
  ai-behaviours.md, game.md.
- Общее ядро: nightcrawler.md (без перепроверки); образец
  sibling-разбора: ayndirel.md.
