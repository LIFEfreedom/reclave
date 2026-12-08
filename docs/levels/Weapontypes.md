# Weapontypes

**Источник:** `Sbz1/Worlds/Weapontypes.XW` (13 корневых объектов OBJECTATTRIBS, индексы 0–12; индекс — позиция в ORIGINAL OBJECTATTRIBS, не runtime ID). Первичная выгрузка: [Weapontypes.json](../../analysis/work/muse-levels/worlds/Weapontypes.json).

## Роль карты

- **Данные:** в [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) нет записи `*map Weapontypes` (проверен полный список `*map`: ролики csl/cs01–csd08, миссии света/тьмы, tolvfors, highvalley, lexe, forbiddenatgard, naglagard, hagastrom). Карта не назначена в этом реестре; само по себе это доказывает только отсутствие назначения.
- **Вывод (вероятная роль):** тестовая/витринная карта оружия, не миссия кампании. Признаки: 7 подборов оружия по одному из каждого семейства, один старт игрока, камера заставки на автозапуске, ни одного явного триггера, дверей, NPC, выходов или целей.
- **Точки старта/выходы/цели (данные):** один `INFO_PLAYER_START` (#1); выходов (`game_trigger_exit`, порталов, телепортов) и целей нет.
- **Режим/сложность (данные):** ни один объект карты не несет `SERVERFLAGS` — по [level-objects.md](../../analysis/formats/level-objects.md) пустое значение означает маску `0xFF`, все объекты создаются при любой сложности; `SPAWNTYPE`/`DIFFICULTY`-гейтинга на карте нет.

## Перепись

Выгрузка удержала 12 из 13 объектов; исключен 1 корневой `light` (индекс 2 — отсюда разрыв нумерации 1→3). Корневых `prefab` и `template_flora` в мире нет. Явных `trigger*` — 0 (`TriggerIndices=[]`).

| Класс | Кол-во | Индексы |
|---|---|---|
| `worldspawn` | 1 | 0 |
| `info_player_start` | 1 | 1 |
| `engine_path` | 1 | 3 |
| `info_intermission` | 1 | 4 |
| `worldsky` | 1 | 5 |
| `item` (`PICKUP`) | 7 | 6–12 |

Ссылок сценариев на исключенный свет нет; вне границ разбора ничего не объявляется отсутствующим.

## Каталог явных триггеров

Пуст: `trigger`, `trigger_ext`, `trigger_message`, `trigger_checkpoint`, `trigger_teleport`, `trigger_damage`, `trigger_destroy`, реле и `messagepipe` на карте отсутствуют. Автоматические действия исчерпываются автозапуском пути #3 и подбором предметов #6–12 при касании.

## Объекты и связи

### #0 `WORLDSPAWN` → `worldspawn`

`RESOURCES="weapontypes.xrs"`, `BSPMODELINDEX="0"`. Корень мира; ресурсная запись `.xrs` вне разбора.

### #1 `INFO_PLAYER_START` → `info_player_start`

`ORIGIN="384,0,32"`, `ANGLES="0,0,180"`. Безымянный, без `TEAM` (сырые ключи; `TEAM` есть только у шаблонов `info_start_*` в [Templates.xrg](../../analysis/work/muse-levels/registry/Templates.xrg), здесь не применены). Появление — слот 90 (`GC:0x10053520`): случайный старт, z + 1 ([game.md](../../analysis/gameplay/game.md)).

### #3 `ENGINE_PATH` → `engine_path`, `TARGETNAME="intermission"`

`ORIGIN="496,0,176"`, `ANGLES="0,-45,180"`, `TYPE="1"`, `FLAGS="GamePhysics+AutoStart"`, `RESOURCEDATA="0"`. Ключей `TIMEDMESSAGE*`, `MESSAGE*`, `MODEL`/`BSPMODELINDEX`/`ATTACH` нет (данные — отсутствующее поле не выдумывается).

- `TYPE 1` — кубический сплайн Эрмита между ключами пути ([paths.md](../../analysis/formats/paths.md)); `RESOURCEDATA 0` — элемент 0 записи запеченных путей, не координата и не runtime-индекс.
- `AutoStart` — `Play` на первом тике; `GamePhysics` — сервер двигает объект по пути каждый тик ([world.md](../../analysis/gameplay/world.md), `GC:0x10017300`/`GC:0x100195B0`). Путь без модели и подмодели — камерная категория.
- Единственный именованный объект карты; адресат `PARENT` объекта #4 (совпадение без учета регистра, единственное).

### #4 `INFO_INTERMISSION` → `info_intermission` (безымянный)

`PARENT="intermission"` → #3; `ORIGIN="496,0,176"`, `ANGLES="0,-45.000005,180"` (дробь −45.000005 — артефакт float, данные). Точка обзора зрителя: зритель появляется здесь, остальные — на старте ([game.md](../../analysis/gameplay/game.md)). Через `PARENT` следует за движущейся камерой #3.

### #5 `SKY_INDOOR` → `worldsky`

`ORIGIN="276.5,128,128"`. Шаблон `*sky_indoor` ([Templates.xrg](../../analysis/work/muse-levels/registry/Templates.xrg)): `*classname worldsky`, `*fog_disable`, `*sky_indoor`, `*sky_name Sky_Default` — закрытое помещение без тумана глубины.

### #6–#12 `PICKUP` → `item` (все безымянные)

Сырые ключи каждого: только `CLASSNAME`, `RPGOBJECT`, `ORIGIN`. Наследуемое из шаблона `*pickup` (проверено в [Templates.xrg](../../analysis/work/muse-levels/registry/Templates.xrg)): `*classname item`, `*physprim0 box, 8, 8, 8,0,0,9, offset, trigger+pickup, 0` (зона касания), `*flags rotate+nofall` (вращается, не падает).

| Индекс | `RPGOBJECT` | `ORIGIN` |
|---|---|---|
| 6 | `weapon_dagger_long` | 96,0,32 |
| 7 | `weapon_sword_long` | 32,0,16 |
| 8 | `weapon_axe_battle` | 32,64,16 |
| 9 | `weapon_hammer_spiked` | 32,-64,16 |
| 10 | `weapon_bow_long` | -32,-32,32 |
| 11 | `weapon_crossbow_heavy` | -32,32,32 |
| 12 | `weapon_fire_ball` | -80,0,0 |

Подбор: касание персонажем зоны `trigger+pickup` → предмет предлагается персонажу (общая семантика — [objects.md](../../analysis/gameplay/objects.md)). `MSG_ONPICKUP`/`USE_RPGOBJECT` у предметов карты отсутствуют (данные). Исходящих сообщений, счетчиков и реле нет.

## Цепочки событий

1. **Появление игрока:** подключение → слот 90 → #1 (+1 по z) → свободное перемещение; переключателей стадий нет.
2. **Витрина оружия:** подход к любому из #6–12 → касание → подбор в инвентарь. Цепочки обрываются на подборе: дверей, триггеров смерти/выхода и следующих стадий нет.
3. **Камера заставки:** первый тик → #3 `AutoStart` → движение по элементу пути 0 (сплайн `TYPE 1`) → #4 едет вместе с #3 по `PARENT`. Зритель наблюдает с движущейся точки.
4. **Разорванные/внешние запуски:** нет — запускать нечего; необнаруженных адресатов нет (единственная связь `PARENT="intermission"` → #3 разрешена).

## Особенности и ремейк

- **Данные:** все обнаруженные связи разрешены; циклов и разорванных цепей в рассматриваемых объектах нет. **Вывод:** небольшое число объектов согласуется с вероятной ролью витрины оружия; намерение авторов отдельно не подтверждено.
- **Не установлено:** содержимое элемента пути 0 (траектория камеры) — бинарная запись путей побайтово не разбиралась; геометрия витрины (BSP) — вне разбора.
- **Ремейк (существенное):** `ItemObject` читает `RPGOBJECT`/`FLAGS`/`MSG_ONPICKUP` и предлагает предмет касающемуся персонажу ([Items.cs](../../src/Reclave.Game.Server/Items.cs)); появление на случайном `Info_Player_Start` с +z повторено ([GameObject.cs](../../src/Reclave.Game.Server/GameObject.cs)); `RESOURCEDATA`/`TYPE`, `AutoStart`/`GamePhysics` разбираются ([Attach.cs](../../src/Reclave.Game.Server/Attach.cs)). Паритет сплайна `TYPE 1` побайтово не проверялся; статикой runtime-паритет не доказывается (P15: ошибок оригинала здесь не найдено).

## Проверочные сценарии (предложены, не выполнены)

1. **Старт:** новая игра на карте → персонаж появляется в (384,0,33), лицом по `ANGLES 0,0,180`.
2. **Подбор меча:** подойти к (32,0,16) → `weapon_sword_long` подобран, предмет #7 исчез, остальные на месте.
3. **Подбор магии:** подойти к (-80,0,0) → `weapon_fire_ball` подобран без урона и взрыва.
4. **Камера:** режим зрителя → обзор с точки (496,0,176), движение начинается на первом тике без входного импульса.
5. **Сложность:** запуск на высокой сложности → все 12 объектов на месте (нет `SERVERFLAGS`-гейтинга).

## Источники

Первичные: [Weapontypes.json](../../analysis/work/muse-levels/worlds/Weapontypes.json), оригинальные [Templates.xrg](../../analysis/work/muse-levels/registry/Templates.xrg) (`*sky_indoor`, `*pickup`, `info_start_*`) и [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) (список `*map`); семантика — [objects.md](../../analysis/gameplay/objects.md), [game.md](../../analysis/gameplay/game.md), [world.md](../../analysis/gameplay/world.md), [level-objects.md](../../analysis/formats/level-objects.md), [paths.md](../../analysis/formats/paths.md); ремейк — [Items.cs](../../src/Reclave.Game.Server/Items.cs), [GameObject.cs](../../src/Reclave.Game.Server/GameObject.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs).
