# Feticia — бонусный персонаж тьмы (только игрок)

> Спецификация поведения оригинала для ремейка. Первичные данные (шаблоны, кампания, census) проверены самостоятельно по локальным копиям registry; общее ядро/бой/восприятие взяты из готовых разборов (ссылки ниже) без повторного аудита. NPC-варианта нет: единственный назначенный шаблон — управление игроком.

## Кто это

Женский бонусный персонаж тёмной кампании (`CHARACTER Feticia`, модель `players\feticia\feticia`). Открывается золотом (GOLD ≥ 13000) и играется только человеком: ни `Ai_*`, ни `Ch_*`, ни Vatar-варианта нет (подтверждено grep по копиям registry, пустым census и `worlds/feticia.json = []`). Вооружена только бесконечным ракетомётом; другой экипировки нет.

Реиспользованные активы, явные в шаблоне: анимации `Anim_boarrider`, реплики `Dlg_Huntress`.

## Матрица вариантов

| Вариант | Родитель | Команда |
|---|---|---|
| `player_feticia` | `template_char` | 1 (тьма) |

Источник: `TplCharacters.xrg:1137-1180`. Других назначенных шаблонов нет.

### player_feticia

- `classname template_char` (не `template_ai`): NPC_AI не определён — только управление игроком.
- Команда: в файле два ключа подряд, `*team 0` затем `*team 1`. Эффективное значение — **вывод: 1** (второе значение; согласуется с тёмной кампанией; семантика дубликатов точечно не установлена).
- HP 5000/5000, мана 300/300, реген 4/0.1 с/задержка 3 — один в один как у `player_9320`, светлого золотого бонуса.
- Скорости и физика — наследованы от `template_char` без переопределений: 8/8/15, ширина 13, рост 28, присед 16, шаг 23.5, трение 0.8. Единственный override: `phys_swim_height 47` (база 41).
- Уязвимости/защита — дословно блок `player_9320`: голова ×2, ноги ×0.25, руки ×0.5, `damage_factor_other All=0.5`, защиты по классам брони 0.0–0.8, `protection_factor_other All=0.5`.
- Камера: stand 0,0,52; crouch 0,0,40; behind 0,−20,−100; shoulder 10,−8,5; face 5,5,5.
- `ai_type Character` наследуется от `template_char`, но без `template_ai` автономного поведения не даёт — остаток базового шаблона, не ИИ.

## Оружие: weapon_rocketlauncher

Источник: `RpgWeapons.xrg:1835-1856`, родитель `template_weapon_crossbow`.

- Класс арбалета, `itemtype 0x17`, `damagetype explosive`, модель `weapons\RocketLauncher`.
- Флаги `aiming+autoreload+keepaftermission` — **нет** `needammo` и `autoaim` (у родителя оба есть). Вывод: бесконечные ракеты, только ручное прицеливание; расход отсутствует, т.к. `Item::Activate` тратит боеприпас лишь при `needammo` ([rpg.md](../../analysis/gameplay/rpg.md)).
- `linkeditemtypes 0x130` — боеприпаса с таким типом в `RpgAmmo.xrg` нет (проверен весь файл); нечему тратиться.
- Выстрел: `spawn projectile_rocket`, дальность 512, скорость 400, разброс 0, перезарядка 0.8 с (`wait` через `0x1031`), урон 100 `pierce+blockable`, `impactforce 50`, звук `dem_expl18c`.
- Определение `projectile_rocket` в локальных копиях отсутствует (`TplProjectiles.xrg` не скопирован): урон/радиус взрыва — **не установлено**.
- Анимации атаки/перезарядки — от родителя-арбалета (`animlist:182-192`).

## Поведение

Автономного ИИ нет — активация, восприятие, Survive/Explore/Engage, выбор цели, патруль, застревание, блок/уклонение/таунт к юниту неприменимы. При игре за Feticia действуют общие механики персонажа игрока:

- движение/физика/камера — [character.md](../../analysis/gameplay/character.md), [physics.md](../../analysis/gameplay/physics.md);
- тик персонажа, применение оружия, `wait`, экипировка — [rpg.md](../../analysis/gameplay/rpg.md);
- ядро ИИ противников Feticia (не её самой) — [nightcrawler.md](nightcrawler.md).

Уникальное для юнита: скорости 8/8/15 при HP 5000 (танк со стандартной подвижностью), единственный слот экипировки — зелья, неубираемый после миссии ракетомёт (`keepaftermission`).

## Кампания (Campaign.xrg, проверено самостоятельно)

- Разблокировка: `*maxgoldaward 13000,feticia` (`:179`, секция `*campaigns/*dark`). Семантика из [game.md](../../analysis/gameplay/game.md): GOLD ≥ 13000 открывает персонажа. Награды `character:feticia` нет — в отличие от `character:stonegnome` после `d_m13` (`:954`).
- Доступна в 18 тёмных испытаниях: `d_m2–d_m13`, `d_c1_1–3`, `d_c3_1–3` (`:785–1056`). Исключения: `d_m1` (только assassin), `d_c2` (только bombardier, Highvalley). В светлой кампании отсутствует.
- Слоты (`*characters/*Feticia`, `:347`): только `itemslot0 0x106` (зелья).
- Стартовый набор (`*newgame_dark`, `:2044`): только `weapon_rocketlauncher`; магазин — он же + зелья здоровья 1–5 с гейтами `d_m2/d_m5/d_m7/d_m10/d_m12`. Брони и второго оружия нет никогда. Флага `*available 1` нет — заблокирована до награды.
- В `*newgame_gameplaytesting` (`:3050`) тот же набор, `*available` закомментирован.
- Мультиплеер: упоминаний в [multiplayer.md](../../analysis/gameplay/multiplayer.md) нет — **не установлено**, доступна ли.

## Размещения и Survival

- OBJECTATTRIBS-размещений нет: `worlds/feticia.json = []`, в census 148 миров совпадений нет, stage55 — 0. Степень доказательства: прямая (полный перебор источников).
- `SURVIVAL_ENEMIES`: во всех 12 волнах только `Ai_*/Ch_*` стандартных типов — Feticia отсутствует (подтверждено чтением всех `*survival_enemies`). Общий механизм волн — [game.md](../../analysis/gameplay/game.md); импульсы Survival (42 → `AI_AWARENESS=16000`) приняты по данным вызывающей стороны, не перепроверялись.
- Сценарных триггеров/импульсов для юнита нет.

## Ремейк (только специфичное, статический вывод)

- В `src` нет ни `feticia`, ни `rocketlauncher` (grep пуст); персонажи как данные отсутствуют в принципе (`DefaultCharacter = "Player_Paladin"` в [GameObject.cs](../../src/Reclave.Game.Server/GameObject.cs)). Бонусный ростер, разблокировка золотом и ракетомёт не реализованы.
- Особенности оригинала для сохранения (P15): бесконечные ракеты без самонаведения; дублирующийся `*team 0/1` трактовать как team 1.
- Runtime-проверка не выполнялась (только чтение).

## Предложенные проверки (не запускались)

1. Исходное: новая тёмная кампания, GOLD 12999. Trigger: набрать 13000. Ожидание: Feticia разблокирована и выбираема на `d_m2`.
2. Исходное: Feticia выбрана на `d_m5`. Trigger: открыть снаряжение. Ожидание: только ракетомёт + доступные по гейту зелья, без брони и второго оружия.
3. Исходное: миссия за Feticia, 50 выстрелов подряд. Trigger: стрельба без подбора боеприпасов. Ожидание: стрельба не прекращается (нет `needammo`), темп ~0.8 с, без автодоводки.
4. Исходное: завершённая миссия за Feticia. Trigger: следующая миссия. Ожидание: ракетомёт сохранён (`keepaftermission`).
5. Исходное: экран выбора на `d_m1` и `d_c2`. Trigger: список персонажей. Ожидание: Feticia недоступна (assassin-only / bombardier-only).

## Источники

- `TplCharacters.xrg`: `template_char` (:1–80), `player_feticia` (:1137–1180), `player_9320` (:1092–1136, эталон сравнения).
- `Campaign.xrg`: `:179` maxgoldaward, `:347` слоты, `:785–1056` испытания, `:954` награда stonegnome (контраст), `:2044` newgame_dark, `:3050` gameplaytesting.
- `RpgWeapons.xrg`: `:1835–1856` ракетомёт, родитель `template_weapon_crossbow`.
- `RpgAmmo.xrg`: типа `0x130` нет (весь файл).
- Отсутствие: `Tpl_AICharacters.xrg`, `TplChallenge.xrg`, `TplVatar.xrg`, `RpgVatar.xrg` (grep пуст); `analysis/work/ai/census-managed-current.json` (148 миров, 0 совпадений); `analysis/work/muse-units/worlds/feticia.json` (`[]`); stage55 (0).
- Общее: [nightcrawler.md](nightcrawler.md), [stonegnome.md](stonegnome.md) (паттерн бонусного персонажа), [ai.md](../../analysis/gameplay/ai.md), [rpg.md](../../analysis/gameplay/rpg.md), [game.md](../../analysis/gameplay/game.md), [character.md](../../analysis/gameplay/character.md).
