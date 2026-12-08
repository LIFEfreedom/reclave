# Deserted_Temple

## 0. Паспорт карты

- **Источник:** `Sbz1/Worlds/Deserted_Temple.XW`, имя мира `The Deserted Temple`, автор `Mikael Fredrik` (данные: #0 `WORLDSPAWN`: `RESOURCES Deserted_Temple.xrs`, `NAME`, `AUTHOR`, `PLAYERS 69`, `BSPMODELINDEX 0`).
- **Роль: миссия светлой кампании** (подтверждено данными). Запись `*l_m4` в [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg): `*location DesertedTemple`, `*type mission`, `*map Deserted_Temple`, награда `challenge:l_m5,character:druid,gold:200` + `specialaward_0 challenge:l_c1_1`, ролик победы `l_sb2`. Это 4-я миссия света; награда-персонаж — друид (спасаемый на карте Drudde, #824).
- **Старт:** один `INFO_PLAYER_START` #142 (`1128,352,-64`, углы `0,0,120`). Точек старта больше нет (данные).
- **«Выход»:** явного объекта выхода, смены мира или телепорта нет (данные: ни одного `trigger_changeworld`/`trigger_teleport` среди явных триггеров). Завершение — скриптовое: победа `0x128;$game;1;` в конце `MissionBreif2` (#680, t=51), поражение `0x128;$game;0;` при смерти Maccan (#596) или Maccan3 (#601). Дверь `Door` (#141, `1180,272,-8`, `RESOURCEDATA 51`) у старта открывается в финале (вывод: выходная дверь; семантика её последовательностей 0/1 из пути 51 статически не декодирована — не установлено).
- **Цели (вывод из цепочек):** дойти с востока на запад через MainDoor/Door2, набрать код на плитах, спасти друида, взять сокровище склепа (вооружает засады и финал), вернуться к `ReinForceTrg` и досмотреть финальный брифинг. Тексты реплик (диалог `LM04`) вне выгрузки — формулировки целей не установлены.
- **Режим/сложность:** ключа `SERVERFLAGS` нет ни у одного объекта выгрузки (данные: поиск по JSON пуст), gating по сложности отсутствует. `PLAYERS 69` проглатывается движком ([world.md](../../analysis/gameplay/world.md)). Чекпоинтов нет. Один старт — одиночная миссия.
- **Камера интермиссии:** `INTERM` (#147, `GamePhysics+AutoStart+Loop`, `RESOURCEDATA 52`) + `INFO_INTERMISSION` (#143, `PARENT INTERM`).

## 1. Перепись

Выгрузка: всего 852, удержано 798. Исключены из разбора (условие задания): корневые `light` 53 шт. и `prefab` 1 шт. Флоры/префабных корней среди триггеров нет. Ссылки сценариев на свет/флору/префабы ниже отмечены как внешние к разбору.

| Класс | Шт | Роль на карте |
|---|---|---|
| trigger_ext | 92 | касание, USE, урон, реле |
| trigger_destroy | 34 | разрушаемые узлы |
| engine_path/dynamic | 173/238 | двери, ловушки, таймеры |
| character | 48 | гарнизон и NPC |
| item | 28 | ключи, сокровище, монеты |
| mergedsoild/model/static | 21/106/15 | стены, мосты, декор |
| emitter/sound | 15/12 | взрывы, озвучка мест |
| прочее | 9 | старт, порталы, rpg, areainfo |

Явных `trigger*` — **126** (индексы — в `trigger_indices` результата; изучены все). `trigger_message`, `trigger_teleport`, `messagepipe`, `messagebranch`, чекпоинтов среди явных нет (данные).

## 2. Как читать каталог

- Индекс `#NNN` — позиция в исходном `OBJECTATTRIBS` (с нуля), не runtime-ID.
- Все 92 `trigger_ext`: `CLASSNAME TRIGGER_EXT`, `TemplateChain [TRIGGER_EXT]` — без шаблонов. Ни у одного нет ключей `PHYSMODEL`, `ACTIVE`, `INTERSECTOBJECTS`, `WAIT`, `Random`, `MESSAGE_DELAYED*`, `LINKEDTRIGGERS` (данные). Умолчания класса ([objects.md](../../analysis/gameplay/objects.md)): `INTERSECTIONFLAGS=Character`, `TRIGGERFLAGS=0`, `DELAY=0`, `HITPOINTS=5`, `MINDAMAGE=0`, `MAXDAMAGE=-1`, `MAXDAMAGETYPE=0`, `SPECIALDAMAGE=0`.
- Все 34 `trigger_destroy`: `CLASSNAME TRIGGER_DESTROY`, без шаблонов; касаний не замечают, бьются уроном; на нуле шлют `0x110` с `MODE` на `TARGET` и на собственное имя (самоудаление + удаление одноимённых; без `TARGETNAME` — многоразовые).
- Формат записей: триггер `КОД;ЦЕЛЬ;P0;СТРОКА`, путь `t;КОД;ЦЕЛЬ;P0;СТРОКА`. У `0x110` отправитель — активатор; у остальных — владелец записи. Имена целей — без учёта регистра; `$player/$activator/$game/$this` — спеццели.

| Код | Имя | Параметры |
|---|---|---|
| 0x110 | импульс | P0 — значение |
| 0x111 | команда ИИ | P0 — тип, строка — аргумент |
| 0x30/0x31 | уничтожить/звук | строка — имя звука |
| 0x100B/0x100C | появление/реплика | P0 — режим/номер |
| 0x128/0x129/0x12A | финал/награда/затемнение | P0 — результат/номер/мс |
| 0x1 | пауза пути | P0 — ждущий импульс |
| 0x1012/0x1016/33 | маска/предмет/слот звука | по ключу |

Значения `0x111` на карте ([ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md)): 0 отпустить, 1 следовать-«морковка», 3 следовать режим 1, 5 анимация по имени, 7 урон себе N, 9 идти к объекту, 15 призрак, 20/21 вектор хода/поворота, 22 защёлка приседа, 23 прыжок, 24 оружие, 30 взгляд в точку прицеливания, 36 атака, 40 команда, 43 дальность зрения, 64 Survive, 65 Patrol (строка — путь), 69 Hold.

## 3. Каталог trigger_destroy (34)

- **#58, #59 — `stairst` (пара, два совпадения).** `-124.25,12.5,-231.19` BSP22 / `-174.25,12.5,-254.19` BSP23. `HITPOINTS 40`. #58 `MODE 1 → TARGET stairs`, #59 `MODE 2 → TARGET stairs` (#52). Выстрел по любому звену ломает лестницу (последовательность 0/1) и удаляет оба звена. Одноразовые.
- **#106 `StoneWall2`, #107 `StoneWall21`.** `774,776.5,-250` BSP49 / `774,757.5,-250` BSP50. #106 `MODE 1 → StoneWall2t1` (#191), `HITPOINTS 80`; #107 `MODE 1 → StoneWall2t2` (#190), `HITPOINTS` отсутствует (умолчание класса; [objects.md](../../analysis/gameplay/objects.md) указывает 100 — верхний сегмент бьётся легче нижнего). Каждый путь гасит парный триггер — срабатывает только один вариант обрушения.
- **Северные витражи (12): #324, #326, #328, #330, #331, #332, #337, #339, #341, #342, #343, #344.** Все `HITPOINTS 5`, `MODE 1`. Пары сторон одного окна: `GlasRu01Trg1→GR1Ctrl1` (#324), `GlasRu01Trg2→GR1Ctrl2` (#330); `02: #326→GR2Ctrl1`, `#331→GR2Ctrl2`; `03: #328→GR3Ctrl1`, `#332→GR3Ctrl2`; `04: #344→GR4Ctrl1`, `#337→GR4Ctrl2`; `05: #343→GR5Ctrl1`, `#339→GR5Ctrl2`; `06: #342→GR6Ctrl1`, `#341→GR6Ctrl2`. ORIGIN `x∈{356…539}, y∈{771…799}, z=18`, BSP188–199. Каждый контроллер гасит свой триггер и парный контроллер — окно бьётся один раз с любой стороны.
- **Южные витражи (12): #432–#443.** Все `HITPOINTS 5`, `MODE 1`, `z=18`, `y∈{-91…-63}`: `GlasRu07Trg2→GR7Ctrl2` (#432), `08Trg2→GR8Ctrl2` (#433), `09Trg2→GR9Ctrl2` (#434), `10Trg2→GR10Ctrl2` (#435), `11Trg2→GR11Ctrl2` (#436), `12Trg2→GR12Ctrl2` (#437), `12Trg1→GR12Ctrl1` (#438), `11Trg1→GR11Ctrl1` (#439), `10Trg1→GR10Ctrl1` (#440), `09Trg1→GR9Ctrl1` (#441), `08Trg1→GR8Ctrl1` (#442), `07Trg1→GR7Ctrl1` (#443). Та же одноразовая парная логика.
- **#423 → `Planka01`, #425 → `Planka02`.** Безымянные, `HITPOINTS 5`, `MODE 1`. `360,104,104` BSP259 / `352,114,104` BSP261. Обрушение досок; #423 дополнительно дёргает `BottleEP` (адресат отсутствует — см. §7). Без `TARGETNAME` — после нуля зовут цель при каждом новом уроне (повторные).
- **Кнопки благословения (3): #480 `K1Trg→MiniKnapp1`, #481 `K3Trg→MiniKnapp3`, #482 `K2Trg→MiniKnapp2`.** `HITPOINTS 5`, `MODE 1`, BSP298–300, `z=-27`. Гасятся путём `Wave2` при проходе дальше (окно благословения закрывается).
- **#711 → `WallDestruct2`.** Безымянный, `HITPOINTS 10`, `MODE 2`. `-403.5,387,-233` BSP399. Открывает вторую последовательность пролома `Stone Wall1`; импульса 1 стене никто не шлёт (данные). Повторный (без имени).

## 4. Каталог trigger_ext (92)

### 4.1. Главные двери и дверь-ловушка: #156, #159, #666, #460, #851

- **#156 безымянный.** `640,352,-32` BSP55. Касание: маска не указана (умолчание Character — игрок и NPC). `MESSAGE 0x110;MainDoor1;2;` + `MESSAGE_INSTANT0 0x110;MainDoor2;2;` ⇒ играть последовательности 1 обеих створок `MainDoor1/2` (#152/#151, портал `up_main`). Многоразовый.
- **#159 безымянный.** `224,352,-44` BSP58. Маска умолчания. `INSTANT0 0x110;Door2_1;1;`, `INSTANT1 0x110;Door2_2;1;` ⇒ открыть `Door2_1/2` (#158/#157, портал `up_main2`). Многоразовый.
- **#666 безымянный.** `544,352,-32` BSP377. Маска умолчания. `MESSAGE 0x110;MainDoor1;1;` + `INSTANT0 0x110;MainDoor2;1;` ⇒ открыть обе створки главной двери. Многоразовый.
- **#460 `TrickDoorTriggy`.** `368,336,-85` BSP288. Маска умолчания. `TRIGGERFLAGS Impulse+Once+WaitSpawn`: флаг `Impulse` без `TARGETS`/`IMPULSE` — холостой (данные). Вооружается только через `0x100b` от `Locksys` (#736, t=1.4). Огонь: `MESSAGE 0x110;Door2_1;2;`, `INSTANT0 0x100b;NewDoorTrg;0;` (вооружить #851), `INSTANT1 0x110;Door2_2;2;` (закрыть/2-е последовательности), `INSTANT2 0x110;DruidRoomStart;1;` (#520). Одноразовый (Once, DELAY 0 — самоудаление).
- **#851 `NewDoorTrg`.** `296,356,-48` BSP456. Маска умолчания. `TRIGGERFLAGS WaitSpawn` — вооружается от #460. `INSTANT0/1 0x110;Door2_1/Door2_2;2;` ⇒ держать вторые последовательности. Без Once — многоразовый после вооружения.

### 4.2. Кельтская дверь: #194, #611

- **#194 `KeltDoorkeyUse`.** `-490,352,36` BSP65. `INTERSECTIONFLAGS Use` + `USE_RPGOBJECT pickup_templekey` — корректный USE-замок: срабатывает только применением ключа (ключ расходуется, если без `DONTDESTROY`). `MESSAGE 0x110;keltdoor_key_s;1;` ⇒ путь ключа (#193): полёт ключа, самоликвидация триггера (t=0.1), `keltdoor` P0=1 (t=3), P0=0 стоп (t=7).
- **#611 `KeltdoorClose`.** `-454,374,28` BSP362. Маска Player. `TRIGGERFLAGS WaitSpawn` — вооружается в финале (`Reinforcements2` #599, t=9). `INSTANT0 0x110;keltdoor;1;` — имя говорит «закрыть», но шлётся P0=1 (та же последовательность, что открытие; семантика пути 71 — не установлено). Без Once — многоразовый.

### 4.3. Плиты кодового замка 01–06: #445, #448, #450, #453, #455

Все: маска Player, `DELAY 2.2` (перезарядка), `MESSAGE 0x110;DoorPlate0N;1;` ⇒ нажать плиту (плита шлёт свой номер в `Locksys` #736). Многоразовые.

- **#445 `DoorPlate06Trg`.** `400,272,-91.5` BSP277 → `DoorPlate06` (#444, номер 4).
- **#448 `DoorPlate04Trg`.** `368,304,-91.5` BSP279 → `DoorPlate04` (#447, номер 2).
- **#450 `DoorPlate03Trg`.** `336,336,-91.5` BSP281 → `DoorPlate03` (#449, номер 1).
- **#453 `DoorPlate02Trg`.** `368,368,-91.5` BSP283 → `DoorPlate02` (#452, номер 3).
- **#455 `DoorPlate01Trg`.** `400,400,-91.5` BSP285 → `DoorPlate01` (#454, номер 5).

### 4.4. Плиты 07–11 (ловушки/награда): #487, #489, #494, #497, #500

Все: `DELAY 1`, `MESSAGE 0x110;DoorPlate0NCtrl;1;`. Многоразовые.

- **#487 безымянный.** `80,432,-94.5` BSP305. Player → `DoorPlate11Ctrl` (#491): награда (`CoinPath2` — адресат отсутствует) + анимация плиты 11 + звук.
- **#489 безымянный.** `48,432,-94.5` BSP307. Player+Character → `DoorPlate08Ctrl` (#490) ⇒ `ArrowCtrl` + плита 08.
- **#494 безымянный.** `80,336,-94.5` BSP309. Player+Character → `DoorPlate07Ctrl` (#495) ⇒ `ArrowCtrl` + плита 07.
- **#497 безымянный.** `48,304,-94.5` BSP311. Player+Character → `DoorPlate09Ctrl` (#498) ⇒ `ArrowCtrl` + плита 09.
- **#500 безымянный.** `80,272,-94.5` BSP313. Player+Character → `DoorPlate10Ctrl` (#501) ⇒ `ArrowCtrl` + плита 10.

### 4.5. Сундуки: #579, #580, #588, #604, #839, #797

Все `Kistlock`: `INTERSECTIONFLAGS Use`, без `USE_RPGOBJECT` (открываются пустой рукой), `MESSAGE 0x110;KistlockN;1;`. Многоразовые (повтор — холостой ход пути).

- **#579.** `706,307,-446.69` BSP354 → `Kistlock1` (#268) ⇒ `C_EP2` (t=1.6).
- **#580.** `818,307,-446.69` BSP355 → `Kistlock2` (#574) ⇒ `C_EP3`.
- **#588.** `838,556,-450.69` BSP358 → `Kistlock3` (#587) ⇒ `C_EP4`.
- **#604.** `-51,165,-299` BSP360 → `Kistlock4` (#606) ⇒ `C_EP1`.
- **#839.** `-50,116,-300` BSP446 → `Kistlock5` (#841) ⇒ `Booom1` (адресат отсутствует — крышка открывается, «бум» — в пустоту).
- **#797 безымянный (испытание).** `478,-179,-424` BSP431. Use + `USE_RPGOBJECT pickup_key_rusty` + `Once` ⇒ `INSTANT0 0x110;chall_chest;1;` (#793). Одноразовый. Награда `chall_ep` (#794) никем не запускается (данные) — сундук открывается без награды.

### 4.6. Урон, лечение, разрушаемые реле: #50, #459, #483, #614, #637, #698, #837

- **#50 безымянный.** `32,404,-652` BSP16. Player+Character. `INSTANT0 0x111;$activator;7;500` ⇒ 500 урона коснувшемуся (смертельная зона). Без DELAY — каждый тик пересечения.
- **#459 `MiniDamage`.** `368,336,-80` BSP287. Маска умолчания (Character). `DELAY 0.35`. `MESSAGE 0x111;$activator;7;2` ⇒ 2 урона каждые 0.35 с (аура двери-ловушки). Гасится `Locksys` (t=1.4).
- **#483 безымянный.** `-260,352,-1020` BSP301. Маска умолчания. `PARENT BlessCtrl` — едет на пути #533 (подземный путь 270). `MESSAGE 0x111;$activator;7;500` ⇒ 500 урона. Живёт 0.3–2.0 с благословения (вывод: зачистка караула; геометрия пути 270 — не установлено).
- **#614 безымянный (лечение).** `-532,828,-338` BSP363. Player+Character. `DELAY 0.2`. `INSTANT0 0x111;$activator;7;-5` (лечить 5) + `INSTANT1 0x110;lifeSnd;1;` (#615). Рядом автостарт-частицы `LifeParticles` (#827). Многоразовый.
- **#637 безымянный.** `674,389,-575.5` BSP367. Player+Character. `INSTANT0 0x111;$activator;7;500` ⇒ смертельная зона. Многоразовый.
- **#698 безымянный (реле креста).** `401,-248,3` BSP392. `INTERSECTIONFLAGS 0` (касаний нет), `TRIGGERFLAGS Once+Destroyable`, `HITPOINTS 1`. Только урон (удар игрока): `INSTANT0 0x110;kors;1;` ⇒ падение креста `kors` (#684) с кусками #693/#695 (уничтожить `Knocker1`, вооружить `Knocker2`). Одноразовый с самоудалением.
- **#837 безымянный (могила).** `-377,161.5,-296` BSP444. `INTERSECTIONFLAGS 0`, `TRIGGERFLAGS Destroyable`, `SPECIALDAMAGE Pierce`, `MINDAMAGE 1`, `MAXDAMAGE 10` (тип 0 — срезка; `HITPOINTS` нет — умолчание 5). Только колющий урон ≥2: `MESSAGE_DAMAGED0 0x100b;SkelRise1;0;` (#836) + `MESSAGE_DAMAGED1 0x31;;0;ev_event08a` (звук себе). На нуле — огонь (пустой), самоудаление.

### 4.7. Засады и спавн ИИ (23)

- **#162 `PushBoxTrg`.** `248,742,-284` BSP60. Player. `INSTANT0 0x100b;BoxerWulf;0;` (#642), `INSTANT1 0x110;box;1;` (#161), `INSTANT2 0x100b;BoxSassin;0;` (#648). Многоразовый (повторы холостые); гасится путём `StoneWall2t2`.
- **#265 `baricade_t`.** `-120,385,-270` BSP131. Player. `Once+WaitSpawn` — вооружается от `TickerNull` (#636). `MESSAGE 0x110;baricade_s;1;` (#264: взрыв баррикады) + `INSTANT0 0x100b;AfterWulf1;0;` (#737). Одноразовый.
- **#417/#419/#421 безымянные → `1stGobGuards`.** `678,986,-2` BSP254 / `610,352,-40` BSP256 / `678,-282,-2` BSP258. Player, `MESSAGE 0x110;1stGobGuards;1;` (#428: подъём гоблинов; 3 из 6 целей живы). Три входа — один эффект. Многоразовые.
- **#418/#420 безымянные → `GobExplor01/02`.** `934.69,705.86,-8` BSP255 / `935,-8,-8` BSP257. Player, `MESSAGE 0x100b;GobExplor0N;0;` — оба адресата отсутствуют (мёртвые триггеры, данные).
- **#518 безымянный → `Wave2`.** `-5,352,-53` BSP316. Player, `MESSAGE 0x110;Wave2;1;` (#519: `OrreVakten3EP`, `Lillgobben` — отсутствует, гашение K1/K2/K3Trg). Многоразовый.
- **#576/#578 безымянные → `SkelSpawn`.** `497,596,-349` BSP352 / `497,180,-419` BSP353. Player. Два входа к подъёму скелетов (#577). Многоразовые.
- **#585 `MegaTrapTrg`.** `727,385,-415` BSP356. Player. `WaitSpawn` (вооружается spotting'ом скелетов `0x100b`). `MESSAGE 0x110;MegaTrapCtrl;1;` (#586). Многоразовый после вооружения.
- **#622 безымянный → `OthersideofBrid`.** `-274,568,-280` BSP364. Player, `INSTANT0 0x110;OthersideofBrid;1;` (#621: подъём BridgeGuard1/2). Многоразовый.
- **#631 безымянный.** `-600,616,-32` BSP365. Player, `Once`. `INSTANT0 0x110;Explore1;1;` (#176) + `INSTANT1 0x100b;StairGuard2;0;` (#177). Одноразовый.
- **#638 безымянный → `AssyOnTree`.** `640.67,130.04,-393.96` BSP368. Player, `Once`, `INSTANT0 0x100b;AssyOnTree;0;` (#593). Одноразовый.
- **#651 `ReinfAssyTrg`.** `628,384,-368` BSP372. Player, `Once+WaitSpawn` (от `TickerNull`). `INSTANT0 0x110;ReinfAssyEP;1;` (#650). Одноразовый.
- **#655 `BombManTrg`.** `240,352,-40` BSP373. Player, `WaitSpawn` (от `TickerNull`). `INSTANT0 0x110;BombManCtrl;1;` (#653) + `INSTANT1 0x100b;ReinforceGob1;0;` (#661). Многоразовый после вооружения.
- **#660 безымянный → `CoinerGuard`.** `642,592,-412` BSP374. Player, `INSTANT0 0x100b;CoinerGuard;0;` (#659). Многоразовый (повторы холостые).
- **#663/#664 безымянные → `DownerGuard`.** `256,-2,-276` BSP375 / `512,498,-368` BSP376. Player, `Once`. Два входа — один страж (#662). Одноразовые.
- **#765 безымянный → `BridgeGuard2ep`.** `-108,388,-272` BSP408. Player, `Once`, `INSTANT0 0x110;BridgeGuard2ep;1;` (#657). Одноразовый.
- **#760 `MorePpl`, #761 `MorePpl2`.** `-600,628,-29` BSP406 / `22,-8,-100` BSP407. Player, `WaitSpawn` (от `TickerNull`). Подъём `MoreAfter2+MoreAfter1` (#759/#758) в разном порядке. Многоразовые после вооружения.
- **#810 безымянный.** `632,908,-268` BSP435. Player, `Once`. `INSTANT0 0x111;BoxSassin;22;` (защёлка приседа) + `INSTANT1 0x111;BoxSassin;64;` (поведение Survive). Одноразовый.

### 4.8. Мост, лестница, фазы: #39, #179, #183, #188, #468, #471, #474

- **#39 безымянный.** `18,387,-329.5` BSP15. Player+Character. `TRIGGERFLAGS Destroyable` (`HITPOINTS` нет — умолчание 5): огонь и касанием, и уроном. `INSTANT0 0x110;bridge;1;` (#34: обрушение моста) + `INSTANT1 0x30;broknak;0;` (уничтожить #787 — гонка со звуком скрипа). Многоразовый, пока не разбит.
- **#179 `Phase2`.** `118,382,-256` BSP61. Player. `TARGETS Delay`, `IMPULSE 1`, `DELAY -1`: чистое импульсное реле (без `MESSAGE`) ⇒ `Delay` (#187). Одно срабатывание без удаления.
- **#183 безымянный.** `-160,30,-201` BSP62. Player. `TARGETS Stairsbreak`, `IMPULSE 1`, `DELAY -1` ⇒ `Stairsbreak` (#184). Одно срабатывание без удаления.
- **#188 `ReinForceTrg` (финал!).** `766,388,-400` BSP63. Player. `Once+WaitSpawn` (от `TickerNull`), `DELAY -1`. `INSTANT0 0x110;DoorCam;1;` (#597). Одно срабатывание без удаления (Once при DELAY −1 не удаляет — [objects.md](../../analysis/gameplay/objects.md)).
- **#468 безымянный → `ab_p1`.** `-113,414,-58` BSP292. Player, `DELAY -1`, `MESSAGE 0x110;ab_p1;1;` (#467). Одно срабатывание.
- **#471 безымянный → `ab_p3`.** `48,-8,-136.39` BSP293. Player, `MESSAGE 0x110;ab_p3;1;` (#473). Многоразовый.
- **#474 безымянный → `ab_p2`.** `5.625,159.375,-56` BSP294. Player, `MESSAGE 0x110;ab_p2;1;` (#470). Многоразовый.

### 4.9. Гроб и скрип: #632, #767, #787

- **#632 `p1Trg`.** `866,352,-434` BSP366. Use, `Once`. `INSTANT0 0x110;CoffinLid;1;` (#108) + `INSTANT1 0x30;p2Trg;0;` (гасит #767). Одноразовый.
- **#767 `p2Trg`.** `866,416,-434` BSP409. Use, `Once`. `INSTANT0 0x110;CoffinLid;2;` + `INSTANT1 0x30;p1Trg;0;` (гасит #632). Взаимное гашение — крышка едет один раз в одну сторону.
- **#787 `broknak`.** `-100,388,-272` BSP429. Player, `Once`. `INSTANT0 0x31;;1;wd_creak05a` (звук себе, слот 1). Одноразовый; уничтожается триггером #39 при другом порядке обхода.

### 4.10. Шаги и вода (21): #768–#786, #814, #815

Все: Player+Character, `DELAY 2.5`, `MESSAGE_INSTANT0 0x31;;0;<звук>` (звук себе). Многоразовые. Безымянные.

- **Кусты `ft_bush01a` (18):** #768 `722,562,-76` BSP410; #769 `1096,740,-40` BSP411; #770 `1008,972,-4` BSP412; #771 `846,1016,-12` BSP413; #772 `356,908,-44` BSP414; #773 `1128,76,-60` BSP415; #774 `1052,38,-48` BSP416; #775 `984,-136,-44` BSP417; #776 `1114,-128,-36` BSP418; #777 `1118,-322,-40` BSP419; #778 `896,-336,-40` BSP420; #779 `686,-328,-44` BSP421; #780 `488,-376,-52` BSP422; #781 `364,-356,-48` BSP423; #782 `548,184,-40` BSP424; #783 `548,516,-52` BSP425; #784 `346,548,-26` BSP426; #785 `352,166,-28` BSP427.
- **Вода:** #786 `ft_water01a`, `-512,814,-344` BSP428; #814 `ft_water01c`, `285,934,-348` BSP436; #815 `ft_water01c`, `660,958.5,-348` BSP437.

### 4.11. Спасение друида и стук: #823, #829, #831

- **#823 безымянный.** `-300,348,-71` BSP440. Use (без предмета — любым использованием), `Once`. `INSTANT0 0x110;DruddeEP;1;` (#658), `INSTANT1 0x110;DruddeFailsafe1;1;` (#700), `INSTANT2 0x110;DruddeFailsafe2;1;` (#701). Одноразовый.
- **#829 `Knocker1`.** `954.5,-188,-4` BSP442. Use, `DELAY 1`. `INSTANT0 0x110;SecretTick;1;` (#830) + `INSTANT1 0x31;;0;door_deep12a`. Многоразовый до гашения.
- **#831 `Knocker2`.** Та же точка `954.5,-188,-4` BSP443 (замена #829). Use, `DELAY 1`, `WaitSpawn` (вооружается падением креста #695). Те же два сообщения. Многоразовый.

### 4.12. Брифинги, наги, финал: #602, #803, #816, #819, #844

- **#602 `wingametrg` (победа).** `1134,332,-34` BSP359. Player, `WaitSpawn` (вооружается `Reinforcements2` #599, t=8.8). `INSTANT0 0x110;MissionBreif2;1;` (#680 ⇒ брифинг 51 с ⇒ `0x128;$game;1;`). Без Once — повторный вход перезапускает брифинг (данные).
- **#803 безымянный (интро).** `1109,331,-36` BSP434 (у старта). Player, `INSTANT0 0x110;MissionBreif;1;` (#679). Многоразовый (повторы перезапускают интро).
- **#816 `NeedTempleKe`.** `-492,348,28` BSP438. Player, `DELAY 5`. `DIALOGUE LM04` — ключ классом не используется (данные/objects.md). `INSTANT0 0x100c;narr;5;` (реплика 5 рассказчику #818). Наг каждые 5 с; гасится `TkeyInfo` (#817) при подборе ключа.
- **#819 `NeedChestKey`.** `478,-179,-425` BSP439. Player (!), `TRIGGERFLAGS 0`, `USE_RPGOBJECT pickup_key_rusty`, `DELAY 5`. `INSTANT0 0x100c;cha_FA;6;` (#796). Флага USE нет: касание без проверки предмета в оригинале и ремейке (решение 5.9.6). Гасится `PickedRust` (#820).
- **#844 безымянный → `Jokkojokk`.** `1127,352,-40` BSP451 (у старта). Player, `Once`, `INSTANT0 0x110;Jokkojokk;1;` (#845: камера + затемнение 1000 мс туда-обратно). Одноразовый.

## 5. Связанные объекты (только участники цепочек)

- **Двери-приводы:** `MainDoor1/2` (#152/#151, `GamePhysics+AutoReset+AutoReverse+BlockNav`, портал `up_main`, звуки дерева/камня), `Door2_1/2` (#158/#157, портал `up_main2`), `Door` (#141, финал, две последовательности), `keltdoor` (#192, путь 71), `ArrowTrapDoor` (#502) + `ArrowTrap` (#503), `CoffinLid` (#108), `chall_chest` (#793), `Kistlock1–5` (#268/#574/#587/#606/#841), `C_EP1–4` (#806–#809, подземные приводы без сообщений), `KeyPathFly` (#623, самоликвидация t=4.75).
- **Таймеры-реле:** `Delay` (#187: t=60 `Reinforcements` — отсутствует, t=61 `Dummy` — отсутствует; фактически мёртв), `Win` (#189: 12 пауз на импульс 1, отправителей нет — мёртв), `Locksys` (#736, AutoStart: 12 пауз/12 ламп `1`–`12` #702–#707/#730–#735), `TickerNull` (#636, AutoStart: пауза-1 ⇒ сокровище продолжает), `SecretTick` (#830, AutoStart: 6 пауз-1 ⇒ wraiths), `Blessing` (#478: 2 паузы-1 ⇒ три хита MiniKnapp), `SmokeStoppa` (#710, AutoStart: гасит дымы), `EnergiBollen` (#699, AutoStart+Loop: звук `forc_metal201b`), `1stGobGuards` (#428), `baricade_s` (#264), `Stairsbreak` (#184), `StoneWall2t1/t2` (#191/#190), `WallDestruct2` (#709), `GR*Ctrl*` (24 контроллера витражей), `SkelSpawn` (#577), `SkellyCtrl` (#575), `MegaTrapCtrl` (#586), `BlowerCtrl` (#641), `ReinfAssyEP` (#650), `BombManCtrl` (#653), `BridgeGuard2ep` (#657), `OthersideofBrid` (#621), `Explore1/3` (#176/#174), `Wave2` (#519), `DruidRoomStart` (#520), `DieDamnIt` (#532), `GhostDrudd` (#821, пауза-2), `DruddeEP` (#658, пауза-2), `HanginCam` (#822), `ForceAnimator` (#667), `DruddeFailsafe1/2` (#700/#701, паузы-2), `DruddeDoll1EP` (#683), `DoorCam` (#597), `MaccanEP` (#805), `Reinforcements2` (#599), `DumyDestruct` (#600), `MissionBreif(2)` (#679/#680), `Breif2snd` (#811), `WinCam` (#799), `Jokkojokk` (#845), `TkeyInfo` (#817), `PickedRust` (#820), `ArrowCtrl` (#492), `lifeSnd` (#615), `LifeParticles` (#827, AutoStart-частицы), `MacSndHelp/Auuu` (#677/#678), `OrreVakten1/2Snd` (#522/#516, Loop), `SoccenSnd` (#524, Loop), `OrreVakten3EP` (#526), `AssyOnTreeEP` (#665), `ab_p1/p2/p3` (#467/#470/#473), `Planka01` (#424), `kors`-кусок (#695), мёртвые без отправителей: `Escape1` (#175), `StairGuard_b` (#475), `Pos01/02` (#181/#182), `CheckNoise` (#186), `DoorPlate06Ctrl` (#446), `DoorPlate03Ctrl` (#451), `chall_ep` (#794).
- **NPC-события (исходящие):** `StairGuard2` (#177) `ON_INJURED 0x110;StairGuard_a;1;` (адресат отсутствует); `ab_e2` (#469) injured/spotted ⇒ `ab_p2`; `Skelly1–4` (#534–#537) injured ⇒ `SkellyCtrl`, spotted ⇒ `0x100b;MegaTrapTrg`; `BoxSassin` (#648) `ON_SPAWN 0x111;BoxSassin;22;`; `AssyOnTree` (#593) spotted ⇒ `AssyOnTreeEP`; `Maccan` (#596) die ⇒ `0x128;$game;0;`, injured ⇒ `MacSndHelp`, spotted ⇒ `MacSndAuuu`; `Maccan3` (#601) die ⇒ поражение; `Maccan2` (#598) — без событий (данные); `Drudde` (#824) `ON_SPAWN0 0x110;GhostDrudd;1;1`; `OrreVakten1/2` (#521/#517), `Soccen` (#523) — die гасит свой Loop-звук, spotted глушит его; `BridgeGuard2` (#620) injured ⇒ `BridgeGuard2ep`; `Blower02` (#640) injured ⇒ себе `0x111;…;0`.
- **Предметы:** `pickup_templekey` (PICKUP, `-88,144,-312`, `MSG_ONPICKUP 0x110;TkeyInfo;1;`), `pickup_key_rusty` (PICKUP, `-600,704,-320`, ⇒ `PickedRust`), `pickup_treasure` (PICKUP, `NoFall`, `836.6875,480,-464` — склеп!, ⇒ `TickerNull`), `coinemmy1–6,8` (#581–#584/#589/#590/#605; `coinemmy7` отсутствует — пропуск нумерации).
- **Диалоги:** `cha_FA` (#796, `DIALOGUE LM04`), `narr` (#818, `DIALOGUE LM04`).
- **Порталы:** `up_main` (#572, `USERPORTAL 1`, `576,352,-54`) обслуживает MainDoor1+MainDoor2; `up_main2` (#573, `USERPORTAL 2`, `260,353,-40`) — Door2_1+Door2_2 (проверено по JSON).
- **Эмиттеры:** `baricade_exp(2)` (#267/#266 ⇐ `baricade_s`), `BombEmmy` (#654 ⇐ `BombManCtrl`), `ScaryBomb` (#591, отправителей нет — мёртв). `0x110` ⇒ испустить ([Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs)).
- **Зона:** `Wratinfo` (#838, `AREAINFO`) + 4 подчинённых объекта (декали склепа wraiths).

## 6. Цепочки

1. **Кодовый замок (12 плит).** Плиты 01/02/03/04/06 шлют в `Locksys` номера 5/3/1/2/4; `Locksys` ждёт последовательность пауз `2,5,3,5,3,5,1,2,4,4,2,5`, т.е. плиты `04-01-02-01-02-01-03-04-06-06-04-01` (данные: порядок пауз и номеров плит), зажигая лампы `1`–`12`. Чужая плита игнорируется паузой. Финал (t=1.4): вооружить `TrickDoorTriggy`, уничтожить `MiniDamage`, играть оба `DoorClearFX` (#461 звук+эффект, #528 гасит `EnergiBollen` — два совпадения имени).
2. **Дверь-ловушка.** #460 (вооружён) при касании: `Door2_1/2` P0=2, вооружить `NewDoorTrg` (#851), `DruidRoomStart` (#520: подъём OrreVakten1/2+Soccen+Drudde со звуками, `ForceAnimator` вешает на Drudde петлю `HangingLoop`). #851 держит двери закрытыми повторно.
3. **Сокровище ⇒ вооружение середины игры.** Подбор `pickup_treasure` (склеп): `TickerNull` (пауза-1 снята) ⇒ уничтожить `Drudde` (даже невосставшего — чистка/порядок обхода!), выдать `pickup_treasure` через `0x1016` повторно (странность данных), вооружить `baricade_t`, `ReinForceTrg`, `ReinfAssyTrg`, `BombManTrg`, `MorePpl(2)`. Без сокровища финал недостижим (вывод из графа отправителей).
4. **Баррикада.** #265 ⇒ `baricade_s`: взрыв (`box_baricade`, `baricade_exp(2)`, `p_baricade`, `BlowerCtrl`⇒Blower01/02, дымы; t=30 добить `box_baricade`) + подъём `AfterWulf1`.
5. **Лестница/мост.** Лестница: выстрел (#58 P0=1 / #59 P0=2) или касание #183 ⇒ `Stairsbreak` (ломает + `StairGuard2` в патруль `Pos03`; `NoiseChecker` — в пустоту). Кусок #57 гасит пару `stairst`. Мост: касание/урон #39 ⇒ `bridge` P0=1 + уничтожение `broknak` (гонка с #787).
6. **Стена 2 и ящик.** Касание #162 или выстрел #106 (80 HP, верх ⇒ `StoneWall2t1` ⇒ стена P0=1) / #107 (умолчание HP, низ ⇒ `StoneWall2t2` ⇒ стена P0=2): стена, дымы, подъём BoxSassin+BoxerWulf+ящик, взаимное гашение пары и `PushBoxTrg`. Один вариант из двух.
7. **Благословение.** Три `K-trg` ⇒ `MiniKnapp1/2/3` ⇒ три импульса `Blessing` (паузы на 0.1/0.2) ⇒ t=0.3: `BlessCtrl` (зона #483 едет путём 270), `DieDamnIt` (стража прыгает — импульс 23), `CPGLOW`, `EvilClenser`; t=2: всё гаснет. `Wave2` уничтожает K-триггеры — окно закрывается проходом.
8. **Друид.** `DruidRoomStart` поднимает Drudde (ON_SPAWN ⇒ `GhostDrudd` P0=1, пауза-2 до освобождения). Использование #823: `DruddeEP` (призрак, камера `HanginCam`, неуязвимость, падение; пауза-2 до t=6.3 `HanginCam`) + оба Failsafe (паузы-2; отпускаются `DoorCam` P0=2 и `Reinforcements2` P0=2 в финале ⇒ куклы `DruddeDoll1EP/2` подменяют уничтоженного сокровищем Drudde — вывод). `HanginCam` шлёт `0x1008/0x1009` цели `$ninja` — неизвестная спеццель (ищется как буквальное имя, никого нет; захват камеры потерян — данные/[objects.md](../../analysis/gameplay/objects.md)).
9. **Кельтская дверь.** Храмовый ключ ⇒ #194 ⇒ `keltdoor_key_s` ⇒ `KeyPathFly`, открыть (t=3), стоп (t=7). Наг #816 (`narr` 5) до подбора. #611 в финале шлёт P0=1 вопреки имени (данные).
10. **Склеп.** Гроб #632/#767 (взаимное гашение, крышка P0=1/2). #576/#578 ⇒ `SkelSpawn` ⇒ Skelly1–4 (зрение 32); ранение ⇒ `SkellyCtrl` (Survive + зрение 700); спот ⇒ вооружить `MegaTrapTrg` ⇒ `MegaTrapCtrl` (обвал + дым). Сундуки 1–4 ⇒ `C_EP2/3/4/1`; сундук 5 ⇒ `Booom1` (пусто); ржавый ключ ⇒ `chall_chest`, награда `chall_ep` мертва. Секрет wraiths: 3+3 стука (`Knocker1/2`, одна точка, смена через падение креста #698⇒`kors`) ⇒ `SecretTick` поднимает wra1–4. Могила #837 (только Pierce) ⇒ `SkelRise1`. Лечение #614 (−5/0.2 с + звук + частицы).
11. **Финал.** `ReinForceTrg` ⇒ `DoorCam`: отпустить Failsafe1 (P0=2), анимации/затемнения, `MaccanEP` (реплика 158, Maccan→Maccan2 у ящика), `Door` P0=1 (t=1.5), `Reinforcements2` (t=3: подъём лидеров/подкреплений — `reinforcement1` дважды: #168+#170, бросок по `Explore3`, затем зачистка манекенов, Maccan2→Maccan3, вооружить `wingametrg`+`KeltdoorClose`, `Door` P0=2, отпустить Failsafe2) ⇒ `MissionBreif2`+`WinCam` ⇒ t=49 затемнение, t=51 победа. `Win` (#189) мёртв. `KeltdoorClose`/`wingametrg` ждут игрока.
12. **Стрелы.** Плиты 07–10 ⇒ свои Ctrl ⇒ `ArrowCtrl` (дверца+`ArrowTrap`, закрытие t=2). Плита 11 ⇒ Ctrl с живой веткой плиты и мёртвой `CoinPath2`. Ctrl 03/06 мертвы целиком.

## 7. Проблемы, особенности, ремейк

**Данные (первично, JSON/сценарий):** висячие адресаты `Dummy`, `Reinforcements`, `StairGuard_a` (рядом живое `StairGuard_b` — опечатка класса `_a/_b`), `StairGuard3`, `NoiseChecker`, `Spellcaster`, `Lillgobben`, `GobExplor01/02`, `GobGuard01/02/05` (засада #428 живёт наполовину: 03/04+`SneakerGob`), `CoinPath/2/3`, `BottleEP`, `Booom1`, `DoorPlate04Ctrl`, `$ninja`; мёртвые пути без отправителей `Win`, `Escape1`, `StairGuard_b`, `Pos01/02`, `CheckNoise`, `DoorPlate06Ctrl`, `DoorPlate03Ctrl` (внутри ещё две паузы-1), `chall_ep`; мёртвый эмиттер `ScaryBomb`; пропуск `coinemmy7`; `DIALOGUE` у #816 (класс не читает); `Impulse` без `TARGETS` у #460 (холостой); `KeltdoorClose` шлёт P0=1; `DoorPlate04Ctrl` гасится, но не существует; двойное сокровище (`0x1016` поверх подбора); `stairst`/`DoorClearFX`/`reinforcement1` — множественные совпадения по дизайну.

**Проверено по оригинальной функции:** паузы `0x1` отпускаются только равным импульсом (GC:10019150 разбор, GC:1001CA10 отпуск — точечно прочитаны); `trigger_ext` не стреляет со `WaitSpawn` и при счётчике ≠0; `DELAY −1` — одно срабатывание без удаления и без отложенной части; удаление `trigger_destroy` по собственному имени; спеццели `$…` и неизвестный `$ninja` ([objects.md](../../analysis/gameplay/objects.md)); `0x100D` — неуязвимость ([character.md](../../analysis/gameplay/character.md)); `0x1008/0x1009` — режим ролика ([ai.md](../../analysis/gameplay/ai.md)).

**Вывод:** порядок замка `04-01-02-01-02-01-03-04-06-06-04-01`; сокровище обязательно для финала; куклы друида — штатная подмена (Failsafe); могила/крест — урон игрока вне сценария; `Door` — выходная дверь; #483 — зачистка путём 270.

**Не установлено (статика):** геометрия путей (`RESOURCEDATA` 51/71/270/361…), тексты реплик `LM04`, проходимость баррикады без взрыва, точный порядок «склеп↔друид».

**Ремейк (существенное для карты):** совпадают паузы/активатор ([Attach.cs](../../src/Reclave.Game.Server/Attach.cs)), gating `Fire` ([TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs)), эмиттеры ([Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs)). По решению пользователя 2026-10-09 в 5.9.6 #819 сохраняет контактное напоминание без ключа; прежняя правка Р15 отменена ([разбор](../plans/stage-5-9-remainders.md)). Остальной паритет статикой не доказывается.

## 8. Сценарии проверки (предложены, НЕ выполнены)

1. **Замок.** Состояние: новая игра, `Locksys` на паузе-2. Действие: наступить на плиты 04-01-02-01-02-01-03-04-06-06-04-01. Ожидание: лампы `1`–`12` по порядку, затем `TrickDoorTriggy` вооружён, `MiniDamage` исчез, `Door2_*` закрываются при входе, подъём комнаты друида.
2. **Сокровище.** Состояние: до подбора (шесть триггеров спят). Действие: подобрать сокровище в склепе. Ожидание: `TickerNull` продолжается, `Drudde` удалён, `baricade_t/ReinForceTrg/ReinfAssyTrg/BombManTrg/MorePpl(2)` вооружились.
3. **Благословение.** Состояние: до `Wave2`. Действие: разбить K1/K2/K3Trg. Ожидание: три хита `Blessing` ⇒ светопредставление 0.3–2.0 с и бросок зоны; после `Wave2` кнопки мертвы.
4. **Wraiths.** Состояние: крест цел. Действие: 3 стука, удар по реле #698 (падение креста), ещё 3 стука. Ожидание: `SecretTick` поднимает wra1–4 со звуком; порядок «крест↔стук» взаимозаменяем.
5. **Финал.** Состояние: сокровище взято, друид пройден. Действие: войти в `ReinForceTrg`, затем в `wingametrg`. Ожидание: `DoorCam` ⇒ дверь, манекены, `Maccan3` говорит ~48 с ⇒ победа t=51; смерть Maccan/Maccan3 в любой момент ⇒ поражение.
6. **Ключи.** Состояние: без ключей. Действие: касание #194 без ключа (тишина, подсказка), с ключом (полёт ключа, дверь); касание #819 (наг `cha_FA` 6 в оригинале при любом инвентаре). Ожидание различается оригиналом и ремейком для #819.

## 9. Источники

- Выгрузка: `analysis/work/muse-levels/worlds/Deserted_Temple.json` (+ компакт `Deserted_Temple-scenario.txt`); кампания: `analysis/work/muse-levels/registry/Campaign.xrg` (`*l_m4`).
- Механика: [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md), [ai.md](../../analysis/gameplay/ai.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), [character.md](../../analysis/gameplay/character.md), [game.md](../../analysis/gameplay/game.md), [level-objects.md](../../analysis/formats/level-objects.md), [paths.md](../../analysis/formats/paths.md), [physics.md](../../analysis/engine/physics.md), [server.md](../../analysis/engine/server.md).
- Оригинал: `analysis/ida/GameClasses.dll.c` (GC:10019150, GC:1001CA10), `analysis/work/ida/GameClasses.dll.funcs.tsv`. Ремейк: [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs).
