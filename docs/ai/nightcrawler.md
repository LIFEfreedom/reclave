# Nightcrawler (ночной ползун)

Монстр ближнего боя с командой −1 (монстры). Все живые варианты — только NPC
под ИИ; игровых (player) и Challenge-вариантов нет: в `TplChallenge.xrg`,
`TplVatar.xrg`, `RpgVatar.xrg` упоминаний нет (подтверждено поиском).
`template_wolfrider` и `template_char` — базовые шаблоны, не юниты.

Модель — `Models\Players\NightCrawler`: `NightCrawler.xmd` (L0/L1),
`NightCrawlerS.xmd` (Small). Своего списка анимаций нет — наследуется
`Anim_Wolfrider` от `template_wolfrider` (в `Anim/` нет `Anim_Nightcrawler`).
Реплики — `Dialogues\Dlg_Nightcrawler.xrg`: боль 25–26, смерть 27,
атака 40–41, idle/detect/spot/charge/taunt/afraid/surprised 60–66.

## Варианты

### Сводка: родители и ИИ

| Вариант | Родитель | AI_TYPE | Поведение |
|---|---|---|---|
| L0 | template_wolfrider | Character (насл.) | Explore (явно) |
| L1 | template_wolfrider | Character (насл.) | Explore (явно) |
| CloseTargeted | Ai_NightCrawler_L0 | Character (насл.) | Explore (насл.) |
| SpiritSpawn | Ai_Nightcrawler_L0 | Character (насл.) | Explore (насл.) |
| Small_L0 | template_wolfrider | Character (насл.) | Survive (умолч.) |

Источник: `Tpl_AICharacters.xrg`, блоки `Ai_Nightcrawler_*`;
слияние подтверждено `census-managed-current.json` → `Templates`.

### Сводка: прочность и оружие

| Вариант | HP | Оружие | Урон за удар |
|---|---|---|---|
| L0 | 50 | nightcrawler, 25 | 17.5 (×0.7) |
| L1 | 100 | nightcrawler, 25 | 50 (×2.0) |
| CloseTargeted | 50 (насл.) | nightcrawler (насл.) | 17.5 |
| SpiritSpawn | 100 | nightcrawler, 25 | 37.5 (×1.5) |
| Small_L0 | 30 | smallnightcrawler, 10 | 5 (×0.5) |

Урон = `DAMAGE × skill` (`SKILL f → f·256`, `SendDamage × skill/256`,
`GC:0x100D3390`). Тип `unarmed+blockable`, блокируется щитом.

### Ai_Nightcrawler_L0

База линейки. HP 50, `skill_unarmed 0.7`, команда −1 (монстры).
Скорости ИИ: `evade/max 8.5`; бег персонажа 8 (насл. `template_char`),
прыжок 18. Веса приёмов: `charge 20`, `flank 15`, остальное 0.
`ai_skill 50` (явно, равно умолчания). Зрение/слух/рассудок — умолчания
50/50/50. Единственный вариант с расставленными инстансами L0 (10 шт).

### Ai_Nightcrawler_L1

Усиление L0: HP 100, `skill_unarmed 2.0`, скорости 11/11. Остальное
как L0. Самый массовый вариант: 30 уникальных расстановок (+21 в
копии мира). Поведение и личность — как L0.

### AI_NightCrawler_CloseTargeted

Наследник L0 с одним ключом: `MaxTargetingDistance 128` (умолчание
20000). Ключ ограничивает дальность захвата цели носителем ключа:
автонаведение цепляет такого ползуна только в радиусе 128
(`GC:0x1014DB70`/`GC:0x1014E650`). В просмотренных мирах не расставлен
(поиск по `worlds/*.json` — 0; размещение в непокрытых мирах —
не установлено).

### AI_Nightcrawler_SpiritSpawn

Наследник L0: HP 100, `skill_unarmed 1.5`, пустой `spawn_anim`,
`spawn_sound forc_magicc05b`, `spawn_effect_center Spawn01`, пустой
`spawn_effect_ground`. Вывод: звук и эффект появления, скорее всего,
не играют — они звучат только вместе со `SPAWN_ANIM` (`GC:0x101462A0`).
Не расставлен (та же оговорка, что у CloseTargeted). Отдельного
механизма призыва духов в данных не найдено.

### Ai_Nightcrawler_Small_L0

Наследник напрямую `template_wolfrider` (не L0!): модель `nightcrawlers`,
HP 30, оружие 10, `skill_unarmed 0.5`. Скорости 5/4 — самые низкие.
Веса: `charge 30`, `flank 8`, остальное 0. `ai_skill 30`.
Ключа `ai_behaviour` нет → поведение по умолчанию Survive
(подтверждено census: `Behaviour: Survive` без ключа).
Коллизия — общая `template_char` (13/28/56), отдельного узкого бокса
нет. 7 уникальных расстановок.

## Общее поведение (движок) и числа юнита

- **Появление.** `FLAGS WaitSpawn` у всех расставленных инстансов,
  кроме `start_nc` ×2 (`Mansion_of_Dreams_I` 364/365) — те живут с
  загрузки уровня. Появление — сообщением `0x100B` (`GC:0x101462A0`);
  P0 < 0 блокирует, P0 0 и 1 оба будят (проверено в декомпиляте:
  `case 4107` в `OnMessage`). Различие P0 0/1 для персонажей —
  не установлено. Неактивный NPC пропускает тик целиком.
- **Активация/LOD.** Общие: радиус пробуждения
  `max(awareness, sight, hearing, 1024)` = 1024; `AI_ACTIVATIONTIME 20`
  (насл.); состояния 0–4, слот 84 `GC:0x100AD070`, гашение `GC:0x100AD210`.
  Урон и импульс 0 будят (→ 2). LOD 0–3 общий; при LOD ≤ 1 мирные стоят,
  Engage держит оборону.
- **Токены.** Очередь погони — 3 на мир, ближнего боя — 3
  (`Sv.xrg`: `ai_numpursuits 3`, `ai_nummelee 2` + 1). Критично для
  ползуна: Explore ходит только с токеном погони; без него стоит.
  Одновременно дерутся ≤ 3 врагов.
- **Восприятие.** База знаний, SPOTTED с задержкой `AI_REACTION`, память
  100 тактов; зрение: `d < range·min(f,1)`, бросок
  `100·SIGHT²/d²·(0.5)·f`, FOV 135, LOS (`GC:0x100A8E60`). Числа юнита:
  по умолчанию 50/50/50, дальности 1000/500, awareness 48.
  Исключения: `BigCrawler` 100/100/100 (рассудок → всегда верный
  поворот на шум: `100²/5000`), `SmallCrawl1` 25/25/25,
  `SmallCrawl1` skill 10, `BigCrawler` skill 35.
- **Отношение.** Команда шаблона −1: враги — все, кроме −1
  (`GC:0x100A2C40`). Но 4 инстанса `ancestors.XW` явно `TEAM 1`: их
  враги — все, кроме команды 1 и −2. То есть те же шаблоны в разных
  мирах воюют с разным составом. Ранг по умолчанию 255: FollowCheck
  ведёт только за игроком своей команды.
- **Цель.** Engage: ближайший замеченный персонаж другой команды,
  переоценка каждые 10 тактов (`GC:0x10079FD0`, `GC:0x1007A130`).
  Известная ошибка оригинала: невидимая принудительная цель вызывает
  переключение каждый такт (чинится Р15, «Поведения 7»).
- **Каркас мирного такта.** Бой → расследование → своя логика. Шум:
  таймер `+1100·(4/5/6)`; расследование — поворот к шуму (шанс
  `REASONING²/5000`), звук DETECT, затем подведение Explore на
  `5·(терпение+20)` тактов. Терпение: Berserker 0–49, Sneaker 50–100,
  Normal 25–100.

## Поведения и личности у этого юнита

Ползун — штатное Explore-существо: 57 из 61 Explore всех уровней —
этот шаблон (подсчёт `ai-behaviours.md`, сходится с 57 Explore-инстансов
в `nightcrawler.json` с учётом копии мира).

- **Explore** (`GC:0x1007C2D0`): блуждание как Survive (Wander 400/200,
  `GC:0x1007F320`), скорость `max(0.75·walk, idlespeed)`, только с
  токеном погони. Бой — через личность (`CreateCombat`, слот 8).
- **Survive** (`GC:0x1007FA80`): у Small по умолчанию и у `roof_nc`
  (явно). Блуждание, дрейф курса, взгляд; при бое W сбрасывается.
- **Engage** (`GC:0x1007A9A0`): явно у `SmallCrawl1`, `start_nc` ×2,
  `nihgta`. Ближний бой: нужен токен ближнего боя + подтверждение
  погони; без токена — WAIT (раненый — STANDFAST).
- **Личности.** В шаблонах личности нет (умолчание Normal). По уровням:
  Berserker — 31 инстанс (все `ancestors` кроме одного, весь
  `Mansion_I`, почти весь `Mansion_II`); Sneaker — 1 (`SmallCrawl2`);
  Normal (по умолчанию) — `Celadia` ×6, `Celenheim`, `Mines` ×6,
  `snc04_ch`, `new_sew2`. Berserker (`GC:0x1009E0F0`): всегда Engage,
  никогда не уклоняется, не блокирует. Sneaker (`GC:0x1009E1B0`):
  Ambush/Engage/Avoid по обстановке — единственный ползун, способный
  отходить в Avoid; при его Survive-распорядке это даёт связку
  «блуждание → засада/бой/бегство».
- **Приёмы.** Веса L0/L1 (20/15/0/0/0/0) и Small (30/8/0…): случайно
  выбираются только CHARGE и FLANK; WAIT/DODGE/RIPOSTE/STANDFAST —
  лишь как вынужденные (нет токена, ранение, LOD). Переоценка приёма
  при SKILL 50 — каждые ~12 тактов (расчёт по формуле; вдвое чаще
  в WAIT). CHARGE: отскок после удара 48+r·16 за 20 тактов, пауза
  10–20. FLANK: шаги `2·скорость+17` без поиска пути. Уклонение —
  слот 45 `GC:0x100AA810` (Berserker в него не входит).
- **Таунт.** `ai_tauntchance 0` у всех шаблонов → случайных насмешек
  в WAIT нет (звук taunt 64 в диалоге есть, но шанс нулевой).
- **Блок.** Нет щита, Berserker не блокирует; Normal/Sneaker блокируют
  «как Normal» только при щите — то есть фактически никто.
- **Застревание.** Общее: погоня — режим обхода со сбросом раз в
  100 тактов; путь не найден — Wander заново. Своих антистаков нет.

## Бой, урон, смерть

- **Атака.** Безоружный взмах `GC:0x100C5670`: бокс полуразмером 8
  вокруг `ATTACHPOINT` (окно анимации не проверяется). Дальность для
  ИИ (`MELEE_UNARMED_SMALL`, `GC:0x10093140`): max = полширины цели
  + 64, min = + 24; в зоне — бросок с вероятностью `SKILL²/10⁴`
  (0.25 при SKILL 50; 0.01 у `SmallCrawl1` со SKILL 10). Анимация удара
  `melee_attack0 animlist:51` (из `Anim_Wolfrider`), комбо нет
  (один удар, `MELEE_NUMBASIC` по умолчанию). Один взмах — не более
  одного персонажа; повтор по нему же — через 10 тиков.
- **Эффект.** `damage_effect attach_hit_clawburn` у обоих штатных
  оружий; звуки `mel_swing04`, `IMP_FSH`/`IMP_GRND02`.
- **Входящий урон.** Таблицы шаблона: защита 0.5 от
  Slash/Crush/Hack/Stab/Unarmed на любой броне, 0.3 от Magic/Summon;
  голова ×2 от стихий/снайпера, ноги ×0.25, руки ×0.5. Формула
  `F = DF·(1−min PF)` (`GC:0x1014CF30`). Оглушение в `wait`, реплики
  боли 25/26, пауза 30 тактов.
- **Смерть** (`GC:0x1014FC80`): анимация из `DEATHANIMS` (насл.),
  реплика 27, труп удаляется через 400 тиков (`keepbody` нет),
  сообщение `0x12B`. `ON_DIE`: `ancestors` → `0x110;Pickups1EP;2`,
  `NCFIN_ch` → `0x110;Mack_end;1`.
- **Самолечение/призыв.** Нет. `ON_INJURED → 0x111;себе;0` у
  `BigCrawler` ×2, `start_nc` (364), `roof_nc`, `nihgta`: импульс 0 =
  сброс сценарного блока + активация (состояние 2). Урон и так будит,
  так что эффект — в основном сброс блока.

## Места в уровнях и сценарии

Присутствие подтверждено цепочками шаблонов (`TemplateChain`) — сильная
степень. Связки триггеров — по именам (`TARGETNAME`), средняя степень:
стартовые триггеры части путей в выборку не попали (не установлено).

- **ancestors.XW** (арена, 4 шт.): `BigCrawler` + `SmallCrawl1/2` —
  первая волна, `BigCrawler2` — вторая (спавн триггером 141:
  `0x100B;BigCrawler2;0`). Путь-контроллер `CrawlerCtrl` по таймеру
  спавнит тройку, открывает ворота, запускает их пути. Пути 190/191
  шлют follow-импульсы (1 = режим 0 «морковка», 3 = режим 1) и
  отпускают (импульс 0) через 4 с; звуки `nc_special03a/10a`.
  Квирк данных (подтверждено): оба пути названы `SmallCrawl1EP`, а
  сообщение `0x110;SmallCrawl2EP;1` уходит в никуда; оба пути реально
  стартуют, т.к. доставка по имени — всем носителям (`objects.md`).
- **Celadia_Village_D/L** (6 шт.): камео-пролёты. Путь спавнит
  (`0x100B`), цепляет follow (импульсы 1/3/8), затем либо отпускает,
  либо уничтожает (`0x30`) через ~1–2 с. `flnc_ep`: follow и release
  в одну секунду 0 — следование фактически отменено. `NCFIN_ch`:
  250 HP (оверрайд), release через 0.8 с + звук `nc_special04a` +
  снос сигнальных триггеров — мини-босс сцены. Стартовые триггеры
  путей — не установлены (вне выборки).
- **Celenheim.XW** (1 шт.): `hatchet_sn` (L1) спавнится триггером 339
  по `Use` с ключом `pickup_key_wood` (+ `0x110;hatchet_sd;1`).
- **Mansion_of_Dreams_I** (4 шт.): `start_nc` ×2 живут с загрузки
  (Engage+Berserker, без WaitSpawn); триггер 375 шлёт им импульс 0
  (релиз). `roof_nc` (Survive+Berserker+WaitSpawn) — триггер 598.
  `nihgta` (Engage) спавнится путём `goblin_ep3` (t=0).
- **Mansion_of_Dreams_II** (26 шт., есть копия мира с тем же): стаи
  `snc01–04_ch`, `ncgang_ch` ×6, канализация `new_sew*`. Спавн —
  одноразовыми Player-триггерами (`0x100B`, `Once`); звук
  `nc_special09a` (триггер 562); триггер 586 добивает `new_sew01`
  (`0x30`) при спавне `new_sew02`. Кто стартует путь `snc02_ep` —
  не установлено. Два инстанса без личности (`snc04_ch`, `new_sew2`)
  остаются Normal — единственные Normal среди Berserker-стаи.
- **Mines_of_Ungard** (6 шт., Normal): `nc_ch1/2` — путь `nc_ep1`
  (спавн + follow 1 с + release); `nc_ch3–6` — Player-триггеры.

## Отличия ремейка, ошибки оригинала, Р15

Статический вывод (рантайм не запускался; наличие функции ≠ parity).

- **Ремейк структурно готов.** `AiCore.Behaviours.cs` — Explore/
  Survive/Engage; `AiCombatRules.cs`, `AiCore.Combat.cs` — все 5
  личностей. Своего кода ползуна нет (поиск по `src/` — 0; поведение
  задаётся данными). Проверка на ползуне не проводилась.
- **HITRADUIS (ошибка, чинится Р15).** Код читает `HITRADUIS`, данные
  пишут `HITRADIUS` → бокс кулака всегда 8 (`GC:0x100C5670`). Прямое
  влияние: `weapon_unarmed_big` (`BigCrawler`) с радиусом 25 бьёт как
  8. Ремейк читает `HITRADIUS` (план `stage-5-1-rpg-melee.md`, п.2) →
  `BigCrawler` станет заметно опаснее. Подтверждено данными+кодом.
- **Токен Explore (ошибка, чинится Р15).** Оригинал отпускает токен
  погони при смене/создании маршрута Explore («Поведения 8»). Ползун —
  57/61 Explore-существ, страдает сильнее всех. Ремейк сохраняет токен.
- **Выбор оружия (ошибки, чинятся Р15).** Тип-как-индекс и наименьший
  тип («Ядро 2/3»): для однопушечных ползунов эффект нулевой, но с
  `BigCrawler` (замена `ITEM0`) выбор остаётся корректным.
- **Память DETECTED (ошибка, чинится Р15).** Проверка бита `0x10`
  вместо `0x80` («Ядро 6», векторы хранят оригинал). Влияет на всех.
- **Переключение принудительной цели (ошибка, чинится Р15).**
  «Поведения 7»: невидимая цель дёргается каждый такт. Ползуны
  принудительных целей не получают (импульсы 112–117 не используются).
- **Сохранённые странности.** Нет упреждения цели; `AI_NUMMELEE+1`;
  задержанный SPOTTED и правила LOST; `MAXTARGETINGDISTANCE` 128 у
  CloseTargeted; пустой `spawn_anim` у SpiritSpawn (звук/эффект,
  видимо, молчат — вывод); общий `PHYS_STEPSIZE` 23.5 не действует
  (движение пишет 12.5); Small делит коллизию со взрослым.
- **Квирки данных (не чинить молча).** Двойное имя `SmallCrawl1EP` +
  мёртвое `SmallCrawl2EP`; `flnc_ep` release в t=0; два `start_nc` на
  одном имени (импульс 0 — обоим); `NCFIN_ch` 250 HP; `TEAM 1` только
  в `ancestors`.

## Предложенные проверки (не запускались)

1. **Арена ancestors.** Состояние: игрок у триггера 141. Триггер:
   войти. Ожидание: `CrawlerCtrl` спавнит тройку (t=0.1), оба пути
   `SmallCrawl1EP` стартуют, `SmallCrawl2EP` — тихий no-op; через 4 с
   follow снят, ползуны на Explore/Survive/Engage по ключам.
2. **Токен Explore.** Состояние: 4+ Explore-ползунов рядом, игрок
   виден. Триггер: бой. Ожидание: в оригинале — лишний сброс токена
   при репатхе (замер), в ремейке токен держится.
3. **Berserker против Sneaker.** Состояние: `SmallCrawl1` (Engage) и
   `SmallCrawl2` (Survive+Sneaker) против игрока. Триггер: урон.
   Ожидание: первый всегда в лоб (без уклонений), второй при
   наблюдателях >2 уходит в Avoid.
4. **Кулак BigCrawler.** Состояние: `BigCrawler` (150 HP,
   `weapon_unarmed_big`). Триггер: удар по игроку в 20 ед. вбок.
   Ожидание: оригинал — мимо (бокс 8), ремейк — попадание (бокс 25),
   урон 35 до таблиц жертвы.
5. **NCFIN_ch.** Состояние: игрок у `NCFIN_ep`. Триггер: старт пути.
   Ожидание: спавн 250 HP, follow 0.8 с, release, звук `04a`, снос
   `ncsig_trig0–2`, далее Explore+Berserker... нет — Normal (личности
   нет): Engage через Normal.
6. **CloseTargeted.** Состояние: инстанс варианта перед игроком.
   Триггер: захват цели с 500 ед. Ожидание: автозахват не цепляет
   (предел 128), руками бить можно.
7. **WaitSpawn-уязвимость.** Состояние: неспавненный ползун.
   Триггер: урон по площади до `0x100B`. Ожидание: урона нет
   (`FLAGS waitspawn` блокирует, `GC:0x10151000`).

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg` → `Ai_Nightcrawler_L0/L1`,
  `AI_NightCrawler_CloseTargeted`, `AI_Nightcrawler_SpiritSpawn`,
  `Ai_Nightcrawler_Small_L0`; родители в `TplCharacters.xrg` →
  `template_wolfrider`, `template_char`. Локальные копии:
  [registry](../../analysis/work/muse-units/registry/).
- Оружие: `RpgWeapons.xrg` → `weapon_unarmed_nightcrawler` (25),
  `weapon_unarmed_smallnightcrawler` (10), `weapon_unarmed_big` (50),
  `template_unarmed` (дальность 256, `melee_attack0 animlist:51`).
- Расстановки: [nightcrawler.json](../../analysis/work/muse-units/worlds/nightcrawler.json)
  (8 файлов миров, TemplateChain+триггеры); слияние ключей:
  [census-managed-current.json](../../analysis/work/ai/census-managed-current.json) → `Templates`.
- Механика: [ai.md](../../analysis/gameplay/ai.md) (ядро, восприятие, токены,
  оружие), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (Survive/Explore/
  Engage, личности, импульсы), [character.md](../../analysis/gameplay/character.md)
  (появление/смерть, `0x100B`), [rpg.md](../../analysis/gameplay/rpg.md)
  (безоружный бой, урон), [objects.md](../../analysis/gameplay/objects.md)
  (доставка сообщений, коды `0x30/0x31/0x110/0x111`).
- Функции (проверены в [ida](../../analysis/work/ida/)
  `GameClasses.dll.funcs.tsv`): `GC:0x1007C2D0` Explore,
  `GC:0x1007FA80` Survive, `GC:0x1007A9A0` Engage, `GC:0x1009E0F0`
  Berserker, `GC:0x1009E1B0` Sneaker, `GC:0x10093140` Melee-рейтинг,
  `GC:0x100AD750` OnImpulse (слот v45), `GC:0x100B02E0` разбор ключей,
  `GC:0x101462A0` появление, `GC:0x1014FC80` смерть,
  `GC:0x100C5670` Unarmed, `GC:0x100D3390` SendDamage.
  Остальные адреса — из разборов `analysis/gameplay/`.
- Оригинал (установленная игра, не копировать в документ):
  `Sbz1/Models/Players/NightCrawler/` (`NightCrawler.xmd`,
  `NightCrawlerS.xmd`), `Sbz1/Dialogues/Dlg_Nightcrawler.xrg`,
  `Sbz1/Anim/Anim_Wolfrider.xrg`.
- Ремейк: [AiCore.Behaviours.cs](../../src/Reclave.Game.Server/AI/AiCore.Behaviours.cs),
  `AiCombatRules.cs`, `AiCore.Combat.cs`; решения Р15:
  [stage-5-1-rpg-melee.md](../../docs/plans/stage-5-1-rpg-melee.md),
  [stage-5-4-ai-core.md](../../docs/plans/stage-5-4-ai-core.md),
  [stage-5-5-ai-combat-script.md](../../docs/plans/stage-5-5-ai-combat-script.md).
