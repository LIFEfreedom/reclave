# DragonBat (драконья летучая мышь)

Летающий монстр команды −1 на **ядре и поведении Wraith** (камикадзе-пикировщик).
Несмотря на имя и диалог `Dlg_Wraith`, к боссу-дракону отношения не имеет: ядро —
Wraith (тип 1), поведение — Wraith (75), оружие — `weapon_wraith`. Живых вариантов
два (L0/L1), оба только NPC. Расстановок в игре нет: 0 инстансов в 148 мирах
managed-переписи и 0 в нативной (подтверждено полным перебором `OBJECTATTRIBS`
всех `.xw`; см. «Места»). Базовый `Ai_DragonBat` — шаблон без наследников
и без расстановок, не юнит.

Модель — `players\DragonBat\DragonBat` (явно в L0/L1), анимации —
`Anim_Vulture`, реплики — `Dlg_Wraith`, шлейф частиц `dragonbattrail` — только
у L0. В `TplChallenge.xrg`, `TplVatar.xrg`, `RpgVatar.xrg`, `Templates.xrg`,
`Sv.xrg`, `RpgAmmo.xrg` упоминаний нет (подтверждено поиском) — сюжетных,
Challenge- и player-вариантов нет.

Общее ядро/восприятие/сообщения — из [nightcrawler.md](nightcrawler.md),
рельсы и оружие дракона — из [dragon.md](dragon.md) (сюда неприменимы: другое
ядро). Поведение Wraith — из [ai.md](../../analysis/gameplay/ai.md#боссы)
(проверено исполнением прежним исследованием); здесь самостоятельно проверены
только первичные шаблоны, цепочка наследования и точечные отличия этого юнита
в коде ядра (дефолты счётчика камикадзе).

## Варианты

### Родители и цепочка (подтверждено реестром и `prepare_worlds.py`)

Родитель задаётся `*classname` (регистронезависимо). У L0/L1 —
`*classname ai_vulture`, т.е. реальный родитель — **`Ai_Vulture`**:
`Ai_DragonBat_L* → Ai_Vulture → template_char → character`. На
`Ai_DragonBat` не ссылается ни один `classname` в реестре (поиск — 0),
расстановок у него тоже нет: это **незадействованный базовый шаблон**,
а не родитель линейки (вывод из данных; замысел — не установлен).
Следствие: скорости 10 из `Ai_DragonBat` L0/L1 **не** наследуют, действует 7
от `Ai_Vulture`.

| Вариант | Родитель | AI_TYPE | Поведение | Личность |
|---|---|---|---|---|
| Ai_DragonBat (база) | template_char | Vulture (явно; ядро не меняет) | Vulture (явно) | — |
| L0 | Ai_Vulture | Wraith (явно) | Wraith (явно) | ключ отсутствует |
| L1 | Ai_Vulture | Wraith (явно) | Wraith (явно) | ключ отсутствует |

`Vulture` в фабрике ядер (`GC:0x100A7980`) ядро не пересоздаёт — только
`WRAITH/ZURANA/VATAR/DURZU/DURZUSPAWN/DRAGON` ([ai.md](../../analysis/gameplay/ai.md#где-живёт-ии)).
В DLL нет ни RTTI, ни функций, ни строк `Vulture` (поиск по 7439 строкам — 0;
есть `CAI_*_Wraith`); `ai_vulture` существует только как имя шаблона. Личность
в данных не задана нигде в линейке; для ядра Wraith её роль не зафиксирована.

### Прочность, оружие, скорости

| Вариант | HP | Оружие / урон | Скорость | Awareness | Особое |
|---|---|---|---|---|
| База | — (шаблон) | — | 10/10 (не наследуется) | 400 | эффекты wraithblack |
| L0 | 10 (`skill_unarmed 1.0`) | `weapon_wraith`, magic 10 → **10** | 7/7 (насл. `Ai_Vulture`) | 400 (явно) | `model1 dragonbattrail` |
| L1 | 10 (`skill_unarmed 1.0`) | то же → **10** | 7/7 (насл.) | **0** (явно) | без шлейфа |

Источник: `Tpl_AICharacters.xrg:3360-3455` (блоки трёх шаблонов),
`Tpl_AICharacters.xrg:3271-3307` (`Ai_Vulture`), слияние AI-ключей —
`census-managed-current.json → Templates`. Наследованные тактические веса
(одинаковы у L0/L1): `evade 8`, `charge 20`, `flank 10`,
`dodge/riposte/wait/standfast/taunt 0`, `ACTIVATIONTIME 20`, idle-звук 5/50,
`useflags switchweapon`.

Ступени L0/L1 **не** различаются прочностью: единственные отличия L1 —
`awareness 0` и отсутствие `model1`. Та же пара различий — у `Ai_Vulture_L0/L1`,
чьи резолвленные ключи census побайтово совпадают с DragonBat.

Оружие (`RpgWeapons.xrg:3822-3837`): класс `spheredamage`, `damagetype magic`,
`damage 10`, `force 5`, `hitradius 8`, `reloadtime 1`, `ai_type MELEE_WRAITH`,
звук попадания `Wra_atksml01`. Механика из [rpg.md](../../analysis/gameplay/rpg.md):
касание сферой при `wait = 0` — урон, затем `wait = RELOADTIME` (`GC:0x100C7420`).
Опечатка `HITRADUIS`/`HITRADIUS` на этот юнит не влияет: значение всё равно 8.

Физика (насл. `Ai_Vulture`): бокс 20/20/20/8, `flyer + ghost + nogravity`,
`no_shadow`, трение 0.8. Факторы урона/защиты свои не заданы — действуют
дефолты `template_char` (`TplCharacters.xrg:39-49`); магической защиты 0.5,
как у базы `Ai_Wraith`, нет. Эффекты: `damageeffect_wraithblack` /
`deatheffect_wraithblack`, `hidewhendead 1`. `*sound` пуст (явно), `spawn_sound`
нет — в отличие от `Ai_Wraith_L*` (`wra_entity`, `wra_spawn01/02`).

## Поведение: общее (ядро Wraith) и числа юнита

Общее — из [ai.md](../../analysis/gameplay/ai.md#боссы) и
[ai-navigation.md](../../analysis/gameplay/ai-navigation.md#летающие), здесь без
перепроверки; числа — из шаблонов выше.

- **Полёт и прохождение сквозь стены.** `phys_ghost` (бит `0x10000000`) +
  `nogravity` + `flyer`: летающий призрак, стены не держат. Поворот —
  `AI_MAXTURN`, дефолт 225°/с (ключ в шаблонах отсутствует).
- **Слепой и глухой.** Ядро переопределяет слоты видения/слуха; замечает цель
  в радиусе `AI_AWARENESS`, только если та атакует, стоит или бежит
  (> 4 ед./такт), — медленно идущего игрока не видит (`GC:0x100860E0`, слот
  29/v0x1D). Числа юнита: L0 — радиус 400; **L1 с awareness 0 сам не замечает
  никого** (вывод из условия радиуса; тот же паттерн у `Ai_Vulture_L1`).
  Радиус пробуждения всё равно ≥ 1024 (формула `Init`: `max(awareness²,
sight², hearing², 1024²)`).
- **Бой: пикирование сквозь цель.** Бродит в `AI_AREA` (ключ обязателен для
  Wraith, но в шаблонах отсутствует — задавался бы расстановкой; расстановок
  нет) и пикирует сквозь цель; урон — сферой 10 magic при касании.
  Обработчик оружия — `CAI_Weapon_Wraith` (vtable `GW`-адрес `101AD20C` —
  sic: адрес в `GameClasses.dll`, `GC:0x101AD20C`), спецслот `GC:0x1008ED40`.
- **Камикадзе — ОТКЛЮЧЁН отсутствием ключей (подтверждено кодом).** Ветка
  `GC:0x10086200` (слот 58/v0x3A): `if (attacks>0 && … && attacks-- == 1)` →
  смерть через `wraithtimer` тиков. Конструктор `GC:0x10085AC0` ставит оба
  поля в −1; ключей `AI_WRAITHATTACKS/AI_WRAITHTIMER` в шаблонах DragonBat
  (и Vulture) нет, в отличие от `Ai_Wraith_L*` (1 / 0.01). При −1 условие
  `> 0` ложно всегда: юнит **не** умирает после ударов. Замысел (фоновые
  летуны vs недописанные данные) — не установлен.
- **Появление/активация/токены/сообщения.** Общие механизмы — см.
  [nightcrawler.md](nightcrawler.md#общее-поведение-движок-и-числа-юнита);
  специфики у юнита нет, расстановок с `WaitSpawn`/импульсами не найдено.
- **Команда −1** (насл.): враги — все, кроме −1. Переопределений `TEAM` на
  картах нет (нечего переопределять — 0 инстансов).

## Места, триггеры, сценарии

Не найдены. `worlds/dragonbat.json` пуст (`[]`), сводка: 0 миров / 0 инстансов
из 148; в нативной переписи только 3 упоминания — имена самих шаблонов.
Степень доказательства: сильная (исчерпывающий перебор), но ограничена
мирами в `Sbz1/Worlds` на момент снятия. Для сравнения: настоящее ядро Wraith
расставлено в `Mansion_of_Dreams_I/II`, `Zuranas_Mansion`, `Deserted_Temple`,
`Ark_Moor_L` ([ai.md](../../analysis/gameplay/ai.md#боссы)) — там стоят
`Ai_Wraith_L*`, не DragonBat. Связи с `The_Guardian` (дракон) по скриптам/
именам нет (`worlds/dragon.json` упоминаний «bat» не содержит).

## Ремейк и ошибки оригинала (только специфичное)

- **Ремейк структурно не готов (ожидаемо).** Поиск по `src/` — кода DragonBat
  нет; есть только enum `Wraith = 75`
  ([AiConfiguration.cs](../../src/Reclave.Game.Server/AI/AiConfiguration.cs))
  и маппинг `WRAITH => 7`
  ([AiWeaponRules.cs](../../src/Reclave.Game.Server/AI/AiWeaponRules.cs)).
  Ядра Wraith/Dragon/Durzu и их бой план относит к 5.8
  ([stage-5-5-ai-combat-script.md](../../docs/plans/stage-5-5-ai-combat-script.md#33-34,76)).
  `SphereDamage` в ремейке уже читает `HITRADIUS` ([rpg.md](../../analysis/gameplay/rpg.md)) —
  для этого юнита эквивалентно оригиналу (8). Наличие enum/map ≠ parity.
- **Незадействованный базовый шаблон.** `Ai_DragonBat` (скорость 10, диалог,
  эффекты) не является родителем L0/L1 — те наследуют `Ai_Vulture` (скорость
  7). Подтверждено данными; баг копипасты или замысел — не установлено.
  Решение по Р15 не принято — требуется вердикт: чинить цепочку (скорость 10)
  или зафиксировать 7 как фактическое поведение. Статический вывод, без
  runtime-проверки.
- **Отсутствие ключей камикадзе** — подтверждённое кодом следствие (юнит
  бессмертен по счётчику), но не обязательно баг: возможно, так задуманы
  «долгоживущие» летуны. Та же картина у Vulture.
- Общие Р15 (выбор оружия, DETECTED, Explore-токены, `HITRADUIS`) — см.
  [nightcrawler.md](nightcrawler.md) и [ai.md](../../analysis/gameplay/ai.md#странности-оригинала);
  здесь не перепроверялись.

## Предложенные проверки (не запускались)

1. **Пикирование L0.** Спавн `Ai_DragonBat_L0` с `AI_AREA`, игрок бежит в
   радиусе 400 → летун замечает и пикирует сквозь цель; касание — 10 урона
   magic, повторное касание не раньше `reloadtime 1`.
2. **Нет самоликвидации.** L0 после попадания по цели продолжает бой
   (счётчик −1); контроль: `Ai_Wraith_L0` в тех же условиях умирает
   на последнем такте перезарядки, примерно через 1 с (attacks 1, timer 0.01;
   уточнение 5.8 в [wraith.md](wraith.md)).
3. **L1 слеп.** `Ai_DragonBat_L1`, игрок бежит/стоит в радиусе 400 → реакции
   нет (awareness 0); тот же L1 после получения урона просыпается общей
   механикой.
4. **Медленный шаг невидим.** Игрок медленно идёт мимо активного L0 →
   обнаружения нет (`GC:0x100860E0`, порог > 4 ед./такт).
5. **Сквозь стену.** L0 между игроком и целью разделены стеной → полёт
   напрямую сквозь геометрию (ghost), без обхода.
6. **Шлейф.** У L0 виден эффект `dragonbattrail`, у L1 — нет (различие
   `model1`).

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg`: `Ai_DragonBat` (:3360–3400),
  `Ai_DragonBat_L0` (:3402–3428), `Ai_DragonBat_L1` (:3430–3455),
  `Ai_Vulture` (:3271–3307), `Ai_Vulture_L0/L1` (:3309–3358),
  `Ai_Wraith`+`Ai_Wraith_L0` (:3088–3172); `RpgWeapons.xrg:3822-3837`
  (`weapon_wraith`); `TplCharacters.xrg:1-49` (`template_char`).
- Переписи: `analysis/work/ai/census-managed-current.json → Templates`
  (резолв ключей), `→ Worlds` (0 инстансов); `census-native-current.json`
  (0 расстановок); `analysis/work/muse-units/worlds/dragonbat.json` (`[]`),
  `world-summary.json`, цепочки — `prepare_worlds.py:chain`.
- Код: фабрика ядер `GC:0x100A7980`, разбор ключей Wraith `GC:0x10085930`
  (слот 77), дефолты −1/−1 `GC:0x10085AC0`, счётчик камикадзе `GC:0x10086200`
  (слот 58), детект `GC:0x100860E0`, сфера урона `GC:0x100C7420`, поведение
  `GC:0x10075F50` (IsValid), vtable `GC:0x101ABF5C`; жено-классы
  `CAI_Core/Behaviour/Weapon_Wraith` — `GameClasses.dll.vtables.tsv`.
- Общие разборы: [ai.md](../../analysis/gameplay/ai.md),
  [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md),
  [ai-navigation.md](../../analysis/gameplay/ai-navigation.md),
  [rpg.md](../../analysis/gameplay/rpg.md), [sounds.md](../../analysis/gameplay/sounds.md),
  [nightcrawler.md](nightcrawler.md), [dragon.md](dragon.md).

Легенда: «подтверждено» — оригинальный шаблон/перепись/декомпилят;
«вывод» — следствие из них; «не установлено» — данных нет.
 norifan 512 chars? no.
