# csd08

Ролик тёмной кампании (`d_cs8`, Ур-Аннон): прибытие и речь Ватара. Спавн-триггер запускает главный таймлайн `master`, который ведёт цепочку камер `cam1→cam2→cam3→cam4→cam5`, платформу `plat` с эффектами, взрывы `fx1`/`fx2`, перенос игрока (`player`, `player2`) и диалог Ватара (`Vatartalk`, реплики 112–120). Два объёма у края карты (`rdoor1`, `sigetele`) ссылаются в пустоту.

## Источник и роль карты

- **Файл:** `Sbz1/Worlds/csd08.XW`, `RESOURCES=csd08.xrs` (объект #0 `WORLDSPAWN`: только `CLASSNAME`, `RESOURCES`, `BSPMODELINDEX=0`).
- **Роль — ролик, подтверждено:** запись `*d_cs8` в [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg): `*location UrAnnon`, `*type cutscene`, `*music_atmosphere theme_mordessa2`, `*hidefrommap 1`, `*map csd08`, `*cutscene_spawncharacter 1`, `*cutscene_length 49`, `*cutscene_fadeoutduration 2`, `*cutscene_cameratarget Cam01`.
- **Место в кампании:** `cutscene_win` испытания `d_m12` (миссия `Ur-Annon_Island`; после победы открываются ролик и `d_m13` `Celenheim`). Играется один раз — только если его ещё не видели (см. [game.md](../../analysis/gameplay/game.md)).
- **Точка старта:** один #18 `INFO_PLAYER_START` (`-416,-944,-240`). Герой появляется по `cutscene_spawncharacter`; камера задаётся `cutscene_cameratarget Cam01` — как оригинал резолвит это имя, в этом разборе не установлено (на карте такого имени нет, см. проблемы).
- **Выходы/цели:** отсутствуют как объекты (нет `trigger_changeworld`, `fleezone`, чекпоинтов, `0x128;$game`). Завершение — по `cutscene_length` 49 + затемнение 2 с (см. [game.md](../../analysis/gameplay/game.md); единица `cutscene_length` кодом здесь точечно не проверялась, секунды — по конвенции sibling-разборов, напр. [Csd05.md](Csd05.md)).
- **SERVERFLAGS:** ключа нет ни у одного объекта; в сыром `.XW` строка `serverflags` встречается 0 раз (проверено поиском по файлу) — все объекты создаются при любой маске сервера; сложность (`DIFFICULTY` → маска `S0`/`S2`) ни на что не влияет. Правила масок — [level-objects.md](../../analysis/formats/level-objects.md).

## Перепись объектов

Всего 44, удержано 32. Исключены из разбора 12 корневых `light` (весь свет карты). Флоры и префабов в `ExcludedObjects` нет; ссылок сценария на свет/флору/префабы нет — внешние к разбору объекты не задействованы.

| Класс | Кол-во | Индексы |
|---|---|---|
| `worldspawn` | 1 | #0 |
| `func_userportal` (`up_bdoor1`) | 1 | #7 |
| `character` (`AI_SPECIAL_VATAR` → `vatar`) | 1 | #12 |
| `trigger_ext` | 2 | #14, #17 |
| `worldsky` (`SKY_INDOOR`) | 1 | #15 |
| `trigger_teleport` | 1 | #16 |
| `info_player_start` | 1 | #18 |
| `engine_path` (таймлайны, камеры, платформа, эффекты) | 20 | #19–#31, #33–#39 |
| `sound` (фоновые, вне сценария) | 4 | #40–#43 |

Явных `trigger*` — 3 (#14, #16, #17). Реле (`messagepipe`/`messagebranch`), дверей (`dynamic`/`mergedsolid`), `teleportcontroller`, чекпоинтов и выходов на карте нет. Весь сценарий — три триггера + сеть `engine_path`.

## Каталог триггеров

### #14 — `TRIGGER_EXT`, безымянный, импульс в пустоту

- **Шаблон/класс:** `CLASSNAME=TRIGGER_EXT`, `TemplateChain=["TRIGGER_EXT"]` — прямой класс движка, `.xrg`-шаблона нет (в [Templates.xrg](../../analysis/work/muse-levels/registry/Templates.xrg) такого шаблона нет). Семантика — [objects.md](../../analysis/gameplay/objects.md) (`CWObject_Trigger_Ext`, `GC:0x1006C3E0`).
- **Объём/позиция:** `BSPMODELINDEX=1`, `ORIGIN=400.000000 -544.000000 56.000000`. `PHYSMODEL`/`TARGETNAME` нет. Далеко от старта (#18); достижимость выводом не устанавливается — геометрия подмодели не проверялась.
- **Условие:** касание объёма персонажем. `INTERSECTIONFLAGS` нет → умолчание класса `CHARACTER` (наследуемое; то же в ремейке — [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs):81). Уведомления `0x03`/`0x300` каждый физшаг, пока персонаж внутри.
- **Исходящее:** `IMPULSE=1`, `TARGETS=rdoor1` (ключ `TARGETS` ставит флаг `Impulse`) — `0x110` с `P0=1` всем объектам с именем `rdoor1`, отправитель — активатор. Ключей `MESSAGE*` нет.
- **Повторяемость:** `DELAY` нет → 0; `TRIGGERFLAGS` нет → 0 (без `Once`/`Random`/`Destroyable`/`Waitspawn`) — срабатывает на каждое уведомление. `INTERSECTOBJECTS`/`USE_RPGOBJECT`/`HITPOINTS`/`ACTIVE`/`WAITSPAWN` нет — урон игнорируется, USE-ветки нет, `ACTIVE` у `trigger_ext` не используется.
- **Адресат отсутствует:** имени `rdoor1` нет ни в выгрузке, ни в сыром `.XW` (ровно 1 вхождение — собственная ссылка триггера). Каждое касание уходит в пустоту. Данные.

### #16 — `TRIGGER_TELEPORT`, безымянный, телепорт без цели

- **Шаблон/класс:** `CLASSNAME=TRIGGER_TELEPORT`, `TemplateChain=["TRIGGER_TELEPORT"]` — прямой класс (`GC:0x1002A9D0`, `GC:0x1002AA70`, `GC:0x100296D0`), см. [objects.md](../../analysis/gameplay/objects.md).
- **Объём/позиция:** `BSPMODELINDEX=2`, `ORIGIN=0.000000 -608.000000 32.000000`. `PHYSMODEL`/`TARGETNAME` нет.
- **Условие:** касание объёма. `INTERSECTIONFLAGS`/`TRIGGEROBJECTS` нет → умолчание `CHARACTER` (наследуемое). `ACTIVE` нет → только уведомления, без опроса по тикам.
- **Исходящее/результат:** `TARGET=sigetele` — перенос в `M_объекта · M_триггера⁻¹ · M_цели` со случайным выбором цели; удача — `0x211` прибывшему, занято — `0x106` мешающим. Но цели нет: `sigetele` встречается в сыром `.XW` ровно 1 раз (собственная ссылка). Поведение оригинала при пустом множестве целей в этом разборе не установлено; ремейк в этом случае молча ничего не делает ([Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs):428-431).
- **Прочее:** `TELEPORT_SILENT` нет → штатные эффекты (`Explosion2`, зацикленный `TELEPORT3` в слот звука), но SFX `TELEPORT1/2/3` в `.xwc` отсутствуют — в оригинале телепорт беззвучен ([objects.md](../../analysis/gameplay/objects.md)).

### #17 — `TRIGGER_EXT`, безымянный, пуск ролика

- **Шаблон/класс:** `CLASSNAME=TRIGGER_EXT`, `TemplateChain=["TRIGGER_EXT"]` — прямой класс движка (см. #14).
- **Объём/позиция:** `BSPMODELINDEX=3`, `ORIGIN=-416.000000 -944.000000 -232.000000` — те же XY, что у старта #18 (`-416,-944,-240`), на 8 выше. Вывод: игрок появляется внутри или вплотную к объёму, ролик стартует сразу (точная геометрия подмодели 3 не проверялась).
- **Условие:** касание игроком. `INTERSECTIONFLAGS=Player` (сужает умолчание `CHARACTER`): уведомления `0x03` только от объектов с флагом `PLAYER`.
- **Исходящее:** `MESSAGE_INSTANT0="0x110;master;1;"` — формат `КОД;ЦЕЛЬ;PARAM0;СТРОКА`: импульс `0x110` (IMPULSE) объекту `master` (единственное совпадение — #19, без учёта регистра), `P0=1` (у `engine_path` — Play последовательности 0), отправитель — активатор (игрок), `P1` — владелец записи (#17). Ключей `TARGETS`/`IMPULSE` нет.
- **Повторяемость:** `DELAY=-1`, `TRIGGERFLAGS=Once` — срабатывает один раз и больше никогда: счётчик `-1` не тикает, отложенная часть не уходит, объект остаётся навсегда (проверено по оригинальной функции `GC:0x1006C8D0`, см. [objects.md](../../analysis/gameplay/objects.md)). `Random`/`INTERSECTOBJECTS`/`USE_RPGOBJECT`/`HITPOINTS` нет.

## Связанные объекты и сообщения

Порядок полей: `MESSAGE*` — `КОД;ЦЕЛЬ;PARAM0;СТРОКА`; `TIMEDMESSAGE*` — `t;КОД;ЦЕЛЬ;PARAM0;СТРОКА`; `TIMEDSOUND*` — `t, звук` (= `0x31` себе). Пустая цель — сам владелец; `$player` — ближайший к владельцу игрок; `$activator` — отправитель Play-импульса; `$this` — владелец. Спеццели — не отсутствующие объекты. `RESOURCEDATA n` — номер элемента пути в ресурсах мира, не координата. Импульс `0x110` с `p≥1` у `engine_path` — Play последовательности `p−1` (`GC:0x1001CA10`); `JUMP "t,имя"` в тике `round(t·20)−1` шлёт цели импульс 1 и дальше отдаёт её матрицу (`GC:0x10018D90`) — см. [world.md](../../analysis/gameplay/world.md).

### #19 `master` — главный таймлайн (без пути и `RESOURCEDATA` — чистый таймер)

Запускается импульсом 1 от #17. `ORIGIN=176,360,128`.

| t, с | Сообщение (исходная строка) | Адресат | Расшифровка |
|---|---|---|---|
| 0 | `0;0x100e;$player;1;` | игрок | `0x100E` — отдать игрока под ИИ (`P0=1`; см. [ai.md](../../analysis/gameplay/ai.md)) |
| 0 | `0;0x110;cam1;1;` | #20 `cam1` | Play камеры 1; её `$activator` = игрок |
| 0.1 | `0.1;0x111;$player;5;Gameplay\talking:1` | игрок | `0x111` тип 5 — замещающая анимация `Gameplay\talking:1` (типы — [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md)) |
| 3 | `3;0x110;platfx;1;` | #26–#29 `platfx` (4 совпадения) | Play эффектов платформы |
| 3 | `3;0x110;plat;1;` | #24 `plat` | Play платформы (последовательность 0) |
| 5 | `5;0x1011;$player;0;4, 3, 5` | игрок | `0x1011` — тряска камеры: сила 4, длительность 3 с, скорость 5 ([character.md](../../analysis/gameplay/character.md)) |
| 5 | `5;0x110;fx1;1;` | #21–#23 `fx1` (3 совпадения) | запуск взрыва |
| 5 | `5;0x31;;0;dem_expl11c` | сам #19 | звук `dem_expl11c` в точке master |
| 6.5 | `6.5;0x110;player;1;` | #25 `player` | Play пути ввоза игрока |

### Камерная цепь `cam1→cam2→cam3→cam4→cam5`

- #20 `cam1` (`FLAGS=GamePhysics`, `TYPE=1`, `RESOURCEDATA=0`, `JUMP=10,cam2`): `0;0x1008;$player;0;` — ставит игроку `AI_SCRIPTONLY` (режим ролика; снимают `0x1009`/объект игры, см. [ai.md](../../analysis/gameplay/ai.md)); `10;0x110;vatartalk;1;` — старт диалога одновременно с уходом камеры.
- #30 `cam2` (`GamePhysics`, `TYPE=1`, `RESOURCEDATA=7`, `JUMP=9,cam3`) — транзит, сообщений нет.
- #31 `cam3` (`TYPE=1`, `RESOURCEDATA=8`, `JUMP=10,cam4`, без `FLAGS`) — транзит; без `GamePhysics` матрицу на экране двигает клиент ([world.md](../../analysis/gameplay/world.md)). Данные, не проблема.
- #37 `cam4` (`RESOURCEDATA=12`, `JUMP=12,cam5`, без `FLAGS`/`TYPE`) — транзит, аналогично ведётся клиентом.
- #35 `cam5` (`TYPE=1`, `RESOURCEDATA=10`, без `FLAGS`): `1.4;0x31;;0;dem_expl11c` (звук от самой камеры); `1.5;0x110;fx2;1;` (#33/#34/#38); `1.5;0x1011;$player;0;7, 1, 5` (тряска 7/1 с/5); `2;0x110;player2;1;` (#36).
- **Хронометраж цепи — вывод:** cam1 с t=0 → JUMP t=10 → cam2 (+9 ≈ 19) → cam3 (+10 ≈ 29) → cam4 (+12 ≈ 41) → cam5 (тряска/взрыв ≈ 42.5, `player2` ≈ 43). Хвост на cam5 ≈ 6 с до конца ролика (49 с).

### #25 `player` и #36 `player2` — ввоз и довоз игрока

- #25 (`FLAGS=GamePhysics+Unreliable`, `RESOURCEDATA=2`): `0;0x5001;$player;0;player` — персонаж сам переносится в матрицу случайного объекта с именем `player`, т.е. сюда же, в точку `(0,60,33)` (единственное совпадение; семантика персонажа `GC:0x10152EE0`, см. [character.md](../../analysis/gameplay/character.md)); `0.1;0x111;$player;1;` — следовать за отправителем (#25), режим 0 — путь «везёт» игрока.
- #36 `player2` (`FLAGS=GamePhysics`, `RESOURCEDATA=11`): `0;0x111;$player;16;` — следовать за отправителем (#36), режим 8.

### #24 `plat` и #26–#29 `platfx` — платформа и её эффекты

- #24 `plat` (`FLAGS=GamePhysics`, `TYPE=1`, `BSPMODELINDEX=4`, `RESOURCEDATA=1`): движущаяся подмодель мира — мост/плита. `TIMEDSOUND`: `0, door_deep02b`; `1.4, door_deep07b`; `0, door_slowed05b`; `0.1, door_slowed05a`.
- #26–#29 `platfx` (одинаковые MODEL-частицы, `RESOURCEDATA=3,4,5,6`, `ATTACH="…, plat"` + `FORCEORIGIN` — едут вместе с платформой): только у #28 есть `TIMEDSOUND` (`0, forc_magicc02b`; `1, forc_mord08a`). Остальные три — чистая геометрия эффектов.

### `fx1` (#21–#23) и `fx2` (#33/#34/#38) — взрывы

- `fx1`: три MODEL-частицы (дым `p_smokeblob01b` + два огня `p_fireblob02`), без путей и сообщений — стартуют импульсом master; точный механизм старта эмиссии в этом разборе не устанавливался (та же оговорка, что у `Tele` в [Csd05.md](Csd05.md)).
- `fx2`: #33 (дым, без пути), #34 (`TYPE=1`, `RESOURCEDATA=9`, `TIMEDSOUND 0, forc_magicc03b`), #38 (`TYPE=1`, `RESOURCEDATA=13`, сфера `smb1`).

### #39 `Vatartalk` и #12 `vatar` — диалог

- #39 (`TARGETNAME=Vatartalk`, без пути — чистый таймер, `ORIGIN=-2,363,26`): восемь реплик `0x100C` (P0 — номер пункта диалога) Ватару: 112 (t=0), 113 (3), 114 (7), 115 (11), 116 (14), затем `17;0x31;;0;vat_roar04` (рык от самого #39, точка рядом с Ватаром), 118 (20), 119 (23), 120 (26). Номер 117 пропущен — данные.
- #12 `vatar` (`AI_SPECIAL_VATAR` → `template_char` → `character`; шаблон [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg):3457): `TARGETNAME=vatar`, `ORIGIN=0,340,8`, `ANGLES=0,0,90`. Переопределения карты: `TEAM=-2` (в шаблоне 1), `AI_PERSONALITY=Normal` (в шаблоне `Berserker`), `AI_BEHAVIOUR=Hold` (в шаблоне `Vatar`), чувства ужаты (`AI_REACTION=0.01`, `AI_SIGHTRANGE`/`AI_HEARINGRANGE`/`AI_FOV`/`AI_AWARENESS=1`, `AI_MAXDISTANCE=1`); `MODEL=Players\Vatar\Vatar` совпадает с шаблоном (кроме регистра), `DIALOGUE=Dlg_Vatar` — ключ карты. Ключей `ON_*`/`SCRIPT_*`/`AI_IMPULSE*` нет; входящие — только реплики `0x100C`. Оружие/здоровье (3500 HP) — из шаблона, в ролике не используется.

### Прочие объекты

- #7 `up_bdoor1` (`FUNC_USERPORTAL`: `PORTALSTATE=0`, `USERPORTAL=1` — портал BSP №1, начально закрыт). Ни один путь не несёт ключа `USERPORTAL`, сообщений на `up_bdoor1` нет — в сценарии инертна; влияет только на отсечение невидимого у клиента ([world.md](../../analysis/gameplay/world.md)). Данные.
- #15 `SKY_INDOOR` (`Sky_ELM16`, туман 0–5000, `0xff602020`, плотность 1.5) и #40–#43 `sound` (фоновые `lop_organic02f`/`lop_organic03d`, случайный `rn_gore01` 9–18 с) — вне сценария.

## Цепочки событий

1. **Старт:** спавн #18 → касание #17 → `0x110;master;1` (однократно; повторные касания — тишина).
2. **t=0–0.1:** игрок под ИИ (`0x100E`), Play `cam1` (`AI_SCRIPTONLY` игроку), замещающая анимация `Gameplay\talking:1`.
3. **t=3:** Play `plat` (движение + дверные звуки) и `platfx` (эффекты едут с платформой).
4. **t=5:** тряска камеры (4/3 с/5), взрыв `fx1`, звук `dem_expl11c`.
5. **t=6.5:** ввоз игрока — телепорт в точку `player`, следование за путём (режим 0).
6. **t=10:** `cam1` уходит на `cam2` (JUMP) и стартует `Vatartalk`; камеры идут `cam2→cam3→cam4→cam5` (≈19/29/41 с).
7. **t=10–36:** реплики Ватара 112–116, рык `vat_roar04` (≈27), реплики 118–120 (117 пропущена).
8. **t≈42.5–43:** на `cam5` — звук взрыва, `fx2`, тряска (7/1 с/5), довоз игрока (`player2`, режим 8).
9. **t=49:** конец ролика по `cutscene_length` + затемнение 2 с. Отдельного сообщения завершения ролик не шлёт.
10. **Вне цепи:** #14 при каждом касании шлёт импульс в пустое `rdoor1`; #16 переносит в пустое `sigetele`; портал `up_bdoor1` статичен.

Все именные адресаты, кроме `rdoor1` и `sigetele`, разрешаются (единственные или кратные совпадения перечислены выше); `$player`/`$activator` — спеццели. Циклов и разрывов рабочей цепи нет.

## Проблемы оригинала и расхождения ремейка

- **Данные:** `rdoor1` (#14) и `sigetele` (#16) не разрешаются: в сыром `.XW` по одному вхождению каждого — собственные ссылки триггеров. #14 спамит в пустоту при каждом касании; эффект #16 при пустом множестве целей не установлен.
- **Данные:** `cutscene_cameratarget Cam01` не совпадает ни с одним `TARGETNAME` (`cam1`–`cam5`; в `.XW` ноль вхождений `cam01` даже без учёта регистра). Как оригинал выбирает стартовую камеру — не установлено.
- **Данные:** пропуск реплики 117 в `Vatartalk`; `cam3`/`cam4`/`cam5` без `GamePhysics` (ведутся клиентом — штатно, см. [world.md](../../analysis/gameplay/world.md)).
- **Проверено по оригинальной функции:** защёлкнутый `DELAY=-1`+`Once` (#17), `0x110→Play` (`GC:0x1001CA10`), тик `JUMP` (`GC:0x10018D90`), матрица телепорта (`GC:0x1002A9D0`), разбор `TIMEDMESSAGE` и спеццели (`GC:0x10016B30`, `GC:0x100261E0`) — см. [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md).
- **Паритет ремейка есть (статически):** `DELAY=-1`/`Once`/маска `Player`/`TARGETS`/`MESSAGE_INSTANT` — [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs); `TIMEDMESSAGE`/`JUMP`/`ATTACH` — [Attach.cs](../../src/Reclave.Game.Server/Attach.cs); `0x1008`/`0x1009`, `0x100E` (`AiControl`), `0x100C` (`PlayDialogue`), `0x111`, `0x5001` — [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs), коды — `GameMessages`; телепорт без цели безопасен ([Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs):428-431). Статический разбор runtime-паритет не доказывает.
- **Существенное расхождение ремейка (статически):** обе тряски (`master` t=5 `4, 3, 5`, `cam5` t=1.5 `7, 1, 5`) — текстовые записи `0x1011` со строкой, а [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs):908 применяет тряску только при `Data is CameraShakeInfo`; разбора строки в тряску не найдено (`CameraShakeInfo` конструируется только в [Effects.cs](../../src/Reclave.Game.Server/Effects.cs)). По Р15 (ошибки ремейка чиним) — проверить и чинить; runtime не проверен.
- **Замечание по ремейку (вывод, не установлено):** `StartCutscene` ищет камеру точным `FindRandom(cameraName)` ([GameObject.cs](../../src/Reclave.Game.Server/GameObject.cs):45-47) — с `Cam01` из Campaign.xrg на этой карте он ничего не найдёт; зависит от того, что ремейк передаёт туда в потоке кампании (в этом разборе не проверялось).
- **Несущественно:** `Func_UserPortal` в ремейке только зарегистрирован без поведения ([GameServerClasses.cs](../../src/Reclave.Game.Server/GameServerClasses.cs):21) — на этой карте портал всё равно инертен.

## Сценарии проверки (предложены, не выполнялись)

1. **Автозапуск:** загрузить карту → спавн в #18 → #17 однократно шлёт `master` 1; повторные касания объёма ничего не дают (`DELAY=-1`).
2. **Открывающая секвенция (t=0–6.5):** игрок под ИИ, камера `cam1`, анимация `talking:1`; на t=3 едет `plat` со звуками дверей и `platfx`; на t=5 — тряска, взрыв `fx1`, `dem_expl11c`; на t=6.5 игрок телепортируется в `(0,60,33)` и следует за путём.
3. **Камеры и диалог:** переходы `cam1→cam2→cam3→cam4→cam5` ≈ t 10/19/29/41; `Vatartalk` стартует на t=10; реплики 112–116, рык, 118–120 слышны/видны в свои секунды; 117 отсутствует.
4. **Финал камеры:** на `cam5` ≈ t 42.5 — взрыв `fx2` + тряска (7/1 с/5); ≈ t 43 — `player2` ведёт игрока; t=49 — конец ролика и затемнение 2 с.
5. **Мёртвые объёмы:** коснуться #14 (#14: `400,-544,56`) → никаких видимых изменений (адресат `rdoor1` пуст); войти в #16 (`0,-608,32`) → никакого переноса (цель `sigetele` пуста), без зависаний и спама в консоль сверх штатного.
6. **Независимость от сложности:** пройти на обычной и высокой сложности — сценарий идентичен (`SERVERFLAGS` нигде нет; портал `up_bdoor1` закрыт в обоих случаях).
