# Skeleton (скелет)

Нежить ближнего боя (команда −1), один стрелок (L6) и один
призывной follower (Summon). Все 11 шаблонов — только NPC под
ядром `Character`; player- и Challenge-вариантов нет (поиск по
`TplChallenge.xrg`, `TplVatar.xrg`, `RpgVatar.xrg`, `Sv.xrg`,
`Campaign.xrg` — 0, подтверждено). `template_char` — база, не юнит;
`Ai_Skeleton` — база линейки, но сам расставлен (2 шт.).

Модели `players\Skeleton\`: `Skeleton` (base, L0–L3),
`Skeleton_Shadow` (L4, Summon), `Skeleton_Dread` (L5, L6),
`SkeletonKing` (L7, L8). Анимации/реплики: `Anim_Skeleton` +
`Dlg_Skeleton`, у L7/L8 свои `Anim_Hellbone` + `Dlg_Hellbone`.

## Варианты: родители и ИИ

| Вариант | Родитель | AI_TYPE | Поведение |
|---|---|---|---|
| base | template_char | Character (насл.) | Survive (умолч.) |
| L0–L8 | ai_skeleton | Character (насл.) | Survive (умолч.) |
| Summon | ai_skeleton | Character (насл.) | follow (явно) |

Источник: блоки `*Ai_Skeleton*` в `Tpl_AICharacters.xrg`; слияние —
`Templates` в `census-managed-current.json`. Ключей `AI_BEHAVIOUR`/
`AI_PERSONALITY` нет ни в одном шаблоне, кроме `ai_behaviour follow`
у Summon. Личность везде Normal (умолчание).

Веса приёмов у всех, кроме Summon: 20/1/2/5/0/5/0
(charge/dodge/riposte/wait/taunt/standfast/flank, явно в base).
У Summon: 20/0/0/0/0/5/10. `ai_tauntchance 0` — случайных
насмешек нет. `ai_useflags switchweapon` (насл. от template_char).

## Варианты: тело и оружие

| Вариант | CHARACTER | HP | Оружие (урон) |
|---|---|---:|---|
| base | Skeleton | 100 | bearded 30 + кинжал 20 |
| L0 | Skeleton | 50 | то же |
| L1 | Undead | 100 | scimitar 60 + кинжал |
| L2 | Skeleton | 150 | morningstar 60 + кинжал |
| L3 | Grim | 300 | war axe 100 + кинжал |
| L4 | Shadow | 150 | shadowstar 70 |
| L5 | Dread | 100 | kama 40 + кинжал |
| L6 | Dread Archer | 170 | light xbow 35 + кинжал |
| L7 | HellBone | 400 | great axe 150 |
| L8 | HellBone | 100 | shatter 210 |
| Summon | Shadow | 300 | shadowstar + щит тени |

Скиллы оружия: base 1.0 (+unarmed 1.0), L0 0.5, L1 0.7, L2 1.0,
L3 1.25, L4 1.5, L5/L6 1.25, L7 1.0, L8 0.35, Summon hammer 1.0.
Кинжал записан бесключевым `*weapon_dagger_long` (конвенция всего
реестра, 83 шт.; трактовка как запасного оружия — вывод по
прецеденту berserker/knight, слот выдачи не проверен).
L6: `weapon_crossbow_light`, 35 pierce+blockable, дальность 1024,
перезарядка 1.25, магазин 1.

## Варианты: скорости

| Вариант | walk/max/evade | skill | Примечание |
|---|---|---:|---|
| base | 6/6/4 | 20 | crouch 20 |
| L0 | 4/4/3 | 10 | — |
| L1 | 5/5/4 | 10 | — |
| L2, L3 | 6/6/4 | 10 | — |
| L4 | 6/6/4 | 70 | no_shadow |
| L5 | 6/6/4 | 40 | — |
| L6 | 6/6/4 | 90 | aim +30 |
| L7, L8 | 9/9/4 | 50 | рост 50/34 |
| Summon | 8/8/8 | 60 | aware 400 |

### Особые варианты

- **L1–L3 — не расставлены.** Определены, но отсутствуют в мирах
  (`worlds/*.json` — 0), в census `Worlds` (только в `Templates`),
  в Campaign/Survival/Challenge/Vatar. Сильная степень.
- **L4 Shadow.** Модель и эффекты тени, `no_shadow 1`, skill 70,
  защита от магии 0.5 (у остальных 0.2–0.3). Только Sanctuary, HP 90.
- **L6 Dread Archer.** Единственный штатный стрелок; skill 90 +
  aimbonus 30. В Underworld_I всем пяти заменено на `bow_short` +
  огненные стрелы.
- **L7/L8 HellBone.** Рост 50, свой anim/dialogue. L7 — танк 400 HP
  (но в мирах HP 200 и оружие shatter); L8 — стеклянный молот:
  shatter 210 при скилле 0.35 и HP 100.
- **Summon.** Призыв посоха рока (см. ниже): follow, aware 400,
  щит тени, эффекты `SkeletonSpawn2`/`SkeletonTimeoutEffect`, звук
  `gol_aichar`. В Ark_Moor_L расставлен напрямую, TEAM 1.

## Общее поведение (из готовых разборов)

Самостоятельно проверены только числа и ключи скелета выше и
сценарии ниже. Ядро — общее, по [nightcrawler](../../docs/ai/nightcrawler.md)
и `analysis/gameplay`: появление `0x100B` (P0 0 и 1 оба будят),
радиус пробуждения 1024, `AI_ACTIVATIONTIME 20`, токены погони/
боя 3/3, восприятие по умолчанию (aware 48, зрение/слух
1000/500, FOV 135, SIGHT/HEARING/REASONING 50), вражда по команде,
переоценка цели каждые 10 тактов, мирный такт бой→расследование→
логика. Случайно выбирается только CHARGE (flank 0; у Summon
flank 10 — CHARGE и FLANK). Блок — только со щитом (Summon,
щитовые оверрайды). Застревание — общее, своих антистаков нет.

## Специфика скелета: переходы

- **Ловушка Deserted_Temple.** Skelly1–4: Hold, `MAXDISTANCE 0`,
  зрение/слух/aware 32, двое Berserker. `ON_INJURED → SkellyCtrl`:
  импульс 64 (= Survive) + 43;700 (= sightrange 700) — раненый
  скелет срывается с поста в охотника. `ON_ENEMY_SPOTTED →
  0x100B MegaTrapTrg` — заметивший будит ловушку.
- **Конвой Underworld_I.** Skel008/014: Survive + `AI_PATH` (под
  Survive ключ, видимо, не читается — вывод), едут сценарным
  follow (импульс 1, режим 0 «морковка»); в конце пути — release
  (импульс 0) + 98 (= Berserker). `ON_INJURED → себе 0` и
  `ONENEMYSPOTTED_RELEASE` снимают конвой при контакте.
- **Союзники Mansion_I.** wizskel01/02: базовый шаблон, но TEAM 0,
  SKILL 100, HITRATIO 50 — дерутся на стороне игрока; спавн
  путями elec04/05 (P0=1) с разрядами, `ON_DIE → wizwait`.
- **Трупы.** Mansion_I/II: L0 с `SpawnDead+NonPushable` +
  `FORCEANIM diverse_animation:16` — декорации, активируемые
  триггерами игрока/ключа.
- **Ark_Moor.** 8 Summon, TEAM 1, `AI_USEFLAGS 0` (кроме sk1),
  `SPEED_FORWARD 3–4` вместо 8 — медленная свита; спавн путями
  be1_s/bsk/platta с эффектами Skel01_fx; `ON_DIE → be2_s`.

## Призыв и тайм-аут

`RpgWeapons.xrg → weapon_staff_doom` (StaffSummon): `summon
AI_Skeleton_Summon`, мана 150, `compisduration 20` (вывод: 20 с),
`maxcompisar 1`, задержка 3.5, дистанция 50–150. Механика
тайм-аута общая (`0x1045` + слот 63 «мёртв и неподвижен»,
[character.md](../../analysis/gameplay/character.md)): скелет умирает с
`SkeletonTimeoutEffect` и `gol_aichar`. Рантайм не проверен.

## Урон, смерть, появление

- Входящий: DF везде Crush 1.2 / Hack 1.1 / остальное 1.0
  (у Summon ноги/руки 0.25/0.5 от стихий). PF: 0.5 ближний и
  стихии; магия 0.3 (base–L3), 0.5 (L4, L7), 0.2 (L8), 0.4
  (Summon). Формула `DF·(1−PF)` — из готового разбора.
- Квирк данных: во всех строках защиты `Crush=0,5` с запятой;
  как парсится — не установлено, не чинить молча.
- Появление: `animlist:245` + `ske_spawn01` + `SkeletonSpawn`
  (наследуется всеми L; у Summon `SkeletonSpawn2`). Смерть:
  `deatheffect_skeleton` / `attach_hit_skeleton`, у теней —
  shadow-варианты. Звук/эффект появления только со `SPAWN_ANIM`.
- Дропы: `item_coin`, `item_potion_health`, один сапфир (Vatar).

## Места в уровнях (101 инстанс, 10 миров)

Присутствие — по `TemplateChain` (сильно); связи — по именам
(средне). Все живые — `FLAGS WaitSpawn`, спавн через `0x100B`.

- **Zuranas_Mansion (13×L0).** Черепа `SkullJaw` + эффекты
  `Skel_PackN`; триггер (Player-Once или попадание) → путь
  `SkelNCtrl`: снести череп (`0x30`), вспышка пака, спавн скелета.
- **Sanctuary (9×L4).** Свита личей: пути `lch*_gr*` с зелёными
  частицами и `forc_magicc04b` спавнят за 1.1 с; `ON_DIE →
  lch1_wi_1 / zlch_mid` (счётчики). HP у всех 90.
- **Underworld_I (13×L5 + 5×L6 + L7).** Волны `Skel00NEP`:
  спавн + `0x31 dem_expl11a` + `0x1011` (назначение не
  установлено). L5 с разным ITEM0; L6 — луки с огнём; L7
  `ON_DIE → blobber` (цель вне выборки).
- **Underworld_II (L7).** Одиночка `skel`: HP 200, Berserker,
  зрение/aware 2000, `ON_DIE → bring_down`; спавн Player-триггером.
- **Vatar (39×L8).** Армия: пути `SkelFx*` (t=1, `forc_magicc03b`)
  и `spawn_*` (t=7, эфир, самоликвидация). `ON_DIE` открывают
  двери (`door_block2_s`) и квиты (`spawn_4`, `SkelFx*`).
  Квирк: `SkelFxV3` будит SkelV2, у SkelV3 спавнера нет в выборке.
- **Mansion/Deserted/Ark_Moor** — см. раздел переходов.
- Не скелеты несмотря на имена: `Skel004_2` (маг), `SkelU5v–U7v`
  и `spawn_s3n` (`AI_LICH_L3`), `Skel_Pack*` (эффекты).

## Survival и кампания

В `Campaign.xrg` скелетов нет ни в одном `survival_enemies`
(проверены все строки: волны из boarrider/huntress/knight/wizard/
engineer/druid/wolfrider/assassin/bombardier/lich). Общий код волн
взят из готового разбора ([game.md](../../analysis/gameplay/game.md),
`GC:0x100437E5`/`GC:0x10044025`); повторный аудит не делался.

## Ремейк и ошибки оригинала (только скелетное)

Статический вывод, рантайм не запускался.

- Своего кода скелета нет: поиск `Skeleton` в `AI/` даёт только
  3D-skeleton модели. Поведение задаётся данными.
- Структура покрывает сценарии: Follow/Hold/Patrol/Guard/Lead —
  [AiCore.Behaviours.cs](../../src/Reclave.Game.Server/AI/AiCore.Behaviours.cs);
  импульсы 41–54 (42 aware, 43 sight — порядок совпал), 64–74,
  96–100, 0/1/2/17/28 —
  [AiCore.Impulses.cs](../../src/Reclave.Game.Server/AI/AiCore.Impulses.cs);
  `staffsummon` — `CharacterObject.cs`, `AiWeapon.cs:159`;
  `TIMEOUT_SOUND` парсится (`CharacterObject.cs:469`).
- Не проверено: срок 20 с и смерть по тайм-ауту, правила
  размещения призыва (50–150, margin 30), поведение
  `switchweapon` с кинжалом, P0 0/1 у `0x100B`. Parity не заявляется.
- Общие Р15 (бит DETECTED, тип-как-индекс — касается
  многопушечных скелетов, токены Explore — скелетов не касается,
  т.к. Explore нет) — см. [nightcrawler](../../docs/ai/nightcrawler.md),
  не перепроверялись.

## Предложенные проверки (не запускались)

1. **Череп Зураны.** Игрок входит в комнату Skel1/2. Ожидание:
   череп снесён, пак вспыхнул, скелет встал за ~0.6 с.
2. **Срыв с поста.** Ударить Skelly1. Ожидание: Hold→Survive,
   sightrange 700, атака игрока; при споттинге — спавн MegaTrapTrg.
3. **Конвой.** Игрок у триггера Skel008. Ожидание: скелеты едут за
   путями ~19 с, затем release + Berserker; ранение — досрочный срыв.
4. **Посох рока.** Призвать при мане 150+. Ожидание: Summon-follower
   на 20 с, затем смерть с SkeletonTimeoutEffect; второй призыв
   при живом — отказ (`maxcompisar 1`).
5. **Союзники.** Бой у wizskel01/02. Ожидание: бьют монстров
   (TEAM 0), смерть шлёт `wizwait`.
6. **Ватар.** Убить spawn_s5/s6. Ожидание: срабатывает `door_block2_s`;
   SkelV3 без спавнера — проверить, встаёт ли вообще.

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg → Ai_Skeleton[_L0–L8][_Summon]`
  (строки ~4703–5110); `TplCharacters.xrg → template_char`; копии:
  [registry](../../analysis/work/muse-units/registry/).
- Оружие: `RpgWeapons.xrg` (урон см. таблицу), посох рока
  (~строка 2324, `summon` 2370); стрелы `RpgAmmo.xrg →
  template_arrow_fire`.
- Расстановки: [skeleton.json](../../analysis/work/muse-units/worlds/skeleton.json)
  (10 миров); слияние: `census-managed-current.json → Templates`
  (11 шаблонов) и `Worlds[].Ai`.
- Механика (готово, здесь не перепроверялось):
  [ai.md](../../analysis/gameplay/ai.md),
  [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md)
  (поведения 64–74, импульсы, личности),
  [character.md](../../analysis/gameplay/character.md) (спавн/смерть/
  тайм-аут), [objects.md](../../analysis/gameplay/objects.md) (коды
  `0x30/0x31/0x33/0x110/0x111/0x100B/0x100C`),
  [rpg.md](../../analysis/gameplay/rpg.md) (предметы, урон).
- Функции из разборов: `GC:0x1007FA80` Survive, `GC:0x1007DF10`
  Hold, `GC:0x1007D610` Follow, `GC:0x1009E0F0` Berserker,
  `GC:0x100AD750` OnImpulse (слот 69), `GC:0x100AC7F0`
  SetBehaviour, `GC:0x100B02E0` разбор ключей, `GC:0x101462A0`
  появление, `GC:0x1014FC80` смерть, слот 63 тайм-аут.
- Оригинал (не копировать): `Sbz1/Models/Players/Skeleton/`,
  `Sbz1/Dialogues/Dlg_Skeleton.xrg`, `Dlg_Hellbone.xrg`.

Полные имена назначенных вариантов этого разбора: `Ai_Skeleton`, `Ai_Skeleton_L0`, `Ai_Skeleton_L1`, `Ai_Skeleton_L2`, `Ai_Skeleton_L3`, `Ai_Skeleton_L4`, `Ai_Skeleton_L5`, `Ai_Skeleton_L6`, `Ai_Skeleton_L7`, `Ai_Skeleton_L8`, `Ai_Skeleton_Summon`.
