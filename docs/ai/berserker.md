# Berserker (берсерк / огр)

Тяжёлый пехотинец ближнего боя тёмной стороны (`team 1`). Все боевые варианты — только NPC под общим ядром `Character`; игровые варианты (`player_berserker`, `A1–A3`) — управление игроком, автономного ИИ у них нет. `template_berserker`, `Ai_Berserker` — базовые шаблоны, не живые юниты.

Модель — `Models\Players\Ogre`: `ogre.xmd` (база/L0), `ogreA1/A2/A3.xmd` (L1/L2/L3; Captain — `OgreA1`). Свой список анимаций — `Anim\Anim_Berserker.xrg` (Unarmed/Dagger/Sword/Axe/Hammer/Crossbow-стойки, комбо `FwdAttack1/Attack1`, `Dead_*`; `Hammer_Attack1*` закомментированы). Реплики — `Dialogues\Dlg_Berserker.xrg`: боль 25–26, смерть 27–30, атака 40–41, idle/detect/spot/charge/taunt/surprised 60–66, субтитры 100–101 (звук `ogre_special12a`).

## Варианты

### Сводка: родители и ИИ

| Вариант | Родитель | CHARACTER | AI_TYPE / поведение / личность |
|---|---|---|---|
| `Ai_Berserker` (база) | `template_berserker` | `Beserker` sic! | Character (насл. от `template_char`) / Survive (умолч.) / Normal (умолч.) |
| L0 | `ai_berserker` | Berserker | то же наследование; всё по умолчанию |
| L1 | `ai_berserker` | Berserker Basher | то же |
| L2 | `ai_berserker` | Berserker Headsmasher | то же; **нигде не расставлен** (см. ниже) |
| L3 | `ai_berserker` | Berserker Brute | то же |
| Captain | `ai_berserker` | Bor'je | то же; `AI_USEFLAGS combo+switchweapon` только у инстанса `endboss` |

Источник: блоки `*Ai_Berserker*` в `Tpl_AICharacters.xrg`; слияние подтверждено `census-managed-current.json` → `Templates` (у всех шести `CoreType: Character`, `Behaviour: Survive`). Ни один шаблон не задаёт `AI_BEHAVIOUR`/`AI_PERSONALITY` явно.

### Сводка: прочность, оружие, тактика

| Вариант | HP | Оружие (урон) | skill | ai_skill/aim/maxspeed | charge/dodge/riposte/wait/taunt/standfast/flank |
|---|---:|---|---|---|---|
| База | 100 | — | 0.5 | — | 30/2/20/5/20/30/10 |
| L0 | 100 | `weapon_hammer_spiked` (40) + `weapon_dagger_long` (20) | 0.5 | 20/1/6.75 | 30/2/15/5/20/30/10 |
| L1 | 150 | `weapon_hammer_heavyclub` (70) + dagger_long | 0.7 | 50/3/7.0 | 30/2/10/4/15/20/15 |
| L2 | 200 | `weapon_axe_great` (150) + dagger_long | 0.85 | 70/6/7.25 | 30/10/15/5/10/15/20 |
| L3 | 400 | `weapon_axe_shatter` (210) + dagger_long + `item_shield_thorn` | 1.0 | 90/10/7.5 | 30/15/15/5/5/10/30 |
| Captain | 150 | heavyclub + `item_shield_thorn` | 0.7 | 50/3/7.0 | как L1 |

Все: `team 1`, `ai_useflags switchweapon` (шаблон), `ai_evadespeed 5` (насл.), `speed_jump 18`, `phys_height_crouch 22`. Заклинаний нет. Урон оружия — из `RpgWeapons.xrg` (подтверждено чтением блоков).

### Бонусные варианты того же типа

- `Ai_Bomb_Ogre` (`TplChallenge.xrg`): огр-бомбист, Patrol по `bomb_target`, ON_SPAWN импульс 28 (`MoveTo` к цели), ON_DIE `0x110;em_ogre;1` + `0x1014;$player;10`. Отдельный тип поведения (камикадзе), не ступень.
- `Ch_Ogre_1`, `Ch_Ogre_1b` (`TplChallenge.xrg`): Survive, `AI_DESTROYTIMER 15`, `AI_ONSTART_IMMUNE 1`, ON_SPAWN импульс 20 (сырой вектор хода `1,0,0`).
- `player_berserker` + `A1–A3` (`TplCharacters.xrg`): управление игроком (ключа `NPC_AI` нет — подтверждено чтением блока). Лоадаут: `weapon_axe_shatter` + `weapon_crossbow_heavy` (урон 65, дальность 2048) + `item_shield_thorn`; `ai_useflags shockwave+magicshield+summon+combo+switchweapon+alwaysblock+scriptmute`.

## Общее поведение (движок) и числа юнита

Ядро — общее `Character` (особого ядра нет): активация/LOD, WaitSpawn, восприятие, Survive/Explore/Engage, доставка сообщений — как в [nightcrawler.md](nightcrawler.md) и [ai.md](../../analysis/gameplay/ai.md); самостоятельно перепроверялись только числа и ключи этого юнита. Числа юнита: `AI_ACTIVATIONTIME 20` (насл.), idle-интервалы 5/50, `RANK` по умолчанию (40 у `1stWaveOgre`, 70 у `StairGuard1` — явно).

Личность `Berserker` (ставится уровнями 224 объектам; у берсерков — у ~половины инстансов явно): пороги удара/выстрела 50–75/50–100, боевое поведение всегда Engage (`GC:0x1009E0F0`), **никогда не уклоняется и никогда не блокирует щитом**, терпение 0–49 — [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md#личности). Исключение: `HoldingOgre` (Ark_Moor) явно `Normal` — единственный «трусливый» огр, блокирует как Normal.

Переходы «условие → действие» — каркасом мирных поведений: SPOTTED-враг → подповедение от личности (Engage); только DETECTED → шум → расследование; таймер шума `+1100·(4/5/6)`. Ближний бой — общим рейтингом `GC:0x10093140`; щит L3/Captain реально блокирует только при личности Normal (у Berserker блок запрещён личностью).

## Поведения и личности у этого юнита

По `berserker.json` (32 инстанса, 9 миров): Survive по умолчанию, Hold (5: `TellyOrge`, `HoldingOgre` с `AI_MAXDISTANCE 256`, `StairGuard1`, `sb_ogre_ch` с `MAXDIST 0`, `Berz`-группа частично), Patrol (4: `NoJumpOgr`+путь, `ogre0`, волны), Follow (`BD3` за `BoatOgre`), Engage (`ab_e3`), Lead (`BoatOgre` — **теряется**: ключ `AI_BEHAVIOUR Lead` движок не понимает, получается Survive; это тот самый 1 объект из статистики общего разбора).

Уникальные приёмы уровней: слепоглухие катсценные огры (`SIGHTRANGE/HEARINGRANGE 1`, `ancestors` 260/263; `SIGHT 2` у `ogr_doorbrk_ch`; `SIGHT 90` у `Leader1`); `AI_PATH` при поведении Survive у `Leader1` (путь не используется — вывод, ключ читают только Patrol/Lead); `AI_TARGET $player` у `ab_e3` (не резолвится — по общему разбору); стартовая пауза (`AI_IMPULSE0 2` / `AI_ONSTART_PAUSE`) снимается импульсом 0, в т.ч. через `AI_ONENEMYSPOTTED_RELEASE`.

## Бой, урон, смерть

Оружие — только рукопашное у NPC (арбалет — только у player-варианта). Рост по ступеням: 40 → 70 → 150 → 210 базового урона; L3/Captain носят шипастый щит (защита + урон брони, точные цифры щита — не установлены, в `RpgWeapons.xrg` нет). Защита растёт: melee-`protection_factor` 0.1 (L0) → 0.3 → 0.5 → 0.7 (L3); голова ×2 от стихий, Sniper ×4 (L0/L1/Captain) / ×3 (L2/L3) — подтверждено чтением `damage_factor_*` блоков.

Смерть — общая (`GC:0x1014FC80`, анимации из наследуемого `DEATHANIMS`); особых фаз, призывов и исчезовений у типа нет. Сценарные `ON_DIE`: победа уровня (`endboss` → `0x110;win_game;1`), открытие двери (`HiddenOgre3` → `HidnDoor4Trg`), триггеры (`booker_tr`, `GobBomDown`, `ogrondie_ep`). Дропы уровнями: `item_coin`, `item_potion_health`.

## Места в уровнях и сценарии

Степень доказательства: прямые записи `berserker.json` (цепочка шаблонов + узел объекта + связанные ENGINE_PATH/TRIGGER_EXT) — высокая. Итог: L3 ×20, L1 ×6, L0 ×5, Captain ×1; **L2 — 0 размещений во всех 148 мирах** (шаблон существует, но ни один мир его не ставит — подтверждено отсутствием в экстракте).

| Мир | Инстансы | Сценарий |
|---|---|---|
| `ancestors.XW` | L3 `BoatOgre` + L1 `BD3` (Follow), L1 `Berz1` (щит), L3 `Berz2/BerZ3(H P200)/Berz3` | Лодочная катсцена: импульсы follow 1/3 по путям `OrgeRun/OrgeRun3`, звуки `ogre_special11a/12a`; `Rushers1` |
| `Ark_Amar.XW` | L3 ×3 (`ogrwt_ch`, `fp_ber_ch`, `kber1_ch`) | Скриптовые анимации `Gameplay\elm_5:10/11` (импульс 5), `ON_INJURED`-релиз, `ONSTART_IMMUNE/PAUSE` |
| `Ark_Moor_L.XW` | L3 ×10 (волны, `HiddenOgre×3`, `TellyOrge`, `HoldingOgre`, `stair_e2`…) | Волновые спавны `0x100b`, триггерные засады, даунгрейд оружия до `axe_great`, `ON_DIE` открывает дверь |
| `Celadia_Village_D.XW` | L0 `rescogr_ch` (`TEAM -2`, безоружен `item_none`, NonPushable) | Пленный: `tied-up`-анимация, импульс 40 меняет команду на 1, затем спавн. `TEAM -2` — не установлено (вывод: нейтральный до освобождения) |
| `Deserted_Temple.XW` | L1 ×4 (`Leader1`, `StairGuard1` Hold+`FRIEND`, `ab_e3` Engage, `Blower01`) | Подкрепления, связка стражей, `ab_e3` с `weapon_axe_kama` |
| `Divided_City.XW` | L0 `ogr_doorbrk_ch` (HP 200), L0 `NoJumpOgr` Patrol, L3 `sb_ogre_ch`, L3 `ogreboss_ch` | Взлом двери (`elm_5:7`, импульс 6), мини-босс `ogreboss_ch` (SKILL 80, `ON_DIE GobBomDown`) |
| `Highvalley.XW` | L0 `ogre0` (Patrol+пауза, звук `ogre_special08a`), L0 #113 без TARGETNAME | #113: без имени и видимого триггера — как спавнится, не установлено |
| `Iellon_Outpost_L.XW` | Captain `endboss` (`SIGHT 800`, combo) | Финал уровня: смерть = `win_game`; `ON_INJURED` → импульс 0 (сброс паузы) |
| `Ur-Annon_Island.XW` | L3 `flyingber` (`TEAM 0`!) | Огр на светлой стороне; `ONSPAWN_PUSH 50` + звук `ogre_special05a` — влетающий вход |

## Отличия ремейка, ошибки оригинала, Р15

Статический вывод (runtime не проверялся; поиск `(?i)berserk` по `src/` — совпадений нет, т.е. спецкода юнита в ремейке нет, идёт общим путём `Character`):

- Ошибка оригинала (сохранить исправление по Р15): `*character Beserker` в `Ai_Berserker` — опечатка; L-ступени пишут правильно.
- Подтверждённые особенности дизайна (сохранять): слепоглухие катсценные огры; `TEAM -2`/`TEAM 0` инстансы; даунгрейд оружия L3→`axe_great` в Ark_Moor; `HoldingOgre`-Normal; `endboss`-победа.
- Квирки движка, затрагивающие юнита (общий разбор, не перепроверялись): потеря `AI_BEHAVIOUR Lead` и `AI_TARGET $player`; `AI_PATH` без Patrol; `0x1014;$player;10` у бомбиста (по общему разбору — «награда игроку», точный эффект — не установлено).
- Общие Р15/DETECTED/Explore-токены/выбор оружия — см. [nightcrawler.md](nightcrawler.md), здесь не дублируются.

## Предложенные проверки (не запускались)

1. L3 vs L0: заспавнить обоих против игрока; ожидать у L3 урон ~210 против ~40 и отсутствие блока/уклонений (личность Berserker из уровня).
2. `HoldingOgre`: нанести удар щитоносцу-Normal; ожидать блок щитом, в отличие от L3-Berserker.
3. `BoatOgre`: стартовать `ancestors`; ожидать поведение Survive (не Lead) + follow-импульсы по `OrgeRun`.
4. `rescogr_ch`: проиграть `rescogr_ep`; ожидать tied-up-анимацию, смену команды −2→1 и спавн.
5. `endboss`: убить Captain в `Iellon_Outpost_L`; ожидать `win_game`.
6. `flyingber`: заспавнить; ожидать бой на стороне игрока (`TEAM 0`) и толчок при появлении.

## Ссылки

- Шаблоны: `Tpl_AICharacters.xrg` (`*Ai_Berserker`, `*Ai_Berserker_L0/L1/L2/L3`, `*Ai_Berserker_Captain`), `TplCharacters.xrg` (`*template_berserker`, `*player_berserker*`), `TplChallenge.xrg` (`*Ai_Bomb_Ogre`, `*Ch_Ogre_1/1b`); локальные копии — [registry](../../analysis/work/muse-units/registry/).
- Размещения: [berserker.json](../../analysis/work/muse-units/worlds/berserker.json) (9 миров, 32 инстанса); слияние — [census-managed-current.json](../../analysis/work/ai/census-managed-current.json) → `Templates`.
- Оружие: `RpgWeapons.xrg` (`weapon_hammer_spiked/heavyclub`, `weapon_axe_great/shatter`, `weapon_dagger_long`, `weapon_crossbow_heavy`).
- Игра: `Sbz1/Anim/Anim_Berserker.xrg`, `Sbz1/Dialogues/Dlg_Berserker.xrg`, `Sbz1/Models/Players/Ogre/*.xmd`.
- Общее ядро: [nightcrawler.md](nightcrawler.md), [ai.md](../../analysis/gameplay/ai.md), [ai-behaviours.md](../../analysis/gameplay/ai-behaviours.md) (личности, импульсы `GC:0x100AD750`, приказ 36, поведение 74), [character.md](../../analysis/gameplay/character.md) (анимации 5/6), [objects.md](../../analysis/gameplay/objects.md) (`0x111`/`0x100B`/`0x31`).
- Ремейк: [AI](../../src/Reclave.Game.Server/AI/) (совпадений `berserk` нет — общий путь).

Полные имена назначенных вариантов этого разбора: `Ai_Berserker`, `Ai_Berserker_L0`, `Ai_Berserker_L1`, `Ai_Berserker_L2`, `Ai_Berserker_L3`, `Ai_Berserker_Captain`.

## Дополнение: динамические волны Survival

Дополнительная проверка первичных данных вызывающей стороной: `Campaign.xrg` → `challenges` → `SURVIVAL_ENEMIES`. Это динамическое появление; отсутствие статической расстановки в `OBJECTATTRIBS` его не исключает.

| Испытание | Мир | Волна: шаблон × количество |
|---|---|---|
| `l_c3_2` | `hagastrom` | 4: `Ai_berserker_L2` ×1 |
| `l_c3_3` | `hagastrom` | 2: `Ai_berserker_L3` ×1; 3: `Ai_berserker_L3` ×2; 4: `Ai_berserker_L3` ×2 |

После успешного создания каждого врага `GC:0x100437E5` шлёт `0x111/98` (личность **Berserker**) и `0x111/42` со строкой `16000` (**AI_AWARENESS=16000**, поле ядра +1056, `GC:0x100AD750`). Это переопределяет соответствующие настройки шаблона; HP, оружие и прочие данные берутся из названного шаблона.

Точка появления — свободная `info_player_start`: `GC:0x10040455` при параметре 0 сортирует сначала точки с TEAM=1, затем TEAM=0, далее прочие, внутри группы — дальше от первого игрока. TEAM точки не является новым TEAM самого юнита. `GC:0x10044025` опрашивает врагов сообщением `0x1002` и запускает следующую волну, когда текущая перебита.

Условия и команды проверены статически по оригинальным функциям вызывающей стороной; запуск Survival не проводился. Общая механика: [game.md](../../analysis/gameplay/game.md). Точные записи: [campaign-survival.json](../../analysis/work/muse-units/campaign-survival.json).
