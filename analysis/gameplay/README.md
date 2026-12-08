# GameClasses.dll: карта геймплея

`Sbz1\GameClasses.dll` — весь геймплей Enclave: объекты мира, персонажи, оружие и магия, ИИ,
эффекты, правила и кампания. Здесь — карта модуля и общее устройство; подсистемы разобраны в
отдельных документах этой папки. Сделано по IDA-выгрузке и коду `GameWorld.dll`, который вызывает
эти классы. Всё, что помечено «гипотеза», проверено только косвенно.

| Документ | О чём |
|---|---|
| [objects.md](objects.md) | жизненный цикл объекта, слоты `CWObject`, сообщения, текстовые сценарии уровней, триггеры и реле, флаги |
| [world.md](world.md) | объекты уровня: пути и двери, разрушаемое, свет, модели, небо и туман, звуки |
| [character.md](character.md) | персонаж (игрок и NPC): управление, физика движения, камера, анимация, урон и смерть |
| [physics.md](physics.md) | физика в игре: как ходит, прыгает, плавает, лазает и падает персонаж, бокс и смерть, отброс, снаряды и предметы, лучи, клиент и предсказание, странности оригинала |
| [rpg.md](rpg.md) | предметы, оружие, магия, инвентарь, характеристики, формула урона, подбор предметов |
| [ai.md](ai.md) | ИИ: ядро (слоты, поля, такт), кадр управления, активация и экономия, ключи, восприятие, оружие, события, боссы |
| [ai-behaviours.md](ai-behaviours.md) | поведения и личности, сценарный блок, импульсы `0x111` и режимы следования, что используют уровни |
| [ai-navigation.md](ai-navigation.md) | движение ИИ: `MoveTo`, запрос пути «прямо → граф → сетка», места поиска, следование, застревание, летающие |
| [game.md](game.md) | объект игры, кампания, золото и награды, чекпоинты, сохранения, окна |
| [effects.md](effects.md) | снаряды, взрывы, зоны урона, процедурные модели и система частиц |
| [sounds.md](sounds.md) | кто в игре какие звуки издаёт: пути звука, персонаж (шаги из событий анимаций, прыжок, падение, вода, боль, голос), оружие и снаряды, объекты мира, лай ИИ, меню; данные и мёртвые ключи |
| [multiplayer.md](multiplayer.md) | режимы DM, TeamDM и CTF, их данные, карты и окна; кампания на нескольких игроков, разделённый экран, как попробовать в оригинале, что нужно ремейку для кооператива |

Форматы данных, найденные по ходу: запечённые пути в `.xw` —
[../formats/paths.md](../formats/paths.md), сохранения — [../formats/savegame.md](../formats/savegame.md).
Движок, на котором всё это работает (сервер и его API, физика и столкновения, клиент, ресурсы,
звук), разобран в [../engine/](../engine/README.md).

## Исходные данные

- `analysis/ida/GameClasses.dll.asm` и `.c` — выгрузка IDA 9.3 из Steam-версии (MD5
  `5ae7c1845ee288f14f2252375a16a7f2` совпадает с [../exe.md](../exe.md#модули-steam-версии)), сборка
  2003-01-10, PDB `...\P3GAMECLASSES\P3GameClasses___Win32_RTM\GameClasses.pdb`. Hex-Rays
  декомпилировал 6 834 функции, не смог две (`1003A332`, `10179534`) — их читать по `.asm`.
- `analysis/work/ida/GameClasses.dll.*` — наша пакетная выгрузка (`ida_export.py (скрипт удалён в acbfc5c, см. git history)`, 4,5 мин):
  8 290 функций без ошибок, списки функций, строк и vtable. 2 508 методов получили имена вида
  `Класс__vNN_адрес`, где NN — **шестнадцатеричный** номер слота, а класс — первая vtable в памяти,
  в которой есть эта функция (не обязательно класс, который её определил). Строковые литералы в
  нашей выгрузке — имена IDA (`aBrushflags`); текст к ним — в объявлениях в начале
  `ida/GameClasses.dll.c`.
- Данные: `Sbz1\registry\*.xrg` (шаблоны `Tpl*`, предметы `Rpg*`, `Tpl_AICharacters`, `Campaign`,
  `Sv*`), 148 миров `Worlds\*.xw`, сохранения `Sbz1\Save\*`.

## Состав модуля

Исходники (по строкам `__FILE__`): `p3gameclasses\wobj_char*.cpp` (char, charanim, charclientdata,
charcreate, chario, charmechanics, charphys, charspectator), `wobj_player.cpp`, `wobj_rpg.cpp`,
`wrpg\wrpgcore.cpp`, `wobj_weapons\wobj_spells.cpp`, `wobj_sys\wobj_trigger.cpp`,
`wobj_game\wobj_gamecampaign.cpp`, `wobj_game\wobj_gamep3.cpp`, `wobj_ai\wobj_areainfo\*.cpp`,
`wobj_misc\wobjects.cpp`, `wobj_misc\wobj_model_butterfly.cpp`, `models\wpartcls.cpp`,
`models\wmodel_debris.cpp`, `models\wmodel_crosshair.cpp`. Статически вкомпилирован код движка:
`mos\classes\gameworld\wobjcore.cpp`, `wclass.cpp`, `wobjects\wobj_hook.cpp`,
`wobj_simplemessage.cpp`, `wobj_system.cpp`, `mos\xr\*.cpp`, `mcc\mrtc.cpp`.

Экспорт — только `MRTC_GetClassContainer` и служебные функции MRTC, плюс две структуры
`CDAPFN0506_*CheckServer` (гипотеза: след защиты диска). Всё остальное модуль отдаёт через реестр
классов.

### Классы

- **MRTC-реестр — 228 классов**, которые можно создать по имени: 133 `CWObject_*`, 62
  `CXR_Model_*`, 29 `CRPG_Object_*` и четыре служебных. Регистрирует их статический
  инициализатор: `sub_10002680(запись, "Имя", размер, флаги, функция_создания, запись_родителя)`,
  затем у объектов мира — 16 клиентских функций в записи с `+0x20`. Флаг 256 — объект мира.
- **RTTI — 542 имени**, из них у 481 есть массив базовых классов. Сверх MRTC это 63 класса `CAI_*`
  (создаются напрямую), вспомогательные структуры и шаблоны контейнеров.
- **MRTC-родитель — не всегда база C++**: из 228 классов расходятся 69. `CWObject_Projectile`
  зарегистрирован под `Ext_Model`, а наследует `Damage`; `Hook_To_*` — `Hook`, а не `Attach`;
  `P3DM` наследует незарегистрированный `CWObject_P3`; `CXR_Model_*` зарегистрированы под
  `CReferenceCount`. Поведение наследуется по C++, поэтому деревья ниже построены по RTTI.

Уровни называют класс без префикса `CWObject_` (`light` → `CWObject_Light`), обычно через
шаблоны ([../formats/level-objects.md](../formats/level-objects.md)).

### Дерево объектов мира

Размеры объектов — байты из регистрации. Полное дерево печатает
`python classes.py (скрипт удалён в acbfc5c, см. git history) GameClasses tree CWObject_CoreData CWObject_`.

```
CWObject_CoreData
└─ CWObject (484)
   ├─ Game (492) → P3 → P3DM (17 104) → P3TeamDM (17 120) → GameCampaign (17 800), P3CTF (17 168)
   ├─ Model (484)
   │  ├─ Attach (624) → Hook (624) → Engine_Path (636) → Dynamic (636), Prefab (660)
   │  │                             → Engine_Rotate, Engine_Wheel, Hook_NoRotate, Hook_Projectile,
   │  │                               Hook_To_Circle, Hook_To_Line, Hook_To_Target, Siege (964)
   │  ├─ Ext_Model (512) → Damage (552) → Projectile (700) → Tracer, Bounce, Instant, Weapon_Rocket,
   │  │                  │                                  Spell_FireBolt …
   │  │                  │               → Explosion (600), PainBox (580) → FireWall,
   │  │                  │                 AttachModel (564), StaffShockwave
   │  │                  → Ext_ModelEmitter, RocketTrail, Blizzard, Bolt, ClientDebris, …
   │  ├─ Light (508) → Light2, DynamicLight2, Light_Flame, Light_WallTorch/3/5
   │  ├─ Physical (500) → RPG (504) → Player (504) → Character (1 672) → Spectator → …Intermission
   │  │                 → Item (796), TestRaft
   │  └─ AnimModel, Static, MergedSolid, Emitter, Sound, WorldSpawn, WorldSky, Wallmark, Model_*,
   │     Func_Float/LOD/Plat/RotatePlat, Trigger_RPG, … (ещё 30)
   ├─ Trigger (504) → DarkZone, FleeZone, Trigger_AIDie/AccPad/ChangeWorld/Checkpoint/Damage/
   │                  Destroy/Message/Teleport/TransitZone
   ├─ Trigger_Ext (596) → Trigger_WaterJump
   ├─ Info_Player_Start → Info_Intermission
   └─ AreaInfo, Flare, FogVolume, Func_Mirror, Func_Portal, Func_UserPortal, Game_Settings,
      Info_Teleport_Destination, MessageBranch, MessagePipe, NavNode, Null, System,
      TeleportController
```

Остальные семейства: `CRPG_Object` — [rpg.md](rpg.md#классы); `CAI_*` — [ai.md](ai.md);
`CXR_Model_*` — [effects.md](effects.md#процедурные-модели-cxr_model_).

## Как устроен объект

Подробно — в [objects.md](objects.md); здесь главное.

- **Сервер и клиент даже в одиночной игре.** Серверный объект — экземпляр класса с виртуальными
  методами; клиент держит лёгкую копию (`CWObject_CoreData`) и вызывает для неё 16 статических
  функций класса (обновление, предсказание, отрисовка, сообщения). Сервер шлёт клиенту дельты полей,
  помеченных «грязными».
- **Тик 20 Гц** (0,05 с, `GameWorld.dll` `100AED30`). Время объектов хранится в тиках, секунды из
  ключей умножаются на 20, скорости задаются в единицах за тик.
- **Создание из уровня:** `OnCreate` (слот 17) → `OnEvalKey` (16) на каждый ключ →
  `OnInitInstance` (19) → `OnFinishEvalKeys` (18); когда созданы все — `OnSpawnWorld` (22) и
  второй проход (23). Каждый тик — `OnRefresh` (27). Класс может удалить себя уже при создании
  (так исчезает весь статический свет).
- **Сообщения** — 48-байтная структура `{код, два параметра, отправитель, два вектора, данные}`,
  синхронный вызов `OnMessage` (25) с ответом. Адресация — по индексу, по имени (`TARGETNAME`, всем
  объектам с этим именем) или отложенно. Самое частое — импульс `0x110`, смысл которого каждый класс
  определяет сам.
- **Сценарии уровней — это данные**: строки `КОД;ЦЕЛЬ;ПАРАМЕТР;СТРОКА` в ключах триггеров,
  путей и предметов, с особыми целями `$activator`, `$player`, `$game`. На 148 уровнях таких записей
  больше 11 тысяч, чаще всего — импульсы, звуки, команды ИИ и появление объектов.

## Что нужно ремейку и в каком порядке

Какие классы стоят на уровнях — в [../formats/level-objects.md](../formats/level-objects.md#какие-классы-нужны-уровням).
Где описан каждый из них:

| Класс на уровнях (объектов) | Документ |
|---|---|
| `light` (6 088), `engine_path` (4 450), `model` (2 832), `dynamic` (2 721), `sound` (743), `static` (657), `emitter` (365), `mergedsolid` (348), `worldspawn` (148), `func_userportal` (106), `info_player_start` (95), `animmodel` (81), `prefab` (67), `model_butterfly` (67), `wallmark` (61), `worldsky` (54), `engine_rotate` (48), `info_intermission` (34), `hook_to_target` (32), `engine_wheel` (24), `hook` (20), `hook_norotate`, `siege`, `hook_to_line`, `model_toggle` | [world.md](world.md) |
| `trigger_ext` (1 810), `trigger_destroy` (104), `trigger` (70), `trigger_teleport` (60), `info_teleport_destination` (43), `trigger_damage` (42), `fleezone` (38), `trigger_accpad` (24), `trigger_waterjump` (20), `trigger_aidie`, `objanim`, `trigger_message`, `messagepipe`, `darkzone`, `teleportcontroller`, `system` | [objects.md](objects.md#триггеры-и-реле) |
| `character` (1 052) | [character.md](character.md), [ai.md](ai.md) |
| `item` (688), `rpg` (61) | [rpg.md](rpg.md#подбор-предметов) |
| `ext_model` (552) | [effects.md](effects.md#ext_model-552-на-уровнях) |
| `areainfo` (35), `navnode` | [ai.md](ai.md) |
| `trigger_checkpoint`, `game_settings` | [game.md](game.md) |

Порядок работ:
1. **Просмотрщик уровней:** пути и разрушаемое на ключе 0, скрытые до появления объекты, туман из
   `worldsky`, модели и процедурные эффекты (`Particles`, `Fire`, `WaterTile`) — [world.md](world.md),
   [effects.md](effects.md).
2. **Мир:** тик 20 Гц, сообщения и текстовые сценарии, триггеры, машина состояний путей —
   [objects.md](objects.md), [world.md](world.md).
3. **Персонаж игрока:** кадр управления, физика и предсказание, камера, анимация —
   [character.md](character.md), [physics.md](physics.md).
4. **Бой:** предметы и оружие, урон, снаряды и взрывы — [rpg.md](rpg.md), [effects.md](effects.md).
5. **NPC:** ИИ поверх того же персонажа — [ai.md](ai.md), поведения и сценарии —
   [ai-behaviours.md](ai-behaviours.md), движение и поиск пути — [ai-navigation.md](ai-navigation.md) и
   [../engine/navigation.md](../engine/navigation.md).
6. **Кампания:** объект игры, карта, снаряжение, брифинг, табло, сохранения — [game.md](game.md).

## Инструменты

Команды — из `analysis/`, с `python` и `PYTHONIOENCODING=utf-8`.

- `python classes.py (скрипт удалён в acbfc5c, см. git history) GameClasses mrtc` — реестр MRTC: запись, класс, размер, флаги, функция
  создания, родитель MRTC, клиентские функции. `rtti` — базы C++ по массивам RTTI. `tree КОРЕНЬ
  [ПРЕФИКС]` — дерево по базам C++ с размерами. `slot КОРЕНЬ СЛОТ [--callees]` — у каждого класса,
  где слот отличается от базы, — строки и метки `case` этой функции: `slot CWObject 16` даёт ключи
  `OnEvalKey` всех классов, `slot CWObject 25` — их `OnMessage`. `vtable КЛАСС` — главная vtable
  класса с именами методов из строк; `python classes.py (скрипт удалён в acbfc5c, см. git history) GameWorld vtable CWServer_P3 --calls
  GameClasses 480` — API сервера и сколько раз объекты зовут каждый слот. Работает и для
  `GameWorld`, `MXR`.
- `python cq.py (скрипт удалён в acbfc5c, см. git history) GameClasses fn АДРЕС` — функция из нашей выгрузки; `grep`, `refs`, `str`, `at`
  — поиск по телам и строкам (для `str` лучше `ida/GameClasses.dll.c`, там строки уже текстом).
