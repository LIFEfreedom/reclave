# Ревью решения, версия 3

Дата: 2026-10-25. Предмет — всё решение на `f0e030d` (локальный `master`; `origin/master` отстаёт
на 97 коммитов). С момента ревью V2 на
`48c3d6a` прошло 76 коммитов: 417 файлов, +7860/−6624. Почти все они исправляют задачи #107–#174.

Как проводилось:
- девять независимых ревьюеров, по одному на область (разбивка как в V2): Formats; Engine; сеть
  (Engine.Server, Engine.Client, Protocol, Transport, Generators); геймплей персонажа и оружия;
  объекты мира Game.Server; ИИ с общим кодом `Reclave.Game`; Rendering и Audio; Game.Client,
  Desktop и Diagnostics; инфраструктура, тесты, инструменты и документы;
- у каждого две задачи: (1) проверить по телу задачи, диффу и тестам, закрыта ли каждая задача
  ReviewV2 своей области; (2) свежее ревью области с упором на дифф `48c3d6a..HEAD`;
- ключевые находки я перепроверил по коду сам — они отмечены «✓» в столбце «Пров.»;
- собрано всё решение (`dotnet build Reclave.slnx -c Debug`): все `src/*`, тесты и XdfDump
  собираются без предупреждений; `tools/Reclave.LevelViewer` — 3 ошибки (S1, #100);
- тесты не запускались: по правилу проекта тесты гоняются только для изменённых модулей, а код не
  правился. Вердикты о тестах — по чтению кода, не по прогону;
- Formats-ревьюер прогнал новые проверки формата скриптами только для чтения по установке: все
  2389 сжатых блоков `.xsa`/`.xmd` проходят новые правила DiskCompression, во всех 7428 BSP-моделях
  есть FACES/BSPNODES/MEDIUMS, в 49 октодеревьях нет общих диапазонов детей (глубина ≤ 8).

Поведение, совпадающее с оригиналом по указанным адресам (`GC:…`, `GW:…`), считается намеренным.

## Итог

Работа по ReviewV2 сделана большая и в основном аккуратно: из 68 задач 9 закрыты раньше, ещё 47
можно закрыть сейчас (вердикты ниже), открытыми остаются 12. Исправления сопровождаются тестами,
во многих — с мутант-контролем.

Главные проблемы:
1. **Регрессия: `trigger_aidie` не работает ни на одной карте** (W-1, blocker). Коммит `41db9a8`
   (#141) добавил в `TriggerAiDieObject.OnRefresh` выход при `Active == 0`. Ключа `ACTIVE` у
   `trigger_aidie` нет ни в одном уровне, умолчание — 0. ИИ в водяных ловушках (Ancestors,
   Kam-Zara, Ark_Amar, Zuranas Mansion, Wilderness I) не тонет и не уносится. Второе добавление
   того же коммита — зажим `first = now − 20` — делает недостижимой задержку `ACTIVATIONDELAY`
   больше 21 такта (W-2), так что и с `ACTIVE` урон не наступает.
2. **Тест, обезвреженный исправлением** (G-1). Коммит `f0e030d` (#138) удалил все три проверки из
   `NpcSpawnedWithCrossbowHasNoShield`; тест проходит всегда.
3. **Исправления, внёсшие новые дефекты в своей же области:**
   - #139: импульс чекпоинта без отправителя включает его без проверки монет, в том числе в
     одиночной игре — бесплатное возрождение (G-6/W-3);
   - #164: отсчёт ожидания фазы 8 не сбрасывается при снятии готовности, принудительная готовность
     приходит раньше срока (D-1);
   - #151: музыка больше не повторяет запуск после отказа устройства (R-4);
   - #150: «переиспользуемый» индексный буфер пересоздаётся при каждой смене видимости, а счётчик
     пересборок всегда 0 по построению (R-1, R-2);
   - #130: фильтр разметки обходится невидимым символом после `§` (N-1).
4. **Сборка решения по-прежнему красная** из-за LevelViewer (#100), а README предлагает его
   запускать.
5. **UDP-тест вне сериализованной коллекции** (I-1): `WeaponTests` с `udp: true` — ровно класс
   флаков, который закрывал #110.

Счёт новых находок: 1 blocker, 3 must-fix, 20 should-fix, 24 nit. Остатки задач, которые
остаются открытыми, перечислены в таблице закрываемости, а не среди новых находок.

## Закрываемость задач

Обозначения: **CLOSE** — критерий приёмки выполнен; **CLOSE+NOTE** — выполнен, остаток вынесен в
новые находки или незначителен; **OPEN** — критерий не выполнен или исправление внесло дефект.

### Можно закрыть (47)

| Задача | Вердикт | Коммиты | Тесты / примечание |
|---|---|---|---|
| #107 I6 | CLOSE | 035a89a | сборка без git пишет `unknown` |
| #108 I7 | CLOSE+NOTE | 597f291, f1c2125 | `NoRelativeCompileIncludes`; `BinkDecoder` уехал в Diagnostics (I-5) |
| #109 I8 | CLOSE+NOTE | 11a8132, adc75db | Diagnostics без `IsAotCompatible` (I-4) |
| #112 I12 | CLOSE+NOTE | acbfc5c, 9e0bf8b | ~40 мёртвых ссылок на удалённые скрипты (I-6) |
| #113 I13 | CLOSE+NOTE | 0893591 | decisions.md/history.md; битые ссылки (I-6) |
| #114 I14 | CLOSE+NOTE | 7fe9675 | `HelpShortCircuitsParsing`; у WinExe `--help` не виден в консоли (I-10) |
| #115 I15 | CLOSE+NOTE | 2c5c8eb | Test.Sdk 17.14.1 устарел (I-8) |
| #116 F3 | CLOSE+NOTE | 8b180e7, 3c960f5 | `Decompress_Rejects*` (9); граница размера на неверной посылке (F-4) |
| #117 F4 | CLOSE | 8d29c1a, 8aa9adc | `ParseOperation_KeepsHexDigitsEndingInF`, `Read_ParsesHexIntegersEndingInF` |
| #118 F5 | CLOSE+NOTE | 03a3cc0 | 7 тестов `PathTests`; квадратичная память по общим смещениям (F-1) |
| #119 F6 | CLOSE | 27a82de, a0265ca | `CountChecksTests`, `Read_RejectsTriangleCountOverflowingInt32` |
| #120 F7 | CLOSE | 5515ee7 | `EntityParse_RejectsNestingPast64`, `ReadAll_RejectsAChainPast64` |
| #121 F8 | CLOSE | c6e93d7 | `Paths_CachesAFailedParse`, `Paths_KeepsASuccessfulParse` |
| #122 F9 | CLOSE | 0940d45 | `Read_RejectsALeafWithNegativePvsOffset` |
| #123 F10 | CLOSE | 8abf83e | `Read_RejectsFacesWithoutMediums`, `Read_RejectsNodesWithoutMediums` |
| #124 F11 | CLOSE | 20e120b | `Read_RejectsASharedChildRange` |
| #125 F12 | CLOSE | 01ea656 | `Read_RejectsASizeNearIntMaxValue`, `Parse_RejectsAPayloadSizeNearIntMaxValue` |
| #126 N1 | CLOSE+NOTE | 718aeca | `StuckPrecachingClientIsClosedAfterLoadTimeout` и др.; обход лимита через IPv6 (N-3) |
| #127 N3 | CLOSE | 6b409a1 | `HelloBuildWithControlCharactersIsCleanedInLog` и др. |
| #128 N4 | CLOSE | 509f163 | `ClientTrustTests` (3) |
| #129 N6 | CLOSE+NOTE | 2eb5920 | 7352 → 932 Б/такт; копии `Take*` и списки клиента остались; потоковая ветка без сверки байтов (N-2) |
| #131 N8 | CLOSE | 09c0f87 | `ReadonlyFieldReportsOe0001WithoutCs0191` |
| #133 G2 | CLOSE+NOTE | 02b3d06 | критерий выполнен; после зелья лук остаётся без стрел (G-2) |
| #134 G3 | CLOSE+NOTE | 5fecc14 | вариант «только игрок на земле» — рекомендация задачи; нужно подтверждение владельца; отличие не в decisions.md (G-4) |
| #135 G4 | CLOSE+NOTE | 55dd760 | `DelayedShotAfterSwitchNeitherFiresNorSpendsAmmo`; анимация старого оружия до проверки (G-3) |
| #136 G5 | CLOSE | c793f32 | `PotionHealTests`; битая кодировка комментария (G-7) |
| #137 G6 | CLOSE | 9d3bf44 | `ItemReplaceTests`; проверка `_pending` пустая (G-8) |
| #140 W1 | CLOSE+NOTE | f94f91a | `ExplosionSpawnResetTelefragsAGnomeThatCannotGoSolid`; выживание первого гнома не проверяется |
| #142 W3 | CLOSE | 41db9a8 | `FireHitsEveryLiveEmitterAfterFireMessages`; в данных у всех машин один EMITTER |
| #143 A1 | CLOSE+NOTE | 0b23772 | `AllySwingsDoNotDeclareAnEnemy`, `AllyAlertCascadeDoesNotDeclareAnEnemy`; шум к союзнику (A-1) |
| #146 A5 | CLOSE | 37a820e | `NoiseAfterCombatGetsAFreshReactionDelayAndVoice` |
| #147 A6 | CLOSE+NOTE | 7a76239 | кэш и биты корректны; `Entries.ToArray()` на такт остался |
| #149 R2 | CLOSE+NOTE | cd5fca5 | снимок в окне не сделан |
| #159 E4 | CLOSE | 04c2293 | `UpdateAndSeesAllocateNothingAfterWarmup` |
| #160 E5 | CLOSE | a3b2832 | `PhysicsTests`, побайтовый `ai-check --motion` |
| #161 E6 | CLOSE+NOTE | 74c90dd | `FlippedContactPlaneContainsTheContactPoint`; physics.md приписывает `(-n,-D)` оригиналу без сверки (E-2) |
| #162 E7 | CLOSE | 587486f | `BoxEndingInSolidHitsWithoutSolidInMask`, `PointInSolidHitsWithoutSolidInMask` |
| #163 E8 | CLOSE | 8dcd4ff | `StepUsesThePrimitiveShrunkInEventZero` |
| #165 D2 | CLOSE | db85415 | `SecondConsecutiveFailedSaveShowsTheErrorAndStillLeaves` |
| #167 D4 | CLOSE+NOTE | a80d572 | `ScreenshotFilesTests`; `--screenshot` при ошибке даёт код 0 (D-4) |
| #168 D5 | CLOSE | a3e268b | `ExitFadeFollowsTheUpdateClockAcrossShiftedRenderTime` |
| #169 D6 | CLOSE | 91722db | тривиальное расширение фильтра |
| #170 D7 | CLOSE+NOTE | e60bf13 | `DamageNumberMatchesTheSceneProjectionAtTheScreenEdge`; формула дублирует `DesktopGame.View` |
| #171 D8 | CLOSE | f892210 | `OutOfRangeNumbersAreUsageErrorsNotCrashes`, `ValidNumbersStillParse` |
| #172 D9 | CLOSE | a04d040, eda7557 | восстановленный файл тестов полный (дифф аддитивный) |
| #173 D10 | CLOSE | c258b3a | таблицы слияния; проводка в меню — только сборкой |
| #174 D11 | CLOSE+NOTE | c29bad9 | `SteadySynchronizeAllocatesNothing`; мёртвое `_layoutHasWindow` (D-5) |

Уже закрытые #132, #144, #152–#158 перепроверены: всё описанное в комментариях есть в истории.
Исключение — #132 обещал запись «docs/architecture.md п. 20», её нет нигде (G-4).

### Остаются открытыми

| Задача | Почему | Что сделать |
|---|---|---|
| #100 S1 | LevelViewer: `ViewerGame.cs:163, 204, 211` (✓ сборка) | обновить вызовы `LightProbe`, `SkyRenderer.Draw`, убрать `DrawSkyMask`; 3 красных теста на всех деревьях: `AiFullFrameTests.NestedMessageObserverKeepsTheEmitterSeparateFromTheActivator`, 2 случая `CombatTests.AiAttackingUsesEquippedItemAndWaitBeforeContactWindow`; флейк `UserPortalTests` |
| #102 | WaveContainer и XMD-кадры не тронуты | `WaveContainer.cs:90` массив по `UserData0`; `XmdModel.cs:328-397` счётчики кадров; тихие `catch` в `SoundCatalog.Load:208` |
| #110 I10 | `WeaponTests` с `udp: true` вне коллекции (I-1, ✓) | `[Collection(UdpCollection.Name)]`; `RuleTests` сверять с реальными пользователями UDP; потолки 5 с → 30 с |
| #111 I11 | работа частично в f1c2125 | `AiPerceptionRegressionTests.cs:349`, `FlareTests.cs:51` проходят на пустой фикстуре; 4 строковых имени вне каталога `PrivateMembers` |
| #130 N7 | фильтр обходится (N-1, ✓) | `"§​CF00Admin"` → `"§CF00Admin"`; `"§§cCF00"` → `"§CF00"`; `FontLayout.Style` принимает пробелы в hex (`"§C F0"`). Удалять Control/Format до разбора разметки, повторять до неподвижной точки |
| #138 G7 | исправление верно, но удалены проверки теста (G-1, ✓) | вернуть три `Assert` в `AiCombatTests.NpcSpawnedWithCrossbowHasNoShield` |
| #139 G8 | регрессия чекпоинта (G-6/W-3) | `Checkpoint.TriggerParty` проверять `Coins >= Cost` и слать `MSG_NOGOLD`; соло — как оригинал (`1006E760` → игрок 0) |
| #141 W2 | `trigger_aidie` выключен (W-1, W-2, ✓) | убрать `Active == 0` и зажим `first`, оставить `Resolve`/фильтр `Player`; тест с умолчаниями (без `ACTIVE`, задержка 40); `_seen` в снимок |
| #145 A4 | перевыбор с `AI_FRIEND`-ведомого на игрока (A-2, ✓) | условие `follower.PlayerNumber >= 0`; строка в реестре Р15 |
| #148 R1 | статический `Decode` на потоке игры | `SoundSystem.cs:226` ёмкость `List` по `TotalSamples` из заголовка → OOM; ловить шире или ограничить; тест на внешний `catch` воркера; имя волны в журнале |
| #150 R3 | IB не переиспользуется, метрика пустая (R-1, R-2, ✓) | не вызывать `ReleaseFlat` при смене видимости; считать пересборки индексов; ключ сортировки прозрачных — по видимым граням (R-3) |
| #151 R4 | критерий < 1 КБ/кадр не достигнут (~1771 КБ) | тени (`Wallmarks.Project` каждый кадр), `RemoveAll` с замыканием, `new Instance` на экземпляр; регрессия музыки (R-4, ✓) |
| #164 D1 | таймер фазы 8 (D-1, ✓); нет решения владельца | сбрасывать начало, когда готовых не осталось; ведущего не форсировать; ручная проверка `stage59-udp.ps1` |
| #166 D3 | окно ошибки только из `Program.Fail` | необработанные исключения и закрытие сессии видны пользователю; регрессии D-2, D-3; проверка в NativeAOT |

ReviewV1: #101 и #103 — после V2 по ним ничего не сделано (`Replicator.cs:187` по-прежнему
`checked`, `_incoming` LiteNetLib без предела, rcon без бэкоффа, README предлагает игру через
интернет). #105 — coverlet нет, чек-лист 6.12–6.14 есть в `stage-6-substages.md`. #106 — симптом
устранён в `381631f`; открыт только вопрос паритета яркости воды (gathering `10166360`). Её можно
закрыть, если вынести этот вопрос в отдельную узкую задачу. #104 вне кода.

## Новые находки

### Blocker и must-fix

| ID | Серьёзность | Где | Суть | Пров. |
|---|---|---|---|---|
| W-1 | blocker | `Game.Server/Triggers.cs:654-657` | `if (Active == 0) return;` в `TriggerAiDieObject.OnRefresh` (внесено `41db9a8`). `Active` по умолчанию 0 (`:32`), у `trigger_aidie` в данных `ACTIVE` нет (`docs/levels/ancestors.md:29`, Ark_Amar 1400, Kam-Zara #1673 и др.). Оригинал `GC:1006BFC0` +492 не проверяет, код на `48c3d6a` — тоже. Ловушки для ИИ не работают нигде | ✓ |
| W-2 | must-fix | `Triggers.cs:681-684` | зажим `first = now − 20` (тот же коммит): `now − first ≤ 21`, при умолчании `ACTIVATIONDELAY` 40 урон `Suffocate` не наступает никогда. В оригинале `first` не пишется. Тесты используют `ACTIVE=1` и задержку 0 | ✓ |
| G-1 | must-fix | `tests/.../AiCombatTests.cs:361-375` | `f0e030d` удалил три `Assert` из `NpcSpawnedWithCrossbowHasNoShield`; тест проходит всегда | ✓ |
| I-1 | must-fix | `tests/.../WeaponTests.cs:1571-1595` | `AimStateIsReplicatedToTheOwnerWithoutLeakingToTheOtherClient(udp: true)` на реальных сокетах, класс без `[Collection(Udp)]`. `RuleTests.cs:301-325` сверяет с жёстким списком, а не с фактическими пользователями UDP; 13 из 14 таких файлов в коллекции | ✓ |

### Should-fix

| ID | Где | Суть | Пров. |
|---|---|---|---|
| A-1 | `Game.Server/AI/AiCore.cs:265-269` | 0x6002 для союзника вызывает `Noise(позиция)` без условий. По asm оригинала (`sub_100A2D10` → `sub_100A2C40`) шум для не-врага не поднимается. Союзники уходят с постов к игроку, получившему отрицательное отношение от сородича. Отличие не записано | код ✓ |
| N-2 | `Engine.Server/ServerNetwork.cs:1146-1222` | #129 раздвоил `WriteUpdate`: диагностическая ветка (при `UpdateWritten`) и потоковая (прод). chain-check и digest-тесты идут через диагностическую, потоковую байтово ничто не сверяет | |
| N-3 | `ServerNetwork.cs:476, 483-502` | лимит соединений с адреса сравнивает полный IPv6-адрес строкой; хост с /64 или privacy-адресами обходит его. Сессии в `Connecting` занимают слоты до `HelloWait` | |
| D-2 | `Desktop/HostLog.cs:87, 108-127` | `HostLog.WriteLine` берёт `Gate`, затем lock `SyncTextWriter`; обычный `Console.WriteLine` с другого потока — в обратном порядке. Взаимная блокировка в обработчике падения | код ✓ |
| D-3 | `HostLog.cs:46-48` | `Console.SetError(tee)`, а `tee` пишет в исходный stdout: stderr сливается в stdout, `game.err.log` в `tools/stage59-play.ps1` пуст | ✓ |
| D-4 | `Desktop/DesktopGame.cs:724-728, 1060-1065` | `try/catch` из #167 в общем `SaveScreenshot`: ошибка записи `--screenshot` даёт код 0, остаётся пустой PNG; `ScreenshotFiles.Reserve` делает до 1000 попыток на любой `IOException` прямо в `Update` | |
| G-2 | `Game.Server/CharacterObject.cs:1886-1897` | `TickPotionUse` при конфликте снимает щит и оставляет вторую руку пустой: лук без связанных стрел, автоперезарядка (`:2129-2132`) встаёт после первого выстрела. Тест #133 без стрел это скрывает | |
| G-3 | `CharacterObject.cs:2112-2126` | `PlayItemAnimation(weapon.AnimationAttack)` вызывается до проверки #135 — атака старого оружия перебивает `ANIM_EQUIP` нового; `return` пропускает автоперезарядки на этом такте; `_heldWeapon` не-лука при смене не сбрасывается | |
| G-4 | `docs/decisions.md:224` | правило «двуручное снимает и возвращает щит» (#132) и шаг назад ×0,7 (#134, сейчас в `architecture.md:1109`) отсутствуют в списке «Отличия от оригинала» | |
| G-5 | `CharacterObject.cs:37, 3277-3297` | `be3f4f1`: клинок при промахе тонких линий заметает объёмом радиуса 5 — отличие от `GC:100C4F40`, нигде не записано | |
| W-4 | `Game.Server/Checkpoint.cs:63-67` | `TriggerParty` шлёт `MSG_ACTIVATE` каждому живому герою; оригинал (`1006E8E0`) — один раз. Sanctuary #885 `CP1count2` в кооперативе срабатывает раньше, звук и вспышка дублируются | |
| E-1 | `Engine/ObjectCore.cs:96-97` | серверный флаг `WantsImpactData` (#158) — публичное поле `[Replicated]`-структуры: уходит клиентам, входит в хэш схемы протокола, хотя оригинал его не слал | ✓ |
| F-1 | `Formats/Worlds/PathLibrary.cs:259-325` | элементы с общим смещением разбираются заново: память ≈ L²/16 (4 ГБ при L = 256 КБ) → OOM мимо `catch (InvalidDataException)` в `World.Paths` | |
| F-2 | `Formats/Worlds/BspModel.cs:221-229` | ацикличность узлов не проверяется: узел с `Front` на себя → бесконечная рекурсия `PortalView.LinkFaces` (`Engine/PortalView.cs:188`) → `StackOverflowException` при загрузке мира | ✓ |
| F-3 | `Formats/Images/DxtDecoder.cs:11-12` | `EncodedSize` в `int` переполняется (131072² DXT1 → 0), mip с пустой нагрузкой проходит `ImageMip.cs:112`; дальше `new byte[w*h*4]` | |
| F-4 | `Formats/Compression/DiskCompression.cs:30-34` | «каждый выходной байт стоит хотя бы бит» неверно для LZSS (до ~300×); в данных максимум 6,55 — запас 1,22×. Корректно сжатая статичная анимация будет отвергнута. Граница: `literals + flagBits × maxMatch` | ✓ |
| I-3 | история acbfc5c, f1c2125, 597f291 | работа задач в чужих коммитах (#112 в коммите #110, #111 в #108); на acbfc5c `Reclave.slnx` ссылается на удалённые проекты — bisect ломается | |
| I-4 | `Diagnostics/Reclave.Diagnostics.csproj` | сборка едет в NativeAOT-exe игрока (`LibraryImport`, рефлексия атрибутов), но без `IsAotCompatible`; `RuleTests.cs:192` проверяет только Rendering/Audio/Formats | |
| I-5 | `Diagnostics/BinkDecoder.cs:8` | продуктовый декодер роликов (`Desktop/BinkPlayback.cs:34`) лежит в «диагностической» сборке; файлы Diagnostics объявляют типы в namespace `Reclave.Desktop` и `Reclave.XdfDump` | |
| I-6 | ссылки после #112/#113 | `analysis/gameplay/rpg.md:490`, `Engine.Client/ControlInput.cs:13`, `Game/Characters/CharacterStep.cs:16` ведут на «Выбрано пользователем» в architecture.md (уехало в decisions.md); `docs/plans/ai-world-corpus.md:266`, `ai-tick-comparison.md:13` — команды с путями к JSON, переехавшим в `docs/archive/plans/`; ~40 ссылок на удалённые скрипты в 24 планах | |

### Nit

| ID | Где | Суть |
|---|---|---|
| A-3 | `AI/AiCore.Events.cs:105-118` | `PurgeStale` квадратичен (записи × элементы) |
| A-4 | `AI/AiKnowledge.cs:195` | `Attacking()` защищает только `Ally`, оригинал — любого не-врага (нейтрал −2) |
| A-5 | `AI/AiCore.Targets.cs:13-19` | мёртвое присваивание в литеральном режиме `ObjectTarget` |
| A-6 | `AI/AiConfiguration.cs:35-36` | `CorrectEvent` обновляет кэш Skill/UseFlags безусловно |
| N-4 | `ServerNetwork.cs:470-479` | двойной Reject: «сервер полон» и «лимит адреса» одновременно |
| N-5 | `Transport/LoopbackTransport.cs:94, 110` | `ArrayPool` в Loopback против правила 4b; Transport не сканируется `RuleTests` — исключение стоит записать явно |
| N-6 | `ServerNetwork.cs:419-438` | лишний блок в `Shutdown` после #129 |
| D-5 | `Game.Client/CampaignWindow.Layout.cs:90, 184, 205` | `_layoutHasWindow` всегда true: окна X → "" → X оставляют `_gui == null` |
| D-6 | `HostLog.cs:95`, `Program.cs:66-71` | модальный `MessageBoxW` в автоматизации; `RECLAVE_NO_MESSAGEBOX` не описан |
| D-7 | `Game.Client/ClientDebrisClient.cs:43` | `new Random(RefreshTick)` — одинаковые обломки у всех вспышек такта |
| G-7 | `Rpg/RpgObjects.cs:1214-1215` | комментарий #136 в битой кодировке (UTF-8, прочитанный как cp1251) ✓ |
| G-8 | `tests/.../ItemReplaceTests.cs:24-38` | проверка `_pending` проходит и без исправления |
| G-9 | `CharacterObject.cs:2129, 2143` | устаревший `_pendingWeapon` блокирует автоперезарядку до SummonDelay |
| W-6 | `GameObject.Possession.cs:12-40`, `Triggers.cs` | `_equipmentWaitStart` и `_seen` aidie не в снимке |
| W-7 | `Triggers.cs:669-672` | запись цели, ставшей игроком, пропускается до проверки устаревания |
| F-5 | `Worlds/SplineBrush.cs:26-28, 441-444` | явный `Tessellation` до 32767 обходит предел 16 → ~13 ГБ |
| F-6 | `Surfaces/SurfaceText.cs:255-268` | `Integer` перестал принимать отрицательные и `64.0` |
| F-7 | `SurfaceText.cs:196-197`, `WorldTests.cs:222` | перепутанные doc-комментарии |
| F-8 | `Surfaces/SurfaceBinary.cs:30, 49-59` | `HashSet chain` не срабатывает никогда (читатель идёт вперёд) |
| I-8 | `Directory.Packages.props:12-14` | `Microsoft.NET.Test.Sdk` 17.14.1; обоснование «runner 2.8.2 — последний» неверно |
| I-9 | `UdpTests.cs:317`, `TestWorld.cs:487, 505` | потолки ожидания 5 с вместо плановых 30 с |
| I-10 | `Desktop/Program.cs:19-23` | WinExe без `AttachConsole`: `--help` из cmd ничего не выводит |
| I-11 | `RuleTests.cs:222-258, 389-393` | текстовые проверки csproj засчитывают закомментированные свойства |
| E-2 | `analysis/engine/physics.md` (слот 19) | `(-n,-D)` описан как поведение `GW:100A3360` без сверки |

## Что дальше

1. W-1/W-2 (#141) — до следующей тестерской сборки: регрессия видна в игре.
2. G-1 (#138), I-1 (#110) — по несколько строк.
3. Регрессии исправлений: #139 (G-6), #164 (D-1), #151 (R-4), #150 (R-1/R-2), #130 (N-1).
4. LevelViewer (#100) — последнее, что держит сборку решения красной.
5. Новые находки should-fix и nit — задачи milestone ReviewV3 (ниже).

## Задачи

Milestone ReviewV3, #175–#222, по одной
на пункт, у каждой есть план исправления. Публикационная граница и CI не заводились.

- ИИ: A-1 #175, A-3 #176, A-4 #177, A-5 #178, A-6 #179, A-7 #180.
- Сеть: N-2 #181, N-3 #182, N-4 #183, N-5 #184, N-6 #185, N-7 #186.
- Desktop и клиент: D-2 #187, D-3 #188, D-4 #189, D-5 #190, D-6 #191, D-7 #192, D-8 #193.
- Оружие и персонаж: G-2 #194, G-3 #195, G-4 #196, G-5 #197, G-7 #198, G-8 #199, G-9 #200.
- Объекты мира: W-6 #201, W-7 #202, W-8 #203.
- Formats: F-1 #204, F-2 #205, F-3 #206, F-4 #207, F-5 #208, F-6 #209, F-7 #210, F-8 #211.
- Engine: E-1 #212, E-2 #213.
- Инфраструктура: I-3 #214, I-4 #215, I-5 #216, I-6 #217, I-8 #218, I-10 #219, I-11 #220, I-12 #221.
- Рендер: R-9 #222.

Добавлены пункты, которых нет среди находок выше, — остатки закрытых задач:
- A-7 (#147): `Entries.ToArray()` и проходы `Records.Any` на такт;
- N-7 (#129): копии `Take*`, списки `Replicator` и клиента;
- D-8 (#170): общая функция фокуса проекции, сверка размера чисел;
- W-8 (#140): тест не проверяет выживание первого гнома;
- I-12 (#115): разбиение `CharacterObject.cs`;
- R-9 (#106): паритет яркости воды и XMD.

Не заведены, потому что уже отслеживаются: W-1, W-2 → #141; G-1 → #138; I-1, I-9 → #110;
W-4 и G-6/W-3 → #139; D-1/W-5 → #164; N-1 → #130; A-2 → #145; R-1…R-8 → #148, #150, #151.
