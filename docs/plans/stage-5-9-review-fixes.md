# Исправления ревью шагов 5.9.6 и 5.9.7

Дата: 2026-10-10. База: `bed1d2f6285ee2d3cd67e73bbe199b3f908a2f88`.
Исправлены замечания [ревью 5.9.6](../review/stage-5-9-6-review.md) и
[ревью 5.9.7](../review/stage-5-9-7-review.md). Исходные отчёты ревью сохранены.
Правки зафиксированы по указанию пользователя 2026-10-10 и готовы к повторному ревью;
приёмка, push и закрытие задач не заявляются.

## Соответствие находкам

| Находка | Исправление / свидетельство |
|---|---|
| 5.9.7 R1 | [Черновик №4](stage-5-9-r15-audit.md#черновик-комментария-для-4) описывает goal +72 → requestStart +60; 71 354 совпадения относятся к исправленному коду оригинала под эмулятором, 13 проб — к историческому запуску 5.3 |
| 5.9.7 R2 | [AiVatarTests](../../tests/Reclave.Engine.Tests/AiVatarTests.cs): особый выбор ITEMTYPE при недоступном соседнем элементе, начальное normal (тип 1) на порядке RpgVatar. [AiDurzuTests](../../tests/Reclave.Engine.Tests/AiDurzuTests.cs): командный выбор типа 42 при индексе 0. Пробы vatar-type, durzu-type, vatar-initial пойманы |
| 5.9.7 R3 | [AiDragonTests](../../tests/Reclave.Engine.Tests/AiDragonTests.cs): pitch меняется при неизменном yaw, поворот продолжается после первых тактов. Проба dragon-pitch поймана |
| 5.9.7 R4 | В [реестр](stage-5-9-r15-ledger.md#дополнения-к-первоначальному-реестру) внесены Flyer, fs без истории и sof; решение sof и реализация описаны ниже |
| 5.9.7 R5 | [rpg-check](../../tools/Reclave.XdfDump/Program.Rpg.cs) дополнительно создаёт RPG всех player_* и печатает отказы по шаблонам; ошибка RPG/инвентаря даёт ненулевой выход. Исправлены исторические итоги 5.1: алиас молота добавлен в 5.9.7, прежняя проверка игрока не охватывала |
| 5.9.7 R6 | [Исходный отчёт](stage-5-9-r15-audit.md#покрытие-и-происхождение-свидетельств) больше не приписывает старому runner отдельный базовый запуск перед каждой пробой. Новые 10 проб записывают базовый запуск и хеш файла теста |
| 5.9.7 R7 | [rpg.md](../../analysis/gameplay/rpg.md#открытые-вопросы): обе регенерации складываются, период RATE + 1; ранние разделы и открытый вопрос согласованы. Реестр ссылается на этот вывод и [аудит писателей Dragon +133](../ai/dragon.md#странности-оригинала-и-р15), где запись 1 в просмотренном коде не найдена |
| 5.9.6 R1 | [DeliveryCensusTests](../../tests/Reclave.Engine.Tests/DeliveryCensusTests.cs) проверяет умолчание Character. [Ресурсная сверка](../../tools/Reclave.XdfDump/Program.Remainders.cs) закрепляет точные 13 пар мир/ключ, включая Wilderness_II / 81.0, и число 61 рассказчик. Проба census-default ловится тестом и инструментом |
| 5.9.6 R2 | В [отчёте остатков](stage-5-9-remainders.md) есть отдельная строка для каждого из девяти классов; смена мира/транзит назначены [этапу 6](stage-6-remainders.md), порталы/зеркала и пока неизвестный Model_Target — [этапу 7](stage-7-remainders.md). Четыре исключённых класса подтверждены решением 5.2 и ресурсной сверкой |
| 5.9.6 R3 | Исправлены Mines_of_Ungard, Iellon_Outpost_D (направление #313 → #475), Divided_City, Tolvfors и итог 5.1 в architecture.md. Историческое решение о USE сохранено с пометкой об отмене в 5.9.6 |
| 5.9.6 R4 | Удалена устаревшая пометка stage 3 в [CharacterObject.OnMessage](../../src/Reclave.Game.Server/CharacterObject.cs) |
| 5.9.6 R5 | Отчёт остатков указывает реальные коммиты: 59b404f для исправлений шага 5, be7e6aa для шага 6; новые правки отделены от той истории |

## Решение по sof и поведение частиц

Пользователь 2026-10-10 выбрал **повторить отладочный показ оригинала**.
При переполнении MP и установленном sof [ParticlesModel](../../src/Reclave.Rendering/Particles/ParticlesModel.cs)
выбирает встроенную поверхность 0; без переполнения или без sof используется обычная поверхность.
Кеш учитывает имя поверхности, поэтому снятие переполнения возвращает обычный материал
даже при неизменном поставщике материалов.

Источник: MXR `10025A90` разрешает номер поверхности; `100266D0` создаёт до загрузки
контейнеров поверхность `$$$DEFAULT$$$`, слой с текстурой `SPECIAL_DEFAULTSURF`.
[SurfaceLibrary](../../src/Reclave.Rendering/SurfaceLibrary.cs) создаёт её тем же способом
с нулевыми флагами и непрозрачным слоем. Проверка фиксирует имя, текстуру, RasterMode.Replace
и DepthFunction.LessEqual. Три случая проверяют сочетания sof/MP и возврат материала.
Это сохранение выбранного поведения; баланс, ресурсы и предел MP не меняются.

Для fs без истории сохранено безопасное поведение: частицы остаются, альфа совпадает
с системой без fs. Отрицательная проба применяет затухание по пустой истории и ломает
проверку альфы. Она проверяет защиту, не выдаётся за запуск исходного падения DLL.
Защита Flyer от нулевой дистанции/неположительного предела уже была реализована;
её существующий тест и свежая отрицательная проба теперь записаны в реестре.

## Отрицательные пробы

Каждая проба запущена в Release после собственного зелёного базового теста.
У всех 10: baseline_exit = 0, mutation_exit = 1, есть упавшее утверждение, ошибок
компиляции и пустых выборок нет. Исходник восстановлен побайтно в finally.
[Манифест](../../analysis/work/stage59/review-fixes/mutations.json) содержит команду,
упавшие тесты, хеши исходника до/после/под мутацией, хеш теста, коды выхода и время UTC.

| Проба | Изменение | Свидетельство |
|---|---|---|
| vatar-type | Weapons[type] вместо поиска по ITEMTYPE | [база](../../analysis/work/stage59/review-fixes/vatar-type-baseline.log), [падение](../../analysis/work/stage59/review-fixes/vatar-type.log) |
| durzu-type | В команду уходит индекс вместо ITEMTYPE | [база](../../analysis/work/stage59/review-fixes/durzu-type-baseline.log), [падение](../../analysis/work/stage59/review-fixes/durzu-type.log) |
| vatar-initial | Общий стартовый выбор принимает индекс вместо типа | [база](../../analysis/work/stage59/review-fixes/vatar-initial-baseline.log), [падение](../../analysis/work/stage59/review-fixes/vatar-initial.log) |
| dragon-pitch | Условие обновления цели поворота проверяет только yaw | [база](../../analysis/work/stage59/review-fixes/dragon-pitch-baseline.log), [падение](../../analysis/work/stage59/review-fixes/dragon-pitch.log) |
| flyer-degenerate | Удалена защита вырожденного расчёта скорости | [база](../../analysis/work/stage59/review-fixes/flyer-degenerate-baseline.log), [падение](../../analysis/work/stage59/review-fixes/flyer-degenerate.log) |
| fs-history | Отсутствующая история заменяется пустой и участвует в затухании | [база](../../analysis/work/stage59/review-fixes/fs-history-baseline.log), [падение](../../analysis/work/stage59/review-fixes/fs-history.log) |
| sof-surface | При переполнении всегда выбирается обычная поверхность | [база](../../analysis/work/stage59/review-fixes/sof-surface-baseline.log), [падение](../../analysis/work/stage59/review-fixes/sof-surface.log) |
| sof-cache | Смена поверхности не обновляет кеш материала | [база](../../analysis/work/stage59/review-fixes/sof-cache-baseline.log), [падение](../../analysis/work/stage59/review-fixes/sof-cache.log) |
| census-default | Маска Character по умолчанию заменена на Use | [база](../../analysis/work/stage59/review-fixes/census-default-baseline.log), [падение](../../analysis/work/stage59/review-fixes/census-default.log); [инструмент](../../analysis/work/stage59/review-fixes/census-default-resource.log) выходит с кодом 2 и сообщает изменение набора 13 триггеров |
| player-hammer | Удалён алиас молота бомбардира | [база](../../analysis/work/stage59/review-fixes/player-hammer-baseline.log), [падение](../../analysis/work/stage59/review-fixes/player-hammer.log); [rpg-check](../../analysis/work/stage59/review-fixes/player-hammer-resource.log) выходит с кодом 1, четыре варианта Bombardier отмечены failed |

Это 10 свежих проб исправлений ревью. Исходные 67 и исторические 33 журнала остаются
свидетельствами прежнего аудита; здесь их повторный запуск не заявляется.
Однократные скрипты, журналы, выгрузки ресурсов и бинарники лежат в игнорируемом analysis/work.

## Полная проверка после восстановления

Debug и Release: **по 1 766 тестов** (1 637 Engine + 121 Formats + 8 Generators),
0 падений, 0 пропусков. Добавлены 10 случаев к исходным 1 756.
Сборки решения с -warnaserror: обе конфигурации, 0 предупреждений / 0 ошибок.
Release Native AOT win-x64 игры и инструмента опубликованы успешно, также 0/0.

Журналы: [Debug сборка](../../analysis/work/stage59/review-fixes/verification/build-Debug.log),
[Release сборка](../../analysis/work/stage59/review-fixes/verification/build-Release.log),
[Debug тесты](../../analysis/work/stage59/review-fixes/verification/tests-Debug.log),
[Release тесты](../../analysis/work/stage59/review-fixes/verification/tests-Release.log),
[AOT игра](../../analysis/work/stage59/review-fixes/verification/aot-game.log),
[AOT инструмент](../../analysis/work/stage59/review-fixes/verification/aot-tool.log).

Первый вызов публикации с глобальным -p:PublishAot=true отказал: NETSDK1207 у netstandard-генератора.
Настройка уже задана в csproj исполняемых проектов; после удаления глобального параметра
публикация прошла. [Первоначальный журнал](../../analysis/work/stage59/review-fixes/verification/aot-game-initial-failed.log)
сохранён и не засчитывается как успешная сборка.

Полные SHA-256 Native AOT:

- игра: `c0992b87705c34addf7877a2bc009ad52e717623c63e3d3ee402a5dff4062c37`;
- инструмент: `c452fed79e5ef299c56da0fc4dc89dcfd959f120808e14b1e062f2281b0cc7ea`.

[Манифест артефактов](../../analysis/work/stage59/review-fixes/verification/artifacts.json)
фиксирует хеши и времена UTC. Эти бинарники использованы в свежих native-проверках ниже.

## Проверки установленных ресурсов

Managed Release и новый Native AOT проверены на установленной игре без изменений ресурсов:

- rpg-check: 148 миров без ошибок, 329/297 RPG-шаблонов, 1 052 NPC, 688 предметов;
  дополнительно **55/55 player_***, failed = 0. Прежние ожидаемые отказы enchantment,
  grappler и абстрактных шаблонов остаются видимы: [managed](../../analysis/work/stage59/review-fixes/verification/rpg-check-managed.log),
  [native](../../analysis/work/stage59/review-fixes/verification/rpg-check-native.log).
- spawn-check --remainders: **13/13 контактных триггеров, 61/61 рассказчиков, 2 130 реплик**:
  [managed](../../analysis/work/stage59/review-fixes/verification/remainders-managed.log),
  [native](../../analysis/work/stage59/review-fixes/verification/remainders-native.log).
  JSON совпадают побайтно с прежним результатом 5.9.6:
  `e6adf139c51dad5203cfbb3140eeb19cf61d5e9088032f4f0eefd0de49a128e7`.
- effect-check: **336 шаблонов / 146 цепочек**, 0 неразрешённых;
  прежние 3 известных отсутствующих эффекта и 2 мёртвых сохранены:
  [managed](../../analysis/work/stage59/review-fixes/verification/effect-check-managed.log),
  [native](../../analysis/work/stage59/review-fixes/verification/effect-check-native.log).

Вывод о четырёх исключённых классах опирается на [разбор и решение 5.2, строка 25](stage-5-2-projectiles.md).
Ресурсная сверка не встречает их в проверяемых цепочках. Наличие старых шаблонов
projectile_firebolt/hefirebolt и projectile_minddagger в TplEffects не скрывается:
оно само по себе не означает использование классами кампании. Список классов effect-check
ограничен поддерживаемым объёмом, поэтому его отсутствие в этом списке отдельно не доказывает мёртвость.
Model_Target остаётся явно неизвестным с задачей этапа 7, а не объявляется мёртвым.

Новые игровые/сетевые маршруты и визуальное сравнение sof с оригиналом не выполнялись;
ручное прохождение и оценка картинки остаются шагам 8–9. Прежние UDP/presentation-прогоны
из отчёта 5.9.6 сохраняют свои даты и сборки; за свежие проверки этой правки не выдаются.
