# Engineer (гном-инженер)

Светлая сторона, команда 0. Линейка NPC: база `Ai_Engineer`
плюс ступени L0–L3; Challenge-вариант `Ch_Engineer_L3`;
игровые `player_engineer*` — управление игроком. CHARACTER:
`Engineer` (база), `Gnome Apprentice/Engineer/Experimentist/
Overseer` (L0–L3). Модель `players\Engineer\Engineer`
(L0), `EngineerA1/A2/A3` (L1–L3), анимации `Anim_Engineer`,
реплики `Dlg_Engineer` (все три подтверждены в Steam:
`Dialogues/`, `Anim/`, `Models/Players/`).

Базовые `Ai_Engineer`, `template_engineer`, `template_char` —
не живые юниты; исключение — один инстанс базы в `Csl02.xw`.

## Варианты

Родитель всех ступеней — `Ai_Engineer`; его родитель —
`template_engineer` → `template_char` → `character`
(подтверждено `TemplateChain` в `engineer.json`).

### ИИ-ядро и поведение (все ступени)

| Ключ | Значение | Откуда |
|---|---|---|
| AI_TYPE | Character | насл. `template_char` |
| AI_BEHAVIOUR | Survive | default (ключа нет) |
| AI_PERSONALITY | Normal | default (ключа нет) |

Подтверждено census: `CoreType Character`,
`Behaviour Survive` у всех пяти шаблонов. Ядро базовое
(тип 0), особых ядер/поведений нет.

### Ai_Engineer (база)

HP 80; прыжок 18, присед 19; evade 5; веса 25/5/15/2/25/15
(charge/dodge/riposte/wait/standfast/flank), taunt 20.
Без оружия в слотах (только скиллы 0.5/0.4/0.3/0.5/0.5/0.5).
Один инстанс в `Csl02.xw` (объект 41, `AI_ONSTART_PAUSE 1`,
без имени) — вероятно тестовая карта (вывод).

### Ступени L0–L3

| Ступень | HP | Молот / урон | ai_skill |
|---|---|---|---|
| L0 | 80 | light 50 / 15 | 10 |
| L1 | 130 | mace 80 / 40 | 40 |
| L2 | 180 | maul 90 / 63 | 60 |
| L3 | 360 | battle 100 / 80 | 80 |

Урон = `DAMAGE × skill_hammer` (0.3/0.5/0.7/0.8);
формула общая (`GC:0x100D3390`, см. `nightcrawler.md`).
Тип `crush+blockable` — блокируется щитом (общий код).

| Ступень | Скорости | Веса приёмов |
|---|---|---|
| L0 | max 7.2, evade 5 | 25/5/15/2/25/15, taunt 20 |
| L1 | max 7.3, evade 5 | 30/5/15/1/15/20, taunt 30 |
| L2 | max 7.4, evade 5 | 30/5/10/0/10/25, taunt 25 |
| L3 | max 7.5, evade 6 | 30/10/4/0/8/25, taunt 20 |

Порядок весов: charge/dodge/riposte/wait/standfast/flank.
`ai_aimbonus` 1/3/6/10; `ai_hitratio` закомментирован →
действует 100 (как у лучника). `SPEED_FORWARD` наследован
8, инстансы обычно ставят 6. Кинжал в инвентаре без слота:
short (L0/L1), long (L2/L3); щит `buckler` только у L3.
Таунт L0 наследован от базы (в блоке L0 ключа нет).

Входящий урон: голова ×2 (×3/×4/×3/×3 от Sniper — L1
с ×4 выбивается, квирк данных), ноги ×0.25, руки ×0.5;
защита от рубящего 0/0.2/0.4/0.6 по ступеням.

### Ch_Engineer_L3 (`TplChallenge.xrg`)

HP 150, maul + `weapon_crossbow_heavy` + `shield_round`,
скиллы 1.0/0.9/0.8/1.0/1.0. Веса наследованы от базы.
Единственный инженер с `ai_useranged 160`, skill 50,
aimbonus 10, maxspeed 7.6. Расстановок в 148 мирах нет
(поиск по `engineer.json` — 0; где играется — не установлено).

### player_engineer, A1–A3 (`TplCharacters.xrg`)

Управление игроком: ключей NPC_AI нет (подтверждено
чтением блоков) — автономного ИИ не назначать.
Нагрузка: `hammer_battle` + `crossbow_heavy` +
`bomb_normal` + `shield_blade`; модели A1/A2/A3.
В `TplVatar.xrg`/`RpgVatar.xrg` инженеров нет.

## Общее поведение и числа юнита

Ядро Character, восприятия и токены — общие, разбор в
`nightcrawler.md` и `analysis/gameplay/ai.md` (не перепроверялись).
Числа инженера: зрение/слух/рассудок 50/50/50,
дальности 1000/500, FOV 135, awareness 48 — всё default,
в шаблонах переопределений нет (подтверждено census).
Команда 0: враги — все, кроме 0 и −2 (`GC:0x100A2C40`).

Поведения по инстансам (48 шт., 9 миров): Survive 39
(включая труп SpawnDead), Patrol 3, Hold 6. Личности:
Berserker 7, Passive 1 (`hunted1_ch`), явный Normal 1,
остальные Normal по умолчанию.

## Бой

- Ближний: молоты `MELEE_HAMMER`, кинжалы `MELEE_DAGGER`.
  Точные min/max молота точечно не проверены
  (не установлено; общий рейтинг `GC:0x10093140`).
- Дальнее — только оверрайдами инстансов: `bomb_4`,
  `bomb_normal`, `bomb_elm5gob` (150 шт), `firebottle_6`,
  `crossbow_dwarven`. Обработчики общие: бомба —
  `RANGED_BOMB` (min 0, до 600 + перепад), арбалет —
  баллистика; `RANGED_MOLOTOV` отдельного класса в списке
  `CAI_Weapon` нет (вывод: общий Ranged).
- Урон снарядов бомб/бутылок — не установлен
  (`TplProjectiles.xrg` вне локальных копий).
- Патроны: слияние `rpgobject` (вывод, общий с `archer.md`):
  120 болтов наследуются из `template_char`; бомбы тратят
  `numitems` (`needammo+consume`).
- Стартовое оружие — баг «тип как индекс» (общий, Р15):
  молотовые нагрузки держат молот; бомбовые инстансы
  (напр. `Knight001`) — бомбу (вывод по оценкам 0/0).
  Смена — наименьший ITEMTYPE; `switchweapon` у всех.
- Щит есть только у L3 (`buckler`) и оверрайдов (`targa`
  у `HouseOwner`, `round` у Ch): блок рейтингом 100 по
  общим правилам; Berserker-инстансы не блокируют.
- Таунт ненулевой у всех ступеней (20–30) — в отличие
  от ползуна, насмешки в WAIT возможны (вывод).
- Смерть общая (`GC:0x1014FC80`): `DEATHANIMS` наследованы,
  труп 400 тиков. `DROPITEM`: зелья, монеты, `pickup_key_wood`,
  `pickup_gp_flint`, `pickup_key_rusty_zale` — по инстансам.

Наблюдаемые звуки (уровень шлёт явно): `ge_engineer021/022/
026/075/128/013/083`, `eng_aisurp`, `eng_aichar`,
`co_engineer002` (подтверждено данными путей).

## Места и сценарии (сильная степень — TemplateChain)

- Celadia_Village_D (10): `1steng` живой с загрузки
  (Patrol `ennepat`, `ON_INJURED → 0x111;1steng;11;$player` —
  делать врага из игрока); `smedeng_ch`/`seceng` на паузе;
  `sewamb1/2` взаимные друзья; `rolorpa` делит имя с
  паладином L0 — триггер `mrc_hnt_tr` спавнит обоих (квирк).
- Csl02 (1): голый `AI_ENGINEER` на паузе.
- Divided_City (1): `hunted1_ch` — жертва (Passive, HP 10,
  пауза через `AI_IMPULSE0 2`), путь ведёт follow-импульсом.
- Iellon_Outpost_D (5): объект 250 — труп-декорация
  (`SpawnDead` + `FORCEANIM diverse_animation:19`);
  `orc_killer7` (Normal, sight 800); `JS_blw_ch` на паузе;
  `JS_rofar_ch1` смертью жмёт `JS_rofar_wi1`.
- Mines_of_Ungard (9): `elevat_e` с рыцарями-лифтерами
  (пауза, иммунитет, взаимные друзья, снятие неуязвимости
  путём в t=15); `feng_ch` (sight 500, spotting/injured →
  `feng_ep`; путь шлёт 54;8 = idlespeed 8); `brdg_chs`
  в группе слепых (5/5/5/5); `brdg_ch5` несёт rusty-ключ;
  `hitgnome` (HP 130, пауза, связка `hitgnome_ep1/2`).
- Outland_Wastes (1): `HouseOwner` — квестовый боец
  (Hold 0, Berserker, HP 400, щит, иммунитет+агрессия,
  реплики путей `0x100c`).
- the_great_wall (14): патруль `MoreBacks`; `SwingaEng`
  на паузе со спавном по ключу; стражи колеса
  (`hammer_magic` = 296 урона, `firebottle_6`+maul);
  `EngyBomba` (`ONSPAWN_PUSH 16`); `EngiTrapper` (Hold,
  бомбы, `ON_SPAWN → 22` присед); `Engi2` (Hold, ранг 70,
  смертью сносит `MachineCtrl`); `TrapActiv` (смерть сносит
  `Safeswing`); `RushPal3/5`, `Ambuser1` (Berserker);
  `Rockman` (победная анимация путём).
- Wilderness_I (1): `Knight001` — инженер под именем
  рыцаря (Hold, бомба 150, `SIGHT 200`, `IMPULSE0 22`).
- Wilderness_II (6): `BombGnome1` — смертник (слепота 8,
  `0x111;7;500` = урон себе от `ExploCtrl`); `EngiInforma`
  (арбалет, Berserker); `TelleKnit1` (Patrol); `TrapSetter`
  (Hold); `gnome_nc` (несёт `pickup_key_wood`).

## Ремейк, ошибки оригинала, Р15 (статика)

- Своего кода инженера нет (поиск `engineer` по `src/` — 0;
  поведение задаётся данными). Общее покрытие: классы
  2/4/14/34 в `AiWeaponRules.cs`, `BowAim`, удержание бомбы
  в `AiWeapon.cs`. Паритет не объявляется.
- Специфично: бомбовые/арбалетные оверрайды зависят от
  общих Р15-правок выбора оружия (начальный «тип как
  индекс», смена по наименьшему типу) — см. `archer.md`
  и `nightcrawler.md`, не повторять.
- Сохранять: веса/таунты ступеней, Sniper ×4 у L1,
  `ai_useranged 160` только у Ch, слепые/сонные оверрайды
  (`brdg_chs`, `BombGnome1`), двойное имя `rolorpa`.

## Предложенные проверки (не запускались)

1. `smedeng_ch`: удар → `smedeng_ep2` играет анимацию
   `elm_5:11` + звук, через 1.5 с импульс 0.
2. `seceng` (HP 2, пауза): замечение врага →
   `ONENEMYSPOTTED_RELEASE` снимает паузу.
3. `HouseOwner`: вход в триггер → реплики путей,
   Hold 0 держит точку, Berserker без блока.
4. `EngiTrapper`: спавн → присед (22); споттинг →
   `WaiterCtrl` шлёт 22 снова (защёлка снимается).
5. `BombGnome1`: доводка до триггера → `ExploCtrl`
   наносит 500 себе (смерть подрывника).
6. `TrapActiv`: смерть → снос `Safeswing`, ловушка
   не срабатывает повторно.
7. `Knight001`: бомба в руках с рождения; бросок
   до 600 несмотря на `SIGHT 200`.

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg` → `Ai_Engineer(L0–L3)`
  (строки ~1023–1248 копии); `TplCharacters.xrg` →
  `template_engineer`, `template_char`, `player_engineer*`;
  `TplChallenge.xrg` → `Ch_Engineer_L3`. Копии:
  [registry](../../analysis/work/muse-units/registry/).
- Оружие: `RpgWeapons.xrg` → молоты, кинжалы,
  `crossbow_dwarven/heavy`, `bomb_4/normal/elm5gob`,
  `firebottle_6`; `RpgAmmo.xrg` → болты `0x110–112`.
- Расстановки: [engineer.json](../../analysis/work/muse-units/worlds/engineer.json)
  (48 инстансов, 9 миров); слияние:
  [census](../../analysis/work/ai/census-managed-current.json)
  → `Templates`, `Worlds[].Ai`.
- Механика: [nightcrawler](../../docs/ai/nightcrawler.md) (ядро),
  [archer](../../docs/ai/archer.md) (дальний бой/патроны),
  [ai.md](../../analysis/gameplay/ai.md),
  [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md)
  (импульсы 0/2/5/22/54/64–95, приказы 4/5/23).
- Оригинал (Steam, не копировать): `Sbz1/Dialogues/
  Dlg_Engineer.xrg`, `Sbz1/Anim/Anim_Engineer.xrg`,
  `Sbz1/Models/Players/Engineer/`.
- Ремейк: [AiWeaponRules](../../src/Reclave.Game.Server/AI/AiWeaponRules.cs),
  [AiWeapon](../../src/Reclave.Game.Server/AI/AiWeapon.cs);
  границы: [5-4](../../docs/plans/stage-5-4-ai-core.md),
  [5-5](../../docs/plans/stage-5-5-ai-combat-script.md).

Легенда: «подтверждено» — данные/функция/бинарь;
«вывод» — следствие без прямого теста; «не установлено» —
проверить не удалось. Общее ядро взято из указанных
разборов, самостоятельно проверены только данные юнита.

Полные имена назначенных вариантов этого разбора: `Ai_Engineer`, `Ai_Engineer_L0`, `Ai_Engineer_L1`, `Ai_Engineer_L2`, `Ai_Engineer_L3`.

## Дополнение: динамические волны Survival

Дополнительная проверка первичных данных вызывающей стороной: `Campaign.xrg` → `challenges` → `SURVIVAL_ENEMIES`. Это динамическое появление; отсутствие статической расстановки в `OBJECTATTRIBS` его не исключает.

| Испытание | Мир | Волна: шаблон × количество |
|---|---|---|
| `d_c1_2` | `tolvfors` | 2: `Ai_Engineer_L0` ×1 |
| `d_c1_3` | `tolvfors` | 1: `Ai_Engineer_L2` ×1; 2: `Ai_Engineer_L2` ×1 |
| `d_c3_1` | `lexe` | 1: `Ai_engineer_L1` ×1; 3: `Ai_engineer_L2` ×1; 4: `Ch_engineer_L3` ×2 |
| `d_c3_2` | `lexe` | 1: `Ch_engineer_L3` ×1; 2: `Ch_engineer_L3` ×1; 3: `Ch_engineer_L3` ×1; 4: `Ch_engineer_L3` ×2 |
| `d_c3_3` | `lexe` | 1: `Ch_engineer_L3` ×1; 2: `Ch_engineer_L3` ×1 |

После успешного создания каждого врага `GC:0x100437E5` шлёт `0x111/98` (личность **Berserker**) и `0x111/42` со строкой `16000` (**AI_AWARENESS=16000**, поле ядра +1056, `GC:0x100AD750`). Это переопределяет соответствующие настройки шаблона; HP, оружие и прочие данные берутся из названного шаблона.

Точка появления — свободная `info_player_start`: `GC:0x10040455` при параметре 0 сортирует сначала точки с TEAM=1, затем TEAM=0, далее прочие, внутри группы — дальше от первого игрока. TEAM точки не является новым TEAM самого юнита. `GC:0x10044025` опрашивает врагов сообщением `0x1002` и запускает следующую волну, когда текущая перебита.

Условия и команды проверены статически по оригинальным функциям вызывающей стороной; запуск Survival не проводился. Общая механика: [game.md](../../analysis/gameplay/game.md). Точные записи: [campaign-survival.json](../../analysis/work/muse-units/campaign-survival.json).
