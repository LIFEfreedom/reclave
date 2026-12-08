# Ревью шага 5.9.6: реплики RPG и касание `trigger_ext`

Дата: 2026-10-10. Предмет: коммит `be7e6aa1f0d6919e044b92250e4ba4927832b87d`
(«feat: restore RPG dialogue and original trigger contact», 43 файла) — реализация шага и
исправления первого ревью. Отчёт автора: [stage-5-9-remainders.md](../plans/stage-5-9-remainders.md),
план: [§6](../plans/stage-5-9-levels-delivery.md#6-остатки). Ревью повторное, без правок кода.

## Итог

Блокеров и must-fix нет. Перенос `CWObject_RPG` совпадает с исходными функциями, восстановление
касания у 13 триггеров проверяется тестами и ресурсной сверкой, заявленные числа воспроизведены.
Найдено 3 should-fix (пробел аудита, незакрытая строка 4 Р15, устаревшие разборы уровней)
и 2 nit. Замечание первого ревью об устаревших разборах уровней закрыто не полностью (R3).
Приёмка шага остаётся за пользователем.

| № | Важность | Кратко |
|---|---|---|
| R1 | should-fix | Ресурсный аудит не закрепляет 13 триггеров: мутация умолчания маски молча даёт 12/12 |
| R2 | should-fix | Строка 4 Р15: у 9 классов без размещений нет ни владельца, ни вывода о мёртвости |
| R3 | should-fix | После решения 5.9.6 остались разборы, противоречащие коду и решению |
| R4 | nit | В `CharacterObject` остался комментарий «stage 3» вопреки §6 плана |
| R5 | nit | Отчёт описывает состояние до коммита («коммита нет», «разделить коммиты») |

## Что проверено независимо

Отдельный worktree на `be7e6aa` в scratchpad. Рабочее дерево пользователя не менялось.

- **Сборки** Release и Debug с `-warnaserror`: 0 предупреждений, 0 ошибок.
- **Тесты** Release и Debug: по 1 744 (1 615 Engine + 121 Formats + 8 Generators), все зелёные.
  Фокус `DialogueObjectTests`, `DeliveryCensusTests`, `ScriptTests.TriggerExt*`, `Subtitle*`: 16/16.
- **`spawn-check --remainders`** собранным Release-инструментом:
  `RPG=61, implicit-USE=13, checked-speakers=61, checked-lines=2130, checked-contact-triggers=13`.
  SHA-256 JSON — `e6adf139c51dad5203cfbb3140eeb19cf61d5e9088032f4f0eefd0de49a128e7`,
  байт в байт с сохранёнными managed/native `step6-delivery*.json` и `step6-review-delivery*.json`.
- **Мутации** (каждая откатывалась через `git checkout`, в конце дерево чистое):

  | Мутация | Результат |
  |---|---|
  | M-A: `Program.DeliveryCensus.cs:80`, умолчание `?? "Character"` → `?? "Use"` | **не поймана**: тесты 14/14, инструмент выходит с кодом 0, `implicit-USE=12` (R1) |
  | M-B: вернуть `IntersectNotify \|= Use` при `_useObject` в `TriggerExt.OnFinishEvalKeys` | поймана: 3 случая `TriggerExtUseRpgObjectKeepsContactAfterWaitSpawn`; инструмент выходит с кодом 2, «изменена маска касания» |
  | M-C: `SubtitlePresentation` пропускает `DialogueClient` | поймана: оба случая `ScriptSpeakerReplicatesText…` |

- **Сверка с оригиналом** (`GameClasses.dll.c`):
  - `10163A70`: на `0x100C` возвращает результат `101630B0` (1 или 0); `0x2000` уходит в слот 34
    (`10162900`), `0x2006` возвращает `this+500`.
  - `101630B0`: звук через слот `0x21` идёт до текста. Непустой `TEXT` пишет номер и тик
    в `m_Data[1]/[2]`. При отсутствии пункта — «Dialogue id %i does not exist…» и 0.
  - `101629E0`: `Sound_At` в позиции объекта, параметр 0, громкость 1,0.
  - `10162F50`: субтитр требует номер > 0 и заданный диалог, учитывает срок или −1,
    `FLAGS & 2` и `SUBTITLES_OFF`.

  `DialogueObject` и `SubtitlePresentation` повторяют это поведение. Возврат 0 на отсутствующий
  пункт совпадает с оригиналом. Разница «`< 0`» ремейка против «`<= 0`» не наблюдаема:
  ни в одном из 80 файлов диалогов нет пункта 0.
- **Данные 61 RPG**. Все 61 имеют `CLASSNAME`, `ORIGIN`, `TARGETNAME`, `DIALOGUE`; 21 — `ANGLES`;
  один — `PARENT`: Ark_Moor_L #697 `JassyNar` → `Princess_gib`. Ни `MODEL`, ни `PHYS*`,
  ни `RPGOBJECT` нет. Значит, `DialogueObject` без наследования Model/Physical на этих данных
  ничего не теряет. `PARENT` обрабатывает база, звук берёт мировую матрицу.
  Сценарии адресуют RPG-именам только `0x100C`: 33 статические отправки в выгрузках
  `analysis/work/muse-levels`, префабы там исключены.
- **PVS**. Объект без физики получает бокс ±8 вокруг позиции (`PhysicsWorld.StateBounds`,
  как GW `100A29C0`). Размещённый RPG связывается по своему листу. Остаточная проверка без
  `LinkInfinite` правильно вынесена в ручные шаги 8–9.
- **Схема протокола**. `DialogueState` лежит в `Reclave.Game`, где подключён генератор
  `WireSchema`. Хеши Game.Server/Client включают хеши ссылок. Клиентский класс ищется по имени `RPG`.
- **Логи отчёта**:
  - presentation: 148/148, 230 звуков, 164 голосовых события;
  - UDP presentation: 148/148, 15 129 сводок;
  - Wilderness_II city: 306 сводок, 121 проверка, 4 промаха, 0 неклассифицированных;
  - `ai-check --scripts`: 1 823 / 7 / 267;
  - `rpg-check`: 329 / 297, 1 052 / 688;
  - `effect-check`: 336 / 146 / 0;
  - `dialogue-check`: 80 / 3 209.

  Все числа совпадают с отчётом.
- **Нумерация**. Ключи переписи у всех 13 триггеров на единицу больше номеров в разборах
  уровней. Это согласуется с оговоркой отчёта.
- **Исправления первого ревью**:
  - защитный `Require` против `TARGETS`, `MESSAGE_DELAYED*`, `MESSAGE_DAMAGED*`, `MESSAGE<n>` есть
    ([Program.Remainders.cs:76](../../tools/Reclave.XdfDump/Program.Remainders.cs));
  - раздел о происхождении прогонов есть;
  - устаревшие разборы уровней исправлены частично, см. R3.

## Находки

### R1. Ресурсный аудит не закрепляет набор из 13 триггеров (should-fix)

[Program.DeliveryCensus.cs:78–87](../../src/Reclave.Diagnostics/DeliveryCensus.cs),
[Program.Remainders.cs:16](../../tools/Reclave.XdfDump/Program.Remainders.cs),
[DeliveryCensusTests.cs:15](../../tests/Reclave.Engine.Tests/DeliveryCensusTests.cs).

Перепись решает, кого проверять, по `INTERSECTIONFLAGS ?? "Character"`. Ресурсная сверка требует
только непустой список (`ImplicitUses.Count > 0`) и проверяет каждого, кто в него попал.
Тест переписи покрывает маски `Player` и `Use`, но не умолчание.

Сценарий: мутация M-A меняет умолчание на `Use`. Wilderness_II `14_Door09` (`81.0`, маска по
умолчанию) молча выпадает из аудита — та самая дверь, с которой началась строка 1 Р15.
Фокусные тесты 14/14 зелёные, `spawn-check --remainders` выходит с кодом 0 и печатает
`implicit-USE=12 … checked-contact-triggers=12`. Ссылки «13/13» в отчёте и в журнале Р15
([stage-5-9-r15-ledger.md:27](../plans/stage-5-9-r15-ledger.md)) такую регрессию не ловят.

Рекомендация:
- добавить в `DeliveryCensusTests` случай без `INTERSECTIONFLAGS` (ожидается учёт как неявного USE);
- в `--remainders` закрепить ожидаемый набор: хотя бы число 13, лучше список
  `мир/ключ`. Данные оригинала неизменны, ложных срабатываний это не даст.
  То же можно сделать для 61/2 130.

### R2. Строка 4 Р15: классы без размещений остались без владельца (should-fix)

[stage-5-9-remainders.md:107–110](../plans/stage-5-9-remainders.md),
[stage-5-9-levels-delivery.md:139](../plans/stage-5-9-levels-delivery.md), строка 4 таблицы Р15.

План требует для каждого класса строки 4: «данные, достижимость, владелец». Мёртвые по 5.2 нужно
«только подтвердить». Критерий §6 — «Остальное перечислено с владельцем».

Отчёт для `Trigger_ChangeWorld`, `Trigger_TransitZone`, `Model_Target`, `Func_Portal`,
`Func_Mirror`, `Weapon_MagicFlame`, `Spell_FireBolt`, `Projectile_Bolt`, `Projectile_Bounce`
даёт только «размещений 0» и оговорку, что это не доказывает мёртвость. Вывода или владельца нет.
В [stage-6-remainders.md](../plans/stage-6-remainders.md) и
[stage-7-remainders.md](../plans/stage-7-remainders.md) этих классов тоже нет.
Шаг 1 ([stage-5-9-preparation.md:86–88](../plans/stage-5-9-preparation.md)) оставил тот же
вопрос открытым, и шаг 6 его не закрыл.

Сценарий: при планировании этапов 6 и 7 смена мира (`Trigger_ChangeWorld`), зона перехода
и порталы/зеркала не попадают ни в один список остатков.

Свидетельства для закрытия уже есть:
- [stage-5-2-projectiles.md:387](../plans/stage-5-2-projectiles.md) (строка 25 Р15 части 5.2)
  объявляет `Projectile_Bolt`, `Projectile_Bounce`, `Spell_FireBolt`, `Weapon_MagicFlame`
  мёртвыми. Список классов `effect-check` по 336 шаблонам не содержит ни одного из них;
- [objects.md:451–454](../../analysis/gameplay/objects.md): `trigger_transitzone` и
  `trigger_changeworld` — механика смены мира, владелец — этап 6;
- [world.md:493](../../analysis/gameplay/world.md): `Func_Portal` и `Func_Mirror` на уровнях
  не стоят, владелец — №32 или этап 7;
- `Model_Target` — разбора нет. Нужен вывод или явное «не установлено» с владельцем.

Рекомендация: по строке на класс в отчёте и соответствующие строки в локальных документах
этапов 6 и 7.

### R3. Устаревшие разборы после решения 5.9.6 (should-fix)

Отчёт отменяет «прежнюю трактовку этих 13 записей как ошибки данных»
([stage-5-9-remainders.md:75–76](../plans/stage-5-9-remainders.md)). Код больше не включает USE
по предмету. Первое ревью исправило пять разборов, но остались:

- [Mines_of_Ungard.md:320–321](../levels/Mines_of_Ungard.md): «`USE_RPGOBJECT` с Р15-правкой
  (USE включается наличием предмета, `TriggerExt.cs:215–248`)». Для текущего кода это неверно,
  ссылка на строки тоже устарела. Поведение карты не меняется: её USE-триггеры с явным `Use`.
- [Iellon_Outpost_D.md:165](../levels/Iellon_Outpost_D.md): #475 по-прежнему «ошибка данных,
  см. ниже». Ниже, в строке 249, эта трактовка уже снята.
  В той же строке «Будит #313», хотя #313 будит #475 (строки 163, 239). Это давняя ошибка
  направления, но строку всё равно править.
- Мелочи той же природы:
  - [Divided_City.md:242](../levels/Divided_City.md): «`USE_RPGOBJECT`-фикс `Р15` на карту
    не влияет» — такого фикса больше нет;
  - [Tolvfors.md:168](../levels/Tolvfors.md): «ошибок данных на карте нет
    (`USE_RPGOBJECT` без `USE` отсутствует)» — снова трактовка как ошибки данных.
- [architecture.md:1851–1853](../architecture.md), «Итог этапа 5, часть 1»: перечисляет
  `USE_RPGOBJECT` среди исправлений Р15 без пометки об отмене. Такая пометка добавлена в
  [stage-5-1-rpg-melee.md:429](../plans/stage-5-1-rpg-melee.md).
  Запись решения в [architecture.md:2242](../architecture.md) историческая, её можно оставить
  с той же пометкой.

Сценарий: проверяющий ручные маршруты шагов 8–9 по разбору Mines_of_Ungard или Iellon_Outpost_D
получает противоречащие коду ожидания. Ровно этот класс дефекта отмечало первое ревью.

Поиск для повторной проверки: `git grep -n -i -E "Р15-правк|USE_RPGOBJECT\`?-фикс|ошибка данных" -- docs/levels docs/architecture.md`.

### R4. Комментарий «stage 3» в `CharacterObject` (nit)

[CharacterObject.cs:898](../../src/Reclave.Game.Server/CharacterObject.cs):
`The messages of a character stage 3 needs (10152EE0)`. §6 плана требует убрать комментарии
этапа 3 в `CharacterObject`. Отчёт ([stage-5-9-remainders.md:125–126](../plans/stage-5-9-remainders.md))
пишет, что они обновлены, но правка `be7e6aa` затронула только сводку класса и `PlayDialogue`.

### R5. Отчёт фиксирует состояние до коммита (nit)

[stage-5-9-remainders.md:6](../plans/stage-5-9-remainders.md) — «рабочая база `ce1dc53` с
сохранёнными незакоммиченными исправлениями»; строка 198 — «коммиты шагов нужно разделить»;
строка 217 — «Коммита, push … нет». В коммите `be7e6aa` эти строки уже неверны: коммиты разделены
(`59b404f` — шаг 5, `be7e6aa` — шаг 6). При следующей правке документа стоит указать SHA.

## Наблюдения вне объёма шага

- **Ответ персонажа на `0x100C`.** `CharacterObject` возвращает 1 и для отсутствующего пункта
  ([CharacterObject.cs:1111–1113](../../src/Reclave.Game.Server/CharacterObject.cs)).
  В оригинале `10152EE0` не обрабатывает `0x100C` сам и уходит в `10163A70`, то есть 0 при
  отсутствии пункта. Расхождение с 5.6. Потребителей этого ответа в правке нет.
  `DialogueObject` отвечает верно.
- **Отправители `0x2000`.** По `10162900` оригинал отвечает игроку ближе 128 окном `0x2005`,
  если у RPG задан диалог. Диалог есть у всех 61. Если действие «использовать» шлёт `0x2000`,
  в оригинале у любого рассказчика открывается окно диалога. Отправитель не установлен, и это
  честно записано в [stage-6-remainders.md:13](../plans/stage-6-remainders.md). Установить его
  при планировании этапа 6.

## Воспроизведение

Из корня worktree на `be7e6aa`, Git Bash:

```bash
dotnet build Reclave.slnx -c Release -warnaserror
dotnet test Reclave.slnx -c Release --no-build
dotnet build Reclave.slnx -c Debug -warnaserror
dotnet test Reclave.slnx -c Debug --no-build
tools/Reclave.XdfDump/bin/Release/net10.0/xdfdump.exe spawn-check 'C:\Program Files (x86)\Steam\steamapps\common\Enclave\Sbz1' --remainders --output review-delivery.json
sha256sum review-delivery.json
```

Мутация M-A: в `src/Reclave.Diagnostics/DeliveryCensus.cs` в строке 80 заменить
`?? "Character", PhysicsKeyFlags` на `?? "Use", PhysicsKeyFlags`, пересобрать, повторить фокусные
тесты и `spawn-check --remainders`, затем `git checkout -- src/Reclave.Diagnostics/DeliveryCensus.cs`.
