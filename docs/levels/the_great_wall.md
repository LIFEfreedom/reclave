# the_great_wall

Миссия тёмной кампании (d_m10, GreatWall) — штурм укреплений: осада на юге, ворота и ловушки в центре, шипы и колесо на западе, крысиная головоломка и ключи на востоке, арена Командира на севере. Источник: `Sbz1/Worlds/the_great_wall.xw` (выгрузка [the_great_wall.json](../../analysis/work/muse-levels/worlds/the_great_wall.json), компактный вид [the_great_wall-scenario.txt](../../analysis/work/muse-levels/worlds/the_great_wall-scenario.txt)). Индексы ниже — номера в исходном OBJECTATTRIBS (с нуля), не runtime-ID.

## Карта и роль

- Роль: **миссия кампании — подтверждено**. Запись `*d_m10` в [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg): `*location GreatWall`, `*type mission`, музыка `light_02_a` / `light_02_b`, `*map The_Great_Wall`, персонажи — все 8 (assassin+berserker+sorceress+wolfrider+bombardier+lich+feticia+stonegnome), награда `challenge:d_m11,gold:550`, особая награда `specialaward_0 challenge:d_c3_1`. Ролика `cutscene_win` у испытания нет (данные). WORLDSPAWN (#0): NAME «Great Wall», RESOURCES `The_Great_Wall.xrs`, автор Mikael Wahlberg; целей/режима в ключах спавна мира нет.
- Старт: один #3 `INFO_PLAYER_START` в точке `(48,-2752,-96)`, ANGLES `0,0,270`.
- Выходы: телепортов, `trigger_changeworld`, `teleportcontroller`, `fleezone` и отправок `0x128` на карте нет (данные). Явное условие победы в retained-данных **отсутствует — не установлено** (см. P14). Особая цель подтверждена данными: свиток #695 → `chall_ep` → `0x129;$game;0` (особая награда №0 = d_c3_1).
- Поражение: гибель героя (общее правило [game.md](../../analysis/gameplay/game.md#победа-и-поражение)); возрождение — чекпоинт #788 `CP_trg1`, COST 10. На высокой сложности (`DIFFICULTY>1`, маска мира S2) чекпоинт и весь его rig отсутствуют: у #775–#785, #791–#792 `SERVERFLAGS S0+S1+S3+S4+S5+S6+S7` (нет S2). У трёх монет (#646–#648) явно стоят все `S0–S7`; у остальных объектов ключа нет (= все режимы). Правило масок — [level-objects.md](../../analysis/formats/level-objects.md#serverflags).

## Перепись объектов

Всего 795, в разборе 700. Исключены из выгрузки: light 91, prefab 4 (корневые объекты; template_flora — 0). Вложенные триггеры факелов/моделей и содержимое префабов не разворачивались; ссылки сценариев на них считаются внешними к разбору, а не сломанными.

| Класс | Шт | Роль на карте |
|---|---|---|
| model | 133 | геометрия, факелы |
| engine_path | 135 | двери, ловушки, таймеры, камеры |
| static | 106 | статика |
| trigger_ext | 65 | сценарии |
| dynamic | 63 | обломки kanna/ruta/Nyplank |
| character | 44 | NPC (все именованы) |
| item | 37 | ключи, монеты, припасы |
| sound | 33 | эмбиент |
| emitter | 21 | бомбы, гранаты, взрывы |
| func_userportal | 14 | видимость (не выходы) |
| ext_model | 13 | эффекты |
| trigger | 9 | двери d_* |
| rpg | 6 | диалоги DM10/Teleporter |
| mergedserial: merged, wallmark, прочие | 5+5+… | стены, decals, старт/небо |
| trigger_destroy | 3 | стены ruta |
| trigger_checkpoint | 1 | CP_trg1 |
| hook_to_target | 4 | безымянные |

Явных trigger\*: **78** (9 `trigger`, 3 `trigger_destroy`, 65 `trigger_ext`, 1 `trigger_checkpoint`). Ни у одного триггера нет `PHYSMODEL`/`MODEL` — объём всегда задан `BSPMODELINDEX` (данные). Все триггеры используют CLASSNAME напрямую (`TemplateChain=[TRIGGER]` и т.п.), наследования из Templates.xrg нет. Реле `messagepipe`/`messagebranch`/`system`/`objanim` на карте отсутствуют (данные).

## Как читать записи сообщений

Формат `КОД;ЦЕЛЬ;P0;СТРОКА`, разбор — [objects.md](../../analysis/gameplay/objects.md#текстовые-сообщения-в-данных). Коды этой карты: `0x110` импульс; `0x111` команда ИИ (значения — [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md#импульсы)); `0x100B` появление; `0x100C` реплика; `0x30` удалить; `0x31` звук; `0x33`/`0x35` слоты звука/модели; `0x129` особая награда; `0x12A` затемнение; `0x1` пауза пути до импульса P0; `0x1012` маска частей модели; `0x1008`/`0x1009` старт/конец ролика; `0x100D` неуязвимость; `0x1011` тряска; `0x1018` непрозрачность. Импульс пути: 0 стоп, ≥1/<−3 играть последовательность p−1, −1 сброс, −2 назад, −3 в конец ([world.md](../../analysis/gameplay/world.md#путь-и-его-время)). Имена целей связаны без учёта регистра; `$player`/`$activator`/`$game` — спеццели, а не отсутствующие объекты.

## Каталог триггеров

### trigger — 9 (дверные; ни ACTIVE, ни TRIGGEROBJECTS ни у кого нет: только уведомления, маска CHARACTER по классу)

- **#74** безымянный, BSP 41, `(320,540,16)`. TARGET `d_2` (#75, #76), MODE 1 → обоим створкам Play(посл. 0). Повтор: каждое касание.
- **#107** безымянный, BSP 47, `(524,272,16)`. TARGET `d_3` (#404, #405), MODE 1 → Play(0). Повтор: каждое касание.
- **#134** безымянный, BSP 53, `(-520,608,296)`. TARGET `d_5` (#414, #415), MODE 2 → Play(1). Повтор: каждое касание.
- **#171** `fallgaller2`, BSP 76, `(-708,544,308)`. MODE 1, но ключа TARGET нет → **ничего не шлёт** (P1, данные). Имя делит с путём #379.
- **#180** безымянный, BSP 79, `(-704,696,16)`. TARGET `d_6` (#177, #178), MODE 2 → Play(1). Повтор: каждое касание.
- **#327** безымянный, BSP 120, `(0,-8,16)`. TARGET `d_main` (#325, #326), MODE 2 → Play(1). Повтор: каждое касание.
- **#338** безымянный, BSP 130, `(0,472,16)`. TARGET `d_1` (#340, #341), MODE 2 → Play(1). Повтор: каждое касание.
- **#342** безымянный, BSP 134, `(0,524,16)`. TARGET `d_1` (#340, #341), MODE 1 → Play(0). Повтор: каждое касание.
- **#357** безымянный, BSP 140, `(-468,272,16)`. TARGET `d_4` (#358, #359), MODE 1 → Play(0). Повтор: каждое касание.

### trigger_destroy — 3 (касаний не замечают; прочность по классу 100, ключей HITPOINTS/TARGET нет; на нуле шлют MODE на TARGET (пусто) и на своё имя, сами удаляются)

- **#165** `ruta_r2_3`, BSP 72, `(-897.5,479.5,323)`. MODE 1. Разрушение → `0x110` P0=1 себе и #157 `ruta_r2_3` (mergedsolid показывает 7 обломков #158–#164, те играют посл. 0). Одноразовый.
- **#166** `ruta_r2_4`, BSP 73, `(-897.5,607.5,323)`. MODE 1. Разрушение → P0=1 себе и #148 (7 обломков #149–#155). Одноразовый.
- **#251** `ruta_r2_1`, BSP 89, `(-897.5,191.5,323)`. MODE 1. Одноимённых mergedolid/обломков нет (имя встречается только здесь) → разрушение только самоудаляет триггер (P2, данные).

### trigger_ext — 65 (умолчания класса: INTERSECTIONFLAGS=CHARACTER, TRIGGERFLAGS=0, DELAY=0, HITPOINTS=5)

- **#312** безымянный, BSP 113, `(0,-136,32)`. Касание, Player. → `0x110;BombaContoll;1;` (#313). Повтор: каждое касание; получатель стоит на паузе `0x1;;2`, импульс 1 игнорируется (P3).
- **#320** `Kan1Trg`, BSP 114, `(28,104,28)`. Касание, Player. Флаги Once+WaitSpawn, DELAY −1, IMPULSE 1 (без TARGETS — мёртвый ключ, P8). Взведён #324. → `0x110;kanna1;1;` (#331), `0x110;kanna1_2;1;` (#334), `0x110;kanna1_3;1;` (#31), `0x31;;0;eng_aichar` (звук в себе). Одно срабатывание, объект остаётся (счётчик −1), отложенного нет.
- **#321** безымянный, BSP 115, `(104,114,29)`. Флаг Use, предмета нет → любое использование. → `0x110;TrapFleer;1;` (#322; тот через 5 с открывает d_main). Повтор: каждое использование.
- **#323** `TrapStata`, BSP 117, `(0,172,42)`. Касание, Player. → `0x110;TrapCtrl;1;` (#324 засада). Повтор: каждое касание, пока #337 его не удалит.
- **#330** безымянный, BSP 123, `(0,108,260)`. Касание, Player. → `0x110;BackWayDestr;1;` (#337). Повтор: каждое касание.
- **#333** безымянный, BSP 126, `(140,104,296)`. Use, DELAY 9.1. Записи в порядке файла: `0x110;kanna1;1;`, `0x110;kanna1_2;1;` (пропуск номера 1 — данные), `0x110;kanna1_3;1;`. Перезарядка 9.1 с.
- **#335** безымянный, BSP 128, `(-140,112,296)`. Use, TRIGGERFLAGS 0 явно, DELAY 7.2. → `0x110;kanna2;1;` (#332), `0x110;kanna2_2;1;` (#336), `0x110;kanna2_3;1;` (#50). Перезарядка 7.2 с.
- **#339** безымянный, BSP 131, `(0,480,32)`. Касание, Player. → `0x110;BackWayDestr;1;` (#337). Повтор: каждое касание.
- **#348** безымянный, BSP 136, `(-220,256,32)`. Use, предмета нет. → `0x110;VattenGaller;1;` (#347). Повтор: каждое использование.
- **#349** безымянный, BSP 137, `(192,254,-50)`. Маски нет → CHARACTER. → `0x110;Pally1EP;1;` (#351). Повтор: каждое касание (включая NPC).
- **#352** безымянный, BSP 138, `(312,-264,144)`. Маски нет → CHARACTER. → `0x100b;GettnSnipPal;0;` (появление #412). Повтор: каждое касание (повторный спавн безвреден).
- **#354** безымянный, BSP 139, `(320,488,16)`. Маски нет → CHARACTER. Записи 0,1,2,4,5 (пропуск 3): `0x110;d_2;2;` (#75,#76), `0x110;MoreBacksEP;1;` (#356), `0x30;DefDestroyTrg;0;` (#582), `0x30;SafeBlocker;0;` (#328), `0x110;GallerFake;1;` (#688). Повтор: каждое касание (удаления идемпотентны).
- **#360** `TrapExitTRG`, BSP 143, `(-520,272,16)`. Player + `USE_RPGOBJECT pickup_key_rusty` + WaitSpawn (взводится #728). В оригинале флага Use нет → срабатывает от касания, ключ не проверяется (P10). → `0x110;d_4;2;` (#358,#359), `0x110;ArchWayStopEP;1;` (#400). Повтор: каждое касание после взвода.
- **#361** безымянный, BSP 144, `(-636,160,60)`. Player, Once. → `0x110;up_g1;1;` (#375), `0x110;SpikeCtrl1;1;` (#392). Одноразовый, самоудаляется.
- **#362** безымянный, BSP 145, `(-680,232,32)`. Player, Once. → `0x110;T5;1;` (#386). Одноразовый.
- **#363** безымянный, BSP 146, `(-696,268,32)`. Player, Once. → `0x110;BigBloxer;1;` (#380). Одноразовый.
- **#364** безымянный, BSP 147, `(-716,352,60)`. Player, Once. → `0x110;up_g1;1;`, `0x110;SpikeCtrl3;1;` (#390). Одноразовый.
- **#365** безымянный, BSP 148, `(-688,320,32)`. Player, Once. → `0x110;T8;1;` (#384). Одноразовый.
- **#366** безымянный, BSP 149, `(-728,296,32)`. Player, Once. → `0x110;T14;1;` (#398), `0x110;t15;1;` (#399; регистр не важен). Одноразовый.
- **#367** безымянный, BSP 150, `(-752,200,32)`. Player, Once. → `0x110;T13;1;` (#396). Одноразовый.
- **#368** безымянный, BSP 151, `(-816,256,60)`. Player, Once. → `0x110;up_g1;1;`, `0x110;SpikeCtrl2;1;` (#391). Одноразовый.
- **#370** безымянный, BSP 152, `(-704,480,20)`. Player, без Once. → `0x110;SpikeCtrlALL;1;` (#389). Повтор: каждое касание.
- **#403** безымянный, BSP 172, `(472,272,16)`. Use + `pickup_key_silver` (корректная проверка; ключ расходуется — вывод). Порядок файла: `0x100b;DoorTrgNinja;0;` (взвести #718), `0x100b;GettnSnipPal;0;` (#412), `0x110;SwingaEngEP;1;` (#406). Повтор: каждое использование с ключом (ключ один — фактически раз).
- **#413** безымянный, BSP 176, `(-468,608,298)`. Маски нет → CHARACTER. → `0x100b;WheelGuard1;0;` (#420), `0x100b;WheelGuard2;0;` (#419), `0x110;d_5;1;` (#414,#415). Повтор: каждое касание.
- **#416** безымянный, BSP 179, `(-704,646,288)`. Use, Once, предмета нет. → `0x110;StoraSnurrhjule;1;` (#417), `0x30;GateOperate2;0;` (#734). Одноразовый.
- **#421** `checkdestro`, BSP 182, `(-704,792,24)`. Маски нет → CHARACTER, DELAY 1. → `0x110;d_6;1;`, `0x110;PatroPally1EP;1;` (#422), `0x110;PalPatroller1EP;1;` (#598), `0x111;LuckArch1;64;` (#377), `0x111;LuckArch2;64;` (#378; смена поведения, пустой параметр). Перезарядка 1 с; удаляется путём #782.
- **#427** безымянный, BSP 183, `(-1106,1230,109)`. Маски нет → CHARACTER, без флагов. → `0x110;CommanderEP;1;` (#437), `0x110;ArchaPalEP1;1;` (#430), `0x110;ArchaKnitEP1;1;` (#434), `0x110;SnippaTimer;1;` (#441). Повтор: каждое касание (диалог 136 повторяется). Дубликат #428 (P6).
- **#428** безымянный, BSP 184, `(-1106,1330,109)`. То же, что #427, дословно. Дубликат (P6).
- **#429** `LaddaBombTrg`, BSP 185, `(-1232,1280,92)`. Player, DELAY 3. → `0x110;2ndFloorBomber;1;` (#436, бомбы). Каждые 3 с внутри; имя делит с #714, оба удаляются путём #440.
- **#444** `Kan2Trg`, BSP 186, `(-36,112,28)`. Player, Once+WaitSpawn, DELAY −1, IMPULSE 1, TARGETS `kanna2`, MODE 1 (MODE классом не читается). Взведён #324. При срабатывании: сначала `0x110` P0=1 на TARGETS (#332), затем `0x110;kanna2_2;1;`, `0x110;kanna2;1;` (дубль, P8), `0x110;kanna2_3;1;`, `0x31;;0;eng_aispot`. Одно срабатывание, остаётся висеть.
- **#449** `Outsideopen`, BSP 187, `(-1024,1570,92)`. Use + `pickup_key_wood` (корректно; ключ расходуется). → `0x100b;OutsideOpen2;0;` (взвести #709). Повтор: с ключом (ключ один). Удаляется путём #505.
- **#477** безымянный, BSP 199, `(1152,986,86)`. Маски нет → CHARACTER. → `0x110;FurnDoor1;2;` (#475), `0x110;FurnDoor2;2;` (#476), `0x110;MachineCtrl;1;` (#520). Повтор: каждое касание.
- **#478** безымянный, BSP 200, `(1152,1066,86)`. Маски нет → CHARACTER. → `0x110;FurnDoor1;1;`, `0x110;FurnDoor2;1;`. Повтор: каждое касание.
- **#505** безымянный, BSP 218, `(-1028,1447,216)`. Use, предмета нет. → `0x110;WinSpak;1;` (#687), `0x30;OutsideOpen;0;` (#449), `0x30;OutsideOpen2;0;` (#709). Повтор: каждое использование.
- **#544** `Safeswing`, BSP 229, `(700,640,260)`. `INTERSECTOBJECTS TrapActiv` (только #542), DELAY 5. → `0x110;Swinga;2;` (#411). Каждые 5 с, пока TrapActiv внутри; удаляется при его смерти (#542), путём #406 и путём #764 (P12).
- **#545** безымянный, BSP 230, `(764,408,158)`. Player. → `0x110;TrapActivEP;1;` (#543), `0x30;SwingaFuse;0;` (адресат не обнаружен, P5). Повтор: каждое касание.
- **#562** `SE_aim`, BSP 234, `(-369,-1512,436)`, PARENT `Seige1`. Player, DELAY 0.2. → `0x110;SE_FireCtrl;1;` (#559; насос пауз огневого пути). Каждые 0.2 с; удаляется путём #560.
- **#574** `SE_aim2`, BSP 236, `(271,-1512,436)`, PARENT `Seige2`. Player, DELAY 0.2. → `0x110;SE_FireCtrl2;1;` (#571). Аналогично; удаляется путём #572.
- **#581** безымянный, BSP 238, `(-20,-1972,-36)`. Маски нет → CHARACTER, DELAY 15. → `0x110;Defenders;1;` (#580; снимает паузы волн). Каждые 15 с.
- **#582** `DefDestroyTrg`, BSP 239, `(0,-1102,200)`. Player, Once. → `0x30;Defenders;0;`, `0x110;AutoBowerEP;1;` (#595). Одноразовый; сам удаляется путём #354.
- **#583** безымянный, BSP 240, `(-248,-420,516)`. Маски нет → CHARACTER, Once. → `0x110;SE1_Spawn;1;` (#665). Одноразовый.
- **#584** безымянный, BSP 241, `(392,-420,516)`. Маски нет → CHARACTER, Once. → `0x110;SE2_Spawn;1;` (#719). Одноразовый.
- **#588** безымянный, BSP 242, `(-66,614,72)`. Маски нет → CHARACTER, Once. → `0x100b;DoorGuard1;0;` (#587). Одноразовый.
- **#592** безымянный, BSP 246, `(0,-1796,-78)`. Маски нет → CHARACTER. → `0x111;$activator;0;` (команда ИИ 0 «отпустить» касающемуся, P11). Повтор: каждое касание.
- **#593** безымянный, BSP 247, `(192,608,340)`. Маски нет → CHARACTER, Once. → `0x110;PalSupport1EP;1;` (#586). Одноразовый.
- **#682** `d_tunnelTRG`, BSP 264, `(514.5,-126,-56)`. Флаги GamePhysics+Destroyable, HITPOINTS 1, INTERSECTIONFLAGS 0 (касаний нет). Любой урон >0 → срабатывание: `0x110;d_tunnel;1;` (#683 портал 14: открыть), `0x110;Nyplank;1;` (#668: показать обломки). Затем самоудаление. Одноразовый.
- **#689** безымянный, BSP 269, `(-28,1747,348)`. Player, DELAY 5. → `0x31;;0;rattledoor`. Каждые 5 с внутри.
- **#690** безымянный, BSP 270, `(1171,1758,348)`. Player, DELAY 5. → `0x31;;0;rattledoor`. Каждые 5 с внутри.
- **#691** безымянный, BSP 271, `(-386,-275,280)`. Use + `pickup_key_rusty` + Once (корректно). → `0x110;chall_chest;1;` (#692 крышка сундука). Одноразовый.
- **#702** безымянный, BSP 273, `(-336,210,320)`. Player, Once. → `0x100b;EngJumper;0;` (#701). Одноразовый.
- **#709** `OutsideOpen2`, BSP 274, `(-1024,1568,90)`. Player + `pickup_key_wood` + WaitSpawn (взводится #449). В оригинале касание, ключ не проверяется (P10). → `0x110;FatGate1;1;` (#793), `0x110;FatGate2;1;` (#794). Повтор после взвода; удаляется путём #505.
- **#714** `LaddaBombTrg`, BSP 279, `(-1220,1280,98)`. `INTERSECTOBJECTS EngyBomba` (только #439), Once. → `0x110;EngiTurner;1;` (#715). Одноразовый; имя делит с #429.
- **#718** `DoorTrgNinja`, BSP 280, `(472,272,18)`. Маски нет → CHARACTER, WaitSpawn (взводится #403). → `0x110;d_3;2;` (#404,#405). Повтор после взвода.
- **#726** `NeedKe1`, BSP 284, `(468,272,12)`. Player, DELAY 5. → `0x100c;narr1;2;` (реплика 2, диалог DM10, #727). Каждые 5 с; удаляется путём #728.
- **#729** `NeedKe2`, BSP 285, `(-1024,1565,83)`. Player, DELAY 5. → `0x100c;narr2;2;` (#730). Каждые 5 с; удаляется путём #641.
- **#731** `ChestSpeak`, BSP 286, `(-386,-275,272)`. Player + `pickup_key_rusty`, TRIGGERFLAGS 0, DELAY 5. В оригинале касание (P10). → `0x100c;cha_FA;7;` (#694). Каждые 5 с; удаляется подбором ржавого ключа (#666).
- **#732** `GateOp1`, BSP 287, `(0,256,44)`. Маски нет → CHARACTER (срабатывает и от NPC), DELAY 5. → `0x100c;narr3;6;` (#733). Каждые 5 с; удаляется путём #688.
- **#734** `GateOperate2`, BSP 288, `(-704,526,62)`. Player, DELAY 5. → `0x100c;GateOp2;6;` (#735). Каждые 5 с; удаляется путём #416.
- **#745** `RocketTrg`, BSP 290, `(262,-560,208)`. Player, Once+WaitSpawn (взводится #747). → `0x110;RocketCtrl;1;` (#741). Одноразовый; удаляется путём #748.
- **#746** безымянный, BSP 291, `(835,-7,192)`. Use, Once, DELAY 1, предмета нет. → `0x110;Rockspa;1;` (#747), `0x31;;0;wd_fall11a`. Срабатывает сразу, самоудаляется через 1 с.
- **#748** `RocketTrg2`, BSP 292, `(252,-587,208)`. Player, Once+WaitSpawn (взводится #747). → `0x30;RocketTrg;1;` (удалить #745). Одноразовый.
- **#760** безымянный, BSP 297, `(1241,1404,49)`. Use, Once. → `0x110;r1;1;` (#757), `0x110;RatWait;2;` (#763). Одноразовый (см. замок C12).
- **#761** безымянный, BSP 298, `(1241,1376,49)`. Use, Once. → `0x110;r2;1;` (#277), `0x110;RatWait;1;`. Одноразовый.
- **#762** безымянный, BSP 299, `(1249,1338,49)`. Use, Once. → `0x110;r3;1;` (#280), `0x110;r4;1;` (#279), `0x110;RatWait;3;`. Одноразовый.
- **#783** безымянный, BSP 310, `(-1023,1476,116)`. Player, DELAY 10. → `0x110;CP1count;1;` (#784). Каждые 10 с.

### trigger_checkpoint — 1

- **#788** `CP_trg1`, BSP 312, `(-1014.7,1120,76)`. COST 10, SERVERFLAGS без S2. MSG_ACTIVATE0 `0x35;l_m2;0;World\Stuff\Statue` (модель статуи #775); MSG_ACTIVATE3 `0x31;ch_iglow;0;ev_event01`; MSG_ACTIVATE4 `0x110;ch_iglow;1;` (#776); MSG_NOGOLD0 `0x110;c_nogolds;1;` (#785); MSG_SPAWN0 `0x31;CP_trg1;0;ev_event04`; MSG_SPAWN1 `0x110;ch_cam;1;` (#781); MSG_SPAWN2 `0x35;l_m2;0;` (сброс модели); MSG_SPAWN5 `0x110;partspawn_s;1;` (#780); MSG_SPAWN6 `0x12a;$game;0;`. Вход с золотом ≥10 — активация, иначе звук; смерть героя — возрождение здесь за 10 ([game.md](../../analysis/gameplay/game.md#чекпоинты)). Запускается также путём #782 (`0x110;CP_trg1;1` — точный эффект импульса на чекпоинт не установлен).

## Связанные объекты

Двери (все пары: FLAGS GamePhysics+AutoReset+AutoReverse+BlockNav, LIGHTINGMODE 1; MODE 1/2 = Play посл. 0/1): d_main #325(путь 64, звуки)+#326(65), портал up_main(3); d_1 #340(71)+#341(72), up_1(13); d_2 #75(38)+#76(39), up_2(4); d_3 #404(99)+#405(100), up_3(5); d_4 #358(78)+#359(79), up_4(6); d_5 #414(103)+#415(104), up_5(7); d_6 #177(56)+#178(57), up_6(8). Открытие портала — запуском пути, закрытие — концом с autoreset. Странность данных: #325 TIMEDMESSAGE4 `4;0x31;;0;W` (звук «W», P7).

Порталы (только видимость, [visibility.md](../../analysis/engine/visibility.md#пользовательские-порталы); `0x110` ставит состояние P0&1): #14(1), #15(2) безымянные статичные; #69 up_main(3), #73 up_2(4), #106 up_3(5), #108 up_4(6), #133 up_5(7), #179 up_6(8) — PORTALSTATE 0, управляются дверями; #181 up_g2(9) без PORTALSTATE (открыт, статичен — у пути #376 нет ключа USERPORTAL); #182 « »(10) статичен; #257 HousePortal(11, закрыт; #794 шлёт 1/0); #271 FurnPortal(12, закрыт; #475 шлёт 1/0); #446 up_1(13, закрыт); #683 d_tunnel(14, закрыт + дистанция 1024; #682 открывает).

Разрушаемые: kanna1_3 #31 (BSP 3, 18 обломков #32–#49), kanna2_3 #50 (BSP 22, 18 обломков #51–#68), ruta_r2_4 #148, ruta_r2_3 #157, Nyplank #668 (BSP 250). Обломки — dynamic с GamePhysics, TIMEDMESSAGE `0;0x110;<NULL>;0;<NULL>` (выбрасывается при разборе, [world.md](../../analysis/gameplay/world.md#путь-и-его-время)).

Эмиттеры (пуск по `0x110`, [Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs)): BombEm1–6 #314–#319 `bomb_los_bananos` (мёртвая ветка P3); 2ndFloorBomber #436 `bomb_normal`; Seige1Gren1/2/3/4/5 #555/#554/#556/#557/#558 и Seige2Gren #567/#566/#568/#569/#570 `projectile_burstarrow_granate` (дети Seige1/2); ExpEm1–3 #744/#743/#742 и RatExplo #750 `explosion_bomb_normal`.

NPC (44; team 0 наследовано из [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg); врагами игрока считаем по агрессивным настройкам — вывод):

| # | Класс | Имя | Спавн и роль |
|---|---|---|---|
| 345 | Archer L3 | TrapArca1 | WaitSpawn, засада |
| 346 | Archer L3 | TrapArca2 | WaitSpawn, засада |
| 350 | Paladin L1 | Pally1 | WaitSpawn, follow |
| 353 | Archer L3 | Accrer | WaitSpawn Hold |
| 355 | Engineer L1 | MoreBacks | WaitSpawn Patrol |
| 377 | Archer L3 | LuckArch1 | сразу, Hold снайпер |
| 378 | Archer L3 | LuckArch2 | сразу, Hold снайпер |
| 401 | Archer L3 | ArchWayStop1 | WaitSpawn Hold |
| 402 | Archer L3 | ArchWayStop2 | WaitSpawn Hold |
| 407 | Engineer L1 | SwingaEng | WaitSpawn |
| 412 | Paladin L3 | GettnSnipPal | WaitSpawn Hold |
| 419 | Engineer L3 | WheelGuard2 | WaitSpawn |
| 420 | Engineer L1 | WheelGuard1 | WaitSpawn |
| 423 | Knight L3 | PatroPally1 | WaitSpawn Patrol |
| 424 | Paladin L3 | DoorPally | WaitSpawn |
| 425 | Archer L3 | TownArch1 | WaitSpawn, огненные |
| 431 | Archer L3 | ArchaPal | WaitSpawn, арбалет |
| 435 | Archer L3 | ArchaKnit | WaitSpawn, арбалет |
| 438 | Commander | Commander | WaitSpawn, смерть→цепь |
| 439 | Engineer L1 | EngyBomba | WaitSpawn |
| 519 | Engineer L1 | EngiTrapper | WaitSpawn Hold |
| 521 | Engineer L3 | Engi2 | WaitSpawn, смерть→×путь |
| 542 | Engineer L3 | TrapActiv | WaitSpawn, смерть→×путь |
| 552 | Archer L2 | SeigeArch1 | сразу, смерть→стоп |
| 564 | Archer L2 | SeigeArch2 | сразу, смерть→стоп |
| 576 | Knight L3 | RushPal1 | WaitSpawn, смерть→волна |
| 577 | Paladin L2 | RushPal2 | WaitSpawn, смерть→волна |
| 578 | Engineer L3 | RushPal3 | WaitSpawn |
| 579 | Knight L3 | RushPal4 | WaitSpawn |
| 585 | Knight L3 | PalSupport1 | WaitSpawn |
| 587 | Knight L3 | DoorGuard1 | WaitSpawn Hold |
| 594 | Archer L3 | AutoBower | WaitSpawn |
| 596 | Engineer L1 | RushPal5 | WaitSpawn, смерть→волна |
| 597 | Paladin L3 | PalPatroller1 | WaitSpawn Patrol |
| 640 | Knight L3 | KeyPatrol | WaitSpawn Patrol |
| 643 | Engineer L1 | Ambuser1 | WaitSpawn Hold |
| 649 | Paladin L3 | Coinman1 | WaitSpawn |
| 660 | Paladin L3 | MoreAgain | WaitSpawn |
| 662 | Archer L3 | Picky1 | WaitSpawn Hold |
| 701 | Engineer L3 | EngJumper | WaitSpawn, бомбы |
| 707 | Engineer L1 | EngyPengman | WaitSpawn |
| 716 | Archer L2 | SeigeArch1_1 | WaitSpawn, безоружен |
| 717 | Archer L2 | SeigeArch2_1 | WaitSpawn, безоружен |
| 737 | Engineer L1 | Rockman | WaitSpawn, HP 50 |

Ключевые NPC-события: ON_DIE Commander→GoingDownEP; SeigeArch1→SE1_Stop+×SeigeArch1_1; SeigeArch2→SE2_Stop+×SeigeArch2_1; SeigeArch2_1→SE2_Destroy (адресат отсутствует, P5; у #716 события нет — асимметрия P13); RushPal1/2/5→Defenders;2; TrapActiv→×Safeswing; Engi2→×MachineCtrl; SwingaEng: спот/рана→SwingaEngEP;2, смерть→×EP; EngiTrapper: спот/рана→WaiterCtrl; ArchWayStop1/2: спавн→себе 22, рана→ArchWayStopEP;2; TrapArca/Pally1: рана→себе `0x111;·;0`.

Предметы (37): ключи #369 silver (−704,480,32)→TextNdoor; #471 wood (1224,1389,12)→KeyPatrolEP; #666 rusty (−240,288,−120)→×ChestSpeak. Сценарий: #695 pickup_mapscroll (−439,−275,248, NoFall)→chall_ep; #657 изумруд→спавн Picky1; монеты #647→Coinman1EP, #659→MoreAgainEP, #706→EngyPengmaEP. Прочие: монеты #472,473,637–639,642,645,646,648,653,654,658,697,698,700,703–705,721 (+#736 PICKUP_COIN); сапфиры #474,644,696; болты #445(60),#699(20); гранатомётные стрелы #656; зелья #374,408,426.

Диалоги (все `DIALOGUE DM10`, кроме TellyArrive `Teleporter`): narr1:2 (#726), narr2:2 (#729), narr3:6 (#732), GateOp2:6 (#734), cha_FA:7 (#731) и cha_FA:1 (#693), TellyArrive:1 (#440), Commander:136 (#437).

## Цепочки

- C1 Осада/Defenders. #561/#573 (AutoStart, безымянные) пускают Seige1/2. #581 (DELAY 15) снимает паузы `0x1;;1` пути #580, смерти RushPal — паузы `0x1;;2`; так выходят волны RushPal1/5→2→3→4. #562/#574 качают паузы `0x1;;1` огневых путей #559/#571 (граната каждые 0.2 с, пока игрок в зоне). Смерть SeigeArch1/2 → SE1_Stop/SE2_Stop (стоп осад, отклейка, удаление прицелов). #582 (Once) → ×Defenders + AutoBowerEP. #583/#584 (Once) → SE1_Spawn/SE2_Spawn: ×SeigeArch, ×Seige, спавн безоружных _1 и Bal1/Bal2 (отсутствуют, P5).
- C2 Ловушка галереи. #321 (Use) → TrapFleer → d_main;1 на t=5. #323 → TrapCtrl: fallgaller;2, fallsound, TrapArca1/2EP (спавн+follow+релиз), спавн JumpaMan (отсутствует, P5), взвод Kan1Trg/Kan2Trg. #320/#444 (Once+WaitSpawn+DELAY−1) → kanna-пути + разрушение _3 + звук. #330/#339 → BackWayDestr → ×Kan1Trg/Kan2Trg/TrapStata.
- C3 d_1/d_2. #338/#342 открывают/закрывают d_1 с двух сторон; #74 открывает d_2, #354 закрывает + MoreBacksEP (патруль) + ×DefDestroyTrg + ×SafeBlocker + GallerFake (fallgaller;2, ×GateOp1).
- C4 Серебряный ключ. Подбор #369 → TextNdoor → ×NeedKe1 + взвод TrapExitTRG. Use у d_3 (#403) → взвод DoorTrgNinja + спавн GettnSnipPal + SwingaEngEP (спавн инженера, тот на спот/рану перезапускает EP; смерть гасит EP). #718 → d_3;2. #360 (взведён; в оригинале касание) → d_4;2 + ArchWayStopEP (спавн пары, 22/64/96-команды).
- C5 Колесо/шипы. #413 → WheelGuards + d_5;1. #416 (Use, Once) → StoraSnurrhjule (PushVeven, BigBloxer;2, fallgaller2;1, GateAddFys1;1) + ×GateOperate2. #361–#368 (Once) → SpikeCtrl1/2/3 + up_g1 (тот через 2 с → up_g2;1); #362/#365/#366/#367 жмут одиночные T; #370 → SpikeCtrlALL (каскад всех T). SpikeCtrl1→2→3 связаны через t=20.
- C6 checkdestro. #421 (DELAY 1) → d_6;1 + патрули (PatroPally1EP, PalPatroller1EP) + LuckArch `0x111;·;64`. Удаляется роликом #782.
- C7 Командир. #427/#428 (дубли, без Once) → CommanderEP (спавн, follow-3, релиз, реплика 136) + ArchaEP1 + SnippaTimer (снятие осадных пар через ~50/70 с). Смерть #438 → GoingDownEP: ArchaEP3, спавн EngyBomba, ×2ndFloorBomber, ×LaddaBombTrg (#429+#714), Fallstege;2, спавн Mord_Telly (отсутствует, P5), реплика TellyArrive:1. #429 качает бомбы (3 с); #714 (касание EngyBomba, Once) → EngiTurner (follow-1).
- C8 Деревянный ключ/ворота. Подбор #471 → KeyPatrolEP (патруль KeyPatrol+Ambuser1, ×NeedKe2). Use #449 → взвод #709 → FatGate1/2;1. Use #505 → WinSpak (FatGate ;2 на t=1, стоп на t=4) + ×OutsideOpen/OutsideOpen2.
- C9 Ракета. Use #746 → Rockspa (взвод #745+#748, звук). #745 → RocketCtrl (спавн Rocket+RockmanEp, полёт, взрывы ExpEm, неуязвимость Rockman). #748 → ×RocketTrg (обезвреживание).
- C10 Печь. #477/#478 → FurnDoor1/2 (портал FurnPortal 1/0, звуки) + MachineCtrl (спавн EngiTrapper+Engi2). EngiTrapper на спот/рану → WaiterCtrl (присесть 22); смерть Engi2 → ×MachineCtrl.
- C11 Маятник. #545 → TrapActivEP (спавн+follow+прыжок) + ×SwingaFuse (отсутствует, P5). #544: пока TrapActiv внутри → Swinga;2 каждые 5 с. Swinga шлёт Deleta;1; Deleta после двух пауз `0x1;;1` удаляет Safeswing (нужны два пуска Swinga — вывод, P12).
- C12 Крысы (замок порядка). Паузы RatWait ждут 3→2→1: порядок рычагов #762→#760→#761. Затем затемнение и RatCam-ролик (камера, спавн rat/ratbomb/ratbox, взрыв RatExplo, тряска, выход из ролика). Рычаги Once: неверный порядок = вечный stall (P9, вывод).
- C13 Сундук испытания. Use #691 (ржавый ключ) → chall_chest;1. Подбор свитка #695 → chall_ep: звук ev_event08a, реплика cha_FA:1, `0x129;$game;0` (награда d_c3_1 — сходится с specialaward_0). Подбор ключа удаляет #731.
- C14 Чекпоинт. Автостарт #779: прячет частицы, шлёт CP1count;2, самоудаляется. #783 → CP1count;1 → CP1ActCam: ролик (0x1008), ×checkdestro, `0x110;CP_trg1;1`, выход (0x1009). Второго ;2 не будет — одноразово (вывод из пауз). #788: золото≥10 — активация, иначе c_nogolds.
- C15 Мёртвая ветка. #313 BombaContoll (AutoStart) встаёт на паузу `0x1;;2` на t=1; #312 шлёт ;1 — игнорируется; #351 позже удаляет путь. BombEm1–6 не стреляют (P3, проверено по механике пауз).
- C16 Флавор. #689/#690 rattledoor (5 с); #348 VattenGaller (Use); #592 `0x111;$activator;0` касающимся (P11); #702 EngJumper; #593 PalSupport1EP; #588 DoorGuard1.

## Проблемы, особенности, ремейк

Данные: P1 #171 без TARGET. P2 #251 ruta_r2_1 без пары. P5 адресаты без объектов: JumpaMan (спавн, #324), Mord_Telly (спавн, #440), SwingaFuse (×, #545), Bal1/Bal2 (спавн, #665/#719), SE2_Destroy (импульс, #717); risesound (#633) никто не запускает. P6 #427=#428. P7 звук «W» (#325). P8 #320 IMPULSE без TARGETS; #444 шлёт kanna2 дважды. P13 #716 без ON_DIE против #717. P14 победы (`0x128`) на карте нет — условие завершения миссии не установлено; поражение и чекпоинт — по общим правилам. Проверено по коду/докам: P3 (паузы `0x1`, [world.md](../../analysis/gameplay/world.md#путь-и-его-время)); P10 (USE-ветка без флага USE — касание, [objects.md](../../analysis/gameplay/objects.md#trigger_ext-1-810-на-уровнях)); порталные `0x110` (#475/#794/#682 — рабочие, [visibility.md](../../analysis/engine/visibility.md#пользовательские-порталы)); чекпоинт/SERVERFLAGS ([game.md](../../analysis/gameplay/game.md#чекпоинты)). Вывод: P9 крысиный soft-lock; P12 двойной импульс для Deleta; C14 одноразовость; команда `0x111;·;64` LuckArch (смена поведения с пустым параметром); эффект `0x110` на чекпоинт (#782→#788) и `Defenders;2` без пути — не установлены.

Ремейк (существенное для карты): по решению пользователя 2026-10-09 в 5.9.6 #360/#709/#731 сохраняют касание. `USE_RPGOBJECT` сам не включает USE; расход деревянного ключа у #449 не блокирует #709, напоминание #731 работает без предмета, #360 не расходует ржавый ключ ([разбор](../plans/stage-5-9-remainders.md)). Остальное покрыто: TriggerExt Once/Random/Delay/IntersectObjects/UseHint и TriggerDestroy (импульс на TARGET и своё имя) соответствуют оригиналу ([Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs) для путей). Статический разбор parity не доказывает.

## Предложенные проверки (не выполнялись)

1. Исходно: игрок у #321. Действие: Use. Ожидается: TrapFleer, d_main открывается через ~5 с.
2. Исходно: серебряный ключ подобран. Действие: Use у #403, затем вход в #718. Ожидается: взвод DoorTrgNinja, спавн GettnSnipPal+SwingaEng; d_3 играет посл. 1.
3. Исходно: без ржавого ключа, #360 взведён. Действие: касание #731/#360. Ожидается в оригинале и ремейке: реплика cha_FA:7 / d_4;2+ArchWayStopEP без ключа (решение 5.9.6).
4. Исходно: рычаги целы. Действие: порядок #762→#760→#761. Ожидается: ролик RatCam и взрыв. Контроль: порядок #760 первым → stall навсегда.
5. Исходно: вход в #312. Действие: стоять в зоне. Ожидается: ничего (банановые бомбы не падают, P3).
6. Исходно: шипы не тронуты. Действие: вход в #361. Ожидается: SpikeCtrl1-каскад, up_g2 открывается через ~2 с.
7. Исходно: Commander жив. Действие: убить #438. Ожидается: GoingDownEP (спавн EngyBomba, Fallstege;2, реплика TellyArrive:1, удаление LaddaBombTrg/2ndFloorBomber).
8. Исходно: <10 золота. Действие: вход в #788; затем смерть с ≥10. Ожидается: звук c_nogolds; возрождение на CP_trg1 −10 золота (на высокой сложности объектов рига нет).

## Источники

Выгрузка: [the_great_wall.json](../../analysis/work/muse-levels/worlds/the_great_wall.json), [the_great_wall-scenario.txt](../../analysis/work/muse-levels/worlds/the_great_wall-scenario.txt); реестр: [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) (d_m10), [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg) (team 0, типажи). Механика: [objects.md](../../analysis/gameplay/objects.md) (триггеры GC:1006C8D0/1006B7A0, реле, прекэш), [world.md](../../analysis/gameplay/world.md) (пути GC:1001CA10/10019150, порталы, mergedsolid GC:100222C0), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md#импульсы) (0x111), [ai.md](../../analysis/gameplay/ai.md#события) (ON_*), [character.md](../../analysis/gameplay/character.md) (0x100B/0x100D/0x1011/0x1018, ролики 0x1008/0x1009), [game.md](../../analysis/gameplay/game.md) (кампания, чекпоинты, победа GC:1003FEF5), [rpg.md](../../analysis/gameplay/rpg.md) (урон/предметы), [effects.md](../../analysis/gameplay/effects.md) (взрывы), [level-objects.md](../../analysis/formats/level-objects.md) (SERVERFLAGS, слияние), [paths.md](../../analysis/formats/paths.md) (RESOURCEDATA), [physics.md](../../analysis/engine/physics.md) (пересечения), [server.md](../../analysis/engine/server.md) (тик/загрузка GW:100BC3F5), [visibility.md](../../analysis/engine/visibility.md) (порталы GC:10028EC0), [music.md](../../analysis/engine/music.md) (light_02). Ремейк: [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs).
