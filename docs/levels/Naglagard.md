# Naglagard

## Источник и роль карты

- Источник: `Sbz1/Worlds/Naglagard.XW`. Первичная выгрузка: [Naglagard.json](../../analysis/work/muse-levels/worlds/Naglagard.json) (индексы — с нуля в ORIGINAL OBJECTATTRIBS, не runtime ID), компакт: `Naglagard-scenario.txt`. Всего 208 объектов, retained 203, явных `trigger*` 31.
- `WORLDSPAWN` #0: `NAME` «Cannon fodder», `AUTHOR` Tom Fritzson, `RESOURCES` Naglagard.xrs, `BSPMODELINDEX` 0. Других ключей нет (данные).
- Роль — **миссия-испытание кампании, подтверждено**: [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) содержит испытание `*l_c2` (`*location Naglagard`, `*type Mission`, `*character engineer`, `*map naglagard`, `*noequip 1`, `*neverfail 1`, `*enemycount 1`, `*forcemaxgold 1000`), открываемое как `specialaward_0` испытания `l_m8`. Связка `neverfail`+`enemycount` — режим «френзи» ([game.md](../../analysis/gameplay/game.md): `l_c2` названо явно): подсчёт убийств и золото из пула, полной победы нет, завершение — через конец испытания.
- Старт: один [info_player_start](../../analysis/gameplay/game.md) #79 (`0,100,328`, углы `0,0,270`). Отдельных выходов с карты (`trigger_changeworld`, `game_trigger_exit`) нет; финал сценария — `0x128;$game;0` из пути `defeatcam` #178 (конец испытания с результатом 0). #172 `info_intermission` (`-158,64,385`) — точка наблюдателя (данные; роль — по общей семантике).
- `SERVERFLAGS` нет ни у одного объекта выгрузки → значение 255, всё создаётся во всех режимах и на любой сложности; `DIFFICULTY` состав не меняет ([level-objects.md](../../analysis/formats/level-objects.md)).

## Перепись классов и триггеров

По выгрузке (retained 203): `worldspawn` 1, `character` 1, `worldsky` 1, `model` 5, `emitter` 4, `trigger_ext` 8, `engine_path` 18, `trigger_accpad` 23, `mergedsolid` 5, `dynamic` 132, `info_player_start` 1, `info_intermission` 1, `sound` 3.

- Явных триггеров 31: `trigger_ext` — индексы 6, 14, 46, 68, 173, 174, 175, 204; `trigger_accpad` — 11, 12, 13, 47, 72, 73, 74, 75, 179–193. Других семейств (`trigger`, `trigger_message`, `trigger_destroy`, `trigger_damage`, `trigger_teleport`, чекпоинты, `messagepipe`, `messagebranch`, `teleportcontroller`, `system`, `siege`) в retained-наборе нет (данные).
- Исключения из разбора (данные выгрузки): `light` 3, `prefab` 2 — корневые объекты с индексами 2, 69, 70, 81, 82 (вывод по пропускам нумерации). Свет, флору, префабы и вложенные триггеры факелов (#76, #77 `LIGHT_RAGTORCH` → `model`, цепочка `TEMPLATE_TORCH_DMG`/`TEMPLATE_TORCH`/`MODEL`) не разбираю; ресурсные `.xw` из `Prefab`/`World/Flora`/`World/Lights` вне задания. Ссылка сценария на имя `cannon` (ниже) в retained-наборе не разрешается — в границах разбора помечена как неразрешённая, без утверждений о префабах.

## Каталог `trigger_ext` (все 8)

Общие умолчания — из класса ([objects.md](../../analysis/gameplay/objects.md)): `INTERSECTIONFLAGS`=`CHARACTER` (касание любым персонажем; игрок — тоже персонаж), `ACTIVE` нет (опроса каждый тик нет; срабатывание по уведомлениям `0x03` при движении внутри объёма), `TARGETS`/`IMPULSE`/`TARGET`/`MODE` нет (исходящие — только записи `MESSAGE_INSTANT*`), `Once`/`Random` нет (уходят все записи в порядке ключей), `Destroyable`/`HITPOINTS`/`MINDAMAGE` нет (урон игнорируется), `INTERSECTOBJECTS`/`USE_RPGOBJECT` нет. Формат записей `КОД;ЦЕЛЬ;PARAM0;СТРОКА`; у `0x110` отправитель — активатор, P1 — владелец записи; у остальных кодов наоборот.

- **#6** — `TRIGGER_EXT`, безымянный, `BSPMODELINDEX` 1, `ORIGIN` `0.000000 112.000000 100.000000`, `DELAY` −1, `TRIGGERFLAGS` нет (взведён со спавна). Условие: касание персонажем. `MESSAGE_INSTANT0`=`0x110;Explode;1;` → путь #8 `Explode` (импульс 1 = играть последовательность 0). `MESSAGE_INSTANT1`=`0x111;$activator;7;1000` → активатору приказ ИИ 7 (урон себе 1000, [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md)). Одноразовый: счётчик −1 не уменьшается ([objects.md](../../analysis/gameplay/objects.md)); объект остаётся, но больше не срабатывает. Имя отсутствует — импульсом извне его не вызвать, только касание (вывод).
- **#14** — `TRIGGER_EXT`, `TARGETNAME` `trig1`, `BSPMODELINDEX` 5, `ORIGIN` `0.000000 104.000000 92.000000`, `DELAY` −1, `TRIGGERFLAGS` `WaitSpawn` (до `0x100B` глух). Условие: касание после взведения путём #8 (`0;0x100b;trig1;1;`). `INSTANT0`=`0x110;Explode2;1;` → #15; `INSTANT1`=`0x111;$activator;7;1000`. Одноразовый.
- **#46** — `TRIGGER_EXT`, `trig2`, `BSPMODELINDEX` 36, `ORIGIN` `0.000000 96.000000 84.000000`, `DELAY` −1, `WaitSpawn`. Взводится путём #15 (`0;0x100b;trig2;1;`). `INSTANT0`=`0x110;Explode3;1;` → #67; `INSTANT1` — урон активатору 1000. Одноразовый.
- **#68** — `TRIGGER_EXT`, `trig3`, `BSPMODELINDEX` 57, `ORIGIN` `0.000000 88.000000 76.000000`, `DELAY` −1, `WaitSpawn`. Взводится путём #67 (`0;0x100b;trig3;1;`). `INSTANT0`=`0x110;Explode4;1;` → #78; `INSTANT1`=`0x110;defeatcam;1;` → #178 (запуск камеры поражения). Урона активатору здесь нет — он приходит из `Explode4` (`TIMEDMESSAGE3`). Одноразовый.
- **#173, #174, #175** — `TRIGGER_EXT`, все три с `TARGETNAME` `LookNMove` (совпадение ×3 — импульс по имени бил бы во все; но никто их не адресует, см. цепочки). `DELAY` 1 (= 20 тиков перезарядки, повторяемые). Без `WaitSpawn`. Условие: касание персонажем. `INSTANT0`=`0x111;$activator;29;bomb_target` → активатору приказ 29 (приказ 10: смотреть на объект `bomb_target` #7). `INSTANT1`=`0x111;$activator;20;1,0,0` → приказ 20 (сырой вектор хода `1,0,0` в локальных осях). Геометрия: #173 `BSPMODELINDEX` 150 `40.000000 1800.000000 46.000000`; #174 BSP 151 `336.000000 1376.000000 6.000000`; #175 BSP 152 `-160.000000 1408.000000 6.000000`. Игрок, войдя в зону, формально тоже получит приказы 29/20; видимый эффект на игроке не установлен.
- **#204** — `TRIGGER_EXT`, безымянный, `BSPMODELINDEX` 168, `ORIGIN` `0.000000 100.000000 334.000000` — совпадает со стартом игрока #79 (`0,100,328`) с точностью до 6 единиц по z. Ключей `DELAY`/`TRIGGERFLAGS` нет → задержка 0 из класса, взведён со спавна, без `Once`. `INSTANT0`=`0x110;cs1;1;` → #205; `INSTANT1`=`0x110;ep_cs1;1;` → #203. Повторяемость: срабатывает на каждое уведомление о пересечении, т.е. при каждом движении игрока внутри объёма (данные + семантика; особенность оригинала, см. ниже).

## Каталог `trigger_accpad` (все 23)

Поведение класса ([objects.md](../../analysis/gameplay/objects.md)): маска `PHYSOBJECT|CHARACTER`; касающемуся задаёт абсолютную скорость `VELOCITY` в единицах за тик (не в секунду; `15` ≈ 300 ед/с), затем 4 тика перезарядки. Все 23 безымянны, ключей кроме `CLASSNAME`/`VELOCITY`/`BSPMODELINDEX`/`ORIGIN` нет. Повторяемые по построению.

| Индекс | BSP | ORIGIN | VELOCITY |
|---|---:|---|---|
| 11 | 2 | `-736.000000 1720.000000 404.000000` | `15,0,10` |
| 12 | 3 | `-320.000000 1720.000000 328.000000` | `10,-5,10` |
| 13 | 4 | `-232.000000 1720.000000 304.000000` | `10,-20,0` |
| 47 | 37 | `-496.000000 1720.000000 360.000000` | `15,0,10` |
| 72 | 58 | `655.000000 1327.000000 264.000000` | `-15,13,0` |
| 73 | 59 | `535.000000 1375.000000 255.000000` | `-20,0,10` |
| 74 | 60 | `487.500000 1323.500000 271.500000` | `-20,0,10` |
| 75 | 61 | `488.000000 1435.500000 281.500000` | `-20,0,10` |
| 179 | 153 | `-304.000000 1888.000000 -10.000000` | `15,-15,10` |
| 180 | 154 | `-304.000000 2144.000000 -34.000000` | `15,-15,10` |
| 181 | 155 | `-128.000000 2144.000000 -34.000000` | `0,-15,10` |
| 182 | 156 | `-128.000000 2352.000000 -70.000000` | `0,-15,10` |
| 183 | 157 | `-128.000000 2482.000000 -56.000000` | `0,-15,10` |
| 184 | 158 | `-128.000000 2610.000000 -20.000000` | `0,-15,10` |
| 185 | 159 | `-128.000000 2696.000000 -8.000000` | `0,-15,10` |
| 186 | 160 | `-128.000000 2920.000000 -94.000000` | `0,-15,15` |
| 187 | 161 | `-128.000000 3064.000000 -150.000000` | `0,-15,15` |
| 188 | 162 | `-128.000000 2792.000000 -38.000000` | `0,-15,10` |
| 189 | 163 | `-72.000000 1928.000000 -10.000000` | `5,-15,10` |
| 190 | 164 | `136.000000 2120.000000 8.000000` | `0,-15,10` |
| 191 | 165 | `136.000000 2312.000000 8.000000` | `0,-20,10` |
| 192 | 166 | `296.000000 2336.000000 24.000000` | `-20,-10,10` |
| 193 | 167 | `136.000000 1944.000000 8.000000` | `0,-15,10` |

Кластеры (вывод по координатам): A — y=1720 на западе (#11, #12, #13, #47, толчок +X/вверх); B — восток x≈487–655 (#72–#75, толчок −X); C — коридор x≈−304…296, y 1888→3064 (#179–#193, толчок −Y/вверх, вдоль маршрута гоблинов от спавна к `bomb_target`). Точное назначение (разгон носителей бомб vs полёт игрока) по статике не устанавливается.

## Связанные `engine_path` (все 18)

Формат `TIMEDMESSAGE`: `t;КОД;ЦЕЛЬ;PARAM0;СТРОКА`; записи сортируются по времени, равные — в порядке ключей ([world.md](../../analysis/gameplay/world.md)). Импульс `p≥1` = играть последовательность `p−1`; код `0x1` = пауза до импульса с номером из параметра.

- **#8 `Explode`** (`0,208,192`), `GamePhysics`, без пути (таймер). t=0: `0x110;Explode_FX;1` (#80 взрыв); `0x110;ras1;1` (#16 обрушение); `0x100b;trig1;1` (взвести #14); `0x110;smoke1;1` (#195 дым); `0x1011;$player;0;15, 3, 6` (тряска: сила 15, 3 с, скорость 6, [character.md](../../analysis/gameplay/character.md)); `0x31;$player;1;dem_expl04b` (звук в точке игрока).
- **#15 `Explode2`** (`0,208,224`): то же + `ras2` #28, `trig2`, `smoke2` #196, звук `dem_expl04c`.
- **#67 `Explode3`** (`0,208,256`): то же + `ras3` (#48 и #61 — оба), `trig3`, `smoke3` #197, звук `dem_expl02a`.
- **#78 `Explode4`** (`0,208,288`), все записи t=1: `0x5001;$player;0;tele1` (ближайший игрок сам телепортируется к случайному `tele1` #207, [objects.md](../../analysis/gameplay/objects.md)); `0x30;cannon;1` (DESTROY цели без объекта в retained-наборе — неразрешённый адресат в границах разбора); `0x110;Explode_FX;1`; `0x111;$activator;7;1000` (активатор пути = коснувшийся `trig3` — урон 1000); тряска `15, 3, 6`; звук `dem_expl02c`; `0x110;finalfx;1` (#198+#199); `0x110;Explode_FX2;1` (#194); `0x110;ras4;1` (#83 + 87 детей). Плюс мусорный ключ `ý`=байты `14 10 01` (данные; классом не используется — вывод, без эффекта).
- **#171 `em_gob`** (`-192,3072,-96`), `GamePhysics+AutoStart` (без `Loop`), 42 записи: 38 пауз `0x1;;1` (t=0.05…2.1) + `TM10/20/30`=`0x110;em_gob;1` (t=0.55/1.05/1.55) + `TM40`=`0x110;ep_spawn_ogre;1` (t=2.05, → #206). Имя `em_gob` делят #5 и #171 — счётчик смертей гоблинов: каждая смерть шлёт импульс 1 обоим (вывод по семантике пауз). До огров нужно 37 импульсов; промежуточные метки спавнят дополнительных гоблинов через emitter #5 (путь в этот момент уже играет, повторный Play — пустая операция).
- **#7 `bomb_target`** (`0,200,32`), `GamePhysics+AutoStart+Loop`, `RESOURCEDATA` 0 — зацикленный маршрут патруля носителей (номер ресурса — не координата).
- **#9 `ep1`** (`-128,3080,-112`), `TYPE` 2 (ступенька без интерполяции, [paths.md](../../analysis/formats/paths.md)), `GamePhysics+AutoStart+Loop`, `RESOURCEDATA` 1 — родитель emitter #5 (точки спавна гоблинов).
- **#177 `ep_ogre`** (`-344,2104,32`), `TYPE` 2, зациклен, `RESOURCEDATA` 138 — родитель emitter #176. Оба `TYPE` 2 уровня — именно эти два пути (данные).
- **#178 `defeatcam`** (`309,1909,58`), `GamePhysics`, `RESOURCEDATA` 139: `0;0x1008;$player;1` (старт ролика, P0=1) → `10;0x128;$game;0` (конец испытания, результат 0, без текста причины).
- **#203 `ep_cs1`** (`0,136,348`): `0;0x100e;$player;1` (отдать игрока под ИИ); `2;0x111;$player;34` (приказ 34: прямо применить оружие/предмет, пустые данные); `3;0x100e;$player;0` (вернуть управление); `3.5;0x100b;goblin;1` (появление #1).
- **#205 `cs1`** (`218.4375,292.530227,386.923097`), `TYPE` 1 (сплайн Эрмита — камера), `RESOURCEDATA` 141: `0;0x1008;$player;0` (старт ролика, P0=0) → `3;0x1009;$player;0` (конец ролика). Различие P0 (`0` vs `1` у `defeatcam`) — не установлено; ремейк P0 игнорирует.
- **#206 `ep_spawn_ogre`** (`-336,2144,32`), `GamePhysics` (стартует импульсом от #171): t=0/180/600 → `0x110;em_ogre;1` (три огра за 10 минут).
- **#207 `tele1`** (`-1472,448,-192`), `GamePhysics+Unreliable`, без пути — точка телепортации финала (вывод: изоляция игрока на поражение).
- **#195/#196/#197 `smoke1/2/3`**, **#198/#199 `finalfx` (×2)** — модели частиц `MODEL` без флагов/пути; запускаются импульсом (`Play` последовательности 0). Точный клиентский старт излучения в границах разбора не устанавливается.

## Эмиттеры, NPC, разрушаемое, прочее

- **#5 `em_gob`** (`-128,3088,-112`): `SPAWN ai_bomb_goblin`, `FREQUENCY` 2, `VELOCITY` 1, `PARENT ep1`. Без `MINDURATION` излучает только по `0x110` ([world.md](../../analysis/gameplay/world.md)). Шаблон [TplChallenge.xrg](../../analysis/work/muse-levels/registry/TplChallenge.xrg) `*Ai_Bomb_Goblin`: класс `ai_wolfrider`, `Goblin Bomber`, HP 50, команда 1, `ON_DIE`→`em_gob`, `ON_DIE1`→золото 10, `ON_SPAWN`→приказ 28 `bomb_target`, `Patrol`/`bomb_target`, чувства 4000/100.
- **#176 `em_ogre`** (`-352,2112,32`): `SPAWN ai_bomb_ogre` (`Berserk Bomber`, HP 100, `ON_DIE`→`em_ogre`), `PARENT ep_ogre`.
- **#80 `Explode_FX`** (`0,208,128`), **#194 `Explode_FX2`** (`0,152,320`): `SPAWN test_explosion` ([TplExplosions.xrg](../../analysis/work/muse-levels/registry/TplExplosions.xrg): класс `explosion`, радиус 256).
- **#1 `goblin`** (`-128,3056,-112`): `AI_WOLFRIDER_L0` (шаблон [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg): `Snotling`, HP 50, команда 1; ключей `AI_EVENT_*` в шаблоне нет — их задаёт карта): `FLAGS WaitSpawn`, `Patrol`, `AI_PATH bomb_target`, скорости 7, чувства 4000/100, `AI_EVENT_ON_SPAWN`=`0x111;;28;bomb_target` (приказ 9: идти в `bomb_target`), `AI_EVENT_ON_DIE`=`0x110;em_gob;1` (респаун + шаг счётчика), `AI_EVENT_ON_DIE1`=`0x1014;$player;10` (+10 монет). Появляется от `ep_cs1` в t=3.5. `ai_wolfrider`/`template_wolfrider`/`template_char`/`character` в цепочке — классы/базовые шаблоны; проверяемых `AI_*` значений в них карта не переопределяет, кроме перечисленных (данные карты + [TplCharacters.xrg](../../analysis/work/muse-levels/registry/TplCharacters.xrg)).
- **Разрушаемое**: `mergedsolid` `ras1` #16 (детей 11), `ras2` #28 (17), `ras3` #48 + #61 (детей 17 на оба), `ras4` #83 (87) — в сумме все 132 `dynamic` (подсчёт по ключам `PARENT` в выгрузке). Механика: импульс прячет целое и запускает обломки ([world.md](../../analysis/gameplay/world.md)). Дети несут `BSPMODELINDEX`+`RESOURCEDATA` (офлайн-траектории), часть — `TIMEDSOUND` (`rock_*`) и `MODEL1`-пыль; примеры #23 (ras1), #39 (ras2), #59 (ras3), #90/#100/#132/#138 (ras4, флаги `GamePhysics[+Pushing]`).
- **Прочее**: #3 `SKY_INDOOR` (`Sky_Nagla`); #4 `TREE03_03`, #10/#71 `MODEL Flora\TreeTile01`/`Tree05_03` (декор, вне детального разбора); #76–#77 факелы (см. исключения); #200–#202 `SOUND` (фоновые `RANDOMSOUND`: сова, волки).

## Цепочки сценария

1. **Интро.** Игрок появляется внутри #204 → `0x110;cs1` + `0x110;ep_cs1`: сплайн-камера `cs1` (ролик 0–3 с через `0x1008`/`0x1009`, [ai.md](../../analysis/gameplay/ai.md), глобальный `AI_SCRIPTONLY`), параллельно `ep_cs1`: захват игрока ИИ (0 с) → приказ 34 (2 с) → возврат управления (3 с) → появление гоблина (3.5 с).
2. **Минное поле.** Касание #6 → `Explode`: взрыв, обрушение `ras1`, дым, тряска, звук, взведение `trig1`, смерть активатора (1000). Далее звенья `trig1`→`Explode2`→`trig2`→`Explode3`→`trig3` (каждое взводится предыдущим взрывом через `0x100B`; других отправителей `0x100B` на карте нет — проверено поиском). Все четыре мины одноразовые (`DELAY` −1).
3. **Респаун и счётчик.** Смерть любого гоблина: `0x110;em_gob;1` → emitter #5 спавнит следующего у `ep1` + путь #171 шагает через одну паузу `0x1`; `0x1014` даёт игроку +10 монет. Вывод по построению: мины — счётчик «утечек» (каждый дошедший гоблин тратит одну мину, не двигая общий счётчик смертей иначе), путь #171 — счётчик всех смертей; 37-я смерть запускает `ep_spawn_ogre` (огры в t=0/180/600).
4. **Финал.** Касание `trig3` → `Explode4` (t=1: телепорт игрока к `tele1`, `DESTROY cannon`, взрывы, `finalfx`, тряска, обрушение `ras4`, урон активатору 1000) + `defeatcam` (ролик 10 с → `0x128;$game;0` — конец испытания; при `neverfail` — подсчёт «френзи»).
5. **Патруль.** Гоблины идут `Patrol`/`bomb_target` (приказ 28 со спавна); зоны `LookNMove` (#173–#175) донаводят их взглядом (приказ 29) и вектором хода (приказ 20); коридор `accpad` толкает вдоль маршрута (вывод).
- Связь по `TARGETNAME` — без учёта регистра; множественные совпадения: `em_gob` (#5, #171), `ras3` (#48, #61), `finalfx` (#198, #199), `LookNMove` (#173–#175). `$player`/`$activator`/`$game` — спеццели, не отсутствующие объекты. Циклов самозапуска нет; разрывов, кроме `cannon`, нет; запуска извне карты не требуется (интро — от спавна игрока).

## Проблемы оригинала и расхождения ремейка

- **Данные.** #204 без `Once`/`DELAY` повторяет интро при каждом движении игрока внутри объёма (эффект повторного `0x100B` гоблину и рестарта путей — вывод: пути на ходу игнорируют Play; персонаж вне ожидания появления `0x100B` игнорирует в ремейке — [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs)). Мины бьют любого персонажа, включая игрока (маска `CHARACTER` по умолчанию).
- **Данные.** Два `ras3`, двойное `em_gob`, двойное `finalfx` — штатная адресация «всем с именем» ([objects.md](../../analysis/gameplay/objects.md)); для `em_gob` это замысел счётчика (вывод), не ошибка.
- **Данные.** Мусорный ключ `ý` в #78; `0x30;cannon` без адресата в retained-наборе (в границах разбора — неразрешённый; имя `cannon` встречается только там и в `NAME` карты). Не объявляю сломанным: держатель имени может быть вне retained-набора.
- **Проверено по оригинальной функции.** `0x1008` — слот ролика `GC:1014B4E0` ([GameClasses.dll.c](../../analysis/ida/GameClasses.dll.c), [funcs.tsv](../../analysis/work/ida/GameClasses.dll.funcs.tsv)): окно `ingame_cutscene`, биты `+308`, `AI_SCRIPTONLY`=1, камера через слоты 46/47. Ремейк в серверном обработчике только переключает `ScriptOnly` ([CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs):845-846) — иммобилизации/окна/привязки камеры на серверной стороне нет. Существенное расхождение для интро (`cs1`) и поражения (`defeatcam`); P0 (`0` vs `1`) дополнительно не установлено.
- **Покрыто ремейком (существенное для карты, статический разбор):** `trigger_ext` (`DELAY` −1/`Once`/`Random`/`WaitSpawn` — [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs)), паузы `0x1` (`_pause` — [Attach.cs](../../src/Reclave.Game.Server/Attach.cs)), `trigger_accpad` ([Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs):505), эмиттеры по импульсу (примечание Р15 в [effects.md](../../analysis/gameplay/effects.md); `MINDURATION` на карте нигде нет — расхождения нет), самопортрет `0x5001` ([CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs):934), тряска (там же:909), монеты `0x1014` (там же:976), `0x100E` (там же:847), ИИ-приказы 7/20/28/29/34 ([AiCore.Impulses.cs](../../src/Reclave.Game.Server/AI/AiCore.Impulses.cs)), `ScriptOnly` ([AiWorld.cs](../../src/Reclave.Game.Server/AI/AiWorld.cs)). По Р15 ошибки оригинала исправляются, дизайн сохраняется; статический разбор runtime-паритет не доказывает.

## Предложенные проверки (не выполнялись)

1. Спавн: игрок появляется в #79 → сразу ролик `cs1` (3 с), в t=3.5 рядом со спавном гоблинов (`-128,3056,-112`) стоит живой `goblin`.
2. Мина 1: коснуться #6 → взрыв у `(0,208,192)`, `ras1` обрушен, дым `smoke1`, тряска/звук; `trig1` взведён (касание до взрыва №1 — без эффекта); активатор мёртв.
3. Респаун: убить гоблина из пушки до мин → новый гоблин у `ep1`, +10 монет, мины не продвинулись; счётчик #171 шагнул (37 смертей → первый огр от #206).
4. Утечки: пропустить 4 гоблинов подряд до мин → 4-й взрыв, игрок телепортирован к `tele1`, `ras4` обрушен, ролик `defeatcam`, через 10 с — конец испытания `0x128` результат 0.
5. `LookNMove`: провести гоблина через #173 → взгляд на `bomb_target` + доворот хода; повторное срабатывание не раньше чем через 1 с (`DELAY` 1).
6. `accpad`: коснуться #187 → скорость `(0,-15,15)` ед/тик; повторное касание в пределах 4 тиков эффекта не даёт.

## Ссылки

Выгрузка и шаблоны: [Naglagard.json](../../analysis/work/muse-levels/worlds/Naglagard.json), [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg), [TplChallenge.xrg](../../analysis/work/muse-levels/registry/TplChallenge.xrg), [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg), [TplCharacters.xrg](../../analysis/work/muse-levels/registry/TplCharacters.xrg), [TplExplosions.xrg](../../analysis/work/muse-levels/registry/TplExplosions.xrg), [Templates.xrg](../../analysis/work/muse-levels/registry/Templates.xrg). Семантика: [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md), [ai.md](../../analysis/gameplay/ai.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), [character.md](../../analysis/gameplay/character.md), [game.md](../../analysis/gameplay/game.md), [effects.md](../../analysis/gameplay/effects.md), [level-objects.md](../../analysis/formats/level-objects.md), [paths.md](../../analysis/formats/paths.md), [physics.md](../../analysis/engine/physics.md). Код: [GameClasses.dll.c](../../analysis/ida/GameClasses.dll.c) (`GC:1014B4E0`), [GameClasses.dll.funcs.tsv](../../analysis/work/ida/GameClasses.dll.funcs.tsv), [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs), [AiCore.Impulses.cs](../../src/Reclave.Game.Server/AI/AiCore.Impulses.cs), [AiWorld.cs](../../src/Reclave.Game.Server/AI/AiWorld.cs), [GameMessages.cs](../../src/Reclave.Game/GameMessages.cs).
