# Выбор монитора и режима вывода

Реализовано 2026-10-19.

- В разделе «Видео» перед разрешением добавлены `Display` и `Display mode`.
- `Display` показывает подключённые SDL-дисплеи с номером и именем; одинаковые модели различаются номером. Каталог разрешений относится к выбранному монитору.
- `Windowed` сохраняет оконный размер и центрирует окно на выбранном мониторе; при необходимости размер ограничивается рабочей областью.
- `Borderless` использует размер рабочего стола выбранного монитора, `Fullscreen` — выбранное разрешение и частоту.
- В Windowed неактивны разрешение и частота. В Borderless неактивны разрешение и вертикальная синхронизация, частота доступна — последнее уточнение пользователя от2026-10-19. Неактивные пункты серые и исключены из фокуса мыши/клавиатуры; сохранённое значение VSync не меняется. Выбранная частота сохраняется; Borderless по-прежнему выводится в размере и частоте рабочего стола, аппаратный видеорежим применяется в Fullscreen.
- При выходе из редактирования применяются изменения монитора/вывода/разрешения. Старый диалог подтверждения и десятисекундный откат охватывают все три параметра.
- После подтверждения локальный User.cfg сохраняет `VID_DISPLAY` (индекс SDL с нуля), `VID_DISPLAYMODE` и прежний `VID_MODE`. При отсутствии сохранённого монитора используется текущий монитор окна, при недоступном разрешении — режим рабочего стола. Старые конфигурации с одним VID_MODE сохраняют прежнюю fullscreen-семантику.

SDL/MonoGame уже входят в проект; новых зависимостей нет. Borderless использует штатный HardwareModeSwitch=false, Fullscreen — true: [исходник MonoGame 3.8.4](https://github.com/MonoGame/MonoGame/blob/v3.8.4/MonoGame.Framework/Platform/SDL/SDLGameWindow.cs).

## Проверка

- Release Desktop: 0 предупреждений, 0 ошибок (`artifacts/display-build.log`).
- 160 целевых тестов настроек: пройдено160, ошибок0 (`artifacts/display-tests/display-options-final.trx`). Проверены три значения вывода, disabled/focus, каталоги двух мониторов, подтверждение/отмена/таймаут и сохранение.
- Два реальных монитора `P24FBA-RAGL`: оконный запуск1280×720 на каждом прошёл, stderr пуст; оба снимка просмотрены (`artifacts/display-options/display-0.png`, `display-1.png`).
- Маршрут меню: переход1→2, отмена/восстановление, повторный1→2, подтверждение; сохранены VID_DISPLAY=1 / VID_DISPLAYMODE=Windowed. Процесс завершился с кодом0, stderr пуст (`confirm.stdout.log`, `confirm.cfg`, `confirmed.png` в том же каталоге).
- Графические запуски только Windowed согласно действующему правилу проекта. Реальное переключение Borderless/Fullscreen аппаратно не проверялось. Оригинальная игра не запускалась.

Команды проверки используют `-m:1 -p:UseSharedCompilation=false -p:AutoRestoreMGCBTool=false`; VSTest запускался вне sandbox из-за отказа соединения с testhost. Фильтр: `FullyQualifiedName~Options|FullyQualifiedName~VideoModeConfirmation|FullyQualifiedName~DisplayOptions|FullyQualifiedName~PlayerPreferences`. Тесты других модулей не запускались.

Уточнение2026-10-19: доступность разрешения/частоты возвращена для Borderless. Последующая проверка клиентского меню:156/156 (`artifacts/display-tests/borderless-options.trx`, фильтр `FullyQualifiedName~Options|FullyQualifiedName~VideoModeConfirmation`); Release Desktop0/0 (`artifacts/borderless-options-build.log`). Графических запусков для этого уточнения не было.

Последнее уточнение2026-10-19 заменяет доступность Borderless выше: разрешение/VSync отключены, частота доступна. Целевые тесты156/156 (`artifacts/display-tests/borderless-disabled-options.trx`), Release Desktop0/0 (`artifacts/borderless-disabled-options-build.log`), diff-check пройден. Проверены серый текст, пропуск в клавиатурном фокусе, отсутствие фокуса по мыши и сохранность VSync. Новых графических запусков не было.
