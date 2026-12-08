# Ark_Amar

Границы: выводы об отсутствии классов, адресатов или режимных ключей относятся к рассмотренным объектам; исключённые префабы могут создавать дополнительные объекты. Разбор статический, предлагаемые игровые проверки здесь не выполнялись.

Источник: `Sbz1/Worlds/Ark_Amar.XW` (`NAME` «Harbour of Amar Haddad», `AUTHOR` Gish, `RESOURCES` Ark_Amar.xrs). Выгрузка: [Ark_Amar.json](../../analysis/work/muse-levels/worlds/Ark_Amar.json) (индексы ниже — `ObjectIndex`, ноль-базовый индекс в `OBJECTATTRIBS`, не runtime-ID).

## Роль карты, старт, выходы, цели

- Роль — **миссия светлой кампании** (подтверждено): [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg), запись `l_m7` (`location ArkAmar`, `type mission`, `*map Ark_Amar`, награда `challenge:l_m8,gold:350`, `specialaward_0 challenge:l_c2`, музыка `dark_03_a/b`).
- `SERVERFLAGS`: ни у одного из 956 retained-объектов ключа нет (проверено сканом выгрузки) — все объекты создаются при любой сложности; чекпоинтов и режимных вариантов на карте нет. `PLAYERS 8-16` в `WORLDSPAWN` движком проглатывается (см. [world.md](../../analysis/gameplay/world.md), [multiplayer.md](../../analysis/gameplay/multiplayer.md)).
- Старт: один `info_player_start` (972) в `(-548,-7168,28)`, `ANGLES 0,0,180` — южный лагерь у Lorus и клетки гоблина.
- Выходов-телепортов нет: классов `trigger_changeworld`/`teleportcontroller`/`trigger_teleport`/`fleezone`/чекпоинтов в выгрузке нет. Победа — сообщение `15;0x128;$game;1;` из пути `Lorus_ep2` (1190) после финального диалога (код — конец испытания, результат 1; см. [game.md](../../analysis/gameplay/game.md)). Бонус — `0x129;$game;0` из `challe_ep` (1304) при подборе карты (бит 0 → `SPECIALAWARD_0` = `l_c2`, Naglagard). Провал — гибель (`NORESPAWN` по умолчанию; данные/теория, на карте своих правил смерти нет).
- Цели (вывод из данных): пройти гавань, подобрать журнал (`pickup_logbook`, 1236) — он вооружает бомбардировку и финал, подобрать карту (`pickup_mapscroll`, 1303) — бонус, открыть дверь ключом (`pickup_key_rusty`, 1233), вернуться к Lorus и дослушать брифинг до победы. Тексты реплик — в диалогах `Dlg_Lorus`/`LM07`, которых в выгрузке нет.

## Перепись

Всего 1430, исключено 474 (`light` 468, `prefab` 6), retained 956. Явных `trigger*` — 73 (`TriggerIndices` выгрузки, изучены все).

| Класс | N | Роль на карте |
|---|---|---|
| `dynamic` | 473 | Обломки (дети `mergedsolid`) |
| `engine_path` | 186 | Двери, таймлайны, взрывы, камеры |
| `trigger_ext` | 67 | Сценарии касания/use |
| `static` | 57 | Декорации |
| `item` | 37 | Подборы, вкл. ключ/журнал/карту |
| `character` | 37 | Враги, патрули, Lorus, гоблин |
| `model` / `ext_model` | 29 | Модели/маркеры |
| `mergedsolid` | 22 | Целые разрушаемые группы |
| `sound` | 20 | Точечные звуки |
| `emitter` | 18 | Взрывные FX |
| `trigger_waterjump` | 5 | Выброс из воды |
| `worldspawn`/`worldsky`/`info_player_start`/`rpg`/`trigger_aidie` | по 1 | Мир, небо, старт, `cha_nagla`, гибель ИИ |

Исключения из разбора (по заданию): свет, флора, префабы и вложенные триггеры из них. Ссылки сценариев на `1stcannon`/`2ndcannon` (пушки катсцены `bmbcs`) указывают, вероятно, на префабные объекты — внешние к этому разбору, не объявляются сломанными. Уникальных `TARGETNAME` — 232 (связывание без учёта регистра).

Коды сообщений — по [objects.md](../../analysis/gameplay/objects.md): `0x110` импульс, `0x111` команда ИИ, `0x100B` появление, `0x100C` реплика, `0x100D` неуязвимость, `0x100E` игрок под ИИ, `0x1011` тряска камеры, `0x1008/0x1009` режим ролика вкл/выкл, `0x30` удалить, `0x31` звук, `0x33` фоновый звук, `0x1` пауза пути, `0x5001` телепорт. Импульсы ИИ — по [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md): 0 отпустить, 1/8 следование, 5/6 анимация, 7 урон себе, 15 призрак, 30 смотреть на объект. Пути: `0x110` p=1/2 — играть последовательность 0/1 (см. [world.md](../../analysis/gameplay/world.md)). `$player`/`$activator`/`$game` — спеццели, не отсутствующие объекты.

## Каталог trigger\* (все 73)

Умолчания: `INTERSECTIONFLAGS` без ключа — `Character` (из класса, см. ремейк `TriggerExtObject()` в [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs)); без `TRIGGERFLAGS` — активен сразу, повторяемый, `DELAY` 0; ключей `ACTIVE`/`WaitSpawn`(как `ACTIVE`) и `INTERSECTOBJECTS` нет ни у кого — не выдумываются. `MESSAGE` и `MESSAGE_INSTANT*` уходят как мгновенные при срабатывании.

### Дверные парные реле (безымянные, повторяемые)

- **199** — BSP 5, `(14,-824,310)` → `0x110;door_h1;1;` ⇒ `door_h1` (198), seq 0.
- **200** — BSP 6, `(-30,-824,310)` → `0x110;door_h1;2;` ⇒ `door_h1` (198), seq 1.
- **212** — BSP 8, `(584,-1670,434)` → `0x110;door_h3;2;` ⇒ `door_h3` (205), seq 1.
- **213** — BSP 9, `(584,-1642,434)` → `0x110;door_h3;1;` ⇒ `door_h3` (205), seq 0.
- **215** — BSP 11, `(282,-1428,446)` → `0x110;door_h4;2;` ⇒ `door_h4` (214), seq 1.
- **216** — BSP 12, `(244,-1428,446)` → `0x110;door_h4;1;` ⇒ `door_h4` (214), seq 0.
- **979** — BSP 503, `(-764,-6584,310)` → `0x110;lh_door1;2;` ⇒ `lh_door1` (367), seq 1.
- **980** — BSP 504, `(-804,-6584,310)` → `0x110;lh_door1;1;` ⇒ `lh_door1` (367), seq 0.
- **981** — BSP 505, `(-852,-6412,310)` → `0x110;lh_door2;2;` ⇒ `lh_door2` (368), seq 1.
- **982** — BSP 506, `(-852,-6372,310)` → `0x110;lh_door2;1;` ⇒ `lh_door2` (368), seq 0.
- **983** — BSP 507, `(-832,-6666,178)`, `Player` → `0x110;lh_doors;1;` ⇒ `lh_doors` (598), seq 0.
- **984** — BSP 508, `(-832,-6628,180)`, `Player` → `0x110;lh_doors;2;` ⇒ `lh_doors` (598), seq 1.
- Все 12: срабатывание касанием (у 199/200/212/213/215/216/979–982 маска `Character` наследуемая, у 983/984 явный `Player`), без `Once` — повторяемые. Пары стоят с двух сторон каждой двери (ORIGIN различаются на ~30–40). Какая последовательность открывает/закрывает — по данным путей `.xrs`, здесь не установлено.

### Ключ, замок, огр у двери h2

- **528** `key_d_tr` — BSP 163, `(1160,-1744,434)`; `Use`, `Impulse+Once`; `USE_RPGOBJECT pickup_key_rusty`; `MESSAGE 0x110;door_h2;1;` ⇒ открыть `door_h2` (1346); `MESSAGE_INSTANT0 0x110;ogrwt_ep;1;` ⇒ разбудить огра (308); `MESSAGE_INSTANT2 0x30;lckdr_tr;1;` ⇒ удалить дребезг замка (1198). Одноразовый. Флаг `Impulse` без `TARGETS`/`IMPULSE` — без эффекта (данные).
- **1198** `lckdr_tr` — BSP 567, `(1160,-1744,422)`; `Player`, `DELAY 2`, без флагов; `MESSAGE_INSTANT0 0x31;;0;rattledoor` — звук в своей точке, повторяемый с перезарядкой 2 с. Удаляется триггером 528.
- **1234** — BSP 581, `(1192,-1744,430)`; `Player`, `Once`; `MESSAGE_INSTANT0 0x110;ogrwt_ep2;1;` ⇒ спецприём огра (306). Одноразовый.

### Ловушки разрушения

- **299** — BSP 19, `(932,-1936,388)`; `Player`, `Once`; `MESSAGE 0x110;trpfal_ep;1;` ⇒ обрушение пола (508).
- **317** — BSP 28, `(204,-972,428)`; `Player`, `Once`; `MESSAGE 0x110;kber1_ep;1;` ⇒ засада (520) + `MESSAGE_INSTANT0 0x110;A_Fall_ep;1;` ⇒ обвал (1191).
- **322** — BSP 32, `(564,-1740,468)` (верхний объём); `Player`, `Once`; `MESSAGE 0x100b;C_Falljumo;1;` ⇒ вооружить 323.
- **323** `C_Falljumo` — BSP 33, `(564,-1740,385)` (нижний объём); `Player`, `Impulse+Once+WaitSpawn`; `MESSAGE 0x110;C_Fall;1;` ⇒ сломать `C_Fall` (473, 30 детей-обломков) + `MESSAGE_INSTANT0 0x110;balkphys;1;` ⇒ толкающая балка (1397). Двухступенчатая: спит до импульса 322. Флаг `Impulse` без `TARGETS` — без эффекта (данные).

### Пробуждение засад и патрулей (все `Player`, `Once`, одноразовые)

- **301** — BSP 21, `(1376,-1288,192)`; `MESSAGE 0x110;brlgob1_ep;1;` ⇒ (510).
- **302** — BSP 22, `(1368,-1220,240)`; `MESSAGE 0x100b;asspat2_ch;1;` ⇒ спавн патруля (517).
- **303** — BSP 23, `(1376,-1368,322)`; `MESSAGE 0x110;ogrwt_ep;1;` ⇒ (308).
- **304** — BSP 24, `(1268,-1824,200)`; `DELAY -1`, без `Once`; `MESSAGE 0x110;fp_ep;1;` ⇒ (311). Одноразовость через счётчик −1 (не удаляется; см. `TriggerExt.cs`).
- **305** — BSP 25, `(896,-2416,192)`; `MESSAGE 0x110;srpgob1_ep;1;` ⇒ (472) + `MESSAGE_INSTANT0 0x100b;asspat3_ch;1;` ⇒ (526).
- **309** — BSP 26, `(1228,-988,200)`; `MESSAGE 0x100b;asspat1_ch;1;` ⇒ (515).
- **316** — BSP 27, `(1424,-480,152)`; `MESSAGE 0x110;fp_ep2;1;` ⇒ (310).
- **318** — BSP 29, `(-32,-772,424)`; `MESSAGE 0x111;bers1_ch;0;` ⇒ снять паузу ИИ (319).
- **320** — BSP 30, `(168,-852,296)`; `MESSAGE 0x100b;bers1_ch;1;` ⇒ спавн (319). Пара: 320 спавнит, 318 отпускает.
- **321** — BSP 31, `(344,-1432,436)`; `MESSAGE 0x110;kwol_ep;1;` ⇒ (523).
- **880** — BSP 498, `(-368,-5768,160)`; `INSTANT0 0x100b;pslg3_ch;1;` (889) + `INSTANT1 0x110;pslg1_ep1;1;` (883) + `INSTANT2 0x110;pslg2_ep1;1;` (886) + `INSTANT3 0x110;runbmb_ep;1;` (891).
- **881** — BSP 499, `(-88,-5752,160)`; `INSTANT0 0x100b;ppatas1_ch;1;` ⇒ (893).
- **890** — BSP 500, `(1284,-5428,176)`; `INSTANT0 0x100b;pspgo;1;` (897) + `INSTANT1 0x100b;ppatas2_ch;1;` (895) + `INSTANT2 0x100b;patbom1_ch;1;` (430) + `INSTANT3 0x100b;desnip_ch;1;` (435).
- **1201** — BSP 568, `(-4,-824,388)`; `INSTANT0 0x100b;Amb_gob;1;` ⇒ (1200).
- **1219** — BSP 569, `(-836,-6508,300)`; `INSTANT0 0x110;stslg_ep;1;` ⇒ адресат **не обнаружен** (разорванная цепь, см. проблемы).
- **1220** — BSP 570, `(-992,-6534,404)`; `INSTANT0 0x110;gobe;1;` ⇒ (1352).
- **1232** — BSP 580, `(-167,-6952,184)`; `INSTANT0 0x110;frsorc_ep;1;` ⇒ (1230).
- **1344** — BSP 609, `(-1123.5,-6520,608)`; `INSTANT0 0x110;fass_ep;1;` ⇒ (1215).
- **1377** — BSP 611, `(756,-1824,280)`; `INSTANT0 0x100b;new_entry3;0;` (1380) + `INSTANT1 0x110;new_entryep2;1;` (1379) + `INSTANT2 0x110;new_entryep1;1;` (1376).

### Бомбардировка `bck_trg` (все `Player`, `TARGETNAME bck_trg`, спят до `lalaal`)

Повторяемые (`WaitSpawn` без `Once`, перезарядка = `DELAY`): 1009, 1101, 1102, 1106, 1107, 1108, 1109, 1110, 1147, 1171, 1178. Одноразовые (`Once+WaitSpawn`): 1103, 1104, 1105, 1152, 1164, 1196. 1159 — одноразовый через `DELAY -1`.

- **1009** — BSP 509, `(1520,-2552,176)`; `DELAY 0.6`; `DELAYED0 0x110;landexpl_ep;1;` (432) + `INSTANT0 0x110;battlesound;1;` (1214).
- **1101** — BSP 536, `(1904,-3584,168)`; `DELAY 0.3`; `DELAYED0 0x110;pirxplo01_ep;1;` (1011).
- **1102** — BSP 537, `(1352,-4480,176)`; `DELAY 0.5`; `DELAYED0 0x110;pirxplo02_ep;1;` (1016) + `INSTANT0 0x110;cpc_b1_ep;1;` (1426) + `INSTANT1 0x110;cpc_b2_ep;1;` (1427).
- **1103** — BSP 538, `(1352,-4608,176)`; `INSTANT0 0x110;pirxplo03_ep;1;` (1018).
- **1104** — BSP 539, `(1268,-5124,120)`; `INSTANT0 0x110;pirxplo04_ep;1;` (1023).
- **1105** — BSP 540, `(968,-5752,168)`; `INSTANT0 0x110;pirxplo05_ep;1;` (1025).
- **1106** — BSP 541, `(736,-5744,184)`; `DELAY 0.5`; `DELAYED0 0x110;pirxplo06_ep;1;` (1027).
- **1107** — BSP 542, `(320,-5752,168)`; `DELAY 0.3`; `DELAYED0 0x110;pirxplo07_ep;1;` (1031).
- **1108** — BSP 543, `(-104,-5792,168)`; `DELAY 0.5`; `DELAYED0 0x110;pirxplo08_ep;1;` (1035).
- **1109** — BSP 544, `(-384,-5952,104)`; `DELAY 0.5`; `DELAYED0 0x110;str_expl_ep;1;` (429) + `DELAYED1 0x30;battlesound;1;` (удалить 1214).
- **1110** — BSP 545, `(-344,-5860,104)`; `DELAY 0.2`; `DELAYED0 0x110;fyrxplo_ep;1;` (1065).
- **1147** — BSP 557, `(1984,-2768,208)`; `DELAY 0.3`; `DELAYED0 0x110;wallxpl_ep;1;` (1146).
- **1152** — BSP 558, `(1352,-4096,176)`; `INSTANT0 0x110;wtrxplo02_ep;1;` (1071).
- **1159** — BSP 559, `(2032,-2840,112)`; `INSTANT0 0x110;wtrxplo03_ep;1;` (1154).
- **1164** — BSP 560, `(564,-5748,168)`; `INSTANT0 0x110;wtrxplo01_ep;1;` (1069).
- **1171** — BSP 561, `(1016,-5752,176)`; `DELAY 1.5`; `DELAYED0 0x110;wtrxplo04_ep;1;` (1166).
- **1178** — BSP 562, `(1356,-4788,176)`; `DELAY 0.4`; `DELAYED0 0x110;wtrxplo05_ep;1;` (1177).
- **1196** — BSP 566, `(1016,-5676,140)`; `INSTANT0 0x110;bombend_step;1;` ⇒ (1197) → `bombend_ep1/ep2` (1194/1195) будят `bombend_ch1/ch2` (1192/1193).

### Брифинги, истории, катсцены

- **1185** — BSP 564, `(-548,-7168,52)`; `Player`, `Once`; `INSTANT0 0x110;Lorus_ep1;1;` (1184) + `INSTANT1 0x110;wolfcapep;1;` (1327). Вход в стартовую зону.
- **1189** `lorend_tr` — BSP 565, `(-582,-7171,76)`; `Player`, `Once+WaitSpawn` (будится `lalaal`); `INSTANT0 0x110;Lorus_epend;1;` ⇒ (1350) — финал.
- **1237** `loppop` — BSP 582, `(600,-1992,264)`; `Player`, `Once+WaitSpawn` (будится `lalaal`); `INSTANT0 0x110;bmbcs_ep;1;` ⇒ (1182) — катсцена с пушками.
- **1328** — BSP 603, `(-396,-7172,72)`; `Player`, `Once`; `INSTANT0 0x110;wolfcapep2;1;` ⇒ (1329) — подход к клетке.
- **1390** `story1tr` — BSP 619, `(-332,-7200,53)`; `Use`, `Once+WaitSpawn` (будится путём 1329); `INSTANT0 0x110;story1ep;1;` (1389) + `INSTANT1 0x30;wolfcapep2;0;` (удалить 1329).
- **1394** `story2tr` — BSP 620, `(-334,-7200,55)`; `Use`, `Once+WaitSpawn` (будится `story1ep`); `INSTANT0 0x110;story2ep;1;` (1391).
- **1395** `story3tr` — BSP 621, `(-332,-7200,57)`; `Use`, `Once+WaitSpawn` (будится `story2ep`); `INSTANT0 0x110;story3ep;1;` (1392).
- **1396** `story4tr` — BSP 622, `(-332,-7200,59)`; `Use`, `Once+WaitSpawn` (будится `story3ep`); `INSTANT0 0x110;story4ep;1;` (1393).
- **1418** `noswegob` — BSP 634, `(-104,-7172,148)`; `Player`, `WaitSpawn` (будится `lalaal`, P0=0 — спавн); `INSTANT0-3 0x30;story1tr..story4tr;0;` — удалить все четыре story-триггера. Без `Once`, повтор безвреден.
- **1403** — BSP 628, `(1400,-2306,404)`; `Use`, `Once`, безымянный; `INSTANT0 0x110;fishcut_st;1;` ⇒ (1404) — ролик рыбака.

### Вода и акулы

- **1383** `TRIGGER_WATERJUMP` — BSP 613, `(-148,-6140,-8)`; сообщений нет; выброс из воды (скорость 10 вперёд/20 вверх в курсе персонажа, теория `objects.md`).
- **1385** — BSP 615, `(874,-5400,4)`; то же.
- **1386** — BSP 616, `(1784,-3204,-12)`; то же.
- **1387** — BSP 617, `(232,-1972,-12)`; то же.
- **1388** — BSP 618, `(1084,-264,-12)`; то же.
- **1384** — BSP 614, `(256,-3840,-324)` (глубокая вода); `Player`, `TRIGGERFLAGS 0` (явный ноль — активен, повторяемый), `DELAY 20`; `INSTANT0 0x110;JSH_master;1;` (1365, атака акулы) + `INSTANT1 0x31;;0;imp_water01` (звук в своей точке). Перезарядка 20 с.
- **1400** `TRIGGER_AIDIE` — BSP 626, `(512,-3840,-326)`; `VELOCITY 0,0,-2`; не-игроков в объёме дольше `ACTIVATIONDELAY` (ключ отсутствует — умолчание класса) душит уроном 10000/тик.

## Связанные пути, NPC, предметы

- Двери — сами `engine_path` с путями `RESOURCEDATA` 0–4/205/570 и `FLAGS GamePhysics+AutoReset+AutoReverse+BlockNav` (кроме `door_h2`: `GamePhysics+Pushing` без авто-закрытия — одноразовое открытие ключом). Таймлайны — только звуки `door_wd02*` (`0x31` себе).
- Взрывной шаблон `_ep`: `0: импульс _bl` (болванка-снаряд `GamePhysics+InvisWhenStopped`) → `1.2–1.3: импульс _dn` (разрушить `mergedsolid`, чьи dynamic-дети по `PARENT` разлетаются) + импульс `_fx` (эмиттер) + `0x30 _bl` + импульс `_smk` (дымовой путь с `0x1011` тряской). Проверено на `pirxplo01_ep` (1011), `pirxplo04_ep` (1023, три `_dn`), `wtrxplo01_ep` (1069), `str_expl_ep` (429), `wallxpl_ep` (1146), `landexpl_ep` (432), `fyrxplo_ep` (1065). Суффиксы `_dn` имеют 3–87 детей по `PARENT` (данные).
- `trpfal_ep` (508): импульс `trpfal_dn` + `0x30 trpfal_ph` (удалить физическую платформу 300) + импульс обоим `sggssg` (1398/1399, `GamePhysics+Pushing`). `A_Fall_ep` (1191): `1.2;0x110;A_Fall;1;` двум динамикам (512/513).
- Пробуждение NPC — везде пара «`0x100b` спавн + `0x111` анимация/следование + `0x111;0` отпустить»: `ogrwt_ep` (308), `ogrwt_ep2` (306, `elm_5:11` + `0x100d;0`), `fp_ep`/`fp_ep2`/`fp_bom_ep`/`fp_ber_ep` (311/310/312/314), `srpgob1_ep` (472), `brlgob1_ep` (510, + импульс падающему `brlgob1_dn`), `kber1_ep` (520), `kwol_ep`→`kwol1/2_ep` (523/524/521), `pslg1/2_ep1` + `pslg1/2_ep2` (883/882, 886/887), `runbmb_ep` (891), `fass_ep` (1215), `gobe` (1352), `frsorc_ep` (1230), `new_entryep1/ep2` (1376/1379), `cpc_b1/b2_ep` (1426/1427). Патрульные пути без таймлайнов: `asspat1/2/3_ep` (514/518/527), `patbom1_ep` (431), `ppatas1/2_ep` (894/896), `pslg3_ep` (888) — цели ключей `AI_PATH`.
- Входящие `AI_IMPULSE`: `Amb_gob` (1200) `AI_IMPULSE0 2` (пауза); `AI_ONSTART_PAUSE` у 319/313/315/884/885/1180/1181/1183/1216/1326; `AI_ONENEMYSPOTTED_RELEASE` (само-импульс 0) у 519/522/525/526/892/1192/1193/1200/1216/1218/1231/1375; `AI_EVENT_ON_INJURED` само-релизы у 319/1216 (`0x111;self;0`), взаимные у пары 313/315, у 884/885 → `_ep2`; `ON_DIE` 307 → `booker_tr` (не найден); `ON_DIE0` 1424/1425 → `cpc_b_odm` (1428).
- `cpc_b_odm`: начинается двумя `0;0x1;;1;` (пауза до импульса 1) — первая смерть запускает, вторая снимает с паузы, дальше `0x30` удаляет 10 взрывных `_ep` (разминирование). Замысел «И» на двух смертях — вывод из данных, сохранить.
- Подборы-ключи сюжета: `pickup_logbook` (1236) `MSG_ONPICKUP 0x110;lalaal;1;`; `pickup_mapscroll` (1303) `MSG_ONPICKUP 0x110;challe_ep;1;`. `lalaal` (1235): `0x100b` всем 17 `bck_trg` + `lorend_tr` + `loppop`, звук `ev_obj02`, `0x100b;noswegob;0`. `challe_ep` (1304): звук, `0x100c;cha_nagla;1` (реплика RPG-объекта 1305, `DIALOGUE LM07`), `0x129;$game;0` (бонус `l_c2`).
- `Lorus_ep1` (1184): `0x111;Lorus;5;talking:1`, `0x111;Lorus;30;$activator` (смотреть), `0x110;ctcam_1;1` (камера 1217: `0x1008`/`0x1009` на 33 с), реплики 107–124. `Lorus_epend` (1350) → `endcam` (1351, `0x1008;$activator;0`) + `Lorus_ep2` (1190, реплики 126–132, `0x128;$game;1`). Lorus (1183, `AI_SPECIAL_LORUS`→`Ai_Special_Lorus`, team 0, `Hold`/`MAXDISTANCE 0`) — статист.
- Гоблин: `wolfcapep` (1327) спавнит `capturedw` (1326, `TEAM 0`) + `elm_5:10`; `wolfcapep2` (1329): `Goblin_in_cage:0`, реплика 120, `6;0x100b;story1tr;0`, `:1`. `storyN_ep` — реплики 121–141 + `:2..:9`, каждый конец будит следующий `storyN+1tr`.
- `bmbcs_ep` (1182) будит `bmbcs1/2_ch` + пути `bmbcs_bt`/`bmbcs_cm`; `bmbcs_cm` (1238): `0x1008`, `0x30 1stcannon` (внешний), `0x100b 2ndcannon` (внешний), `csq_stub`/`csq_cb` (ядра `Weapons\Cannonball`, `DAMAGE 40`) → `csq_cb2` → `csq_cb3` (эмиттер `instant_explosion` + `0x1011` тряска).
- JSH (акула): `JSH_master` (1365): `0x100e $player 1`, `JSH_player` (1364: `0x5001;$player;0;JSH_player` — телепорт к пути + анимация победы), `JSH_cam` (1367, `0x1008`), `JSH_fx_b1`/`JSH_haj` (акула 1366 + звуки), `0x1011` тряска, `0x100e 0`, `SharkReset` (1429, всем JSH `-1`), `0x111;$player;7;5000` — смертельный урон (вывод: гибель). `Shark01-04` (1360–1363) — пути без таймлайнов (визуал).
- `fishcut_st` (1404): `0x12a` затемнение ±, `0x111;fishcut_ch;15` (призрак), спавн `fishcut_ch/kg/p1/sh/p2`, `fishcut_ep` (1412: `0x111;8` нести + `:20`), `fishcut_ca` (1415, `0x1008`) → `JUMP 5,fishcut_ca2` → `fishcut_ca2` (1410): `0x1009`, затемнение, `0x30` всей группе. `fishcut_sh` — `MODEL World\Stuff\Shark`.
- Звуки: `battlesound` (1214, `0x33;;0;amb_battle02f`) стартует 1009, удаляется 1109.

## Цепочки

1. Старт → 1185 → `Lorus_ep1` (брифинг 33 с) + `wolfcapep` (гоблин в клетке) → подход 1328 → `wolfcapep2` (реплика 120, вооружить `story1tr`) → use 1390 → `story1ep` (+ удалить 1329) → … → `story4ep`. Выход через 1418 (после журнала) удаляет story-триггеры.
2. Журнал (1236) → `lalaal` → вооружены 17 `bck_trg` + `lorend_tr` + `loppop` + `noswegob` → проход гавани запускает взрывы/сцены.
3. Карта (1303) → `challe_ep` → реплика `cha_nagla` + `0x129;$game;0` (бонус `l_c2`).
4. Ключ (1233) → use 528 → `door_h2` открыт + огр разбужен + `lckdr_tr` удалён → проход 1234 → спецприём огра.
5. Падение C: 322 → вооружить 323 → 323 → `C_Fall` разрушен + `balkphys` толкает.
6. Пол-ловушка: 299 → `trpfal_ep` → `trpfal_dn` разрушен + платформа удалена + `sggssg` толкают.
7. Обвал A: 317 → `A_Fall_ep` → через 1.2 с падают оба `A_Fall`.
8. Засады: касание → спавн (`0x100b`) и/или анимация+релиз (`0x111` 5/1/8, затем 0); раненые/заметившие добирают `_ep2`/`ON_*` сами.
9. Разминирование: 1102 будит `cpc_b1/2_ch` → обе смерти → `cpc_b_odm` снимается с паузы → удалены 10 взрывных `_ep`.
10. Пушечная сцена: журнал → `loppop` (1237) → `bmbcs_ep` → бомбардиры + `bmbcs_cm` → внешние пушки + ядра `csq_cb/cb2/cb3` + тряска.
11. Финал: журнал → `lorend_tr` (1189) → `Lorus_epend` → `endcam` + `Lorus_ep2` → реплики 126–132 → `0x128;$game;1` (победа).
12. Акула: глубокая вода 1384 (каждые 20 с) → `JSH_master` → телепорт к пути, камера, укус, урон 5000 → `SharkReset`. Рядом `trigger_aidie` (1400) душит только ИИ.
13. Рыбак: use 1403 → `fishcut_st` → ролик с `JUMP`-цепочкой камер → зачистка группы.
14. Маяк: 1344 → `fass_ep`, 1232 → `frsorc_ep`, 1220 → `gobe` (все — спавн+следование+релиз); 1219 → в никуда (разрыв).

## Проблемы, особенности, ремейк

- Данные (первично — выгрузка): адресат `stslg_ep` (1219) отсутствует — цепь обрывается; адресат `booker_tr` (`ON_DIE` огра 307) отсутствует; `1stcannon`/`2ndcannon` отсутствуют — вероятно префабы, внешние к разбору. Пропуски нумерации (`Lorus_ep2` без `TIMEDMESSAGE7`, `pirxplo04_ep` 9→13, `lalaal`/`fishcut_ca2` не по порядку) безвредны: уход по времени/порядку ключей.
- Данные: `door_h2` без `AutoReset/AutoReverse` (одноразовый); `TRIGGERFLAGS 0` у 1384 (явный ноль); `Impulse` без `TARGETS` у 323/528; `DELAY -1` без `Once` у 304/1159 (одноразовость через счётчик); `noswegob` без `Once` (повтор безвреден).
- Проверено по документации кода: `0x110` p=1/2 — seq 0/1; `mergedsolid` на `0x110` показывает детей и пересылает им P0 (`100222C0`, `world.md`); `0x1;;1` — пауза до импульса 1; `JUMP 5,fishcut_ca2` — сцепка камер (`10018D90`); `USE_RPGOBJECT` требует use-цепочку предмета (`10133190`/`100CAED0`); `trigger_waterjump`/`trigger_aidie` — фиксированные скорости/удушение.
- Вывод: журнал — gating-предмет финала (без него `lorend_tr`/`loppop`/`bck_trg` спят); JSH заканчивается гибелью (урон 5000); `_smk`/`_bl` — дым/снаряды (по именам и `MODEL` частиц); `fyrlad` (1225, физический BSP-объект) удаляется взрывом — точная роль не установлена.
- Ремейк (`../../src/Reclave.Game.Server/`): `TriggerExt.cs` покрывает `Once/Random/WaitSpawn/USE_RPGOBJECT/DELAY −1`; `TriggerWaterJumpObject`/`TriggerAiDieObject` зарегистрированы (`GameServerClasses.cs`, `Triggers.cs`); `MergedSolid` — импульс/спавн (`Models.cs`); `TIMEDMESSAGE`/`JUMP`/машина пути (`Attach.cs`) — существенных расхождений для сценариев карты точечной проверкой не найдено. Обработчики `0x128/0x129/0x12A` и реплик `0x100C`/`LM07` в ремейке здесь не проверялись — не установлено, отсутствием поддержки не объявляется. Статический разбор parity не доказывает (Р15: ошибки оригинала чиним, дизайн храним).

## Проверки (предложены, не выполнялись)

1. Исходно: новая игра. Действие: войти в объём 1185. Ожидается: старт `Lorus_ep1` (камера 33 с, реплики) + спавн гоблина. Результат: брифинг идёт, гоблин в клетке.
2. Исходно: брифинг идёт. Действие: подойти к клетке (1328), затем use у 1390. Ожидается: реплика 120, вооружение `story1tr`, старт `story1ep`, удаление `wolfcapep2`. Результат: история 1 звучит, в конце будится `story2tr`.
3. Исходно: журнал не взят. Действие: пройти объём 1103. Ожидается: ничего (WaitSpawn). Взять журнал (1236) и пройти снова. Ожидается: взрыв `pirxplo03`. Результат: `bck_trg` вооружаются только журналом.
4. Исходно: ключ не взят. Действие: толкаться у двери h2 (1198). Ожидается: `rattledoor` не чаще раза в 2 с. Взять ключ (1233), use у 528. Ожидается: дверь открыта, огр активен, дребезг пропал. Результат: проход + засада огра.
5. Исходно: журнал взят. Действие: убить обоих `cpc_b1/2_ch`. Ожидается: `cpc_b_odm` удаляет 10 взрывных `_ep`; объёмы 1103/1105/1152/1164 молчат. Результат: участок разминирован.
6. Исходно: журнал взят. Действие: войти в 1237, затем дослушать финал у 1189. Ожидается: сцена `bmbcs`, затем `Lorus_epend` → реплики → `0x128;$game;1`. Результат: победа и табло.
7. Исходно: жив, журнал взят. Действие: уплыть в глубокую воду (1384). Ожидается: сцена JSH (камера, тряска) и гибель от урона 5000; повторный заплыв раньше 20 с — тихо. Результат: вода смертельна с перезарядкой.
8. Исходно: журнал взят. Действие: пройти объём 1418 после старта историй. Ожидается: `story1-4tr` удалены, use у клетки молчит. Результат: истории недоступны после ухода.

## Ссылки

- [Ark_Amar.json](../../analysis/work/muse-levels/worlds/Ark_Amar.json), [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg), [Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg) (`Ai_Special_Lorus`), [Templates.xrg](../../analysis/work/muse-levels/registry/Templates.xrg).
- [objects.md](../../analysis/gameplay/objects.md) (триггеры, коды, use-цепочка), [world.md](../../analysis/gameplay/world.md) (пути, `mergedsolid`, `JUMP`), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (импульсы `0x111`), [character.md](../../analysis/gameplay/character.md), [game.md](../../analysis/gameplay/game.md) (победа/награды), [multiplayer.md](../../analysis/gameplay/multiplayer.md) (`PLAYERS`), [level-objects.md](../../analysis/formats/level-objects.md) (`SERVERFLAGS`, `OBJECTATTRIBS`, `PARENT`), [paths.md](../../analysis/formats/paths.md).
- [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [Models.cs](../../src/Reclave.Game.Server/Models.cs), [Attach.cs](../../src/Reclave.Game.Server/Attach.cs), [GameObject.cs](../../src/Reclave.Game.Server/GameObject.cs).
