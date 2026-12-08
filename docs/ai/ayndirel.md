# Ayndirel (королева Aylindel)

Сюжетный персонаж Светлых, команда 0. В данных имя пишется двояко:
`CHARACTER` — «Queen Aylindel», ключи шаблонов и миры — Ayndirel.
Три роли: актриса катсцен `Csl01`/`Csl02`, говорящая королева
в финале `Celenheim`, затем дуэлянт там же. Оба назначенных
варианта разобраны ниже; Challenge/player-вариантов нет (поиск
по всему registry — 0). Базовые `template_char`/`character` —
не юниты. Все инстансы — NPC под обычным ядром `Character`;
отдельных C++-классов, босс-рельс и уникального оружия-ИИ нет.

Модель — `players\QueenAyndirel\Queen`: один `Queen.xmd`
(Sbz1/Models/Players/QueenAyndirel). Своего списка анимаций нет —
`Anim_Druid`, общий с друидом (`Anim_Ayndirel` отсутствует).
Реплики — `Dialogues/Dlg_Aylindel.xrg` (UTF-16): боль 25–26,
смерть 27–30, атака 40–41, сюжет 100–170; строк 60–66
(detect/spot/taunt) нет (подтверждено чтением файла).

## Варианты

| Вариант | Родитель | AI_TYPE |
|---|---|---|
| Ai_Special_Ayndirel | template_char | Character (насл.) |
| Ai_Special_Ayndirel_Act | Ai_Special_Ayndirel | Character (насл.) |

| Вариант | HP | Оружие |
|---|---|---|
| Ai_Special_Ayndirel | 350 (явно) | staff_queen |
| Ai_Special_Ayndirel_Act | 350 (насл.) | нет (item none) |

Слияние подтверждено census → Templates: у обоих ровно
9 AI-ключей, поведение Survive без ключа, личность Normal
по умолчанию.

### Ai_Special_Ayndirel

База. Команда 0 (явно). Скорости: ход 8 (насл.), прыжок 18
(явно, вместо 15), `ai_maxspeed`/`ai_evadespeed` 10 (явно).
`ai_skill` 60, `tauntchance` 0 (вместо 20). Флаги только
`switchweapon` (насл.). Веса приёмов не заданы — все 10
(умолч., см. ai.md). Зрение/слух/рассудок 50, дальности
1000/500, awareness 48, FOV 135 — умолчания (числа взяты из
nightcrawler.md без перепроверки). Бокс 13/28/41 (насл.),
присед 20 (явно). `ACTIVATIONTIME` 20, idle-интервалы 5/50
(насл.). Защита 0.4 ко всему урону и любой броне (явно,
плоско); входящий урон ×1, голова ×1 (sniper ×4).

### Ai_Special_Ayndirel_Act

Наследник с одним отличием: `rpgobject` задаёт `item0/item1`
`item_none`. Актриса катсцен: безоружна, всё ИИ-наследовано.
В мирах всегда с `AI_ONSTART_PAUSE`.

## Оружие: staff_queen

`RpgWeapons.xrg:2426`, класс StaffFire, дальность 2048 (насл.).
Урон 100 `magic+blockable`, мана 10, перезарядка 1.0 с. Эффекты
QueenBlast/Release/Shield/Impact/Wave (определения в TplMagic.xrg —
в локальных копиях его нет, не проверено). Мана щита 4, волны
150 (насл. template_staff).

- **ИИ посоха.** `RANGED_MAGICSTAFF_QUEEN` парсер `GC:0x1008F300`
  не знает (знает только FIRE/COLD/LIGHTNING/POISON/SPIRIT/DOOM/
  MORDESSA) → fallback 20 → конструктор `GC:0x10091860` →
  `vt_CAI_Weapon_MagicStaff_Zap` (подтверждено декомпилятом).
  Уникальной логики нет: обычная Zap-атака посохом, мана
  вместо патронов.
- **Флаги.** Только `switchweapon`: щит/волну/призыв ИИ
  не использует (нужны `magicshield`/`shockwave`/`summon`).
  QueenShield в данных есть, но ИИ его не поднимает —
  вывод из флагов.
- **Ближний бой.** Оружия нет. `weapon_unarmed_queen` (50,
  `MELEE_UNARMED_SMALL`, `RpgWeapons.xrg:3037`) не используется
  ни одним шаблоном и ни одним разобранным миром — orphan
  (подтверждено поиском). Рукопашный fallback — общий
  механизм ядра, здесь не расписывается.
- Скилл `magic` 1.0 → полные 100 урона. Мана 300 и реген —
  из `template_char`, если вложенный блок сливается (та же
  оговорка «не установлено», что в ancestorhead.md).

## Общее поведение и числа юнита

Ядро — обычный Character: появление `0x100B`, активация/LOD,
токены, восприятие, база знаний, Hold/Engage, расследование —
всё общее, см. nightcrawler.md (беру оттуда без перепроверки).
Единичное для юнита:

- Команда 0: враги — все, кроме 0 и −2; союзники — только 0
  (`GC:0x100A2C40`, см. ai.md).
- Шаблон без `AI_BEHAVIOUR` → Survive; оба боевых инстанса
  перекрывают на Hold.
- Личность шаблона Normal; дуэлянт — Berserker: Engage,
  никогда не уклоняется и не блокирует, терпение 0–49.
- Реплик 60–66 нет: что играет на detect/spot/taunt при
  отсутствующих ключах — не установлено.

## Размещённые инстансы

### Celenheim.XW 189 «ayndirel» — говорящая королева

`WaitSpawn`; Hold, `MAXDISTANCE` 0 (стоит в точке);
`AI_ONSTART_IMMUNE`; HP-override 150 (только `ATTRIB_HEALTH`;
max 350 и посох сохраняются при поключёвом слиянии — вывод,
формально не установлено). Позиция 632,−380,−248.

- `AI_EVENT_ON_INJURED0` → `0x100B la_finaletr` (что это —
  не установлено, в связях ayndirel.json его нет).
- `AI_EVENT_ON_INJURED1` → `0x110 ep`: путь `ep` (304) спавнит
  `ayndirel2`, играет `QFX_ep` и удаляет её `0x30` через 0.2 с.
- Сценарий `ass_enter_ep` (186): спавн с `spawn_effay/spawn_magay`,
  реплики через `Aylindelspeak` (223): строки 139/141/143/149/150;
  иммунитет `0x100D=1` и пауза `0x111 P0=2` на время церемонии.
  `run_fight_ep` (208) снимает сферу и иммунитет (`0x100D=0`,
  `0x111 P0=0`) к бою.

### Celenheim.XW 314 «ayndirel2» — дуэлянт

`WaitSpawn`; Hold 128; Berserker; `AI_ONSTART_PAUSE`;
`AI_ONENEMYSPOTTED_RELEASE`; `AI_EVENT_ON_DIE0` →
`0x110 EndCut_st`; HP-override 150. Позиция 250,−384,−444.

- Пауза (импульс 2) до первого `ON_ENEMY_SPOTTED` (импульс 0
  себе) — вывод из ключей; явного релиза в пути `ep` нет.
- Дерётся посохом в радиусе 128 от поста, без блока и
  уклонений. Смерть запускает финальную катсцену.
- Триггер `Qhealth_tr` (322): пока `ayndirel2` в зоне — импульс
  7 с N=−5, т.е. лечение 5 HP (`DELAY` 0.2 — повторное,
  вывод). Сам триггер `WaitSpawn`; кто его спавнит —
  не установлено.

### Csl01.XW 33 / Csl02.XW 54 «QueenAnim» — актриса

Шаблон `_Act`, `AI_ONSTART_PAUSE`. Только скрипты: полнотелые
анимации `0x1017` (`Cutscenes\CSL_1_queen`, `CSL_02_Queen`)
и реплики `0x100C`: Csl01 — строки 100–130, Csl02 —
132/133/135/138. Боя нет (пауза + безоружна). Размещение
подтверждено прямо цепочками шаблонов в мирах. Файл stage55
новых вариантов не даёт — те же команды Celenheim.

## Ремейк

Специфичного кода нет (поиск Ayndirel/Aylindel/QUEEN в
`src/.../AI` и `Characters` — 0). Фолбэк QUEEN→20 в
`AiWeaponRules.cs` есть (`_ => 20`) — статика, runtime
не проверен. Ошибок оригинала, специфичных для юнита,
не обнаружено. Общее (Р15, выбор оружия, токены) —
см. nightcrawler.md.

## Проверки (предложенные, не запускались)

1. Спавн 189: `0x100B` после `WaitSpawn` → стоит (Hold 0),
   иммунна, держит посох.
2. Ранение 189 после снятия иммунитета → `la_finaletr` + `ep`:
   появляется 314, 189 удалена `0x30`.
3. 314: пауза до спота игрока → Engage-Berserker в 128 от
   поста, без щита и блока.
4. Смерть 314 → запуск `EndCut_st`.
5. Зона `Qhealth_tr`: вход 314 → +5 HP.
6. Посох в бою: урон 100 magic, расход 10 маны, перезарядка
   ~1 с; волны и щита от ИИ нет.
7. Csl01: `QueenAnim` играет анимации и реплики 100–130,
   не атакует.

## Источники

- Шаблоны: `Tpl_AICharacters.xrg` (`*Ai_Special_Ayndirel`:3963,
  `*_Act`:4007), родитель `TplCharacters.xrg` (`*template_char`:1);
  посох `RpgWeapons.xrg` (`*weapon_staff_queen`:2426,
  `*weapon_unarmed_queen`:3037 orphan).
- Данные Steam (имена файлов): `Sbz1/Dialogues/Dlg_Aylindel.xrg`,
  `Sbz1/Anim/Anim_Druid.xrg`,
  `Sbz1/Models/Players/QueenAyndirel/Queen.xmd`.
- Миры: ../../analysis/work/muse-units/worlds/ayndirel.json
  (Celenheim 189/314 + скрипты 186/208/223/304/322; Csl01 33;
  Csl02 54); census
  ../../analysis/work/ai/census-managed-current.json → Templates.
- Функции: `GC:0x1008F300` (парсер AI_TYPE),
  `GC:0x10091860` (ctor Zap), `GC:0x100A2C40` (враг/команды);
  сообщения `0x100B/0x100C/0x100D/0x111/0x30/0x1017` — см.
  ../../analysis/gameplay/character.md, ai-behaviours.md.
- Общее ядро: nightcrawler.md (без перепроверки); оружие и
  флаги: ../../analysis/gameplay/ai.md.
