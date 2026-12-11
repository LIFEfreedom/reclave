# Поведение юнитов Enclave

Статический разбор оригинальных данных и `GameClasses.dll` для ремейка. Подготовлены 46 документов: каждый тип исследован одним отдельным запуском Muse с моделью `muse-spark-1.3-contributor`, `effort=max`; одновременно работали не более двух процессов этой задачи. Повторных запусков не было. Завершено 2026-10-05; журналы запусков, охват шаблонов, ссылки и кодировка проверены.

Варианты сложности, призыва и сюжетных сцен находятся внутри документа соответствующего типа. Таблица ниже охватывает все 156 верхних блоков `Tpl_AICharacters.xrg`, включая два базовых шаблона животных, а также отдельные типы из `TplChallenge.xrg` и бонусных player-шаблонов `TplCharacters.xrg`. Остальные player/Challenge-варианты рассматриваются с соответствующим семейством.

Перепись первичных объектов просмотрела 148 файлов миров: 57 корневых уровней и 91 вложенный ресурс. Отсутствие размещённого объекта не доказывает отсутствие динамического призыва или скриптового появления. Связи сценариев, найденные поиском подстроки имени, требуют проверки конкретного адресата.

Динамические волны проверены отдельно по `Campaign.xrg`: 12 испытаний Survival используют 12 семейств юнитов. При создании врагов оригинал назначает личность Berserker и `AI_AWARENESS=16000`; соответствующие документы содержат список волн и подтверждённые переопределения.

Документы описывают условия активации, восприятие и цели, движение, бой, сценарные команды, варианты, различия с текущим кодом и предлагаемые проверки. Статический анализ не подтверждает прохождение runtime- или ручных проверок. Сравнения с ремейком относятся к состоянию рабочего дерева во время конкретного запуска: параллельные изменения кода могут появиться позже.

Исходные данные: [общий разбор ИИ](../../analysis/gameplay/ai.md), [поведения](../../analysis/gameplay/ai-behaviours.md), [навигация](../../analysis/gameplay/ai-navigation.md), [RPG](../../analysis/gameplay/rpg.md). Полные декомпиляции и извлечённые ресурсы остаются в `analysis/work/` и `analysis/ida/`, которых [в репозитории нет](../../analysis/README.md); публичные документы пересказывают поведение своими словами.

| Тип | Назначенные шаблоны |
|---|---|
| [AncestorHead](ancestorhead.md) | `Ai_Special_AncestorHead` |
| [AncestorWarrior](ancestorwarrior.md) | `Ai_AncestorWarrior`, `Ai_AncestorWarrior_L0`, `Ai_AncestorWarrior_L1`, `Ai_AncestorWarrior_L2`, `Ai_AncestorWarrior_L3`, `Ai_AncestorWarrior_L4`, `Ai_AncestorWarrior_L5`, `Ai_AncestorWarrior_L6`, `Ai_AncestorWarrior_L7` |
| [Archer](archer.md) | `Ai_Archer`, `Ai_Archer_L0`, `Ai_Archer_L1`, `Ai_Archer_L2`, `Ai_Archer_L3` |
| [Assassin](assassin.md) | `Ai_Assassin`, `Ai_Assassin_L0`, `Ai_Assassin_L1`, `Ai_Assassin_L2`, `Ai_Assassin_L3` |
| [Assembly](assembly.md) | `Ai_Assembly_L0`, `Ai_Assembly_Act`, `Ai_Assembly_ActNoCull` |
| [AssemblyGuard](assemblyguard.md) | `Ai_AssemblyGuard_L0` |
| [Ayndirel](ayndirel.md) | `Ai_Special_Ayndirel`, `Ai_Special_Ayndirel_Act` |
| [Berserker](berserker.md) | `Ai_Berserker`, `Ai_Berserker_L0`, `Ai_Berserker_L1`, `Ai_Berserker_L2`, `Ai_Berserker_L3`, `Ai_Berserker_Captain` |
| [boar](boar.md) | `template_boar`, `Ai_Boar`, `Ai_Boar_L0`, `Ai_Boar_L1`, `Ai_Boar_L2`, `Ai_Boar_L3` |
| [Boarrider](boarrider.md) | `Ai_Boarrider`, `Ai_Boarrider_L0`, `Ai_Boarrider_L1`, `Ai_Boarrider_L2`, `Ai_Boarrider_L3` |
| [Bombardier](bombardier.md) | `Ai_Bombardier`, `Ai_Bombardier_L0`, `Ai_Bombardier_L1`, `Ai_Bombardier_L2`, `Ai_Bombardier_L3`, `Ai_Bombardier_Act`, `Ai_Bombardier_Ghost`, `Ai_special_Bombardier_Torch` |
| [Dragon](dragon.md) | `Ai_Special_Dragon` |
| [DragonBat](dragonbat.md) | `Ai_DragonBat`, `Ai_DragonBat_L0`, `Ai_DragonBat_L1` |
| [Druid](druid.md) | `Ai_Druid`, `Ai_Druid_L0`, `Ai_Druid_L1`, `Ai_Druid_L2`, `Ai_Druid_L3` |
| [Durzu](durzu.md) | `Ai_Special_Durzu` |
| [Engineer](engineer.md) | `Ai_Engineer`, `Ai_Engineer_L0`, `Ai_Engineer_L1`, `Ai_Engineer_L2`, `Ai_Engineer_L3` |
| [Golem](golem.md) | `Ai_Golem`, `Ai_Golem_L0`, `Ai_Golem_Summon` |
| [Huntress](huntress.md) | `Ai_Huntress`, `Ai_Huntress_L0`, `Ai_Huntress_L1`, `Ai_Huntress_L2`, `Ai_Huntress_L3` |
| [Jasindra](jasindra.md) | `Ai_Special_Jasindra` |
| [Knight](knight.md) | `Ai_Knight`, `Ai_Knight_L0`, `Ai_Knight_L1`, `Ai_Knight_L2`, `Ai_Knight_L3`, `Ai_Knight_Commander` |
| [Lich](lich.md) | `Ai_Lich`, `Ai_Lich_L0`, `Ai_Lich_L1`, `Ai_Lich_L2`, `Ai_Lich_L3` |
| [Lorus](lorus.md) | `Ai_Special_Lorus` |
| [Marcus](marcus.md) | `Ai_Special_Marcus` |
| [Marna](marna.md) | `Ai_Special_Marna` |
| [Mordessa](mordessa.md) | `Ai_Mordessa`, `Ai_Special_Mordessa`, `Ai_Special_Mordessa_ArkMoor`, `Ai_Special_Mordessa_Act1`, `Ai_Special_Mordessa_Act2`, `Ai_Special_Mordessa_Act3` |
| [Nightcrawler](nightcrawler.md) | `Ai_Nightcrawler_L0`, `Ai_Nightcrawler_L1`, `AI_NightCrawler_CloseTargeted`, `AI_Nightcrawler_SpiritSpawn`, `Ai_Nightcrawler_Small_L0` |
| [Paladin](paladin.md) | `Ai_Paladin`, `Ai_Paladin_L0`, `Ai_Paladin_L1`, `Ai_Paladin_L1_Act`, `Ai_Paladin_L2`, `Ai_Paladin_L3` |
| [Scaara](scaara.md) | `Ai_Scaara_L0` |
| [Skeleton](skeleton.md) | `Ai_Skeleton`, `Ai_Skeleton_L0`, `Ai_Skeleton_L1`, `Ai_Skeleton_L2`, `Ai_Skeleton_L3`, `Ai_Skeleton_L4`, `Ai_Skeleton_L5`, `Ai_Skeleton_L6`, `Ai_Skeleton_L7`, `Ai_Skeleton_L8`, `Ai_Skeleton_Summon` |
| [Sorceress](sorceress.md) | `Ai_Sorceress`, `Ai_Sorceress_L0`, `Ai_Sorceress_L1`, `Ai_Sorceress_L2`, `Ai_Sorceress_L3` |
| [Stonegnome](stonegnome.md) | `Ai_Stonegnome_L0`, `AI_StoneGnome_DurzuSpawn` |
| [Vatar](vatar.md) | `Ai_Special_Vatar` |
| [Vulture](vulture.md) | `Ai_Vulture`, `Ai_Vulture_L0`, `Ai_Vulture_L1` |
| [Wizard](wizard.md) | `Ai_Wizard`, `Ai_Wizard_L0`, `Ai_Wizard_L1`, `Ai_Wizard_L2`, `Ai_Wizard_L3` |
| [wolf](wolf.md) | `template_wolf`, `Ai_Wolf`, `Ai_Wolf_L0`, `Ai_Wolf_L1`, `Ai_Wolf_L2`, `Ai_Wolf_L3` |
| [Wolfrider](wolfrider.md) | `Ai_Wolfrider`, `Ai_Wolfrider_L0`, `Ai_Wolfrider_L1`, `Ai_Wolfrider_L2`, `Ai_Wolfrider_L3` |
| [Wraith](wraith.md) | `Ai_Wraith`, `Ai_Wraith_L0`, `Ai_Wraith_L1`, `Ai_Wraith_L2`, `Ai_Wraith_L3` |
| [Zale](zale.md) | `Ai_Zale`, `Ai_Special_Zale`, `Ai_Special_Zale2`, `Ai_Special_Zale_Act` |
| [Zurana](zurana.md) | `Ai_Special_Zurana`, `Ai_Special_Zurana_Copy` |
| [Goblin_Bomber](goblin_bomber.md) | `Ai_Bomb_Goblin` |
| [Berserk_Bomber](berserk_bomber.md) | `Ai_Bomb_Ogre` |
| [Sniper](sniper.md) | `template_sniper`, `Ch_Sniper1`, `Ch_Sniper2`, `Ch_Sniper3`, `Ch_Sniper4`, `Ch_Sniper5`, `Ch_Sniper6` |
| [DragonWizard](dragonwizard.md) | `Ai_DragonWizard_L0`, `Ai_DragonWizard2_L0`, `Ai_DragonWizard3_L0`, `Ai_DragonWizard4_L0` |
| [9320](9320.md) | `player_9320` |
| [Feticia](feticia.md) | `player_feticia` |
| [Mondelore](mondelore.md) | `player_mondelore` |
