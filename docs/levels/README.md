# Разбор уровней и триггеров Enclave

Статус: сохранено 57 из 57 разборов. Все уровни разобраны. Очередь и журналы запусков — `analysis/work/muse-levels/`; этой папки в репозитории нет, см. [«Чего нет в репозитории»](../../analysis/README.md).

Параметры: `muse-spark-1.3-contributor`, `effort=max`, один запуск на уровень, максимум два разбора одновременно. Каждый результат сохраняется в `<имя_мира>.md` с исходным регистром имени файла.

Область: все `.xw` непосредственно в корне `Sbz1/Worlds`, включая миссии, ролики, Campaign и тестовые карты. Исключены 91 ресурс из `Prefab`, `World/Flora` и `World/Lights`; свет, флора и объекты префабов также исключены из каталогов разбора.

Основа каждого задания: ключи `OBJECTATTRIBS` одного уровня, относящиеся к нему оригинальные шаблоны `.xrg`, точечные фрагменты декомпилированных функций для проверки значений и сообщения, а также исходники ремейка для существенных различий. Личная память, секреты и конфиги авторизации исключены. Рабочие выгрузки, prompts и логи находятся в игнорируемой папке `analysis/work/muse-levels/`.

Индекс объекта в документах — индекс с нуля в исходном `OBJECTATTRIBS`, а не runtime ID. В таблице учитываются явные корневые классы `trigger*` после разрешения цепочки шаблонов; вложенные объекты префабов не учитываются. Для каждого результата список индексов Muse сверяется с выгрузкой; дополнительно проверяются документы и журнал запусков. Статический анализ не заменяет прохождение игры.

| Уровень / документ | Объектов в оригинале | Объектов после исключений | Явных триггеров |
| --- | ---: | ---: | ---: |
| [ancestors](ancestors.md) | 580 | 533 | 117 |
| [Ark_Amar](Ark_Amar.md) | 1430 | 956 | 73 |
| [Ark_Moor_D](Ark_Moor_D.md) | 689 | 571 | 95 |
| [Ark_Moor_L](Ark_Moor_L.md) | 872 | 766 | 114 |
| [Campaign](Campaign.md) | 7 | 5 | 0 |
| [Celadia_Village_D](Celadia_Village_D.md) | 528 | 387 | 81 |
| [Celadia_Village_L](Celadia_Village_L.md) | 563 | 425 | 93 |
| [Celenheim](Celenheim.md) | 346 | 284 | 33 |
| [checkpoints](checkpoints.md) | 39 | 34 | 0 |
| [Csd01](Csd01.md) | 65 | 37 | 1 |
| [Csd02](Csd02.md) | 71 | 43 | 1 |
| [Csd03](Csd03.md) | 64 | 36 | 1 |
| [Csd04](Csd04.md) | 70 | 42 | 1 |
| [Csd05](Csd05.md) | 71 | 42 | 1 |
| [CSD07a](CSD07a.md) | 126 | 98 | 1 |
| [csd07b](csd07b.md) | 43 | 31 | 3 |
| [csd08](csd08.md) | 44 | 32 | 3 |
| [Csl01](Csl01.md) | 56 | 38 | 1 |
| [Csl02](Csl02.md) | 66 | 48 | 1 |
| [Deserted_Temple](Deserted_Temple.md) | 852 | 798 | 126 |
| [Divided_City](Divided_City.md) | 1154 | 922 | 123 |
| [Eam2](Eam2.md) | 149 | 44 | 2 |
| [Eam3](Eam3.md) | 124 | 42 | 6 |
| [Eam4](Eam4.md) | 58 | 25 | 3 |
| [Fast](Fast.md) | 6 | 5 | 0 |
| [fastc](fastc.md) | 21 | 8 | 2 |
| [ForbiddenAtgard](ForbiddenAtgard.md) | 84 | 36 | 2 |
| [Hagastrom](Hagastrom.md) | 177 | 48 | 2 |
| [Highvalley](Highvalley.md) | 121 | 102 | 12 |
| [Iellon_Dungeon](Iellon_Dungeon.md) | 681 | 569 | 57 |
| [Iellon_Outpost_D](Iellon_Outpost_D.md) | 607 | 534 | 50 |
| [Iellon_Outpost_L](Iellon_Outpost_L.md) | 693 | 621 | 53 |
| [Kam-Zara](Kam-Zara.md) | 1693 | 926 | 117 |
| [Lexe](Lexe.md) | 138 | 47 | 11 |
| [Mansion_of_Dreams_I](Mansion_of_Dreams_I.md) | 628 | 435 | 48 |
| [Mansion_of_Dreams_II](Mansion_of_Dreams_II.md) | 632 | 437 | 55 |
| [Mansion_of_Dreams_II_Copy](Mansion_of_Dreams_II_Copy.md) | 632 | 437 | 55 |
| [Mines_of_Ungard](Mines_of_Ungard.md) | 874 | 597 | 39 |
| [Mordessa](Mordessa.md) | 40 | 12 | 0 |
| [Naglagard](Naglagard.md) | 208 | 203 | 31 |
| [Outland_Wastes](Outland_Wastes.md) | 914 | 742 | 67 |
| [PelleDarkModels](PelleDarkModels.md) | 409 | 385 | 23 |
| [Ramp](Ramp.md) | 61 | 2 | 0 |
| [Sanctuary](Sanctuary.md) | 918 | 546 | 57 |
| [the_great_wall](the_great_wall.md) | 795 | 700 | 78 |
| [The_Guardian](The_Guardian.md) | 780 | 706 | 70 |
| [Tolvfors](Tolvfors.md) | 128 | 44 | 6 |
| [Tom](Tom.md) | 194 | 98 | 12 |
| [Underworld_I](Underworld_I.md) | 719 | 324 | 32 |
| [Underworld_II](Underworld_II.md) | 380 | 150 | 16 |
| [Ur-Annon_Island](Ur-Annon_Island.md) | 186 | 149 | 33 |
| [Vatar](Vatar.md) | 519 | 388 | 50 |
| [VatarB](VatarB.md) | 171 | 57 | 0 |
| [Weapontypes](Weapontypes.md) | 13 | 12 | 0 |
| [Wilderness_I](Wilderness_I.md) | 341 | 339 | 74 |
| [Wilderness_II](Wilderness_II.md) | 592 | 490 | 113 |
| [Zuranas_Mansion](Zuranas_Mansion.md) | 930 | 863 | 82 |

Итого: 57 миров, 2127 явных триггеров.

Итоговая проверка: 57 успешных запусков Muse, по одному на уровень; максимальная одновременность — 2. Во всех запусках использована `muse-spark-1.3-contributor`, в команде задан `--reasoning-effort max`. Списки триггеров сверены с первичными выгрузками; все 2127 индексов явно присутствуют в документах. Проверены кодировка, локальные файловые ссылки и полнота индекса (57 ссылок).

Это статический разбор. Предложенные игровые сценарии не выполнялись; неустановленные связи и предположения отмечены в соответствующих документах. Изменения исходного кода, коммит и push в рамках этого исследования не выполнялись.
