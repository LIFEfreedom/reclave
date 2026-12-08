# Ur-Annon_Island

## Источник и роль

- Файл: `Sbz1/Worlds/Ur-Annon_Island.XW` (выгрузка: `Ur-Annon_Island.json`, компакт: `Ur-Annon_Island-scenario.txt`).
- `#0 WORLDSPAWN`: NAME=`Ur-Annon Island Boss-Level`, AUTHOR=`Gish`, PLAYERS=`1`, RESOURCES=`Ur-Annon_Island.xrs`, BSPMODELINDEX=`0`. Других ключей нет.
- Роль — **миссия тёмной кампании** (подтверждено): запись `d_m12` в [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) (строки 927–941): `*location UrAnnon`, `*type mission`, музыка `dark_01_a`/`dark_01_b`, `*cutscene_win d_cs8`, все 8 тёмных персонажей, награда `challenge:d_m13,gold:650,item:bombardier:weapon_sword_mordessa`. Имя мира и босс `#82 AI_SPECIAL_MORDESSA` согласуются с наградой-мечом (`item:bombardier:weapon_sword_mordessa`).
- Старт: единственный `#83 INFO_PLAYER_START` `(1200,880,-740)`. Камера интермиссии `#37` `(736,0,-304)`.
- Выходы/цели: в retained-объектах нет телепортов, выходов, чекпоинтов и `0x128;$game` — путь победы **не установлен в границах разбора**. Цель «убить Мордессу» — вывод из дизайна (босс + меч в награде), не данные.
- SERVERFLAGS: ключ отсутствует у всех объектов → умолчание `0xFF`, все 186 объектов создаются при любой сложности (`DIFFICULTY` S0/S2 не фильтрует); правило — [objects.md](../../analysis/gameplay/objects.md). Режим одиночный (PLAYERS 1).

## Перепись

- Raw 186, retained 149. Исключены из задания: `light` 36, `prefab` 1 (корневые; вложенное не разворачиваю).
- Классы retained: worldspawn 1, trigger_ext 29, trigger_waterjump 4, engine_path 20, character 9, item 26, emitter 12, mergedsolid 2, dynamic 1, model 24, ext_model 8, fleezone 4, sound 6, worldsky 1, info_intermission 1, info_player_start 1.
- Явных trigger\*: **33** (все изучены): 1, 2, 10, 11, 28, 29, 35, 47, 48, 88, 93, 105, 143, 148, 151, 157–164, 169–172, 173, 179, 180, 181, 184, 185.
- Все `TRIGGER_EXT`/`TRIGGER_WATERJUMP` идут классом напрямую (TemplateChain из одного имени, без шаблонных ключей); умолчания — из кода класса по [objects.md](../../analysis/gameplay/objects.md). Ни у одного триггера нет `INTERSECTOBJECTS`, `TARGETS`/`IMPULSE`, `HITPOINTS`/`MINDAMAGE` (не `Destroyable`), `USE_RPGOBJECT`, `MODE`/`TARGET` (класс их не читает).
- Предметы (26, напр. `#84–86 PICKUP_COIN`), `model`/`ext_model`, `sound`, `worldsky` сообщений не несут — декорации/подбор, вне сценария.

## Коды сообщений на карте

| Код | Имя | Значение здесь |
|---|---|---|
| `0x110` | IMPULSE | P0: путь — Play(P0−1); свет — вкл/выкл |
| `0x111` | Приказ ИИ | P0: 0 отпуск, 1/3 след, 5 анимация |
| `0x30` | DESTROY | Удалить адресата |
| `0x31` | PLAY_SOUND | Звук из строки в точке адресата |
| `0x100B` | SPAWN | Снять `WaitSpawn` (P0 ≥ 0) |
| `0x100C` | Реплика | P0 — номер строки диалога |
| `0x100D` | Неуязвимость | P0 = 0 — снять |
| `0x1008/9` | Ролик | Вкл/выкл `AI_SCRIPTONLY` |

Формат записей `КОД;ЦЕЛЬ;P0;СТРОКА`, семантика — [objects.md](../../analysis/gameplay/objects.md), пути — [world.md](../../analysis/gameplay/world.md), приказы ИИ — [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md).

## Каталог trigger\*

Дверные пары (касание → импульс двери; `Play`: P0=1 seq 0, P0=2 seq 1; какая seq открывает — .xrs вне разбора):

- **#1** (безымянный) — BSP 1, `(112,-88,-236)`. Касание, маска CHARACTER (умолчание). → `0x110;EDM3_Door1;1;` на #74. На каждое уведомление.
- **#2** (безымянный) — BSP 2, `(112,-120,-236)`. Как #1. → `0x110;EDM3_Door1;2;` на #74.
- **#10** (безымянный) — BSP 3, `(56,352,-152)`. Как #1. → `0x110;EDM3_Door2;1;` на #77.
- **#11** (безымянный) — BSP 4, `(24,352,-152)`. Как #1. → `0x110;EDM3_Door2;2;` на #77.
- **#28** `edm3_doort` — BSP 5, `(-552,-440,-236)`. Касание Player, `WaitSpawn` (неактивен до `0x100B`). → `0x110;EDM3_Door3;1;` на #75.
- **#29** (безымянный) — BSP 6, `(-552,-472,-236)`. Касание Player. → `0x110;EDM3_Door3;2;` (#75), `0x100b;edm3_doort;0;` (активировать #28), `0x30;rattlesound;0;` (удалить #180). На каждое уведомление.
- **#47** `End_door` — BSP 9, `(-408,-144,-236)`. Касание Player, `WaitSpawn` (активируется только смертью Мордессы, #82). → `0x110;EDM3_Door4;2;` на #76.
- **#48** (безымянный) — BSP 10, `(-376,-144,-236)`. Касание Player. → `0x110;EDM3_Door4;1;` на #76. На каждое уведомление.
- **#35** (безымянный) — BSP 8, `(-512,-536,-168)`. Касание Player, `Once`. → `0x110;EDM3_Secret1;1;` на #34 (секретный dynamic). Однократно, самоудаление.

Вилка засад у ворот (взаимоисключающая, см. цепочку C):

- **#148** `trig_1` — BSP 26, `(-552,-488,-236)`. Касание Player, `Once`. → `0x110;ep_1;1;` на #149.
- **#88** `trig_2` — BSP 19, `(-40,-244,-192)`. Касание Player, `Once`. → `0x100b;svikare_1;0;` (появить #87), `0x30;trig_1;0;` (удалить #148), `0x110;end_gate;1;` (#89+#90, Play seq 0).

Спаун/засады:

- **#105** (безымянный) — BSP 24, `(1632,752,-516)`. Касание Player, `Once`. → `0x110;run_ep;1;` на #104.
- **#173** (безымянный) — BSP 40, `(368,0,-208)`. Касание Player, `Once`. → `0x110;backup_ep;1;` (#174+#175), `0x30;flyingbertr;0;` (удалить #179; ключ `MESSAGE_INSTANT1` пропущен в данных). Однократно.
- **#179** `flyingbertr` — BSP 41, `(816,-32,-288)`. Касание Player, `Once`. → `0x100b;flyingber;0;` (появить #178).
- **#184** (безымянный) — BSP 44, `(-16,312,-116)`. Касание Player, `Once`. → `0x100b;gunner_1;1;` (#182), `0x100b;gunner_2;0;` (#183). Разные P0 ≥ 0 — оба появляются (данные).
- **#185** (безымянный) — BSP 45, `(176,0,-248)`. Касание Player, `Once`. → `0x30;fegis;0;` (удалить #103).

Катсцены/финал:

- **#151** (безымянный) — BSP 27, `(-568,-24,-176)`. Касание Player, `Once`. → `0x110;End_mor;1;` на #91.
- **#93** (безымянный) — BSP 23, `(-603,104,64)`. Только цепочка USE (`INTERSECTIONFLAGS Use` → `USE|PLAYER`), DELAY=`-1`. Касание — подсказка `0x101F` (без `USE_RPGOBJECT` → `use_generic`); использование — `0x110` себе → `0x110;end_ep;1;` на #94. Срабатывает один раз, не удаляется, повторно никогда.

Ловушка стрел:

- **#143** `arrow_tr` — BSP 25, `(1536,-19,-256)`. Касание Player, `Random`, без DELAY. За срабатывание уходит ОДНО случайное: `0x110;arrow_ep1;1;` (#144+#147) или `0x110;arrow_ep2;1;` (#145+#146). На каждое уведомление, пока объект внутри.

Водные звукозоны (все: касание Player+Character, DELAY=`3` = перезарядка 60 тиков, звук себе, повторяемые):

- **#157** — BSP 28, `(1448,736,-814)` → `0x31;;0;ft_water01a`.
- **#158** — BSP 29, `(1900,-128,-958)` → `0x31;;0;ft_water01a`.
- **#159** — BSP 30, `(1112,-800,-958)` → `0x31;;0;ft_water01a`.
- **#160** — BSP 31, `(-552,-800,-958)` → `0x31;;0;ft_water01a`.
- **#161** — BSP 32, `(-1184,28,-958)` → `0x31;;0;ft_water01a`.
- **#162** — BSP 33, `(-800,896,-958)` → `0x31;;0;ft_water01a`.
- **#163** — BSP 34, `(264,896,-958)` → `0x31;;0;ft_water01a`.
- **#164** — BSP 35, `(1448,736,-1008)` → `0x31;;0;ft_uwater01a` (подводный слой под #157 — вывод из координат).

Выпрыгивание из воды (все `TRIGGER_WATERJUMP`, ключей кроме CLASSNAME/BSP/ORIGIN нет; скорость фиксирована кодом: 10 вперёд, 20 вверх в курсе активатора + режим движения; только через цепочку USE):

- **#169** — BSP 36, `(776,624,-772)`. **#170** — BSP 37, `(1156,942,-772)`. **#171** — BSP 38, `(1720,576,-772)`. **#172** — BSP 39, `(1352,-356,-772)`. Рядом со стартом #83 — помощь выбраться из воды (вывод).

Звуковые реле (оба: касание Player, DELAY=`3`, ключ `MESSAGE` — уходит при срабатывании как INSTANT, повторяемые):

- **#180** `rattlesound` — BSP 42, `(-552,-440,-240)` (точка #28). → `0x31;;0;rattledoor`. Удаляется триггером #29.
- **#181** `rattlesound2` — BSP 43, `(-408,-144,-240)` (точка #47). → `0x31;;0;rattledoor`. Удаляется смертью Мордессы (#82).

## Связанные объекты

- Двери `#74 EDM3_Door1` (RD 1), `#75 EDM3_Door3` (RD 2), `#76 EDM3_Door4` (RD 3), `#77 EDM3_Door2` (RD 4): все `GamePhysics+AutoReset+AutoReverse+BlockNav`, BSP 15–18, звуки `door_mt02*` в `TIMEDMESSAGE0–4`.
- `#89`+`#90` `end_gate` (RD 5/6, BSP 20/21, `GamePhysics+AutoReset`; у #89 звуки `door_deep22a`, `met_impact18c`). Импульс по имени получают оба.
- `#92 gate_op` (RD 7, BSP 22): звуки `door_deep01a/02a`. `#34 EDM3_Secret1` dynamic (RD 0, BSP 7, `GamePhysics`, UNSTABLE, VELOCITY `0,0,-150`, ELASTICITY 0.3): импульс играет seq 0 — разлёт/падение (вывод), звуки `met_dem11a`, `met_impact09c`.
- Таймеры: `#91 End_mor` (t0: `end_gate` 1, `MordCam` 1; t0.1: `mor_ep` 1), `#149 ep_1` (t0: появить `svikare_2`, удалить `trig_2`), `#94 end_ep` (t0: `gate_op` 1; t1: `end_gate` 2, появить `v_tele` — адресат не найден, см. ниже).
- Катцена Мордессы: `#168 MordCam` (RD 15, TYPE 1, `0x1008;$player` в t0, `JUMP 2,MordCam2`), `#167 MordCam2` (RD 14, TYPE 1, `0x1008` в t0, `0x1009;$player` в t11 — конец ролика ~13 с при пути ≥2 с). `0x1008/0x1009` — `AI_SCRIPTONLY` (`GC:1014B4E0`/`GC:1014C930`) по [ai.md](../../analysis/gameplay/ai.md); при одном игроке `$player` однозначен.
- `#95 mor_ep` (RD 8, GamePhysics): t0 появить `mord_z` + `met_impact13a` + `0x111;mord_z;5;Cutscenes\CSD_04:0` (замещающая анимация); реплики `0x100c` 48/49/50/51/52 в t3/6/7/9/11; t13 `0x111` P0=3 (следовать за mor_ep, режим 1); t14 P0=0 (отпустить); t16 `0x100d` P0=0 (снять неуязвимость; предшествующего `0x100D(1)` в границах разбора нет — данные). Ключи `TIMEDMESSAGE8/9` идут в файле не по порядку (t14/t13) — безвредно, сортировка по времени.
- `#104 run_ep` (RD 9, TYPE 1, GamePhysics): t0 появить `fegis`, t0.01 `0x111` P0=1 (следовать-«морковка» за run_ep), t0.1 `orc_special03a`, t2.1 `0x30;fegis` (удалить).
- `#174`+`#175 backup_ep` (RD 16/17, GamePhysics): #174 — появить `backup_b2`, t0.2 следование P0=1, t0.9 отпуск P0=0; #175 — появить `backup_b3`, t0.1 P0=1, t0.2 `orc_special02a`, t0.6 P0=0.
- `#144`+`#147 arrow_ep1` (RD 10/13, AutoReset): t4 → `arrow_1`, t4.5 → `arrow_2`. `#145`+`#146 arrow_ep2` (RD 11/12): t5 → `arrow_1`, t6 → `arrow_2`. `#129 arrow_2` / `#136 arrow_1` — `mergedsolid` без модели (чистые группы); по `0x110` пересылают всем прямым детям (`GC:100222C0`) — 12 эмиттерам (`SPAWN projectile_burstarrow_granate`, VELOCITY 16, DISTORTION 0.10, по 6 на группу), эмиттер без MINDURATION излучает по `0x110`.
- NPC (все `WaitSpawn`, все TEAM 0 = светлая сторона против тёмного игрока; шаблон Мордессы `team 1` перекрыт ключом): `#82 mord_z` (AI_SPECIAL_MORDESSA ← Ai_Mordessa ← template_char; 1500 HP, диалог `Dlg_Mordessa`, посох+меч, `ai_useranged 75` — [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg):3730–3798; ON_DIE: появить `End_door`, реплика 53 себе, удалить `rattlesound2`); `#87 svikare_1`, `#150 svikare_2` (L3; ON_DIE: `end_gate` 2); `#103 fegis` (L3, HP 500 в объекте); `#176 backup_b3`/`#177 backup_b2` (Berserker, взаимные `AI_FRIEND`, `AI_ONENEMYSPOTTED_RELEASE 1`; у #177 ON_SPAWN `orc_special01a`); `#178 flyingber` (BERSERKER_L3, ON_SPAWN `ogre_special05a`); `#182 gunner_1`/`#183 gunner_2` (Hold, Berserker, взаимные друзья, ON_DIE: удалить `arrow_tr`).
- `#61–64 fleezone` (BSP 11–14, края карты): простой игрока 6 с — провал «побег» (`0x128` результат 3 из кода персонажа) по [game.md](../../analysis/gameplay/game.md).

## Цепочки

- A. Двери: касание с одной стороны → Play seq N → `AutoReset+AutoReverse` (возврат). Door3: сначала активна одна сторона (#29), она же включает вторую (#28) и гасит дребезг (#180). Door4: сторона #47 включается только смертью Мордессы.
- B. Секрет: #35 (Once) → #34 рассыпается/падает со звуками.
- C. Вилка svikare: кто первым — #148→`ep_1` (появить `svikare_2`, удалить #88) или #88 (появить `svikare_1`, удалить #148, открыть `end_gate` seq 0). Смерть каждого svikare → `end_gate` Play seq 1.
- D. Интро Мордессы: #151 → #91 → `end_gate` seq 0 + `MordCam` (ролик, JUMP→`MordCam2`, конец ~t13) + `mor_ep` (появление, анимация CSD_04, реплики 48–52, отпуск, уязвимость в t16).
- E. Смерть Мордессы → активна #47 (дверь 4), реплика 53, удалён #181.
- F. Финал: #93 (USE) → `end_ep` → `gate_op` Play, `end_gate` seq 1, `0x100b;v_tele` — в никуда в границах разбора.
- G. Fegis: #105 → появление, 2.1 с следования, удаление; #185 — дублирующее удаление при касании игрока (порядок зависит от маршрута — данные).
- H. Засада: #173 → `backup_b2/b3` + удаление #179; #179 → `flyingber`. Прошёл через #173 раньше — `flyingber` не появится никогда (порядок важен — данные).
- I. Стрелы: #143 → случайный график залпов (4/4.5 с или 5/6 с) → эмиттеры; #184 включает ганнеров; смерть любого ганнера гасит #143 (первого достаточно — данные).
- J. Вода: звукозоны #157–164 (перезарядка 3 с); #169–172 — выпрыгивание.
- K. Дребезг дверей: #180 живёт до прохода #29, #181 — до смерти Мордессы. Циклов и самозапусков нет; запуск извне карты не требуется.

## Проблемы, особенности, ремейк

Данные: `v_tele` (#94) не разрешается ни в один retained-объект (единственный такой адресат; выборки `$player`/`$activator` корректны); `0x128` победы отсутствует в retained-объектах; пропуск `MESSAGE_INSTANT1` у #173; дубли #185/#104; парные `end_gate`/`backup_ep`/`arrow_ep*` получают импульс оба (замысел, не ошибка); #1/#2/#10/#11 без `INTERSECTIONFLAGS` → CHARACTER, игрок подпадает (флаги игрока CHARACTER+PLAYER — [physics.md](../../analysis/engine/physics.md):101).

Проверено по документации RE (адреса оригинала): огонь `trigger_ext` (`GC:1006C8D0`), DELAY −1, USE-цепочка (`GC:1014ACA0`), импульсы путей (`GC:1001CA10`), пересылка `mergedsolid` (`GC:100222C0`), эмиттер по `0x110` (`GC:100653B0`), waterjump (`GC:1006EBF0`), ролик `0x1008/0x1009` (`GC:1014B4E0`/`GC:1014C930`), сообщения персонажа (`GC:10152EE0`). Точечный RE-код в этом разборе не повторялся.

Вывод: дверные seq открывают/закрывают; #34 — падающий секрет; #164 — подводный слой; waterjump — помощь у старта; победа — убийство Мордессы; тексты реплик 48–53 и геометрия путей (`.xrs`) — вне разбора.

Не установлено: содержимое исключённого префаба (1 шт.; возможный дом `v_tele`/победы — не проверено, не утверждаю), тексты `Dlg_Mordessa`, тайминги путей, доставка реплики 53 в тик смерти.

Ремейк ([TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [Models.cs](../../src/Reclave.Game.Server/Models.cs), [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs)): Once/Random/WaitSpawn/DELAY−1/USE-подсказка, waterjump, JUMP путей, пересылка `mergedsolid`, `0x1008/0x1009/0x100D`, реплики через файлы диалогов — реализованы чтением кода. Существенных расхождений для механизмов этой карты не найдено; runtime-паритет статическим разбором не доказывается (Р15).

## Проверки (предложены, не выполнены)

1. Старт #83 → идти к #105: `fegis` появляется, бежит ~2 с, исчезает; звук `orc_special03a`.
2. Касание #143: залп эмиттеров через 4/4.5 или 5/6 с (случайно); убить ганнеров (#184→бой) — залпы прекращаются.
3. Касание #148 раньше #88: появляется только `svikare_2`, #88 мёртв; и наоборот.
4. Касание #151: ролик (камера MordCam→MordCam2 ~13 с), появление Мордессы, реплики, бой после t16.
5. Смерть Мордессы: #47 активна (дверь 4 открывается с обеих сторон), #181 молчит.
6. USE у #93: `gate_op` движется, `end_gate` seq 1, `v_tele` без видимого эффекта; вода у старта: звуки и выпрыгивание #169–172.

## Ссылки

- Выгрузка: [Ur-Annon_Island.json](../../analysis/work/muse-levels/worlds/Ur-Annon_Island.json), [Ur-Annon_Island-scenario.txt](../../analysis/work/muse-levels/worlds/Ur-Annon_Island-scenario.txt).
- Реестры: [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) (d_m12: 927–941), [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg) (Mordessa: 3730–3798), [TplPrefabs.xrg](../../analysis/work/muse-levels/registry/TplPrefabs.xrg).
- Доки: [objects.md](../../analysis/gameplay/objects.md), [world.md](../../analysis/gameplay/world.md), [character.md](../../analysis/gameplay/character.md), [game.md](../../analysis/gameplay/game.md), [ai.md](../../analysis/gameplay/ai.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md).
- Ремейк: [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [Models.cs](../../src/Reclave.Game.Server/Models.cs), [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs).
