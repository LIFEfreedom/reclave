# Berserk Bomber (огр-бомбист / огр-мишень)

Мишень бонусных испытаний, а не войсковой противник: NPC тёмной стороны (`team 1`) на общем ядре `Character`, без ступеней L0–L3 и без player-варианта. Живых шаблона три — все в `TplChallenge.xrg`: ходячая мишень-бомбист `Ai_Bomb_Ogre` и бегущие мишени тира `Ch_Ogre_1` / `Ch_Ogre_1b`. `ai_berserker` и `template_berserker` — базовые шаблоны, не живые юниты (см. [berserker.md](berserker.md)).

Модель — `players\ogre\Ogre` (базовый огр без брони, как L0). Анимации `Anim_Berserker` и реплики `Dlg_Berserker` наследуются от `template_berserker` (подтверждено чтением цепочки). Отдельного блока характеристик под именем `Berserk Bomber` в доступных копиях реестра нет — это CHARACTER-метка, все числа идут из цепочки шаблонов.

## Варианты

| Вариант | Родитель | CHARACTER | HP / team |
|---|---|---|---|
| `Ai_Bomb_Ogre` | `ai_berserker` | Berserk Bomber | 100 / 1 |
| `Ch_Ogre_1` | `ai_berserker` | Berserk Bomber | 100 / 1 |
| `Ch_Ogre_1b` | `ai_berserker` | Berserk Bomber | 100 / 1 |

| Вариант | AI_TYPE | AI_BEHAVIOUR | AI_PERSONALITY |
|---|---|---|---|
| `Ai_Bomb_Ogre` | Character (насл.) | Patrol (явно) | Normal (умолч.) |
| `Ch_Ogre_1` | Character (насл.) | Survive (явно) | Normal (умолч.) |
| `Ch_Ogre_1b` | Character (насл.) | Survive (явно) | Normal (умолч.) |

Источник: `TplChallenge.xrg:32-60,152-172,235-256`; наследование — `Tpl_AICharacters.xrg:1478-1505`, `TplCharacters.xrg:1-73,602-642`. Ни один вариант не задаёт личность явно; умолчание Normal — [ai.md](../../analysis/gameplay/ai.md).

- **Общее у всех трёх** (наследуемое): молот `weapon_hammer_spiked` (урон 40, `RpgWeapons.xrg:1097`), без кинжала и щита; навыки 0.5; `ai_useflags switchweapon` (от `template_char`); веса 30/2/20/5/20/30/10 (charge/dodge/riposte/wait/taunt/standfast/flank); `ai_evadespeed 5`, `speed_jump 18`; защита `template_berserker` (кожа 0.1 к рубящему, голова ×2). Заклинаний, дальнего боя нет.
- **`Ai_Bomb_Ogre`**: `ai_skill 1` (явно, против умолчания 50 — мишень, не боец); `SPEED_FORWARD 8`, `AI_IDLESPEED 8`; восприятие 4000/4000/4000/4000 (`SIGHTRANGE/AWARENESS/HEARINGRANGE/FOV`), `SIGHT/HEARING 100`; `AI_PATH bomb_target`; `ON_SPAWN 0x111;;28;bomb_target`; `ON_DIE 0x110;em_ogre;1` + `0x1014;$player;10`.
- **`Ch_Ogre_1` / `1b`**: `ai_skill 1`; `SPEED_FORWARD 7` (медленнее базы!); восприятие по умолчанию; `ON_SPAWN 0x111;;20;1,0,0`; `AI_ONSTART_IMMUNE 1`; `AI_DESTROYTIMER 15`; `ON_DIE` нет вообще. Разница `1b`: `targetname ogre1b`.

## Поведение: общее ядро + числа юнита

Ядро — общее `Character`: активация/LOD, WaitSpawn, восприятие, Survive/Explore/Engage, доставка сообщений — как в [nightcrawler.md](nightcrawler.md); самостоятельно здесь проверены только ключи и размещения юнита.

- **Восприятие.** У `Ai_Bomb_Ogre` все дальности 4000 (умолчания 1000/500/48) и `FOV 4000` при формуле «угол×2 < FOV» ([ai.md](../../analysis/gameplay/ai.md)) — вывод: видит и слышит всё вокруг почти всегда. У `Ch_Ogre` — умолчания (1000/500, FOV 135°, 50/50). Личность Normal у всех: в отличие от полевых огров-Berserker, могут блокировать и уклоняться.
- **`Ai_Bomb_Ogre`: спавн → марш → патруль.** Импульс 28 — приказ 9: идти в точку `bomb_target`, снятую в момент приказа, со скоростью персонажа 8; конец — ближе 8 ([ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md), `GC:0x100AD750`). По прибытии — Patrol `GC:0x1007E970`: догон точки пути и следование за движущимся контуром на `AI_IDLESPEED 8`. В бою — общий каркас: SPOTTED → Engage, ближний бой общим рейтингом `GC:0x10093140`.
- **`Ch_Ogre`: спавн → бег по прямой → исчезновение.** Импульс 20 держит «сырой» вектор хода `1,0,0` в локальных осях — бег вперёд без конца приказа. Через 15 с `AI_DESTROYTIMER` вызывает `ON_DIE` и удаляет объект ([ai.md](../../analysis/gameplay/ai.md)). Поведение Survive под приказом почти не видно.
- **`AI_ONSTART_IMMUNE`** (только `Ch_Ogre`): неуязвимость на старте ([ai.md](../../analysis/gameplay/ai.md)). Как снимается — не установлено; вывод: снимается сама (иначе неуязвимые мишени противоречили бы замыслу тира; в `Highvalley.XW` нет ни одного `0x100d`).
- **Смерть.** Общая (`GC:0x1014FC80`, `DEATHANIMS` из `template_char`). `ON_DIE` бомбиста: `0x110;em_ogre;1` (респавн через эмиттер, см. ниже) и `0x1014;$player;10` — +10 золота игроку ([game.md](../../analysis/gameplay/game.md), [rpg.md](../../analysis/gameplay/rpg.md)). У `Ch_Ogre` нет `ON_DIE` — вывод: за огра очков не дают (в отличие от соседей по тиру); точный замысел не установлен.

## Места в уровнях и сценарии

Статических размещений нет: 0 вхождений во всех 148 мирах census, 0 в `worlds/*.json`, `berserk_bomber.json` пуст. Все появления — динамические, из эмиттеров (степень доказательства высокая: имена шаблонов в бинарниках миров + ключи эмиттеров + тайминги путей).

- **`Naglagard.XW` = `l_c2`** (игрок — engineer, `*enemycount 1`, `*neverfail 1`): эмиттер `em_ogre` (`SPAWN ai_bomb_ogre`, `VELOCITY 1`, `PARENT ep_ogre`, −352,2112,32) срабатывает от пути `ep_spawn_ogre` в t=0/180/600. Эмиттер без `MINDURATION` излучает по `0x110` ([world.md](../../analysis/gameplay/world.md)), поэтому `ON_DIE → em_ogre` замыкает респавн-цикл (вывод). `bomb_target` — контурный путь (Loop, 0,200,32); три `LookNMove` шлют активатору 29 (смотреть на `bomb_target`) + 20 (идти вперёд) — чей активатор, не установлено, вероятнее игрок.
- **`Highvalley.XW` = `d_c2`** (игрок — bombardier): 4 эмиттера `em_ogre_1–4` (`SPAWN ch_ogre_1`, `VELOCITY 12`), пуск в t=2.5 от `ep_start_event1–4` после эмиттеров друида/халфлинга/охотницы — волна бегущих мишеней. `em_ogre_5` (`SPAWN ch_ogre_1b`) срабатывает в t=0, в t=0.05 `ogre1b` получает импульс 1 — следование за путём в режиме 0 («морковка»). В Highvalley нет `bomb_target` — сходится с отсутствием путей у `Ch_Ogre`.
- Не путать: статичные `ogre0`/`#113` в Highvalley — `AI_BERSERKER_L0`, а `goblin` в Naglagard — гоблинский аналог (`Ai_Bomb_Goblin`, отдельный тип, не разбирается).
- **Survival:** `Ai_Bomb_Ogre`/`Ch_Ogre` отсутствуют во всех `SURVIVAL_ENEMIES` (`Campaign.xrg`, `campaign-survival.json` — проверено, 0 вхождений). Волн нет; общая механика — [game.md](../../analysis/gameplay/game.md).

## Отличия ремейка, ошибки оригинала

Статический вывод, runtime не проверялся:

- Спецкода юнита в ремейке нет (поиск `Bomb_Ogre|bomb_target|Berserk Bomber` по `src/*.cs` — 0). Общее покрытие есть: `AI_DESTROYTIMER` ([AiCore.cs](../../src/Reclave.Game.Server/AI/AiCore.cs)), `AI_ONSTART_IMMUNE`→Immortal ([AiCore.Events.cs:50](../../src/Reclave.Game.Server/AI/AiCore.Events.cs)), импульсы 20/28/29 ([AiCore.Impulses.cs](../../src/Reclave.Game.Server/AI/AiCore.Impulses.cs)), эмиттеры ([Emitters.cs](../../src/Reclave.Game.Server/Emitters.cs)). Паритет не утверждается.
- Особенность дизайна (сохранять по Р15): `SPEED_FORWARD 7` у `Ch_Ogre` против 8 у базы; отсутствие `ON_DIE` у `Ch_Ogre`; респавн-цикл `ON_DIE → em_ogre` у бомбиста.
- Ошибок оригинала, специфичных для юнита, не обнаружено. Общие Р15/выбор оружия/DETECTED — см. [nightcrawler.md](nightcrawler.md).

## Предложенные проверки (не запускались)

1. `l_c2`: дождаться t=0/180/600; ожидать спавн ogrа у `ep_ogre`, марш к `bomb_target`, затем патруль по контуру.
2. Убить бомбиста; ожидать +10 золота и немедленный респавн из `em_ogre`.
3. Встать перед идущим бомбистом; ожидать обнаружение почти сразу (восприятие 4000) и Engage.
4. `d_c2`: запустить `ep_start_event1`; ожидать друид → халфлинг → огр с интервалом, бег по прямой.
5. Не стрелять по `Ch_Ogre_1`; ожидать исчезновение через ~15 с без золота.
6. Обстрелять `Ch_Ogre_1` в первую секунду; ожидать неснимаемое/короткое окно неуязвимости, затем урон.

## Ссылки

- Шаблоны: `TplChallenge.xrg` (`*Ai_Bomb_Ogre`, `*Ch_Ogre_1/1b`, соседи `*Ai_Bomb_Goblin`, `*Ch_Sniper*`), `Tpl_AICharacters.xrg` (`*Ai_Berserker`), `TplCharacters.xrg` (`*template_berserker`, `*template_char`); копии — [registry](../../analysis/work/muse-units/registry/).
- Испытания: `Campaign.xrg` (`*d_c2`, `*l_c2`, тип Mission); миры `Sbz1/Worlds/Naglagard.XW`, `Sbz1/Worlds/Highvalley.XW` (эмиттеры/пути — байт-контексты, census их ИИ-объекты не покрывает).
- Механика (общие разборы): импульсы/приказы/Patrol — [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md); ключи и умолчания — [ai.md](../../analysis/gameplay/ai.md); эмиттеры — [world.md](../../analysis/gameplay/world.md); `0x1014` — [game.md](../../analysis/gameplay/game.md), [rpg.md](../../analysis/gameplay/rpg.md); команды шаблонов — [stage55-census-managed-delivery.json](../../analysis/work/ai/stage55/stage55-census-managed-delivery.json).
- Родственный разбор: [berserker.md](berserker.md) (L-ступени, Captain), [nightcrawler.md](nightcrawler.md) (ядро).

Полные имена назначенных вариантов этого разбора: `Ai_Bomb_Ogre`, `Ch_Ogre_1`, `Ch_Ogre_1b`.
