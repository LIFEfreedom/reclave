# Окна GUI в реестре: `Gui\P3Wnd.xrg`, `Gui\P3Inv*.xrg`

Справочник по формату оконных реестров. Каркас, отрисовка, ввод и фронтенд — в
[engine/gui.md](../engine/gui.md), общий синтаксис `.xrg` — в [registry.md](registry.md),
шрифты — в [xfc.md](xfc.md). Всё ниже снято с кода `GameWorld.dll` (`GW:`) и сверено с данными
установки; исключения — с текстами оригинала.

## Файлы и блоки

Код просит реестр без расширения: меню — `GUI\P3Wnd`, внутриигровые окна —
`GUI\P3Inv%d` с номером локального игрока (`GW:10028B50`, `GW:100E7B70`). Имя окна ищется среди
детей корня с ключом `WINDOW` (`GW:1001D690`); значение ключа — имя (`*WINDOW "MENU"` или
голое `*WINDOW status`).

- Класс создаётся через MRTC как `CMWnd_<значение CLASSNAME>` **без учёта регистра** (дерево
  классов `MCC:1000DC5A`, сравнение `MCC:100082EA`): `*CLASSNAME "P3Loadgame"` даёт
  `CMWnd_P3LoadGame`. Имена окон в `cg_menu` и в коде тоже пишутся в другом регистре (`intro`,
  `options`) и работают — гипотеза: поиск узла реестра регистра не различает.
- Окно верхнего уровня (`GW:1001D690`) без `CLASSNAME` или с неизвестным классом не создаётся, без
  исключения: фронтенд пишет предупреждение `(CWFrontEnd_P3::Create) …` и оставляет текущее меню
  (`GW:10028B50`), клиент — `(CWClient_P3::SetInventoryWindow) Could not create window`
  (`GW:100E8E50`). У вложенного окна это исключения: на пути реестра (`GW:10019F20` → слот 24)
  `No class name.` (`MWindows.cpp`:976) и `Invalid classname: %s` (:979), в слоте 25
  (`GW:1001DBA0`) — `No classname.` (:958) и :961. Префикс сообщения «Класс::Функция» строится из
  RTTI-имени объекта.
- Имена ключей база и большинство классов сравнивают с учётом регистра (`GW:100F1C1A` →
  `GW:100F09CA`). Без учёта регистра свои ключи сравнивают шесть классов: `P3Menu`, `P3GameCreate`,
  `P3MenuBindings`, `P3BindingEdit`, `P3BindingText`, `IconButton` (`GW:100F4E8A`); у скроллера без
  учёта регистра и значения выравнивания, тени и затухания. Флаги в значениях (`STYLE`, `TEXTSTYLE`,
  …) режутся по запятым, обрезаются по краям и сравниваются с учётом регистра; к верхнему регистру
  ничего не приводится, пункты `OPTIONS` хранятся как есть. В данных всё заглавными.
- Вложенные `*WINDOW` внутри блока — дети окна (слот 24 `GW:1001DE90`, рекурсивно); блок без
  вложенных ключей молча пропускается. Имя вложенного окна не обязано быть уникальным; кнопки
  ищутся родителем по `*ID`.
- Повтор ключа в одном блоке: числовые и строковые поля перезаписываются последним значением;
  `STYLE`/`STATUS`/`CLIENTSTYLE` накапливаются (`|=`), а `TEXTSTYLE`/`IMAGESTYLE` каждый раз
  сбрасываются в 0 — действует только последнее значение целиком. Данные на это опираются: пустой
  `*TEXTSTYLE` снимает стиль кнопки по умолчанию `0x1F00`.
- После ключей слот 49 возвращает классу биты по умолчанию (кнопки и поля ввода — `TABSTOP`, списки —
  `MSGTOPARENT`, полосы — стиль `0x40`, рамка — `BEHIND`); данные снять их не могут.

## Базовые ключи (`CMWnd::EvaluateKey`, `GW:10019080`)

| Ключ | Значение | Смысл |
|---|---|---|
| `CLASSNAME` | имя | только для создания, здесь игнорируется |
| `ID` | строка | команда окна: кнопки шлют её родителю сообщением 7; поиск ребёнка по `ID` — слот 20 |
| `POS` | `x,y` | левый верхний угол, размер сохраняется |
| `SIZE` | `w,h` | размер, позиция сохраняется |
| `RGN` | `x,y,w,h` | позиция и размер сразу; хранится как `x0,y0,x1,y1` |
| `COLOR_BG` / `COLOR_HL` / `COLOR_SHDW` / `COLOR_DSHDW` / `COLOR_ALPHA` | цвет | пять цветов окна (`+224/+220/+228/+232/+216`) |
| `COLOR_CUSTOM0` / `COLOR_CUSTOM1` | `цвет,цвет` | по два цвета (`+236/+240`, `+244/+248`); списки и кнопки читают их в отрисовке |
| `STYLE` | флаги через `,` | слово стиля (ниже) |
| `STATUS` | флаги через `,` | слово состояния (ниже) |
| `ALIGN` | `x,y,w,h` | привязки при ресайзе родителя (4 числа) |
| `VIEW` | имя | создать `CMWnd_<имя>` и прицепить видом (слот 46) |
| `SCRIPT_CREATE` / `SCRIPT_DESTROY` | консольная строка | скрипты создания/уничтожения окна |
| `ACCELLERATOR_n` | `клавиша,фокус,скрипт` | горячая клавиша окна (формат ниже); имя с тремя `L` — так в коде и в данных |
| `ABUTTONHELP` / `BBUTTONHELP` | текст | подсказки кнопок геймпада A/B (`+164`/`+172`); рисует только клиент — у окна в фокусе, по блоку `PAD_BUTTON_DESCRIPTOR` (`GW:100E37E0`) |

Форматы значений: числа — `sub_100EF13A` (целые, понимает `0x…`, например `0xffffffff`),
дроби — `sub_100EF1AA`; цвета — `0xAARRGGBB`; списки — запятые, пробелы по краям режутся.

`STYLE` (`GW:10019080`, слово `+16` прямоугольника размещения):

| Флаг | Бит | Флаг | Бит |
|---|---:|---|---:|
| `MOVABLE` | `0x1` | `BEHIND` | `0x10` |
| `RESIZABLE` | `0x2` | `CLIENTEDGE` | `0x20` |
| `TABSTOP` | `0x4` | `NOKEYPROCESS` | `0x40` |
| `ONTOP` | `0x8` | `HIDDENFOCUS` | `0x80` |
| | | `NOCLIPPING` | `0x100` |

`STATUS` (слово `+20`): `MAXIMIZED 0x2`, `MINIMIZED 0x4`, `DISABLED 0x8`, `INACTIVE 0x10`,
`PREASURE 0x20` (так в коде, с одной `S`), `MSGTOPARENT 0x40` (любое необработанное сообщение —
родителю; без флага оно отбрасывается),
`ALIGNY0_TOP 0x10000`, `ALIGNY0_BOTTOM 0x20000`, `ALIGNX0_LEFT 0x40000`,
`ALIGNX0_RIGHT 0x80000`, `ALIGNY1_TOP 0x100000`, `ALIGNY1_BOTTOM 0x200000`,
`ALIGNX1_LEFT 0x400000`, `ALIGNX1_RIGHT 0x800000`. Ключа `STATUS` в данных нет.

`ACCELLERATOR_n` (суффикс любой, сравнение по префиксу): значение делится запятыми на три
части — сканкод (`esc`, `ctrl+z`, `gui_ok`, `gui_cancel`, `gui_back`, `gui_start`, …),
`ID` окна для фокуса (может быть пустым) и консольный скрипт. Неизвестный сканкод — предупреждение
`(CMWnd::EvaluateKey) Invalid scancode definition %s`, запись отбрасывается. Срабатывание — в
слоте 62 (сначала фокус, потом скрипт через слот 66).

## Окно с рамкой (`CMWnd_Window`, `GW:1001B5C0`)

| Ключ | Значение |
|---|---|
| `CAPTION` | заголовок (строка) |
| `CAPTIONCLASS` / `CLIENTCLASS` / `BORDERCLASS` | классы частей (`CMWnd_<имя>`); пустая строка — части нет |
| `CLIENTSIZE` | `w,h` клиентской области |
| `CLIENTSTYLE` | `CLIENT_SCROLLX 0x100`, `CLIENT_SCROLLY 0x200`, `CLIENT_RESIZEPAD 0x800` (в `+300` окна) |

`STYLE`: `WND_CAPTION 0x1000`, `WND_NOFRAME 0x2000`, `WND_THINFRAME 0x4000`,
`WND_TOOLWINDOW 0x100`, `WND_CLOSEBTN 0x200`, `WND_MAXBTN 0x400`, `WND_MINBTN 0x800`;
неизвестные флаги по одному пересылаются базовому разбору `STYLE`.

## Кнопки и текст

`CMWnd_Button` / `CMWnd_Edit` (`GW:1001C100`, `GW:10007900`): `TEXT` (кнопка `+252`, поле ввода
`+312`; у `IMAGE` своё поле — `+288` / `+280`: псевдокод Hex-Rays здесь теряет `this`, верно по
листингу), `TEXTCOLOR_BG/HL/SHDW`, `TEXTSTYLE`
(`TEXT_CUTOUT 0x100`, `TEXT_SHADOW 0x200`, `TEXT_HIGHLIGHT 0x400`, `TEXT_CENTER 0x800`,
`TEXT_CENTERY 0x1000`, `TEXT_WORDWRAP 0x2000`), `TEXTPOS x,y`, `IMAGE` (имя картинки),
`IMAGESTYLE` (`IMG_CENTERX 1`, `IMG_CENTERY 2`, `IMG_STRETCHX 4`, `IMG_STRETCHY 8`,
`IMG_STRETCHFITX 0x10`, `IMG_STRETCHFITY 0x20`), `IMAGEPOS x,y`, `IMAGESIZE w,h`.

`CMWnd_Text` (`GW:1001A400`): `TEXT`; `STYLE` с теми же шестью флагами `TEXT_*` (биты `0x100`…`0x2000`
в слове стиля — бит `0x100` совпадает с `NOCLIPPING`, для текста это одно и то же).

`CMWnd_P3Button` (`GW:10048060`, `+316/+324/+333/+340`): `SCRIPT_PRESSED` (выполняется слотом 60
при нажатии, со звуком `menu_ok`; при получении фокуса слот 51 играет `menu_select`; флаг `+334`,
который глушит оба звука, никто не ставит), `PADEDIT_SCANKEY` (клавиша экранной клавиатуры; особое
значение `EXIT`), `NO_PAINT_BACKGROUND` (байт `+333` = 1), `P3COMMAND` (число: вместо скрипта и звука
код уходит в `+200` родителя, `P3GameMenu` исполняет его своим кодом, `GW:1002B600`).

## Списки, клиенты, полосы, сплиттеры

- `CMWnd_Client` (`GW:1001AAF0`): `CLIENTSIZE w,h`; `STYLE`: `CLIENT_SCROLLX 0x100`,
  `CLIENT_SCROLLY 0x200`, `CLIENT_BORDER 0x400`, `CLIENT_RESIZEPAD 0x800`.
- `CMWnd_List` (`GW:1001D140`): `STYLE`: `LIST_MULTISELECT 0x10000`, `LIST_AUTOWIDTH 0x20000`;
  `LIST_WIDTH` (число). Неизвестные флаги уходят в `CMWnd_Client`.
- `CMWnd_List2` (`GW:100484B0`): `CLIENTSTYLE` как у `CMWnd_Window` (биты в `+296`).
- `CMWnd_P3ItemList` (`GW:100532F0`): `LISTREGISTRY` (имя ветви реестра клиента; в данных только
  закомментированным).
- `CMWnd_SplitWnd` (`GW:1001B0B0`): `SPLITPOS` (число), `SPLITWND1`/`SPLITWND2` (строки),
  `STYLE`: `SPLITWND_Y 0x100` (вертикальный сплит).
- `CMWnd_DragbarX` (`GW:1001CCF0`, наследник `DragbarY` — те же): `DRAG_MIN`, `DRAG_MAX`,
  `DRAG_VIEWSIZE`, `DRAG_VIEWPOS` (дроби).

## Кнопки P3

- `CMWnd_IconButton` (`GW:1002B2F0`): `ICONSURFACE` (полное имя поверхности, обычно `*VIDEO_…`;
  без контекста поверхностей — исключение `No Surface Context`), `ICONSIZE w,h` (дроби).
- `CMWnd_P3MainMenuIconButton` (`GW:10037220`): `ICON_SURFACE`, `DESCRIPTION` (текст с `§`-кодами),
  `OUTRO` (видео перехода). `ABUTTONHELP`/`BBUTTONHELP` класс глотает — не хранит и не пересылает
  базе, хотя данные их задают.
- `CMWnd_P3NewGameButton` (`GW:10039E40`): `TPK` (строка), `TPKC` (число 1–5).
- `CMWnd_P3SelectDifficultyButton` (`GW:10046D40`): `TEXTURE` (голое имя, код дописывает `*VIDEO_`),
  `TEXT`, `TEXTPOS x,y`, `TEXTSIZE w,h`. Остальные ключи уходят мимо `P3Button` сразу в базу
  `CMWnd`: `SCRIPT_PRESSED` здесь не действует (в данных его и нет), нажатие обрабатывает родитель
  по `ID`. Слот 60 кнопки (`GW:10047340`) пишет в окружение `SYSTEM` ключ `DIFFICULTY` (`EASY` 0,
  `MEDIUM` 1, `HARD` 2).
- `CMWnd_GfxButton` (`GW:100066C0`): только `SCRIPT_PRESSED`, остальное — в `CMWnd_Button`.

## Привязки клавиш

- `CMWnd_P3MenuBindings` (`GW:1002E8D0`): `BACKGROUND_INTROBINK`/`BACKGROUND_OUTROBINK` (голые имена,
  код дописывает `*VIDEO_`).
- `CMWnd_P3BindingEdit` (`GW:1002EB10`): `VIDEO_FOCUS`/`VIDEO_FOCUSEDIT` (голые имена видео),
  `COLOR` (`WHITE` 0, `YELLOW` 1, `BLUE` 2; неизвестное значение игнорируется). Остальное уходит
  прямо в базу `CMWnd`, мимо `CMWnd_Edit`.
- `CMWnd_P3BindingText` (`GW:1002EDE0`): `STYLE` съедает флаги до `TEXT_CENTER` (байт `+288` = 1) и
  пересылает остаток строки дальше; флаги до него (или все, если его нет) теряются. В данных
  заголовок привязок (`TEXT_CENTER, HIDDENFOCUS`) получает `HIDDENFOCUS`, а 14 строк
  (`HIDDENFOCUS` без `TEXT_CENTER`) — нет. `COLOR` как у `BindingEdit` (`+292`).
- `CMWnd_P3OptionBox` (`GW:10048D30`): `OPTIONS` — пункты через запятую (обрезаются по краям,
  регистр сохраняется, дописываются в список). Остальное уходит прямо в базу `CMWnd`, мимо
  `CMWnd_Text`.

## Меню P3

- `CMWnd_P3Menu` (`GW:10026D10`): `BACKGROUND` (строка; ключ всегда дублируется в базу).
- `CMWnd_P3GameMenu` (`GW:10026E10`): `SCRIPT_SECRET1` (чит-меню; выполняется, когда в меню набрано
  `ihavethepower`, `GW:10029590`; в данных — только у `GAMEMENU_CAMPAIGN`).
- `CMWnd_P3GameCreate` (`GW:100270A0`): `PREVMENU` (строка).
- `CMWnd_P3MenuScroller` (`GW:1004F180`, титры): `SCROLL_FONT_NAME`, `SCROLL_FONT_COLOR`,
  `SCROLL_FONT_SIZE`, `SCROLL_FONT_ALIGNMENT` (`LEFT`/`RIGHT`/`CENTER`), `SCROLL_TEXT_SHADOW`
  (`UP`, `UPRIGHT`, `RIGHT`, `DOWNRIGHT`, `DOWN`, `DOWNLEFT`, `LEFT`, `UPLEFT`, `ALL`) и
  `SCROLL_TEXT_SHADOW_THICKNESS` (`UP` присваивает флаг 1, остальные добавляют биты 2…0x80 по порядку
  списка, `ALL` = 255; `GW:1004FB70` рисует чёрные копии `0xFF000000` в порядке битов со сдвигом на
  толщину, по умолчанию 1, затем строку, без общего контура), повторяющийся `SCROLL_LINE`, фон `SCROLL_BG_NAME`,
  `SCROLL_BG_IS_BINK`, `SCROLL_BG_CLIP`, `SCROLL_BG_COLOR`, `SCROLL_BG_SCALE_X`,
  `SCROLL_BG_SCALE_Y`, `SCROLL_BG_ORIGO`, `SCROLL_SPACING`, `SCROLL_OFFSET`, `SCROLL_REPEAT`,
  `SCROLL_TIME`, `SCROLL_TIME_WAIT_BEFORE`, `SCROLL_TIME_WAIT_AFTER`, скрипты
  `SCROLL_EXIT_SCRIPT`, `SCROLL_START_SCRIPT`, `SCROLL_CANCEL_SCRIPT`, `SCROLL_FADE_TIME`,
  `SCROLL_FADE_OPTIONS` (`IN`/`OUT`/`BETWEEN`; неизвестное значение уходит в слот 68 скроллера,
  который ничего не печатает), `SCROLL_ALLOW_SKIP`, `SCROLL_IGNORE_CONDITIONAL`. Наследник `PC`
  (`GW:10051A70`) молча глотает `SCROLL_LINE`, у `US` — разбор базы; в данных `SCROLL_LINE` нет.
  Ключ `*SCROLL_FONT` в двух окнах `CREDITS_PC_STARBREEZE_*` код не знает (нужен
  `SCROLL_FONT_NAME`) — он игнорируется, титры идут Clairvaux. Ремейк тоже его игнорирует
  (решение пользователя 2026-11-29, отменяет чтение как `SCROLL_FONT_NAME` от 2026-10-02).
