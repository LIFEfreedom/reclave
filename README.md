# Reclave

<p align="center"><img src="docs/images/logo.svg" alt="Reclave" width="400"></p>

Открытый ремейк Enclave (Starbreeze, 2002) на MonoGame и .NET. Ремейк работает на ресурсах вашей
установленной копии оригинала и без неё не запускается.

[![Discord](https://img.shields.io/badge/discord-Reclave-blue?logo=discord&logoColor=white&style=flat)](https://discord.gg/B6Wb83Ta7Y)

<!-- TODO: включить бейджи, когда появится первый релиз, а репозиторий станет публичным
(бейджи GitHub и shields.io не видят приватные репозитории).
[![Сборка](https://github.com/LIFEfreedom/reclave/actions/workflows/ci.yml/badge.svg)](https://github.com/LIFEfreedom/reclave/actions/workflows/ci.yml)
[![Лицензия](https://img.shields.io/github/license/LIFEfreedom/reclave)](https://github.com/LIFEfreedom/reclave/blob/master/LICENSE)
[![Релизы](https://img.shields.io/github/downloads/LIFEfreedom/reclave/total?label=releases)](https://github.com/LIFEfreedom/reclave/releases)
-->

## Состояние

Ремейк в разработке, версия 0.9. Уже работают:

- главное меню и кампании Light и Dark: глобальная карта, брифинги, магазин снаряжения, сохранения,
  музыка;
- миры оригинала с физикой, сценариями и триггерами, ИИ противников и союзников, HUD, репликами,
  роликами на движке и видеороликами;
- кооператив по сети: хост и клиенты по UDP, поиск игр в локальной сети. Разделённого экрана нет.

Полная приёмка кампании ещё не закончена: сквозные переходы между всеми миссиями проверяются
([этап 6](docs/plans/stage-6-game.md)).

Ошибки оригинала исправляются, а странное, но последовательное поведение сохраняется как задуманное
(правило `Р15` в [решениях](docs/decisions.md#выбрано-пользователем)). Все осознанные расхождения
собраны в [«Отличиях от оригинала»](docs/decisions.md#отличия-от-оригинала).

Если что-то работает не так, как в оригинале, [заведите issue](https://github.com/LIFEfreedom/reclave/issues).

## Что нужно

- Купленная Enclave для ПК. Ремейк сверен со Steam-версией; версии GOG и с диска пока не сверялись.
- Windows x64. Другие системы пока не проверялись.
- FFmpeg для видеороликов (Bink). В архиве выпуска он уже лежит рядом с программой — минимальная
  сборка только для Bink. При сборке из исходников его ищут рядом с программой, в `PATH` или в
  Program Files; иначе путь задаёт `--ffmpeg`. Минимальную сборку делает
  [tools/ffmpeg/build-minimal.sh](tools/ffmpeg/build-minimal.sh).
- Для сборки из исходников — .NET 11 SDK (версия закреплена в [global.json](global.json)).

## Скачать

Готовых сборок пока нет. Сборку для Windows (x64) CI соберёт по тегу версии и выложит в
[Releases](https://github.com/LIFEfreedom/reclave/releases): архив с `reclave.exe`, его библиотеками,
`ffmpeg.exe` и лицензиями. Выделенный сервер в архив не входит: он собирается из исходников (ниже). Распакуйте его в любую папку. До первого
выпуска — сборка из исходников.

## Сборка и запуск

```bash
git clone https://github.com/LIFEfreedom/reclave.git
cd reclave
dotnet build Reclave.slnx
dotnet run --project src/Reclave.Desktop
```

Установка оригинала ищется сама: переменная `RECLAVE_GAME`, папка программы, реестр Steam и
GOG. Если не нашлась — `--game <папка Enclave>`. Без флагов открывается главное меню, все ключи —
`--help`.

Сетевая игра: хост открывает игру, остальные подключаются по адресу. У всех должны быть одна и та же
сборка ремейка и одинаковые файлы оригинала; хост слушает UDP-порт 28000. Сетевая игра рассчитана
на локальную сеть среди доверенных игроков: трафик не шифруется, клиент получает больше, чем видит
игрок ([подробно](docs/development.md#сетевая-игра)).

```bash
dotnet run --project src/Reclave.Desktop -- --world Csd01 --host
```

```bash
dotnet run --project src/Reclave.Desktop -- --connect 192.168.1.10 --name Bob
```

Выделенный сервер — без окна, графики и звука, все игроки подключаются к нему по `--connect`;
в его консоли — `map <мир>`, `pause`, `status`, `quit`:

```bash
dotnet run --project src/Reclave.Server -- --world Csd01 --name "LAN party"
```

Тесты установленной игры не требуют:

```bash
dotnet test Reclave.slnx
```

## Документация

- [Разработка](docs/development.md) — устройство решения, все ключи запуска, сетевая игра и проверки
  на ресурсах оригинала;
- [Архитектура](docs/architecture.md) — сервер и клиент, протокол, физика, персонажи, ИИ, звук;
- [Решения](docs/decisions.md) — выбранные варианты и отличия от оригинала;
- [Разбор оригинала](analysis/README.md) — устройство движка и форматы файлов, описанные своими
  словами;
- [Журнал работ](docs/history.md) — итоги этапов.

Номера вида #31 и №31 в документах до ноября 2026 года — задачи закрытого архива разработки, они
не открываются в этом репозитории.

## Участие

Перед первым PR прочитайте [CONTRIBUTING](CONTRIBUTING.md): правовые правила в нём обязательны.

## Правовая информация

Reclave — неофициальный некоммерческий проект. Его цели — сохранить игру, запустить её на
современных системах и дать возможность её дорабатывать. Проект не связан со Starbreeze и другими
правообладателями Enclave и не одобрен ими. «Enclave» — торговая марка своего владельца.

Строка с экрана Copyright оригинала:

> © 2002 Swing! Entertainment Media AG. All rights reserved. Enclave, Swing! Entertainment Media AG
> and the Swing! Entertainment Media AG logo are trademarks and/or registered trademarks of Swing!
> Entertainment Media AG. All other trademarks and copyrights are the property of the respective
> holders.

В лицензионном соглашении нынешнего издания в Steam лицензиаром указана TopWare Interactive.

В репозитории и в сборках ремейка нет ресурсов оригинальной игры: графики, моделей, звука, видео,
текстов. Нет в них и кода оригинала. Код ремейка написан заново по описаниям, составленным своими
словами, а ресурсы читаются из установленной копии во время работы. Мы не поддерживаем пиратство:
для игры нужна купленная копия оригинала.

Код ремейка распространяется по лицензии MIT, её текст — в файле [LICENSE](LICENSE).

Сторонние компоненты распространяются под своими лицензиями: MonoGame (MS-PL) с SDL2 (zlib) и
OpenAL Soft (LGPL), LiteNetLib (MIT), NVorbis (MIT). FFmpeg запускается как отдельная программа под
своей лицензией: сборка из архива выпуска — под LGPL 2.1 или новее, её исходники выложены рядом с
архивом; FFmpeg, поставленный вами, — под лицензией своей сборки (LGPL или GPL).
