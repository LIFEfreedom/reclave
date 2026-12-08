# Archer (лучник)

Светлый стрелок, команда 0. Только NPC под ИИ — во всех 34 расстановках
(6 миров). Игровых (player) вариантов линейки `Ai_Archer` нет; управление
игроком — отдельные шаблоны `player_archer*` (см. ниже).

Модели — `Models\Players\Archer`: `Archer.xmd` (L0), `ArcherA1–A3.xmd`
(подтверждено каталогом Steam). CHARACTER: `Elven Archer/Marksman/Elite
Archer/Hunter`. Анимации `Anim_Archer`, реплики `Dlg_Archer` (файлы есть
в Steam; содержимое не разбиралось). Базовые `Ai_Archer`, `template_char`
и `character` — не юниты.

## Варианты: родители и ИИ

| Вариант | Родитель | AI_TYPE | Поведение |
|---|---|---|---|
| Ai_Archer | template_char | Character (насл.) | Survive (умолч.) |
| L0–L3 | ai_archer | Character (насл.) | Survive (умолч.) |
| template_sniper | ai_archer | Character (насл.) | Engage (явно) |
| Ch_Sniper1–6 | template_sniper | Character (насл.) | Engage (насл.) |
| Ch_Huntress_1/1b | ai_archer | Character (насл.) | Survive (явно) |
| player_archer* | template_archer | нет ключа | игрок, не ИИ |

Источник: `Tpl_AICharacters.xrg` (`Ai_Archer`, строки ~274–463 локальной
копии), `TplChallenge.xrg`, `TplCharacters.xrg`; слияние подтверждено
census → `Templates` (все пять `Ai_Archer*`: `CoreType Character`,
`Behaviour Survive`). Личности нет ни в одном шаблоне → Normal.

## Варианты: прочность и оружие

| Вариант | HP | Дальнее | Кинжал |
|---|---|---|---|
| Ai_Archer_L0 | 60 | light crossbow, 35 | short, 10 |
| Ai_Archer_L1 | 110 | dwarven crossbow, 40 | long, 20 |
| Ai_Archer_L2 | 160 | long bow, 70 | curved, 30 |
| Ai_Archer_L3 | 320 | burst bow, 100 | curved, 30 |
| sniper (Ch) | 60 | special crossbow, 40 | нет |
| Huntress (Ch) | 60 | нет | нет |

Урон за выстрел/удар = `DAMAGE × skill`: L0 болт 24.5, L1 34, L2 70,
L3 150; кинжалы 7/20/37.5/45. Типы `pierce/sniper/stab+blockable` —
блокируются щитом (общий код, `rpg.md`).

### Ai_Archer_L0, Ai_Archer_L1, Ai_Archer_L2, Ai_Archer_L3

- L0: skill 50, aimbonus 2, maxspeed 6.75. Единственная L1-расстановка —
  `corat_ch2`; L0 — 5 шт. в `Celadia_Village_D`.
- L1: skill 70, aimbonus 5, maxspeed 7.0, магазин 2 (dwarven).
- L2: skill 80, aimbonus 8, maxspeed 7.5, лук (два режима по боеприпасу).
- L3: skill 90, aimbonus 10, maxspeed 7.75, HP 320. Самый массовый: 18 шт.
- Общее линейки (явно в `Ai_Archer`): evade 5, jump 18, charge 25,
  dodge/riposte 15, wait/standfast 5, flank 25, tauntchance 10.
  `ai_hitratio` закомментирован (намерения 40/60/80/100) → действует 100.
- Боеприпасы наследуются из `rpgobject` `template_char`: 120 болтов +
  120 разрывных стрел (вывод о слиянии; согласуется с очистками `item_none`
  у осадных лучников и `DROPITEM` болтов).

### Challenge-варианты (`TplChallenge.xrg`, подтверждено данными)

- `template_sniper` + `Ch_Sniper1–6`: Engage, `AWARENESS 2000`,
  `SIGHT 2000` (вне шкалы 0–100 — фактически всегда видит в радиусе,
  вывод по формуле броска), `ONSTART_PAUSE 1`, skill 40, aimbonus 20,
  `weapon_crossbow_special` (дальность 4096, разброс 0, перезарядка 3 с,
  магазин 1000), `hidewhendead`. События: спавн открывает дверь и путь,
  смерть рестартует путь и платит игроку 10 (`0x1014`).
- `Ch_Huntress_1/1b`: Survive, skill 1, `DESTROYTIMER 15`, оружия нет
  (ближний бой — presumably безоружный, не установлено).
  Размещение в миссиях Challenge не проверялось.

### Player-варианты (управление игроком, ИИ нет)

`player_archer`, `player_archerA1–A3` (`TplCharacters.xrg`): модели
`Huntress…A3` (не `Archer`!), бег 9, прыжок 15, `bow_sniper` +
`crossbow_heavy` + `curved dagger`, стрелы sniper/grenade/fire.
Ключей `NPC_AI`/поведения нет — автономного ИИ не назначать.

## Активация, восприятие, отношения, цель

Общее ядро — из `nightcrawler.md`/`analysis/gameplay/ai.md`; числа юнита:

- Появление: `FLAGS WaitSpawn` у 28 из 34 (живут с загрузки: оба
  `trg_arch_ch`, `sewsnip1`, `LuckArch1/2`, `SeigeArch1/2`). Механика
  `0x100B` общая (`GC:0x101462A0`); `SPAWN_ANIM` нет → появление без анимации.
- Активация: радиус `max(48, 1000, 500, 1024)` = 1024; `ACTIVATIONTIME 20`
  (насл.). Ключи `AI_ACTIVATIONRANGE` у 9 инстансов не действуют (перетирает
  `Init`, общее). Состояния 0–4, токены погони/боя общие.
- Восприятие: 50/50/50, дальности 1000/500, FOV 135 — умолчания.
  Оверрайды: `sewsnip1` FOV 100/sight 500; `GateArc01` hearing 350;
  `Archer003` awareness 300; `ArchWayStop*` hearing 128/awareness 32;
  `TrapArca*` hearing 100; Mines sight 400–600/hearing 400.
- Отношение: команда 0 → враги все, кроме 0 и −2 (`GC:0x100A2C40`).
  `GateArc01` явно `TEAM 0` + три `AI_FRIEND` (избыточно, команда та же).
- Цель: ближайший замеченный чужой, переоценка каждые 10 тактов
  (общее, `GC:0x10079FD0`).

## Поведения и личности в мирах

Распределение 34 инстансов (census `Behaviour`, сходится с ключами):
Survive 13, Hold 16, Patrol 5. Berserker — 5 (`Accrer`, `ArchWayStop1/2`,
`AutoBower`, `Arch02` из Wilderness_II); остальные Normal.

- Survive (`GC:0x1007FA80`): блуждание; бой — через личность.
- Hold (`GC:0x1007D880`): «турели» `maxdist 0` (оба `trg_arch_ch`,
  `roof_sni1_ch`), поводки 8 (`LuckArch*`), 128 (`GateArc01`), 512
  (`TownArch1`), без поводка (`Picky1`, `Arch01`, `Arch02`).
- Patrol (`GC:0x1007E970`): `roof_pat1_ep`, `Archer001/003EP`, `Arch3EP`,
  `Arch02EP` — все пути существуют (`PathStatus: engine_path`).
- Пауза: `roof_sni1_ch` (`ONSTART_PAUSE` + `ONENEMYSPOTTED_RELEASE`) стоит
  до первого замеченного врага. Присед-импульс 22 при разборе ключей:
  `roof_sni1_ch`, `sewsnip1`, `arch4/5_ch` (защёлка стойки, поведение идёт).
- `ONSTART_AGGRESSIVE` (импульс 36: бить замеченного не двигаясь):
  `TrapArca1/2`, `ArchaPal/Knit`, `AutoBower`, `Arch2`.

## Дальний бой

Механика общая (`ai.md`); точечно открыт `GC:0x100941D0` (Bow v0D):
годность лука зависит от связанных стрел (коды 6/8/7/9 полностью не
расшифрованы). Стартовое оружие — дальнее (баг «тип как индекс» здесь
безвреден: индекс 32/33 вне списка → fallback на первое годное, `item0`).

- Engage с дальним: в досягаемости — стоять и стрелять; вне — погоня.
  Стрелки дистанцию не держат и укрытий не ищут (общее).
- Порог выстрела Normal 25–75; точность копится (`GC:0x10090B80`), по
  неподвижной +`AIMBONUS` (ключ в секунду, ×0.05 за такт: L3 10 → 0.5).
  `GateArc01` явно `HITRATIO 50` — каждый второй выстрел нарочно мимо.
- Баллистика лука/арбалета: g 1.2 (1.8 у разрывных), натяг до 150
  (`GC:0x10096870`); стрелы по приоритету SNIPER > EXPLOSIVE > FIRE >
  BURST. Поэтому `LuckArch*` (sniper-стрелы), `ArchWayStop*`/`TownArch1`
  (fire 60), `archo1` (grenade 5) стреляют особыми, остальные — burst.
- `switchweapon`: в ближнем бою → кинжал (0.3/10 тактов), в погоне с
  кинжалом → обратно дальнее. `AI_USERANGED`/`AI_MAXSHOOTINGRANGE` нет.
- Не установлено: учитывает ли ИИ дальность оружия 1024 (burst 1024,
  heavy 2048, special 4096) и требует ли LOS на выстрел. Дистанция
  открытия огня, вероятно, задана восприятием (sight 1000 ≈ 1024) — вывод.

## Ближний бой и защита

Кинжал `MELEE_DAGGER`: max = полширины цели + 64, min = +24; в зоне —
бросок `SKILL²/10⁴`. Атаки `melee_attack0–10` (`animlist:48…`), комбо
множители закомментированы → ×1 (баг `__ftol2` не бьёт). Щита нет →
блока нет; Normal/Berserker блокируют только со щитом. Уклонение —
общее (слот 45); Berserker не уклоняется. Таунт: шанс 10/200 раз в
10 тактов в WAIT при d > 100.

## Урон, смерть, исчезновение

- Входящий: `damage_factor` как у всех (голова ×2, ×4 снайперским L0/L1
  и ×3 L2/L3; ноги ×0.25, руки ×0.5); защита растёт по ступеням (огонь
  0→0.3, рубящий 0→0.7 в зависимости от брони). Формула общая.
- Смерть (`GC:0x1014FC80`): `DEATHANIMS` наследованы, реплика 27,
  труп через 400 тиков, `0x12B`. `DROPITEM`: болты 20 (Celadia L0/L1),
  fire/sniper-стрелы, зелья, монеты — по инстансам.
- Событийные связки смерти: `SeigeArch1/2` → `0x110;SE1/2_Stop;1` +
  `0x30;SeigeArch*_1;0` (останов осадной машины и снос сменщика);
  `arch5_ch` → `0x30;arch5_trg;0`. `ON_INJURED → 0x111;себе;0` у Mines и
  `TrapArca*`: сброс сценарного блока + активация.

## Места в уровнях и сценарии

Присутствие — цепочки шаблонов (сильно). Связки триггер→путь — по именам
(средне; сами триггеры/пути вне выборки `archer.json`).

- Celadia_Village_D (6): `corat_ch2` (L1, единственный) шлёт
  `0x30;corat_ep2;1` при spotting; `roof_pat1_ch` патруль (HP 80, скорость
  3); `roof_sni1_ch` турель на паузе; `sewsnip1` турель с узким зрением.
- Iellon_Outpost_D (2): `GateArc01` (Hold 128, друзья, hitratio 50,
  +20 болтов); `archo1` (чистый Survive + 5 гранат-стрел).
- Mines_of_Ungard (3): снайперские гнёзда; `arch2_ch` без поведения
  (Survive) сносит `arch2_ep` при spotting.
- the_great_wall (16): засада `TrapArca*`, `Accrer`, `LuckArch*` (живут
  с загрузки), `ArchWayStop*` (Berserker, crouch-on-spawn, `0x110` при
  ранении), `TownArch1`, `ArchaPal/Knit` (dwarven/heavy арбалеты),
  разоружённые `SeigeArch*` (`ITEM0/1=item_none`, вывод: без оружия),
  `AutoBower` (турель-автострелок, repeating crossbow), `Picky1`.
- Wilderness_I (3): два патруля (один с awareness 300) + Hold с
  игнорируемым `AI_PATH`. Wilderness_II (4): Survive-агрессор, патрули
  (`Arch02` Berserker), Hold `Arch01`.

## Ремейк, ошибки оригинала, Р15

Статика, runtime не запускался.

- Своего кода лучника нет (поиск `Archer` по `AI/` — 0). Общее:
  `AiConfiguration.cs` (AimBonus/HitRatio/SwitchWeapon),
  `AiWeapon.cs`, `AiWeaponRules.cs` (`BowAim`, g 1.8 для ammoKind 8).
  Паритет не объявляется.
- Баг стартового оружия безвреден для лучников (первое и есть дальнее).
  Смена по наименьшему типу: при пустом колчане mode 0 → кинжал —
  разумно. Повторять баг «тип как индекс» нельзя (Р15).
- Общая правка памяти DETECTED (бит `0x10` вместо `0x80`) касается и
  наведения лучников. Других подтверждённых багов у лучника нет.
- Сохранённые странности: закомментированный `hitratio` (хотели
  40–100, действует 100); `SIGHT 2000` у Challenge-снайпера; двойное имя
  `trg_arch_ch`; недействующие `AI_ACTIVATIONRANGE`; избыточные
  `ITEM0=weapon_bow_burst` у `TrapArca*` и `TEAM 0` у `GateArc01`.

## Предложенные проверки (не запускались)

1. GateArc01: обстрел игрока → каждый второй выстрел уходит мимо
   (hitratio 50); союзники-паладины не атакуются.
2. AutoBower: игрок в радиусе → огонь без движения и без погони
   (aggressive + Berserker); вблизи — переход на кинжал.
3. TrapArca: ранение → `ON_INJURED` self-0 (поведение продолжается);
   смерть не роняет осадную машину (нет ON_DIE).
4. SeigeArch1: урон → `SE1_Stop` + снос `SeigeArch1_1`; сам безоружен
   (проверить отсутствие выстрелов).
5. roof_sni1_ch: до spotting стоит на паузе в приседе; заметил → пауза
   снята, ведёт огонь с турели.
6. archo1: при наличии гранат-стрел первые выстрелы — взрывные
   (приоритет SNIPER > EXPLOSIVE > FIRE > BURST).

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg` → `Ai_Archer/L0–L3` (~274–463);
  `TplChallenge.xrg` → `template_sniper`, `Ch_Sniper1–6`,
  `Ch_Huntress_1/1b`; `TplCharacters.xrg` → `template_char`,
  `template_archer`, `player_archer*`. Копии: [work](../../analysis/work/)
  `muse-units/registry/`.
- Оружие: `RpgWeapons.xrg` → `weapon_crossbow_light/dwarven/heavy/`
  `repeating/special`, `weapon_bow_long/burst`, `template_weapon_dagger`
  + три кинжала; `RpgAmmo.xrg` → болты `0x110–112`, стрелы `0x120–124`.
- Расстановки: [archer.json](../../analysis/work/muse-units/worlds/archer.json)
  (34 инстанса, 6 миров); слияние: [ai](../../analysis/work/ai/)
  `census-managed-current.json` → `Templates`, `Worlds[].Ai`.
- Механика: [ai.md](../../analysis/gameplay/ai.md) (ядро, выбор оружия, лук),
  `ai-behaviours.md` (Survive/Hold/Patrol/Engage, импульсы),
  `rpg.md` (лук/боеприпасы/урон), `character.md` (появление/смерть).
- Функции: `GC:0x100941D0` Bow v0D (открыта точечно), `GC:0x10090CC0`
  Ranged v0D, `GC:0x10094270` CrossBow v08, `GC:0x1007A9A0` Engage,
  `GC:0x1007D880` Hold, `GC:0x1007E970` Patrol, `GC:0x10096870` баллистика,
  `GC:0x10090B80` точность, `GC:0x101462A0` появление,
  `GC:0x1014FC80` смерть, `GC:0x100D3390` SendDamage.
- Оригинал (Steam, не копировать): `Sbz1/Models/Players/Archer/`,
  `Sbz1/Anim/Anim_Archer.xrg`, `Sbz1/Dialogues/Dlg_Archer.xrg`.
- Ремейк: [AiConfiguration.cs](../../src/Reclave.Game.Server/AI/AiConfiguration.cs),
  `AiWeapon.cs`, `AiWeaponRules.cs`, `AiCore.Combat.cs`.

Легенда: «подтверждено» — данные/функция/бинарь; «вывод» — следствие без
прямого теста; «не установлено» — проверить не удалось.
