# Stonegnome — каменный гном (Outland_Wastes, бонусный персонаж тьмы)

> Спецификация поведения оригинала для ремейка. Первичные данные (шаблоны,
> размещения, census) проверены самостоятельно; общее ядро/восприятие/бой —
> из готовых разборов, ссылки ниже; спецмеханика DurzuSpawn — из
> [durzu.md](durzu.md) без повторного аудита.

## Кто это

Мелкий лавовый гном команды 1 (`CHARACTER Stonegnome`, модель
`players\StoneGnome\StoneGnome`, анимации `Anim_Stonegnome`). Живых
NPC-варианта два: базовый `Ai_Stonegnome_L0` (18 размещений, все `WaitSpawn`)
и призываемый боссом `AI_StoneGnome_DurzuSpawn` (на карте отсутствует,
создаётся кодом поведения Durzu по имени шаблона). Плюс bonus player-шаблон
`player_stonegnome` — управление игроком, автономного ИИ нет. Challenge- и
Vatar-вариантов нет (подтверждено grep по копиям registry).

## Матрица вариантов

| Вариант | AI_TYPE | AI_BEHAVIOUR | AI_PERSONALITY |
|---|---|---|---|
| `Ai_Stonegnome_L0` | `DurzuSpawn`, явно | нет ключа → `SURVIVE` | нет ключа → Normal |
| `AI_StoneGnome_DurzuSpawn` | `DurzuSpawn`, явно | `Explore`, явно | `Berserker`, явно |
| `player_stonegnome` | нет (игрок) | нет (игрок) | нет (игрок) |

Источник: `Tpl_AICharacters.xrg:4507-4581`, `TplCharacters.xrg:1229-1272`.
Census подтверждает: все 18 карт-размещений `DURZUSPAWN`/`SURVIVE`.

### Ai_Stonegnome_L0

Родитель `template_char`. Явные ключи: `team 1`, скорости 6/6/18,
`ai_maxspeed 6`, `ai_evadespeed 5`, `ai_charge 30`, `ai_skill 50`,
`ai_dodge/riposte/wait/taunt/standfast/flank 0`, HP 100/100,
`skill_unarmed 1.0`, оружие `weapon_unarmed_stonegnome`,
`ai_explosion explosion_stonegnome`,
`ai_FreezeEffect attach_hit_stonegnomeFreezeEffect`. Уязвимости:
`Cold=2`, `Poison+Fire=0.1`, `Explosive=0.25`, остальное 1.0; защита 0.5,
`Magic+Summon=0.3`. Эффекты `attach_hit_stonegnome` / `deatheffect_stonegnome`.

### AI_StoneGnome_DurzuSpawn

Родитель `Ai_Stonegnome_L0`. Наследует HP 100, team 1, оружие, взрыв,
заморозку. Отличия: `phys_ghost 1`, `phys_immune 1` («сбросит взрыв»),
скорости 4/4/18, `ai_awareness 400`, `ai_lifetimer 30`, `ai_lifedrain 10`,
`ai_flightspeed 20`.

### player_stonegnome

Родитель `template_char`, `team 1`, скорости 6/6/18, HP 5000,
`weapon_unarmed_stonegnome2`, те же уязвимости, но защита
`Magic+Summon=0.5` (у NPC 0.3). Бонусный персонаж: `Campaign.xrg`, награда
`character:stonegnome` после `d_m13` (Celenheim), доступен в тёмных
миссиях/испытаниях. NPC_AI не определён — только управление игроком.

## Оружие

База `template_unarmed` (`RpgWeapons.xrg:2913`): дальность 256, урон
`unarmed+blockable`, скилл `unarmed`, атака `animlist:51`.

- `weapon_unarmed_stonegnome` (NPC): урон 35, `hitradius 8`, эффект
  `attach_hit_fireburn`, звуки `imp_fire`/`mel_fire01`, `MELEE_UNARMED_SMALL`.
- `weapon_unarmed_stonegnome2` (игрок): урон 250, `hitradius 16`,
  `impactforce 40`, те же огненные эффекты, `MELEE_UNARMED_SMALL`.

## Поведение: общее и уникальное

Общее (не аудировалось заново, ссылки): кадр ядра, Survive/Explore,
восприятие, ближний бой — [nightcrawler.md](nightcrawler.md),
[ai.md](../../analysis/gameplay/ai.md),
[ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md). `AI_ONSPAWN_PUSH N`
шлёт себе `0x111` P0=14 (толчок вперёд со скоростью N) при `ON_SPAWN`.
`AI_EVENT_ON_SPAWN 0x31` — PLAY_SOUND (`lav_special01/02/03`).

Уникальное (из [durzu.md](durzu.md), адреса перепроверены там): ядро
`CAI_Core_DurzuSpawn` (тип 5): урон `GC:0x100837B0`, ключи `GC:0x10081900`
(`AI_FLIGHTSPEED`, `AI_EXPLOSION`, `AI_FREEZEEFFECT`). Первое попадание
холодом — заморозка (урон ×2 по шаблону): слоты моделей сдвигаются
(`+322 ← +324 ← +326`, последний пуст), и при `render_first_only 1` тело гнома
становится `model1` — `StoneGnomeF` (поверхность `STONEGNOMEF1`, остывший камень);
`0x1025` при этом только отмечает `cd+2288`, которого не читает ни одна запись
анимации. Второе попадание — полёт со скоростью 20
с наведением в Durzu и взрыв ближе 200, урон Special
`500·min(1, 1 − (d − 100)/300)`. Призванный гном без этого живёт 30 с
(`lifetimer 30`, `lifedrain 10`). Содержимое `explosion_stonegnome` в копиях
registry отсутствует — **не установлено**.

Базовый гном (`SURVIVE`, личность Normal по умолчанию; `Berserker` явно
только у `Lavaboy1/2` на уровне): обычный ближний бой одним кулаком
(35 урона, огня), без уворота/рипоста/таунта (все 0), `charge 30`, скилл 50.
Ходит 6, `ai_maxspeed 6`. Ключи `AI_DISTANCE/AI_MAXDISTANCE 64` стоят у 7
размещений, но при `SURVIVE` их читатель — Hold (см. ai-behaviours),
т.е. вероятно игнорируются — **не установлено точечно**.

## Размещения и сценарии (Outland_Wastes.XW)

Все 18 — `Ai_Stonegnome_L0`, `WaitSpawn`, старт по `0x100B` (SPAWN) со
скриптовых путей `ENGINE_PATH`. Степень доказательства: прямая (цепочка
шаблона + имя + census).

- Пары `Lavaboy1/2`, `lavaboy_01/02`, `lavaboy_03/04`, `lavaboy_05/06`,
  `lavaboy_m1/m2`, `lavaboy005/006`: пути `Lavaboys1-5,7` шлют `0x100B` паре +
  включают дымовые эффекты `lp*` (`0x1012`), гасят через 3 с, удаляют через
  5 с (`0x30`). `Lavaboy1`: `SPEED_FORWARD 6` (= шаблон, no-op).
  `ON_SPAWN_PUSH` 35–80 (толчок при появлении).
- `lavaboy_m4` + несуществующий `lavaboy_m3`: путь `Lavaboys6` шлёт `0x100B`
  обоим, но `lavaboy_m3` на карте нет (и эффекта `lp11` нет) — половина
  скрипта висит в пустоту. Причуда данных уровня, подтверждена перечислением.
- `ef_sv_e1/e1a/e1b/e1c`: будит путь `Oldschool` вместе с `SwordGateTrg*`,
  эффектами и `FrostSword`.
- `DurzProject` (арена, `2372,5984,192`): `AI_ONSTART_IMMUNE 1`, при появлении
  ставит себе призрак (`0x111` P0=15). Цепочка: триггер `Bridgeblowa` → путь
  `DurzProjectEP` (`0x100B` + следование P0=16) → триггер по пересечению →
  `BridgeExpCtrl`: урон себе 500 (P0=7), призрак выкл, импульс 0. Сценарный
  гном-снаряд; взаимодействие `ONSTART_IMMUNE` с P0=7 — **не установлено**.
- `DROPITEM item_arrow_fire_10` у 5 размещений (282, 331, 346, 351, 554).
- Апстрим-триггеры путей `Lavaboys1-5,7` и `Oldschool` в срезе
  `stonegnome.json` отсутствуют — **не установлено**, кто их запускает.
- В `SURVIVAL_ENEMIES` всех волн `Campaign.xrg` гнома нет — подтверждено
  отсутствием; в игре он враг только в Outland_Wastes (+ призыв босса).

## Ремейк (только специфичное)

Статический вывод: в `src` нет ни `Stonegnome`, ни `DurzuSpawn` (grep по
`*.cs` пуст); есть лишь `Durzu = 78` в
[AiConfiguration.cs](../../src/Reclave.Game.Server/AI/AiConfiguration.cs#L13).
Ядра DurzuSpawn (заморозка/наведение/взрыв, lifetimer), поведения-призыва по
имени шаблона и обоих оружий нет — паритет отсутствует. Runtime не проверен.
Ошибок оригинала, специфичных для гнома, не выявлено (висячий `lavaboy_m3` —
дефект данных уровня, не поведения; по Р15 не требует портирования).
Общие Р15/выбор оружия/DETECTED — см. [nightcrawler.md](nightcrawler.md).

## Предложенные проверки (не запускались)

1. **Появление пар.** Исходное: `Lavaboy1/2` в `WaitSpawn`. Триггер: пуск
   `Lavaboys1`. Ожидается: оба спавнятся, звук `lav_special03`, толчок 44/45,
   дым `lp1/lp2` 3 с.
2. **Висячий m3.** Триггер: пуск `Lavaboys6`. Ожидается: появляется только
   `lavaboy_m4`; ошибок движка нет.
3. **Заморозка-наведение.** Триггер: два попадания холодом по призванному
   гному. Ожидается: заморозка, затем полёт в Durzu и взрыв ближе 200.
4. **Время жизни.** Триггер: призванный гном без холода 30 с. Ожидается:
   смерть/исчезновение (`lifetimer 30`, `lifedrain 10`).
5. **Снаряд DurzProject.** Триггер: игрок в `Bridgeblowa`. Ожидается: спавн,
   следование, взрыв моста, гибель гнома (500 себе).
6. **Бонусный персонаж.** Триггер: победа `d_m13` за тьму. Ожидается: доступен
   Stonegnome с HP 5000 и кулаком 250.

## Ссылки

- Registry: `Tpl_AICharacters.xrg` (`*Ai_Stonegnome_L0:4507`,
  `*AI_StoneGnome_DurzuSpawn:4564`), `TplCharacters.xrg`
  (`*template_char:1`, `*player_stonegnome:1229`), `RpgWeapons.xrg`
  (`*template_unarmed:2913`, `*weapon_unarmed_stonegnome:3005/3020`),
  `Campaign.xrg` (награда `d_m13`, волны Survival без гнома).
- Census: [census](../../analysis/work/ai/census-managed-current.json)
  (`Outland_Wastes.XW`, 18 `DURZUSPAWN`/`SURVIVE`);
  [stonegnome.json](../../analysis/work/muse-units/worlds/stonegnome.json)
  (объекты 282–892).
- Спецмеханика: [durzu.md](durzu.md) (`GC:0x100837B0`, `GC:0x10081900`,
  `GC:0x10071720` — порождение по имени); общее ядро —
  [nightcrawler.md](nightcrawler.md), [ai.md](../../analysis/gameplay/ai.md),
  [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (импульсы,
  `0x100B`/`0x31` — [objects.md](../../analysis/gameplay/objects.md)).
- Ремейк: [AiConfiguration.cs](../../src/Reclave.Game.Server/AI/AiConfiguration.cs).
