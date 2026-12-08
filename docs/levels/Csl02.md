# Csl02

Источник: `Sbz1/Worlds/Csl02.xw`, ресурсы `CSL02.xrs` (#0 `WORLDSPAWN`, `BSPMODELINDEX 0`).
Выгрузка: `Total=66`, после исключений `48`, явных `trigger*` — `1` (#55).

## Роль карты

**Ролик светлой кампании** (подтверждено данными). Запись `*l_cs02` в [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg): `location Celenheim`, `type cutscene`, `map csl02`, `music_atmosphere theme_celenheim`, `hidefrommap 1`, `cutscene_spawncharacter 1`, `cutscene_length 65`, `cutscene_fadeoutduration 2`, `cutscene_cameratarget Cam01`. Сцена: королева Айнирел, Зейл, совет из шести и солдат — совещание в зале (вывод по составу и таймлайну).

- Старт: #56 `INFO_PLAYER_START` (`-32,-84,-492`, курс 180).
- Выходы, `info_intermission`, `0x128`, чекпоинты, порталы, `fleezone`: отсутствуют в границах разбора. Завершение — движком по `cutscene_length` 65 с (данные + [game.md](../../analysis/gameplay/game.md)).
- Цели миссии: нет, это ролик, не миссия.
- `SERVERFLAGS`: ключа нет ни у одного объекта выгрузки → маска `0xFF`, все объекты создаются при любой сложности. Состав от режима/сложности не зависит (данные + [level-objects.md](../../analysis/formats/level-objects.md)).

## Перепись

Классы retained-объектов (48): `worldspawn` 1, `model` 12, `worldsky` 1, `character` 15, `engine_path` 17, `trigger_ext` 1, `info_player_start` 1.

Исключено из разбора: 18 корневых `light`. Дополнительно вне разбора по заданию: 12 `model` — все `LIGHT_STANDBOWL2` (факелы-чаши, свет) и 1 `worldsky` (`SKY_INDOOR`, `Sky_Elm3b`). Сценариев они не несут: ни один не имеет `TARGETNAME`/сообщений (данные выгрузки).

Сценарное ядро: один `trigger_ext` (#55) запускает таймлайн-мастер #35 (`Master`), тот веером запускает диалоговые субтаймеры, звуковой таймер, телепорт солдата и цепочку камер. `messagepipe`/`messagebranch`/`objanim`/`dynamic`/`mergedsolid`/`emitter`/дверей на карте нет.

## Каталог триггеров

### #55 — безымянный `TRIGGER_EXT`, пуск ролика

- `CLASSNAME TRIGGER_EXT`, `TemplateChain=[TRIGGER_EXT]` (шаблонных умолчаний нет, всё классовое).
- `TARGETNAME`: нет (безымянный). `ORIGIN -32 -84 -436`, `BSPMODELINDEX 1` — объём из подмодели мира 1, стоит одним переносом (точка спауна игрока #56 — те же x,y).
- `INTERSECTIONFLAGS Player` — замечать объекты с флагом `PLAYER` (перекрывает классовое `CHARACTER`). `INTERSECTOBJECTS`, `TRIGGEROBJECTS`: нет.
- Исходящие: только `MESSAGE_INSTANT0 = "0x110;Master;1;"` — импульс `1` всем объектам с именем `Master` (#35); отправитель — активатор (игрок), `P1` — владелец #55. `TARGET`/`TARGETS`/`IMPULSE`: нет.
- `ACTIVE`: нет → опроса каждый тик нет, только уведомления `0x03` при движении игрока в объёме. `TRIGGERFLAGS`: нет → без `Once`/`Random`/`Waitspawn`/`Impulse`. `DELAY`: нет (=0) → перезарядки нет, срабатывает на каждое уведомление. `USE_RPGOBJECT`, `HITPOINTS`, границы урона: нет — не `use`, не разрушаемый.
- Повторяемость: да, пока игрок в объёме (данные + [objects.md](../../analysis/gameplay/objects.md)). Безвредно: повторный `Play` на ходущем пути — no-op (вывод по [world.md](../../analysis/gameplay/world.md)).

## Движок ролика: `engine_path`

Формат записей: `t;КОД;ЦЕЛЬ;P0;СТРОКА`; код `0x110` — импульс пути (`p=1` — играть последовательность 0), `0x100C` — реплика (P0 — номер), `0x1017` — полнотелая анимация по имени (P0 — сдвиг старта в мс назад), `0x1008` — режим ролика `AI_SCRIPTONLY`, `0x111` — импульс ИИ, `0x5001` — телепорт персонажа к объекту по имени из данных, `0x31` — звук в точке получателя. Подробности — [world.md](../../analysis/gameplay/world.md), [character.md](../../analysis/gameplay/character.md), [sound.md](../../analysis/engine/sound.md).

### #35 `Master` — главный таймлайн (t = 0–49,5 с)

Чистый таймер: ни пути, ни модели, ни `RESOURCEDATA`. Получает `0x110;Master;1` от #55.

- t=0: `0x110;Cam01;1` — пуск камеры; `0x1017` анимации: `QueenAnim;6500`, `Zale;7000`, `Ass01..Ass06` со сдвигами `0/2000/3200/4500/6000/7200` (`Cutscenes\CSL_02_Queen:0`, `CSL_02_Zale:0`, `CSL_01_Assembly:2`). Разные сдвиги одного `Assembly:2` — рассинхрон статистов (вывод).
- t=4: `0x110;Queen;1` — реплики королевы. t=8,1: `0x110;Zale1;1`. t=20,8: `0x110;Queen2;1`. t=26: `0x110;Zale2;1`.
- t=34: `0x110;Soldierfoley;1` — шаги/двери. t=37: `0x110;SoldierPort;1` — телепорт+активация солдата.
- t=43: `0x1017;Soldier;0;Cutscenes\CSL_02_Soldier:0`. t=45: `0x110;Soldier01;1` — реплика 115. t=49,5: `0x110;Zale3;1` — финал (49,5+10,5 ≈ 60 с ≈ `cutscene_length` 65, вывод).

### Диалоговые субтаймеры (все — чистые таймеры)

- #34 `Queen`: `0;0x100c;QueenAnim;132;csl02_01`, `2;…;133;`.
- #36 `Queen2`: `0;…;QueenAnim;135;csl02_03`, `4.5;…;138;`.
- #43 `Zale1`: `146;csl02_02`, `147`, `148`, `149`, `150` (t = 0/3,5/5,5/7/9,5).
- #44 `Zale2`: `181;csl02_04`, `151`, `152`, `153`, `183`, `155`, `156` (t = 0–15).
- #45 `Zale3`: `158;csl02_06`, `159`–`164` (t = 0–10,5).
- #37 `Soldier01`: `0;0x100c;Soldier;115;csl02_05` и `5.3;0x31;;0;foley_armour10a` (пустая цель — звук в точке себя). Строки `csl02_0N`: получатель читает только P0, назначение данных не установлено, вероятно метки сцены (вывод). Тексты реплик — во внешних `Dlg_*`, не в копиях реестра.

### #64 `SoldierPort` — телепорт и активация солдата

`FLAGS GamePhysics`, `RESOURCEDATA 8`, `ORIGIN 600,-432,-196`, курс 315. Записи: `0;0x111;Soldier;15;1` (призрак вкл) → `0.05;0x5001;Soldier;16;SoldierPort` (телепорт в матрицу объекта `SoldierPort`, т.е. себя) → `0.1;0x111;Soldier;0;` (импульс 0 — снять `AI_ONSTART_PAUSE`) → `0.1;0x111;Soldier;15;0` (призрак выкл). P0 импульса 15 — число из строки (проверено: `GC:100AD750`, `case 15` шлёт `0x1039` с этим числом; см. [GameClasses.dll.c](../../analysis/ida/GameClasses.dll.c)). `TARGETNAME SoldierPort` одновременно имя пути и адреса телепорта. Назначение `GamePhysics`/`RESOURCEDATA 8` у таймера — не установлено (ресурс пути не читался).

### #65 `Soldierfoley` — таймер звуков

`RESOURCEDATA 9`, 28 `TIMEDSOUND` (t = 0–10,5): `door_ri02op/ri03*`, `door_deep*`, шаги `ft_/fw_groundf`, броня `foley_armour*`. Нумерация ключей непорядковая — порядок ухода не важен (уход по времени).

### Камеры #46–53: `Cam01`–`Cam07`, `Cam09` (`Cam08` нет)

Все с `RESOURCEDATA 0`–`7` (элементы пути в `CSL02.xrs`, см. [paths.md](../../analysis/formats/paths.md)); `TYPE 1` только у `Cam02`/`Cam06`. `Cam01` несёт `0;0x1008;$activator;1;` — режим ролика игроку-активатору (`GC:1014B4E0`, [ai.md](../../analysis/gameplay/ai.md)). Цепочка `JUMP "t,имя"` (импульс 1 цели на тик раньше t): `Cam01`→4→`Cam02`→15→`Cam04`→7→`Cam05`→17,2→`Cam06`→12→`Cam07`→5→`Cam09`. Сумма ≈ 60,2 с ≈ длина ролика (вывод). `Cam03` (`JUMP 11.4,Cam04`) не имеет входящих — сирота, его переход никогда не выполняется (данные). `Cam08` отсутствует как объект и нигде не упоминается — пропуск нумерации, не разрыв (данные).

## Персонажи (все 15 — с `AI_ONSTART_PAUSE 1`)

| Индекс | Имя | Класс | Роль |
|---|---|---|---|
| #54 | QueenAnim | AI_SPECIAL_AYNDIREL_ACT | королева |
| #38 | Zale | AI_SPECIAL_ZALE | Зейл |
| #57–62 | Ass04,05,06,03,02,01 | AI_ASSEMBLY_ACT | совет |
| #63 | Soldier | AI_PALADIN_L1_ACT | солдат |
| #32,33,39–42 | безымянные | Knight/Huntress/Boar/Druid/Eng/Wiz | статисты |

Шаблоны ([Tpl_AICharacters.xrg](../../analysis/work/muse-levels/registry/Tpl_AICharacters.xrg)): диалоги `Dlg_Aylindel` / `Dlg_Zale` / `Dlg_Assembly`, команда 0, `_Act`-варианты без оружия. #57 `Ass04` дублирует `DIALOGUE Dlg_Assembly` поверх шаблонного (данные). Безымянные статисты (#32, #33, #39–42) входящих сообщений не имеют — живые декорации (данные). Входящих `AI_IMPULSE`/`ON_*`/`SCRIPT_*` ключей на карте нет; ИИ-импульсы 0/15 шлются только солдату.

## Цепочки

- Пуск: спавн игрока #56 в объёме #55 → `0x03` → `0x110;Master;1` → `Master` идёт 49,5 с и веером пускает субтаймеры, анимации, звук, телепорт, камеры.
- Солдат: t=37 призрак+телепорт+активация → t=43 анимация → t=45 реплика 115 + звон брони.
- Камеры: движок держит `Cam01` (`cutscene_cameratarget`), далее `JUMP`-эстафета до `Cam09`; `Cam03` выпадает из эстафеты.
- Финал: `Zale3` до ≈60 с → конец ролика движком на 65 с (вывод).
- Все именные адресаты разрешаются однозначно (сверка без учёта регистра по индексу `TARGETNAME`); `$activator` — игрок, спеццель, не объект. Циклов и входящих извне карты нет; запуск извне — только старт ролика кампанией.

## Особенности оригинала и ремейк

- Данные: `Cam03`-сирота; нет `Cam08`; #55 без `Once`; #57 дублирует `DIALOGUE`; строки `csl02_0N` при `0x100C`.
- Проверено по оригинальной функции: импульс ИИ 15 берёт вкл/выкл из строки (`GC:100AD750`, `case 15` → `0x1039`).
- Вывод: повторы #55 безвредны; P0 у `0x1017` — рассинхрон; времена камер и реплик сходятся к 60–65 с.
- Не установлено: содержимое элементов пути 0–9 в `CSL02.xrs`; тексты реплик 115–183; роль `GamePhysics` у #64.
- Ремейк: `TIMEDMESSAGE`/`TIMEDSOUND`/`JUMP` ([Attach.cs](../../src/Reclave.Game.Server/Attach.cs)), `trigger_ext` с `Once`/`Delay`/`Random`/`Waitspawn` ([TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs)), `0x1008`→`ScriptOnly` и призрак ([CharacterObject.cs](../../src/Reclave.Game.Server/CharacterObject.cs), [AiCore.Impulses.cs](../../src/Reclave.Game.Server/AI/AiCore.Impulses.cs)), ролик ([GameObject.cs](../../src/Reclave.Game.Server/GameObject.cs)) — поддержано; существенных расхождений для сценариев карты не выявлено. Статический разбор parity не доказывает.

## Проверки (предложены, не выполнены)

1. Спавн: игрок появляется в #56 → #55 срабатывает → `Master` идёт, `Cam01` активна, игрок в режиме ролика.
2. t=0: у `QueenAnim`/`Zale`/`Ass01–06` стартуют `0x1017` с заданными сдвигами; сборка рассинхронизирована.
3. t=4–26: реплики 132–183 идут по субтаймерам `Queen/Zale1/Queen2/Zale2` с субтитрами у камеры.
4. t=34–37: слышен `Soldierfoley`; солдат телепортируется к #64 невидимым (призрак) и активируется.
5. Камеры: эстафета `Cam01→Cam02→Cam04→Cam05→Cam06→Cam07→Cam09` без захода на `Cam03`.
6. t=43–60: анимация и реплика 115 солдата, финал `Zale3`; ролик кончается на 65 с с затуханием 2 с.

Первичный источник полей: [Csl02.json](../../analysis/work/muse-levels/worlds/Csl02.json); семантика кодов: [objects.md](../../analysis/gameplay/objects.md).
