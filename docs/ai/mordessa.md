# Mordessa (Мордесса)

Маг-босс и сюжетный персонаж: ядро `CHARACTER`, поведение по умолчанию Survive, личность Normal. Живых вариантов пять (все `Ai_Special_*`); базовый `Ai_Mordessa` нигде не размещён. Управления игроком, Challenge- и бонусных вариантов нет. Один настоящий бой — `murran` в Ark_Moor_L; один бой-засада — `mord_z` в Ur-Annon; остальное — роликовые куклы `MordAnim` в CSD-мирах и два слепых пролёта в Ark_Moor.

Самостоятельно сверены: все 6 шаблонов, оружие, 11 размещений в 9 мирах, их скрипты. Общее ядро/восприятие/Survive/Engage не перепроверялись — см. [nightcrawler.md](nightcrawler.md) и [ai.md](../../analysis/gameplay/ai.md), `ai-behaviours.md`. Пометы: [данные] — первичка, [общее] — готовое исследование, [вывод], [не установлено].

## Варианты

Родитель базы — `template_char` из `TplCharacters.xrg:1`. Ни один шаблон не задаёт `AI_TYPE`/`AI_BEHAVIOUR`/`AI_PERSONALITY`: тип Character [данные-наследование], поведение Survive и личность Normal [общее-умолчания].

### Ai_Mordessa (база, не размещена)

- Файл: `Tpl_AICharacters.xrg:3730`. `character Mordessa`, модель `players\Mordessa\Mordessa`, `animlist anim_archer`, `team 1`, `dialogue Dlg_Mordessa`, `lipsync_limits -5,27`.
- Явное: HP/мана 1500/300; `skill_sword/magic 1.0`; скорости 10/10/18, `phys_height 35`, `ai_maxspeed 10`, `ai_evadespeed 10`, `ai_skill 80`, `ai_awareness 100`.
- Приёмы: `charge 20`, `dodge/riposte/wait/standfast/flank 0`. `ai_tauntchance` задан дважды (0, затем 10) — побеждает 10 [данные, за мусор отвечает порядок разбора].
- Флаги: `shockwave+magicshield+combo`. Нет `switchweapon`, нет `ai_useranged` (выкл. [общее]).
- Защита своя: 0.5 от всего, кроме `Magic+Summon` 0.2; урон по ногам 0.25 от стрел/магии, по рукам 0.5. Зрение/слух/FOV — умолчания 1000/500/135/50 [общее].
- Размещений нет: все 11 инстансов — Special-варианты [данные].

### Ai_Special_Mordessa (Ur-Annon)

- `Tpl_AICharacters.xrg:3784`, родитель `Ai_Mordessa`. Явное: посох в `item0`, щит в `item1`, меч в `item2`; `skill_sword/magic 1.2`; `ai_useranged 75` — единственный вариант с дальним приоритетом.
- HP 1500, флаги и скорости — от базы. Размещена 1 раз (`mord_z`, team перебит на 0).

### Ai_Special_Mordessa_ArkMoor (босс и пролёты)

- `Tpl_AICharacters.xrg:3800`. Явное: модель `Mordessab`; HP 1000/1000 (мана 300 от базы); те же 3 предмета; `useflags …+switchweapon` — единственный вариант с автосменой оружия.
- Размещена 3 раза в Ark_Moor_L (инстансы ниже перебивают флаги/зрение).

### Ai_Special_Mordessa_Act1 (безоружная кукла)

- `Tpl_AICharacters.xrg:3818`. Явное: `clientflags linkinfinite`; модель `MordessaPoint`; `item0/item1 item_none`. Меча нет и у родителя — безоружна [данные].
- 4 размещения: Csd01, Csd04, CSD07a, Mines_of_Ungard (там же перебит `MODEL` в нижнем регистре — та же модель [вывод]).

### Ai_Special_Mordessa_Act2 (кукла с посохом)

- `Tpl_AICharacters.xrg:3832`. Явное: посох + щит. 2 размещения: Csd03, Csd05.

### Ai_Special_Mordessa_Act3 (кукла с мечом)

- `Tpl_AICharacters.xrg:3843`. Явное: меч + щит. 1 размещение: Csd02.

## Ядро и общее поведение

- Тип Character, Survive→Engage, восприятие, память DETECTED, токены, LOD/активация — общие, см. [nightcrawler.md](nightcrawler.md); `AI_ACTIVATIONTIME 20` наследовано из `template_char`.
- Уникальное: связка маг+меч при `skill 80`; вес только `charge 20`, остальные приёмы 0 — в ближнем бою только рывок [данные+общее]; `ai_maxspeed/ai_idlespeed` 10 против типичных 6–8.
- Враги: team 1 — все, кроме своей команды и −2; `mord_z` с team 0 — все, кроме 0 и −2 [общее-таблица].

## Оружие и бой

- Посох `weapon_staff_mordessa` (`RpgWeapons.xrg:2462`): класс 33 `RANGED_MAGICSTAFF_MORDESSA`, урон 45 `magic+blockable`, перезарядка 1.5 с, мана 45 за выстрел (300 маны ≈ 6 выстрелов, реген 4/0.1 с после 3 с [данные]); дальность 2048 от `template_staff`. Волна при щите ближе 150, щит `mordessa_aura` (мана 4/с) [общее].
- Меч `weapon_sword_mordessa` (`RpgWeapons.xrg:764`): класс 3, урон 100 `slash+blockable`, `animtimescale 1.2`, комбо ×1/×1.5/×2 с окном 0.5 с (от `template_weapon_melee`), 7 базовых атак, дальность 256.
- Старт: баг выбора даёт первое выданное — посох у Special/ArkMoor/Act2, меч у Act3, кулаки у Act1 [общее]. Автосмена (мин. `ITEMTYPE`: меч 0 < посоха 0x11) — только у ArkMoor-шаблона; но босс `murran` перебивает флаги на один `combo`, т.е. остаётся на посохе, а меч ему включает скрипт приказом 24 [данные+вывод].
- `item_staff_shield` (слот 1) не имеет блока в скопированных registry — определение вне выборки [не установлено]. Блок/щит/уклонение — общие правила ([nightcrawler.md](nightcrawler.md)); `alwaysblock` нигде нет.

## Размещения и сценарии

| Мир | Объект | Шаблон | Роль |
|---|---|---|---|
| Ark_Moor_L | murran | ArkMoor | босс, бой |
| Ark_Moor_L | fly_murra2 | ArkMoor | скрипт-пролёт |
| Ark_Moor_L | fly_murra | ArkMoor | слепой пролёт, Hold |
| Ur-Annon | mord_z | Special | засада, дверь |
| 5 CSD-миров | MordAnim | Act1/2/3 | кукла ролика |
| Mines_of_Ungard | MordAnim | Act1 | кукла ролика |

Все боевые стоят `WaitSpawn` + `AI_ONSTART_PAUSE 1`; куклы — только пауза [данные].

### Босс murran (Ark_Moor_L, obj 569)

- Перебито: `USEFLAGS combo`, `ON_INJURED → MurranTalk1` (реплики 251/252/97, затем 78), `ON_DIE → уничтожить LooseTrg + заспавнить WinTrg`. Цели MurrTimer/WinTrg/LooseTrg в выборке отсутствуют — связь по именам [данные-частично].
- Пуск: триггер игрока (obj 123) → `MurranSpawnCtrl` → `0x100B` спавн → `cut_murran` → `murra_p`: следование (импульс 1), замещающая анимация (импульс 5, строка `Gameplay\magic:0` [не установлено]), отпуск (импульс 0) на 8-й секунде.
- Телепорты MurT1–4: импульс 16 (приклейка, режим 8), импульс 0, приказ 24 −1 (предыдущее оружие) [общее-значения].
- Итог: Survive/Normal с посохом, HP 1000, без щита/волны/автосмены; меч — только по скрипту.

### Пролёты fly_murra2 / fly_murra (Ark_Moor_L)

- `fly_murra2` (obj 477, `idle 10`): триггер `MurraJaktTrg` → путь `fly_murra2_p` (чередует следование 1/3/8, неуязвимость, реплика 78) → путь `fly_murra2pa` (реплика 98, FX MorFXStair) → уничтожение `0x30` на 6-й секунде. Первоисточник пуска пути в выборке нет [не установлено].
- `fly_murra` (obj 606): `Hold`, `maxdistance 4`, зрение/слух/чутьё 0, скорость 3 — слепая марионетка; путь `MurraShow1EP`: спавн → неуязвимость → следование → отпуск → уничтожение на 12-й секунде [данные].

### Засада mord_z (Ur-Annon_Island, obj 82)

- Перебито: `TEAM 0` (при шаблоне team 1 — враг игроку тёмной стороны [вывод]), `AI_ONSTART_IMMUNE 1`, `ON_DIE → спавн End_door + реплика 53 + глушение rattlesound2`.
- Путь `mor_ep`: спавн → реплики 48–52 (`0x100C`) → импульс 3 → отпуск (0) на 14-й секунде → снятие неуязвимости (`0x100D 0`) на 16-й. До этого — иммунная кукла; после — Survive с `useranged 75`.

### Куклы MordAnim (CSD01–05, CSD07a, Mines_of_Ungard)

- Пауза на старте, `USEFLAGS shockwave+magicshield` (без combo). Путь Master: `0x1017` цепляет ролик `Cutscenes\CSD_*`, sub-пути `Mordessa…Mordessa5` шлют `0x100C` (реплики 81–253 со звуками `csdXX_NN`). Автономного ИИ нет — чистые марионетки [данные].
- Привязка звуков к строкам `Dlg_Mordessa` — вне registry [не установлено].

## Кампания и Survival

- В `survival_enemies` Мордессы нет (проверено поиском по `Campaign.xrg`) — в волнах не участвует. Импульс Survival 42 = осведомлённость [общее-таблица], к ней неприменим.
- Кампания: `theme_mordessa2` — атмосфера 7 миссий; `weapon_sword_mordessa` — награда испытаний l_m14/d_m13. Это меч, не юнит [данные].

## Ремейк (статика; runtime не проверен)

- Спец-кода Мордессы нет; единственное упоминание — класс 33 `MORDESSA` в [AiWeaponRules.cs:31](../../src/Reclave.Game.Server/AI/AiWeaponRules.cs#L31).
- Ошибок оригинала у юнита не найдено; двойной `ai_tauntchance` — мусор данных, поведение определено порядком разбора. Общий баг стартового оружия и Р15 — см. [nightcrawler.md](nightcrawler.md), не перепроверялись.

## Проверочные сценарии (предложены, не запускались)

1. Исходно: murran заспавнен, игрок в радиусе. Триггер: LOS. Ожидание: огонь из посоха, без щита; меч только после приказа 24.
2. Исходно: бой с murran. Триггер: первое ранение. Ожидание: реплики MurranTalk1 (251/252/97).
3. Исходно: murran жив. Триггер: смерть. Ожидание: WinTrg заспавнен, LooseTrg уничтожен.
4. Исходно: mord_z до 14-й секунды. Триггер: урон. Ожидание: урона нет (иммунность); после 16-й — уязвим.
5. Исходно: mord_z мёртв. Триггер: смерть. Ожидание: End_door появился.
6. Исходно: игрок у MurraJaktTrg. Триггер: вход. Ожидание: fly_murra2 летит по пути, реплика 78/98, исчезновение на 6-й секунде пути.
7. Исходно: любая CSD-карта. Триггер: старт. Ожидание: MordAnim не отзывается на игрока (пауза), только реплики по таймлайну.

## Ссылки

- Шаблоны: registry `Tpl_AICharacters.xrg` — `Ai_Mordessa:3730`, `Ai_Special_Mordessa:3784`, `ArkMoor:3800`, `Act1:3818`, `Act2:3832`, `Act3:3843`; родитель `TplCharacters.xrg:1`.
- Оружие: registry `RpgWeapons.xrg` — меч `:764`, посох `:2462`, шаблоны `:1`, `:86`, `:1867`.
- Миры: [mordessa.json](../../analysis/work/muse-units/worlds/mordessa.json) (9 миров, 11 инстансов); census [census-managed-current.json](../../analysis/work/ai/census-managed-current.json) (CHARACTER/SURVIVE, fly_murra HOLD).
- Механики [общее]: [ai.md](../../analysis/gameplay/ai.md) (ключи/восприятие/оружие), `ai-behaviours.md` (импульсы 0/1/3/5/8/16/24, приказы, Hold), `objects.md` (`0x30/0x100B/0x100C/0x100D/0x1012/0x110/0x111`), `character.md` (ролики, `0x1017`), `world.md` (`0x1` — пауза пути), `game.md` (Survival).
- Ремейк: [AiWeaponRules.cs:31](../../src/Reclave.Game.Server/AI/AiWeaponRules.cs#L31).
