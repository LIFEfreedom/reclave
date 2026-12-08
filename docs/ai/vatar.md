# Vatar — Ватар (`Ai_Special_Vatar`)

Финальный босс светлой кампании: гигант-телепортёр с командой 1 (тёмные).
Единственный живой вариант — NPC `Ai_Special_Vatar`; ступеней L0–L3,
Challenge-вариантов и волн Survival нет (подтверждено поиском по
`Tpl_AICharacters.xrg`, `TplChallenge.xrg`, `Campaign.xrg` и census).
`template_char` и `template_paladin` — базовые шаблоны, не юниты.
`player_vatar` — тестовый игрок (тело паладина + оружие Ватара),
в проверенной переписи и данных кампании не используется; NPC-ИИ у него нет по построению.

Модель — `Models\Players\Vatar` (`players\vatar\vatar`). Свои
`Anim/Anim_Vatar.xrg` (только Hammer-слоты поверх `Anim_Default`) и
`Dialogues/Dlg_Vatar.xrg` (реплики ниже). Файлы Steam — именами,
без путей установки.

## Варианты

### Сводка: родители и ИИ

| Вариант | Родитель | AI_TYPE | Поведение |
|---|---|---|---|
| Ai_Special_Vatar | template_char | Vatar (явно) | Vatar (явно) |
| player_vatar | template_paladin | Character (насл.) | Survive (умолч.) |

Источник: `Tpl_AICharacters.xrg:3457–3507`, `TplVatar.xrg:5–16`;
слияние подтверждено `census-managed-current.json` → `Templates`
(там только `Ai_Special_Vatar`).

### Сводка: прочность и оружие

| Вариант | HP/мана | Оружие | Скорости ИИ |
|---|---|---|---|
| Ai_Special_Vatar | 3500/5000 | 4 оружия Ватара | max 10, evade 5 |
| player_vatar | 350/300 (насл.) | те же 4 | как паладин |

### Ai_Special_Vatar

Явные ключи: `character Vatar`, `team 1`, `animlist Anim_Vatar`,
`phys_width 32`, `phys_height 100`, `speed_forward/up 10`,
`ai_maxspeed 10`, `ai_evadespeed 5`, `ai_skill 85`,
`ai_type/ai_behaviour Vatar`, `ai_personality Berserker`,
`FLAGS NonPushable+noblink`. Навыки `unarmed/magic 1.0`.
Наследует из `template_char`: `AI_ACTIVATIONTIME 20`,
`ai_useflags switchweapon` (только он), `speed_jump 15`,
`deathanims 221,222,223,224,220`, `manareg 4/0.1/3`.
Тактических весов (`charge/dodge/riposte/wait/taunt/standfast/flank`)
нет — особое поведение их не потребляет (вывод).
Камерные офсеты (голова 120) — данные шасси, ИИ не использует.
Защита skin: 0.5/0.3/0.6 (плоская по всем броням — своих нет).

### player_vatar (тест, управление игроком)

Помечен комментарием `TEST PLAYER`. Наследует паладина целиком
(тело рыцаря, `team 0`, `Anim_Paladin`, `Dlg_Knight`) и добавляет
4 оружия Ватара. Своих AI-ключей нет. Ни одна `*character`-строка
кампаний (включая Steam `SvDM/SvCTF/SvTeamDM/SvCampaign`) и ни один
мир его не ссылают — в игру попасть не может. Автономного ИИ
не назначать; его бой — кадр управления игрока ([character.md]).

## Размещения в уровнях

Всего 3 объекта с ядром VATAR на 148 миров (census `CoreTypes`),
все — прямые `CLASSNAME AI_SPECIAL_VATAR` (сильнейшее доказательство).
В `VatarB.XW` и префабах (`BallistaVatar`, `tele_vatar`) ИИ нет.

| Мир | Роль | Ключевые override |
|---|---|---|
| Vatar.XW | босс финала l_m14 | awareness 2048, ON_SPAWN/DIE |
| csd07b.XW | статист ролика | Hold, слеп/глух, team −2 |
| csd08.XW | статист ролика | то же, другие реплики |

Vatar.XW (объект 45, `0,284,0`): `AI_PERSONALITY Berserker`,
`AI_REACTION 0.01`, `AI_EVENT_ON_SPAWN 0x100d;vatar;1` (неуязвимость
при появлении), `AI_EVENT_ON_DIE0 0x110;endgame;1` (объект `endgame`
в этой выгрузке не проверен), `DIALOGUE Dlg_Vatar`,
`AI_AWARENESS 2048`. Команда 1 (наследована).

csd07b/08 (объект 12, `0,340,8`): `AI_BEHAVIOUR Hold`,
`AI_PERSONALITY Normal`, `AI_SIGHT/HEARINGRANGE/FOV/AWARENESS/
MAXDISTANCE = 1`, `TEAM −2`. Семантика −2 точно не установлена;
практически юнит — говорящий реквизит: только реплики `0x100c`
(105–109 в csd07b, 112–116/118–120 в csd08) и рыки `0x31`.

`Campaign.xrg`: `l_m14` → `*map Vatar` (финал света). В 12 блоках
`survival_enemies` Ватара нет — импульсы 42/98 Survival
неприменимы (42 = `AI_AWARENESS`, [ai-behaviours.md], проверено
вызывающей стороной).

## Активация, LOD, пауза

Общее (без перепроверки): появление — [nightcrawler.md],
восприятие/память — [ai.md](../../analysis/gameplay/ai.md) (восприятие). Специфика Ватара:
`WaitSpawn` нет — активен со старта мира; слот 85 ядра
(`GC:0x10080C60`→`0x10080C40`) возвращает 0 — босс не выключается
([ai.md]). Паузы `AI_ONSTART_PAUSE` нет; сценарные захваты снимает
импульс 0. Неуязвимость — сценарная (`0x100d`, см. ниже), не ключ.
Частный случай странности #5 (`AI_TYPE` теряет `AI_ACTIVATIONTIME`)
для Ватара отдельно не проверялся.

## Восприятие и цели

Бой: `awareness 2048`, слух/зрение — умолчания 1000/500,
`reaction 0.01` (≈0 тактов задержки SPOTTED — вывод по формуле
`×40` из [ai.md]). Ролики: все радиусы 1 — слеп и глух.
Враги — чужая команда и игрок (общий механизм [ai.md]);
союзников на арене нет, скелеты-призыв — обычные NPC со своим ИИ.
Уклонения/блока/отступления у поведения 77 не зафиксировано;
`useflags` — только `switchweapon`, щита в инвентаре 0 нет,
таунт-анимации замаплены на стойку (не таунтит).

## Автомат поведения (`GC:0x10074350`, поведение 77)

Числа — из готового разбора [ai.md](../../analysis/gameplay/ai.md) (боссы) (перепроверки функций
здесь нет); диспетчер и строки подтверждены точечно: слот 6
`0x10074350`, слот 12 `0x100747A0` (там строки `ADDPOINTS`,
`PLATTFORMPOINTS`, `ONPLATTFORM`, `TELEPORTTO`, `TELEPORTTIME`,
`CLEARPOINTS`), эффекты `vat_teleffstart/end` в `0x10074C30`;
ядро типа 3, размер `0xA50`, слоты 59/66–69/74/77/85 свои.

- Бой на 120–960; ближе 190 — ближний бой (по инвентарю это
  может быть только `weapon_vatar_stomp` — факт данных; механизм
  выбора не установлен). Иначе — магия.
- Телепорт, если игрок дальше 800 дольше 20 тактов, потерян из
  виду или по таймеру `TELEPORTTIME`; точка — свободная перед
  игроком (проверка прохода 96/8/8); эффекты старта/конца/шлейфа
  (`vat_teleffstart`, `vat_teleffend`, `vatar_teltrail` — модели
  есть в мире, объект 279–280).
- Ходьба между телепортами — базовые слоты движения ядра
  (не переопределены) со скоростью 10 ([ai-navigation.md]).

## Оружие и взрывы

Все 4 — `RpgVatar.xrg`, модели невидимы, `flags aiming`,
`skill magic`, стойка `animlist:112`. Ключей `*damage` нет:
урон идёт волной взрыва. Порядок `SHOCKWAVE` — `R, сила, урон,
типы` ([effects.md]). Стартовое оружие оригинала — `vatar_homing`
(ошибка «тип-как-индекс», [ai.md]).

| Оружие | Класс/тип | Темп | Поражение |
|---|---|---|---|
| normal (t1) | summon/MAGICBALL | 1 / 0.7 | vel 15, взрыв phase3 |
| homing (t2) | spread/MAGICBALL | 4 / 3.3 | 3–5 самонав., взрыв |
| grenade (t3) | spread/MAGICBALL | 1 / 0.8 | vel 40, мина → взрыв |
| stomp (t4) | summon/VATARSTOMP | 1.5 / 0.8 | взрыв в точке |

Взрывы: `phase3` 256/50/50 (normal и мина), `homing` 230/50/25,
`stomp` 300/50/80. Самонаведение: цели — персонажи, автовыбор,
задержка старта 1, скорости 3–8. Граната: `numbounces 0`, через
`phase12` (бомба 1–3 с, `explodeontimeout`). Атаки `:134/:133/
:134/:137`; смерть `Main\Vatar:9`; `:2` атака, `:8` комбо,
`:3` стан — их же шлют ролики импульсом 5.
Мёртвые данные: `explosion_vatar_normal` (отключён), `phase1/2`
(`NOT USED`), ключи `SHOCKWAVE_RELOAD/STALL/DELAY` у stompa
движок не читает ([effects.md]), дубль оружия в `RpgWeapons.xrg`
(`weapon_vatarprojectile/homing/stomp/bomb`, строки 3264–3387)
не используется никем в копиях. `VATARTHROW` есть в строках
бинарника, в данных не используется.

## Сценарий Vatar.XW (сообщения юниту)

Все команды ниже адресованы `vatar` явно (сильное доказательство);
отправители вне выгрузки помечены. Коды — готовый разбор
([objects.md], [character.md]): `0x100c` реплика, `0x100d`
неуязвимость=P0, `0x1012` маска частей модели, `0x1011` тряска,
`0x12a` затемнение, импульсы — [ai-behaviours.md].
Полная цепочка фаз сердца/баллист (5 `PREFAB_BALLISTAVATAR`,
триггеры `bltrig/hstrig`, `VatarsHeart`) здесь не трассировалась.

- Интро `cam_vat1` (отправитель вне выгрузки): `0x1008` ролик,
  импульс 5 `Main\Vatar:8`, рык, реплики 100–102 → `cam_vat2`:
  импульс 5 `:2`, боль, затемнение 1000 мс.
- Арена (триггер Once): `ADDPOINTS tele1–12`, `PLATTFORMPOINTS
  tele1;tele4;tele4a;tele4b`, `TELEPORTTIME;2;3`; зона
  `ONPLATTFORM` (повторно). `TELEPORTTO vat_mess` (Once).
- Вход `spawn_vat` (+ `0x101a VATARSPAWN` игре — обработчика нет,
  [game.md]): призрак вкл, тряска `10,3,6`, импульс 16 (привязка
  к пути), призрак выкл, импульс 5 `:3`, импульс 0 (бой),
  щит виден, `ADDPOINTS s_t1–11`.
- Середина: `TELEPORTTO tele4b` (`str_2`, +`shield_off` и скелеты);
  `spawn_skell_tur`: `TELEPORTTO` на себя, импульс 5 `:8`,
  импульс 9 (параллельно пути), призыв скелетов, импульс 0,
  `TELEPORTTO tele9`. `ADDPOINTS up_t1–6` (верх).
- `bsprep` (отправитель вне выгрузки): прячет сердце/щит,
  `0x100d;0` (уязвимость!), себе урон 100 (импульс 7 — назначение
  100 неясно), реплика 61, `bdoor1_t_s`: `CLEARPOINTS`,
  `TELEPORTTO tele11`. Финал: `VatarAdScript` — `CLEARPOINTS`,
  `ADDPOINTS tele10–10c`, `TELEPORTTO tele9`.
- Ошибка данных оригинала: `bdoor1_t_s TIMEDMESSAGE4`
  `0x111;;120;ADDPOINTS;tele11` — пустой адресат, уходит пути
  без ИИ и не исполняется (подтверждено stage55 census
  `Resolution`). Прямой `TELEPORTTO tele11` следом работает.
- Смерть: `0x110;endgame;1`, анимация `:9`, звук `vat_death`.
  Призыва существ и фаз бессмертия у самого Ватара нет.

Диалог `Dlg_Vatar`: боль 25–26, смерть 27–30, атака 40–41,
рыки 60–61/70–71, речи 100–103/105–110/112–116/118–120
с субтитрами; номеров 104/111/117 нет (безвредно).

## Состояние ремейка (2026-10-07)

- Подключены Vatar/77, шесть команд120/0x6400, выбор ближайшего подходящего
  игрока (при равенстве — меньший слот), свободной точки и навигационная
  проверка96/8/8. Явный TELEPORTTO сохраняет приоритет.
  До190 единиц выбор stomp/самонаводящейся магии; с190 — одна из трёх магий.
  Атаки используют обычные RPG, оценку/терпение личности и паузы122/52/42.
  Stomp получает направление тела и точку2 скелета на узле10 (GC:10092DA0).
  В AiVatarTests23 случая, в эталонах DLL3020. Ресурсный стенд проверяет
  четыре автономные атаки, щиты/баллисту/bsprep и ON_DIE/endgame/0x128;1;
  полное прохождение и клиентская приёмка остаются открытыми.
  [Подробные результаты](../plans/stage-5-8-preparation.md#vatar-автономный-бой-и-сценарная-победа).
- Р15 меняет стартовое оружие: оригинал — `vatar_homing`, ремейк
  (`InitialIndex`) возьмёт первый со счётом 10 — `vatar_normal`
  ([синтетический тест стартового выбора](../../tests/Reclave.Engine.Tests/AiVatarTests.cs),
  `SyntheticWeaponOrderStartsWithNormalInsteadOfTheHomingItemTypeAsIndex`).
- Роликовые override Hold/team−2 проверены на csd07b/csd08;
  особые команды не запускают телепорт у этих экземпляров.
- К сохранению/исправлению по Р15: битый `ADDPOINTS tele11`
  (данные уровня — решать владельцу уровня); мёртвые ключи
  stompa и неиспользуемые взрывы/дубль оружия действий
  не требуют.

## Проверочные сценарии (предложены; не запускались)

1. Исходно: старт Vatar.XW. Триггер: появление. Ожидание: экипирован
   `vatar_homing`; входящий урон 0 (`0x100d;1`).
2. Исходно: игрок за триггером арены. Триггер: 20+ тактов дальше
   800. Ожидание: телепорт со шлейфом в точку перед игроком.
3. Исходно: бой. Триггер: дистанция < 190. Ожидание: ближняя атака
   (stomp, волна 300/50/80), иначе залпы магии 120–960.
4. Исходно: залп homing. Триггер: атака. Ожидание: 3–5 снарядов,
   доводка на персонажей после 1 с.
5. Исходно: `bsprep`. Триггер: скрипт сердца. Ожидание: щит скрыт,
   `0x100d;0`, урон проходит, реплика 61.
6. Исходно: csd07b/08. Триггер: любой шум игрока. Ожидание: Vatar
   на Hold, SPOTTED нет, только реплики по таймлайну.
7. Исходно: смерть Ватара. Триггер: HP 0. Ожидание: анимация `:9`,
   `0x110;endgame;1`.
8. Исходно: `bdoor1_t_s`. Триггер: таймлайн. Ожидание: `ADDPOINTS
   tele11` с пустым адресатом — тихий no-op, `TELEPORTTO tele11`
   срабатывает.

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg` `Ai_Special_Vatar` (3457–3507),
  `TplCharacters.xrg` `template_char` (1–73), `TplVatar.xrg`
  `player_vatar`/снаряды/взрывы, `RpgVatar.xrg` 4 оружия,
  `RpgWeapons.xrg` устаревший дубль (3264–3387),
  `Campaign.xrg` `l_m14` (743–758), Survival (960–1169).
  Локальные копии: ../../analysis/work/muse-units/registry/.
- Миры: `Worlds/Vatar.XW`, `VatarB.XW`, `csd07b/csd08.XW`,
  `Worlds/Prefab/BallistaVatar.XW`, `tele_vatar.xw` (+ `registry/
  TplPrefabs.xrg` `prefab_ballistavatar/prefab_tele_vatar`),
  `Models/Players/Vatar`, `Anim/Anim_Vatar.xrg`,
  `Dialogues/Dlg_Vatar.xrg` (Steam, именами).
- Census: ../../analysis/work/ai/census-managed-current.json
  (`CoreTypes VATAR:3`, `Behaviours VATAR:1`, `Templates`, ключи
  миров); ../../analysis/work/muse-units/worlds/vatar.json
  (размещения и скрипты); ../../analysis/work/ai/stage55/
  stage55-census-managed-delivery.json (34 команды `0x111`, классы
  обработчиков 35/11/34).
- Декомпилят (точечно, самостоятельно):
  ../../analysis/work/ida/GameClasses.dll.strings.tsv
  (2859–2868, 3956, 3968), .funcs.tsv (2833, 2841–2843),
  .vtables.tsv (199, 219, 273–274). Адреса: поведение слот 6
  `GC:0x10074350`, слот 12 `GC:0x100747A0`, телепорт
  `GC:0x10074C30`, такт `GC:0x10072C70`, ядро слот 11
  `GC:0x10080C30`, слот 85 `GC:0x10080C40`.
- Готовые разборы (без перепроверки):
  [nightcrawler.md](nightcrawler.md) (общее ядро),
  [dragon.md](dragon.md) (рельсы/оружие босса),
  ../../analysis/gameplay/ai.md (боссы, оружие, восприятие),
  ../../analysis/gameplay/ai-behaviours.md (импульсы 0/5/7/9/15/
  16/42/120), ../../analysis/gameplay/character.md (сообщения
  `0x1008/0x100c/0x100d/0x1011/0x1039`, `TEAM`),
  ../../analysis/gameplay/effects.md (`SHOCKWAVE`, взрывы),
  ../../analysis/gameplay/rpg.md (summon, урон),
  ../../analysis/gameplay/game.md (`0x12a`, `0x101a` без
  обработчика, Survival), ../../analysis/gameplay/objects.md
  (`0x110/0x111/0x1012`, префабы), ../../analysis/gameplay/
  ai-navigation.md (движение).
- Ремейк (статика):
  ../../src/Reclave.Game.Server/AI/AiConfiguration.cs (13),
  ../../src/Reclave.Game.Server/AI/AiWeaponRules.cs (19, 28).

[character.md]: ../../analysis/gameplay/character.md
[ai.md]: ../../analysis/gameplay/ai.md
[ai-behaviours.md]: ../../analysis/gameplay/ai-behaviours.md
[ai-navigation.md]: ../../analysis/gameplay/ai-navigation.md
[effects.md]: ../../analysis/gameplay/effects.md
[objects.md]: ../../analysis/gameplay/objects.md
[game.md]: ../../analysis/gameplay/game.md
[nightcrawler.md]: nightcrawler.md
[dragon.md]: dragon.md
