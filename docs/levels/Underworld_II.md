# Underworld_II

Источник: `Sbz1/Worlds/Underworld_II.XW` («Down Underworld», автор Gish,
`RESOURCES Underworld_II.xrs`, `PLAYERS 1`, #0). Роль — миссия кампании
l_m11 (подтверждено): [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg)
(`*location Underworld`, `*type mission`, музыка `dark_04_a`/`dark_04_b`,
награда `challenge:l_m12,gold:550`). Босс-миссия: бой с Зураной и вселение
в её копию. Старт один: #352 `INFO_START_LIGHT` (`-648,-1232,-312`).
Выходов-порталов, чекпоинтов, `trigger_changeworld` нет; победа —
`0x128;$game;1` через 2 с после смерти Зураны (#300), поражение —
`0x128;$game;0` при смерти копии (#298). Ключа `SERVERFLAGS` нет ни у
одного объекта — фильтра по сложности/режиму нет (данные).

## Перепись

Всего 380, исключено 230 `light`, осталось 150. Исключения из разбора
(по заданию): свет, флора, префабы; в выгрузке исключён только свет,
`prefab`/`template_flora` среди корневых нет. Явных `trigger*` — 16.

| Класс | n | Роль на карте |
|---|---|---|
| `trigger_ext` | 15 | рычаги, зоны тряски/звука, спавн |
| `trigger_damage` | 1 | смертельный объём |
| `engine_path` | 51 | таймлайны, камеры, механизмы, fx |
| `character` | 3 | Зурана, копия, скелет |
| `dynamic`+`mergedsolid` | 23 | два обвала |
| `static` | 3 | барьеры с `WAITSPAWN` |
| `item`/`sound`/`model` | 46 | лут, амбиент, частицы |
| старт/небо/мир | 4 | #0, #22, #249, #352 |

Коды (подробно — [objects.md](../../analysis/gameplay/objects.md)):

| Код | Смысл | P0 | Строка |
|---|---|---|---|
| `0x110` | импульс/`Play(p−1)` | номер+1 | мертва у путей |
| `0x111` | команда ИИ | тип ([таблица](../../analysis/gameplay/ai-behaviours.md)) | аргумент |
| `0x100B` | спавн | `<0` ждать, `≥0` вкл | — |
| `0x30`/`0x31` | удалить/звук | —/— | имя звука |
| `0x1` | пауза пути | ждущий импульс | — |
| `0x1008/9` | ролик вкл/выкл | — | — |
| `0x100C/D/E` | реплика/неуязв/под ИИ | номер/флаг/флаг | — |
| `0x1010/11` | вселение/тряска | —/— | тело / `сила,с,скор` |
| `0x128/2A` | конец/затемнение | результат/мс | причина |

Умолчания `trigger_ext` ([objects.md](../../analysis/gameplay/objects.md),
`TemplateChain` у всех — один класс): `TRIGGERFLAGS=0`, `DELAY=0`,
маска `CHARACTER`. Ключей `ACTIVE`, `INTERSECTOBJECTS`, `PHYSMODEL`,
`Random`, `USE_RPGOBJECT` нет ни у одного `trigger*`. Формат записей:
`КОД;ЦЕЛЬ;P0;СТРОКА`, у `TIMEDMESSAGE` спереди `t;`. Связывание по
`TARGETNAME` — без учёта регистра.

## Каталог trigger\* (все 16)

### #23 — смертельный объём (безымянный)

- `TRIGGER_DAMAGE`, BSP 18, `ORIGIN 0 -64 -456`.
- Условие: касание; маска `PICKUP|CHARACTER` (насл.).
- `DAMAGE 1000`, `HITSPERSECOND -1` → 1 000 000 (в `int16` — 16960)
  на каждое уведомление, без лимита «раз в тик».
- Исходящих нет. Повторяемость: всегда; обычно вне доступа.

### #291 `trig_2` — рычаг пара (USE, повторный)

- `TRIGGER_EXT`, BSP 29, `ORIGIN -8 -444 -216`.
- Условие: использование (подсказка `0x101F`); `Use`→`USE|PLAYER`.
- `TRIGGERFLAGS 0`, `DELAY 2` (кд 2 с). Без `Once`/`WaitSpawn`.
- `MESSAGE_INSTANT0 = 0x110;steam_ep_2;1;` → #292 (1 совп.): `Play`
  seq 0; у цели `AutoReset` — повторяется.
- Повторяемость: да, каждые 2 с. `0x100b;trig_2;0` из #274 — no-op
  (флага `WaitSpawn` нет; данные).

### #293 — рычаг интро (USE, безымянный, разовый)

- `TRIGGER_EXT`, BSP 30, `ORIGIN 0 -640 -208`.
- Условие: использование. `TRIGGERFLAGS Once`, `DELAY` нет (=0,
  насл.) → после срабатывания удаляет себя.
- `MESSAGE_INSTANT0 = 0x110;steam_ep_3;1;` → #294.
- `MESSAGE_INSTANT2 = 0x110;Cutscene_Mach;1;` → #369.
- `MESSAGE_INSTANT3 = 0x110;Block_exit;1;` → #315.
- Пропуск `INSTANT1` — безвреден (нумерация — перечисление).
  Безымянный: по имени недостижим. Повторяемость: нет.

### #308 `GoingIn` — вход на арену (мёртвый: не будят)

- `TRIGGER_EXT`, BSP 32, `ORIGIN 0 -1300 124`.
- Условие: касание игрока. `Once+WaitSpawn`, `DELAY` нет (=0).
- `MESSAGE_INSTANT0 = 0x110;Zurana_stunned;2;DUCK_N_GRAB;ZPos;ZGrab_ep;ZRecoil_ep`
  → #302: `Play` seq 1; строка у пути мертва (декодер импульса
  читает только P0 — [world.md](../../analysis/gameplay/world.md)).
- Никто не шлёт `0x100b;GoingIn` (проверено сканом целей) → не
  срабатывает никогда (данные). `ZGrab_ep` есть только в этой
  мёртвой строке (всюду иначе `ZPos` — квирк данных).

### #310 `Pushback` — толкатель (будится #309)

- `TRIGGER_EXT`, BSP 33, `ORIGIN 8 -512 124`.
- Условие: касание игрока. `WaitSpawn`, `DELAY 0.2` (кд).
- `MESSAGE_INSTANT1 = 0x110;push_ep;1;` → #314: `Play` seq 0.
- Будильник: #309 t=1 `0x100b;pushback;0`. Снос: #299 t=0.
  Повторяемость: да, пока жив.

### #311 `Shakecamera3` / #312 `Shakecamera2` / #313 `Shakecamera1`

- Все: `TRIGGER_EXT`, касание игрока, `WaitSpawn`, `DELAY 0.2`.
- #311: BSP 34, `0 -634 130`; #312: BSP 35, `-4 -766 120`;
  #313: BSP 36, `26 -876 118`.
- Исходящие (цель `$activator` — коснувшийся, P0=2 — данные
  как есть): #311 `0x1011;$activator;2;20,3,6`, #312
  `0x1011;$activator;2;10,3,4`, #313 `0x1011;$activator;2;5,3,2`
  (сила, длительность с, скорость — [character.md](../../analysis/gameplay/character.md)).
- Будильник: #319 t=0 (всем трём). Снос: #299 t=0. Повтор: да.

### #323 `Zur_Rise_trig` — подъём Зураны (разовый)

- `TRIGGER_EXT`, BSP 38, `ORIGIN 0 -1018 118`.
- Условие: касание игрока. `Once+WaitSpawn`, `DELAY 0.2`.
- `MESSAGE_INSTANT1 = 0x110;ZShake;2;` → #309: `Play` seq 1
  (ср. #302 → тот же путь с P0=1/seq 0).
- Будильник: #309 t=0 `0x100b;Zur_Rise_trig;22` (P0=22: важен
  только знак ≥0). Повторяемость: нет (`Once`).

### #324 `end_mission` — эпилог (мёртвый: не будят)

- `TRIGGER_EXT`, BSP 39, `ORIGIN -2 -442 124`.
- Условие: касание игрока. `WaitSpawn`, `DELAY -1` (одно
  срабатывание без удаления и без отложенной части).
- `MESSAGE_INSTANT1 = 0x110;epilogue;1;` → #325.
- Никто не шлёт `0x100b;end_mission` → цепь `epilogue` →
  `Death_cloud` недостижима (данные).

### #335 `keep_away` — отброс от Зураны (будится #304)

- `TRIGGER_EXT`, BSP 40, `ORIGIN 472 296 -152`.
- Условие: касание игрока. `WaitSpawn`, `DELAY 0.2`.
- `MESSAGE_INSTANT0 = 0x110;keep_away_ep;1;DUCK_N_GRAB;ZPos;ZPos;ZRecoil_ep`
  → #334: `Play` seq 0; строка мертва (как у #308).
- Будильник: #304 t=7.8; снос: #302 t=3.05. Повтор: да.

### #337 — крик Зураны (безымянный, разовый)

- `TRIGGER_EXT`, BSP 41, `ORIGIN 512 -1192 -236`.
- Условие: касание игрока. `Once`, `DELAY` нет (=0) →
  самоуничтожение. Жив со старта.
- `MESSAGE_INSTANT0 = 0x110;Zuranasceam;1;` → #343 (звук
  `zur_zurana07`). Повторяемость: нет.

### #340 `Soundshaker1` / #341 `Soundshaker2` / #342 `Soundshaker3`

- Все: `TRIGGER_EXT`, касание игрока, `WaitSpawn`, `DELAY 1.5`.
- #340: BSP 42, `-7 -955 55`; #341: BSP 43, `-13 -798 59`;
  #342: BSP 44, `-4 -686 90`.
- #340: `0x31;;1;rock_bould03c3` (звук себе). #341: плюс
  `0x31;;0;rock_bould03c3`. #342: `0x31;;1;rock_bould01c1` +
  `0x31;;0;rock_bould04c2`. P0 (1/0) — как есть; обработчик
  `0x31` играет разовый звук в точке цели, P0 не читает
  ([sound.md](../../analysis/engine/sound.md)) — вкл/выкл-петли
  лишь замысел (вывод).
- Будильник: #319 t=0. Снос: #299 t=0. Повтор: да.

### #377 — спавн скелета (безымянный, разовый)

- `TRIGGER_EXT`, BSP 47, `ORIGIN 0 -752 148`.
- Условие: касание игрока. `Once`, `DELAY` нет (=0). Жив.
- `MESSAGE_INSTANT0 = 0x100b;skel;0;` → #376: снять `WaitSpawn`.
  Повторяемость: нет.

## Связанные объекты

- NPC: #307 `Zurana` (`AI_SPECIAL_ZURANA`→`character`, `WaitSpawn`,
  `AI_ONSTART_IMMUNE`, `AI_AWARENESS 1000`, HP 3500 по шаблону;
  `ON_DIE = 0x110;Victory_ep;1;`). #298 `Zurana_Copy`
  (`..._COPY`→`ai_special_zurana`→`character`, `WaitSpawn`,
  `AI_ONSTART_PAUSE`, HP 3000; `ON_DIE0 = 0x128;$game;0;` —
  поражение). #376 `skel` (`AI_SKELETON_L7`→…→`character`,
  `WaitSpawn`, `TEAM 1`, `Berserker`, зрение/awareness 2000, HP 400;
  `ON_DIE0 = 0x110;bring_down;1;`). Механика босса (импульс 120,
  стадии, вселение) — [zurana.md](../ai/zurana.md); `stage1..5` (#371,
  #361, #362, #359, #360) в этой выгрузке ЕСТЬ (поправка к zurana.md).
- Камеры/интро: #369 `Cutscene_Mach` (TYPE 1, RD 53,
  `JUMP 0.5,Zaparratjo`) ← #293; #374 `Zaparratjo` ← JUMP;
  #375 `Portoflorp` (захват игрока: `0x100e;1` + `0x111;16` +
  `0x100e;0`); #367/#366 (`Cutscene_Zur_sp`/`_M2`) — только из
  мёртвого #368; #301 `Copy_Cutsc_ep` (камера вселения);
  #305 `Cutscene_Eat_ep`, #317/#318 `frustrated1/2` — без входящих.
- Зурана-цепь: #306 `ZStart_ep` → #321 `ZTeleport_To`
  (`DUCK_N_GRAB;ZPos;ZPos;ZRecoil_ep`, t=1.8) → #304 `ZRecoil_ep`
  (играется ИИ босса, входящих `0x110` нет — данные) → #302
  `zurana_stunned` (P0=1; дубль `0x100d;0` ×2 — квирк) → #309
  `ZShake` → #319 `shaking` (Loop, будит 6 триггеров) → #303
  `ZTurn_ep` → #299 `Copying_ep` (старт — 6-е Special-попадание,
  код урона) → вселение t=12.9 `0x1010;$activator;0;Zurana_Copy`
  (единственное в данных) + пауза/команда −2 старому телу.
- Механика: #261 `steam`, #290 `rele_1`, #295/#43/#44 `push_*`
  (Loop+Pushing), #315 `block_exit` (снос #304 t=0), #274 `steam_ep`
  ( TTC 6: `0x30;trig_1` — адресата НЕТ; 7: `0x100b;trig_2` — no-op),
  #292 `steam_ep_2`, #294 `steam_ep_3` (`0x100b;trig_1` — в никуда),
  #297 `Muzzle` (`STEAM;Muzzle` Зуране).
- Обвалы: #1 `terass_fall` + дети #2–#17 ← #309 t=4; #265
  `rock_fall` + дети #266–#270 ← #304 t=8.6 (`0x110`→показ детей
  + `Play(P0−1)` — [world.md](../../analysis/gameplay/world.md)).
- Статики: #378 `block_zurana` ← #302 (вкл t=2, снос t=3.2);
  #372/#373 `zur_fig_phy` (×2) ← #299 t=12. Маркеры/fx: #322 `ZPos`,
  #320/#328–333 (`birth_*`), #326/#327 (`death_cloud`, мёртвая цепь).
- Прочее: #250 посох (`PARENT bring_down` — съезжает к игроку
  после смерти скелета); монеты, зелье #271, камни — без `MSG_*`;
  15 `SOUND` — амбиент; #24/#119 вода, #18/#19/#40/#41 огонь.

## Цепочки

1. Интро: USE #293 → #294 (rele+звуки) + #315 (барьер) + #369:
   затемнения, `0x1008` игроку, JUMP→#374 (параллельно #369:
   t=1 `steam_ep`, t=5 `ZStart_ep`), #374 t=5 → #375 (проезд
   игрока), t=14.3 `0x1009`+проявление. Живо.
2. Пар: USE #291 (кд 2 с) → #292 → `steam` + `Muzzle` (пар +
   `STEAM` Зуране). Живо, повторно.
3. Бой: #306 (спавн/призрак/реплики 78–79) → #321 → режим 1
   `DUCK_N_GRAB` → захваты → #304 (откат, обвал `rock_fall`,
   тряска) → #302 (ступор, `block_zurana`) → #309 (снос обвала,
   `terass_fall`, `shaking`) → тряска/звуки/толкатель.
4. Стадии→вселение: 6 Special-попаданий → `Copying_ep` (#299):
   зачистка 7 триггеров, камера #301, `FADE_IN`, спавн копии +
   `:24`, спавн `zur_fig_phy`, вселение t=12.9; #303 →
   `FIGHTCOPY` (t=12.9) + релиз (t=13.85).
5. Скелет→посох: касание #377 → спавн #376 → смерть →
   #316 `bring_down` (звуки) + съезд посоха #250. Живо.
6. Финал: смерть Зураны → #300 → `0x128;$game;1` (t=2,
   победа); смерть копии → `0x128;$game;0` (поражение). Живо.
7. Мёртвые цепи (данные, входящих нет): #368 (без имени/флагов)
   → #367 → #366; #308 → (P0=2 к #302); #324 → #325 → #326/#327;
   #305; #317/#318; `trig_1` (#274/#294 — в никуда).

## Проблемы, особенности, ремейк

- Данные: `trig_1` не существует (есть только `trig_2` #291) —
  `0x30`/`0x100b` на него no-op; #368 без имени и `FLAGS` не
  стартует; #308/#324 в `WaitSpawn` без будильника; `ZGrab_ep`
  только в мёртвой строке #308; дубль `0x100d` (#302 t=3.2);
  пропуски номеров `TIMEDMESSAGE`/`INSTANT` — безвредны.
- Проверено по оригинальной функции: `trigger_ext` USE/Once/
  `DELAY −1`/`0x100B` (GC:1006C8D0), `0x110→Play(p−1)`/no-op на ходу
  (GC:1001CA10/10017610), пауза `0x1` (GC:10019150), JUMP-тик
  (GC:10018D90), `mergedsolid` (GC:100222C0), `0x1008/9`
  (GC:1014B4E0), вселение `0x1010→0x137` (GC:100509B0), импульсы
  ИИ (GC:100AD750), `0x128/0x12A` ([game.md](../../analysis/gameplay/game.md)).
- Вывод: #304 запускается ИИ босса (входящих нет, 3-й аргумент
  `DUCK_N_GRAB`); активатор `Copying_ep` — атакующий игрок;
  камера #301 следует отправителю `0x1008` (как CSD); P0 в `0x31`
  задумано вкл/выкл, кодом не читается.
- Не установлено: тексты целей/реплик; геометрия BSP/путей;
  последовательности RD 31/37 (P0=1 vs 2 — движение);
  чем бьёт игрок со Special (вне разбора); сработает ли `ON_DIE`
  копии при сносе `0x30` (цепь всё равно мертва).
- Ремейк (статика, существенное): НЕТ `0x1010`/вселения (поиск
  пуст) — переход к копии не отработает; НЕТ `0x128` (победа/
  поражение не закроются); `0x1011` строкой игнорируется
  ([CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs):909
  требует `CameraShakeInfo`, конструктор — только
  [Effects.cs](../../src/Reclave.Game.Server/Effects.cs)) — тряска в 7 местах;
  импульс 120 отложен до 5.8 ([AiCore.Impulses.cs](../../src/Reclave.Game.Server/AI/AiCore.Impulses.cs):98).
  Покрыто: `TriggerExt` USE/Once/DELAY/`WaitSpawn`, `Attach`
  (`TIMEDMESSAGE`/JUMP/пауза/`AutoReset`/`Loop`),
  `MergedSolid`/статики, `ON_DIE`, `0x1008/9/C/D/E`, `0x12A`,
  `trigger_damage` HPS−1. По Р15 мёртвые цепи — no-op, не падения.

## Предложенные проверки (здесь НЕ выполнены)

1. Старт→#293 (USE): интро #369, проезд #375, пуск `steam_ep`
   (поршни) и `ZStart_ep` (спавн Зураны), релиз t≈14.3.
2. USE #291 дважды подряд: пар+Muzzle со 2-й секунды; второй
   нажим в кд — тишина.
3. Касание #377 → скелет; убить → звуки `bring_down`, посох
   съезжает к месту боя.
4. Шесть Special-попаданий (пауза >11 тактов): `stage1..5`,
   уязвимость, `Copying_ep` → вселение t=12.9 (тело копии,
   старое на паузе, команда −2).
5. Смерть Зураны телом копии → победа через 2 с; смерть копии
   раньше → поражение сразу.
6. Касания #308/#324: ничего (WaitSpawn); #337: один крик;
   #323 после #309: `ZShake` seq 1 один раз.

## Источники

- [Underworld_II.json](../../analysis/work/muse-levels/worlds/Underworld_II.json),
  [Underworld_II-scenario.txt](../../analysis/work/muse-levels/worlds/Underworld_II-scenario.txt)
  (первичные данные; индексы — OBJECTATTRIBS с нуля).
- [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) (`l_m11`),
  [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg)
  (`Ai_Special_Zurana[_Copy]`, `Ai_Skeleton_L7`).
- [objects.md](../../analysis/gameplay/objects.md),
  [world.md](../../analysis/gameplay/world.md),
  [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md),
  [ai.md](../../analysis/gameplay/ai.md),
  [character.md](../../analysis/gameplay/character.md),
  [game.md](../../analysis/gameplay/game.md),
  [sound.md](../../analysis/engine/sound.md),
  [zurana.md](../ai/zurana.md).
- Ремейк: [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs),
  [Attach.cs](../../src/Reclave.Game.Server/Attach.cs),
  [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs),
  [Models.cs](../../src/Reclave.Game.Server/Models.cs),
  [CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs),
  [GameObject.cs](../../src/Reclave.Game.Server/GameObject.cs),
  [GameMessages.cs](../../src/Reclave.Game/GameMessages.cs),
  [AiCore.Impulses.cs](../../src/Reclave.Game.Server/AI/AiCore.Impulses.cs),
  [AiCore.Events.cs](../../src/Reclave.Game.Server/AI/AiCore.Events.cs),
  [SimpleMessage.cs](../../src/Reclave.Engine.Server/SimpleMessage.cs).
