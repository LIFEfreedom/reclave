# Zale (Зейл)

Светлый волшебник-NPC, команда 0. Модель `players\Zale\Zale` (`Sbz1/Models/Players/Zale/Zale.xmd`, один файл), анимации `Anim_Wizard` (наследованы от `template_wizard`), реплики `Dialogues/Dlg_Zale.xrg` (файл есть, ID 120–131 точечно подтверждены). Все живые варианты — NPC под ИИ; player- и Challenge-вариантов нет: полнотекстовый поиск `zale` по всем локальным копиям реестра даёт совпадения только в `Tpl_AICharacters.xrg` и `RpgWeapons.xrg`. `Ai_Zale` — базовый шаблон, не живой юнит.

## Варианты

Ядро у всех одинаковое: `AI_TYPE Character` (наследовано от `template_char`), поведение Survive (ключа нет — умолчание, подтверждено census: `CHARACTER`/`SURVIVE` во всех мирах), личность Normal (умолчание). Скорости ИИ ключами не заданы — умолчание «скорость персонажа или 8» ([ai.md](../../analysis/gameplay/ai.md)); `ai_evadespeed 5`, `ai_tauntchance 0` — явно. Веса приёмов ключами не заданы — общие умолчания (см. [nightcrawler.md](nightcrawler.md)).

| Вариант | Родитель | HP | Мана (magic) |
|---|---|---|---|
| `Ai_Zale` (база) | `template_wizard` | 300 | 300 (2.0) |
| `Ai_Special_Zale` | `Ai_Zale` | 300 | 9000 (5.0) |
| `Ai_Special_Zale2` | `Ai_Zale` | 300 | 500 (1.5) |
| `Ai_Special_Zale_Act` | `Ai_Zale` | 300\* | 300\* (2.0\*) |

\*наследовано от базы. Источник: `Tpl_AICharacters.xrg:4017-4099`.

| Вариант | skill | Оружие | Размещение |
|---|---|---|---|
| База | 50 | щит из `template_char` | шаблон, в мирах нет |
| Special | 85 | earthspirit + щит | Csl02, Kam-Zara |
| Special2 | 50\* | earthspirit + щит | Mansion II (+Copy) |
| Act | 50\* | нет (`item_none`) | Sanctuary |

Замечание по родителю: у `Ai_Special_Zale` записан `*classname ai_zale` строчными — это тот же `Ai_Zale` (имена нечувствительны к регистру; цепочка census подтверждает: `ai_special_zale → ai_zale → template_wizard → template_char → character`). Отдельного нативного класса `ai_zale` нет (в MRTC/строках GameClasses `zale` встречается только один раз — см. ниже).

Защита (явно в базе): голова ×2, ноги ×0.25, руки ×0.5 для стрелково-магических типов; броня 0.2/0.3/0.5/0.7 против физики и стихий, Magic+Summon ровно 0.4 на всех бронях; Sniper ×4 в голову. Флаги `shockwave+magicshield` у всех (явно в базе).

## Посох и магия

`weapon_staff_earthspirit` (`RpgWeapons.xrg:2500`): класс `StaffFire`, урон 75 `magic+special+blockable`, мана 20, перезарядка 1.25 с, дальность 2048 от `template_staff`, `ai_type RANGED_MAGICSTAFF_ZALE`. Запас выстрелов без регена (арифметика — вывод): база 15, Special 450, Special2 25. Волна 150 маны/5 с, щит 4 маны/0.2 с (условия применения — общие, см. [ai.md](../../analysis/gameplay/ai.md)). Множитель `skill_magic` к урону — вывод по аналогии, точечно не проверен; складывается ли реген маны посоха и `Char` — не установлено ([rpg.md](../../analysis/gameplay/rpg.md)).

Отдельного обработчика `MAGICSTAFF_ZALE` в оригинале нет: строка `aZale` используется в GameClasses ровно один раз — в подсчёте приоритета (`GC:0x100A7340`, точечно проверено через `cq.py grep`), значит посох ведёт общий MagicStaff-обработчик. `weapon_lightning_strike_zale` (180 урона) и `weapon_lightning_strike_zaleboss` (50 урона, слабее) никому не назначены — неиспользуемые данные (вывод: в реестре только их определения).

## Общее поведение и уникальное

Каркас такта, активация/LOD, восприятие, выбор цели, Survive/Engage, пауза, следование, застревание — общие, см. [nightcrawler.md](nightcrawler.md), [ai.md](../../analysis/gameplay/ai.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md). Самостоятельно здесь проверены только числа Зейла и его уникальные точки.

- **Приоритет (уникальная проверка).** `GC:0x100A7340` сравнивает поле имени объекта (+401) с литералом `"Zale"` регистрозависимым сравнением в стиле `strcmp` (цепочка `10005C8A → 10004C2A → 1000499A`, точечно проверено). Но имя в +401 хранится в ВЕРХНЕМ регистре (проходит `+492`, [server.md](../../analysis/engine/server.md#имена); `GW:0x100B6560` копирует как есть). Итог: `"ZALE" ≠ "Zale"` — ветка «приоритет 255» в оригинале недостижима ни для одного инстанса. Это ошибка оригинала (мёртвый код); формулировку «персонаж ZALE — всегда 255» в [ai.md](../../analysis/gameplay/ai.md) следует читать с этой поправкой.
- **Kam-Zara** (`AI_SPECIAL_ZALE`, `Zale`): `AI_BEHAVIOUR Survive` (явно, совпадает с умолчанием), `AI_ONSTART_AGGRESSIVE` (стартовый импульс 36 — приказ 23 «атаковать стоя», [ai.md](../../analysis/gameplay/ai.md)), `AI_SKILL 100`, `AI_SIGHT 100`, `AI_AWARENESS 128`, `AI_MAXDISTANCE 8` (эффект при Survive, не Hold, — не установлен), HP переопределены на 600/600, `AI_EVENT_ON_DIE → 0x110;LooseGame` (смерть Зейла = поражение — эскорт).
- **Mansion II** (`AI_SPECIAL_ZALE2`, `zaleboss`): `WaitSpawn`+`AI_ONSTART_IMMUNE`+`AI_ONSTART_PAUSE`, `AI_SKILL 75`, `AI_REACTION 0.2` (период 8 тактов), HP 250/250, `DROPITEM pickup_key_rusty_zale` (определение ключа вне локальных копий — не установлено), `ON_DIE → 0x100b;segat_tri`.
- **Sanctuary** (`AI_SPECIAL_ZALE_ACT`, `zale`): `WaitSpawn`+пауза, безоружен — чистый актёр сценария.
- **Csl02**: `AI_ONSTART_PAUSE` — актёр ролика.
- Импульсы в сценариях Зейла (значения — из общей таблицы [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md)): 0 релиз, 1/3 следование (режимы 0/1), 5/6 анимации, 15 призрак, 36 приказ атаки; `0x100B` спавн, `0x100C` реплики, `0x100D` снять иммунитет (`GC:0x10152EE0` case 4109, проверено в [wizard.md](wizard.md)), `0x100E` отдать/забрать под ИИ, `0x1011` тряска камеры (не урон!), `0x1017` полнотелая анимация со сдвигом P0 мс, `0x12A` затемнение экрана ([objects.md](../../analysis/gameplay/objects.md), [character.md](../../analysis/gameplay/character.md)).

## Места в уровнях и сценарии

Присутствие — по `TemplateChain` (сильная степень). Источник: [zale.json](../../analysis/work/muse-units/worlds/zale.json).

- **Csl02.xw**: `Zale` стоит на паузе; путь `Master` шлёт ему `0x1017` (`Cutscenes\CSL_02_Zale:0`, сдвиг 7000 мс); пути `Zale1/2/3` — реплики 146–164 (`csl02_02/04/06`). Вывод: актёр катсцены.
- **Kam-Zara.XW**: эскорт. Цепочка `ZaleEP1–8` ведёт Зейла за игроком: каждый путь шлёт `0x111/0` (сброс), `0x111/36` (приказ атаки), `0x111/1` (следование «морковка») — эскорт идёт и отстреливается. `DoorCtrl` — жесты `Gameplay\magic:3` и реплика 116; финал `zale_end` (стартует смертью `master_lich`): реплики 101–109, жест `Gameplay\magic:2`, звук `zal_atksml01`, тряска камеры игроку, взрыв `dem_expl04a`. Смерть Зейла — `LooseGame`.
- **Mansion_of_Dreams_II.XW** (+ `_Copy` — dev-дубликат того же): босс `zaleboss`. Интро `zb_steer`: заморозка игрока (`0x100E`), камеры, затемнение (`0x12a` ±), на 8 с — спавн (`0x100d;0` снимает иммунитет, `0x100b` появление через `zaleboss_ep`), на 8.75 с — релиз (`0x111/0`). Смерть — ключ + запуск `segat_tri`.
- **Sanctuary.XW**: спасение/гибель. `zale_ep1` спавнит (`0x100b`) с анимацией падения; ветка спасения `save_zaleep` — реплики 123–135 (`ls09_02`); ветка гибели `zaledieep` — звуки `imp_gore01`/`zal_death`, `DieFx`, затем `0x111/7;5000` игроку (урон себе 5000 — фактическое поражение, вывод). Камеры `zalecam`/`camerazale` — реплики 118–122.
- **Выживание** (`Campaign.xrg`, списки `*survival_enemies` проверены): Зейла нет ни в одной волне. Чужих AI-ключей на Зейла нет, кроме `ON_DIE → zale_end` у `master_lich` (census, точечно).

## Отличия ремейка и ошибки оригинала

Статический вывод, runtime не запускался.

- Приоритет: оригинал никому не даёт 255 (мёртвый код, см. выше); ремейк сравнивает без учёта регистра (`AiCore.cs:155-175`, `Owner.Name` = TARGETNAME): инстансы `Zale`/`zale` получат 255, `zaleboss` — нет. По Р15 мёртвый код чинем, но эффект отличается и от оригинала, и между инстансами — отметить при приёмке.
- `RANGED_MAGICSTAFF_ZALE` в ремейке падает в общий класс 20 (`AiWeaponRules.cs:29-31`); в оригинале отдельного обработчика тоже нет — сходится.
- Своего кода Зейла в ремейке нет, кроме флага `zale` в `UpdatePriority`. Общие Р15/выбор оружия/DETECTED/токены — см. [nightcrawler.md](nightcrawler.md), здесь не перепроверялись.

## Предложенные проверки (не запускались)

1. **Эскорт Kam-Zara.** Зейл следует по `ZaleEP`. Триггер: убить Зейла. Ожидание: `LooseGame` (поражение).
2. **Связка следование+атака.** Зейл на `ZaleEP2`. Триггер: враг в досягаемости посоха. Ожидание: идёт за путём и стреляет (приказ 23 + режим 0).
3. **Босс Mansion.** `zaleboss` в `WaitSpawn`. Триггер: войти в триггер `zb_steer`. Ожидание: затемнение, спавн на 8 с, снятие иммунитета, релиз на 8.75 с; смерть — ключ `pickup_key_rusty_zale`.
4. **Ветка гибели Sanctuary.** Триггер: досмотреть `zkill_arm` до `zaledieep`. Ожидание: звуки гибели, `DieFx`, игроку 5000 урона.
5. **Ветка спасения Sanctuary.** Триггер: использовать `morsan`. Ожидание: `save_zale`, камера `camerazale`, реплики 123–135.
6. **Пауза Csl02.** Зейл на `AI_ONSTART_PAUSE`. Триггер: старт `Master`. Ожидание: стоит, играет `CSL_02_Zale`, говорит реплики 146–164.

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg:4017-4099` → `Ai_Zale`, `Ai_Special_Zale`, `Ai_Special_Zale2`, `Ai_Special_Zale_Act`; родители `TplCharacters.xrg:1-73` (`template_char`), `:365-404` (`template_wizard`). Локальные копии: [registry](../../analysis/work/muse-units/registry/). Полный поиск `zale` по реестру — совпадений в `TplCharacters/TplVatar/TplChallenge/Campaign/Templates/Sv` нет.
- Оружие: `RpgWeapons.xrg:1867-1941` (`template_staff`), `:2500-2534` (`weapon_staff_earthspirit`), `:3556-3616` (запасные `weapon_lightning_strike_zale*`).
- Расстановки: [zale.json](../../analysis/work/muse-units/worlds/zale.json); слияние ключей: [census-managed-current.json](../../analysis/work/ai/census-managed-current.json) → `Worlds[].Ai` (Csl02, Kam-Zara, Mansion II(+Copy), Sanctuary).
- Механика: [nightcrawler.md](nightcrawler.md) (общее ядро), [ai.md](../../analysis/gameplay/ai.md) (приоритет, useflags, MagicStaff), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (приказы, импульсы 0/1/3/5/6/15/36), [objects.md](../../analysis/gameplay/objects.md) (`0x30/0x100B/0x100C/0x12A`), [character.md](../../analysis/gameplay/character.md) (`0x100D/0x100E/0x1011/0x1017/0x1039`), [server.md](../../analysis/engine/server.md#имена) (верхний регистр имён).
- Точечно проверено в [ida](../../analysis/work/ida/) через `cq.py`: `GC:0x100A7340` (сравнение `+401` с `"Zale"`, единственное использование `aZale`), `GC:0x10004C2A`/`0x1000499A` (регистрозависимое сравнение), `GW:0x100B6560` (копия имени как есть); остальное — из разборов `analysis/gameplay/` и [wizard.md](wizard.md) (`0x100D`, призрак).
- Оригинал (не копировать): `Sbz1/Models/Players/Zale/Zale.xmd`, `Sbz1/Dialogues/Dlg_Zale.xrg` (503 строки), анимации — `Sbz1/Anim/Anim_Wizard.xrg` (`Anim_Zale.xrg` отсутствует).
- Ремейк: [AiCore.cs](../../src/Reclave.Game.Server/AI/AiCore.cs) (`CalculatePriority`, `UpdatePriority`), [AiWeaponRules.cs](../../src/Reclave.Game.Server/AI/AiWeaponRules.cs), [ServerObject.cs](../../src/Reclave.Engine.Server/ServerObject.cs) (`Name` = TARGETNAME); границы: [stage-5-4-ai-core.md](../../docs/plans/stage-5-4-ai-core.md), [stage-5-5-ai-combat-script.md](../../docs/plans/stage-5-5-ai-combat-script.md).
