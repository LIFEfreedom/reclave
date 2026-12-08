# Enclave.exe: карта

Адреса — виртуальные (imagebase `0x400000`). Полная таблица имён с основаниями:
[names/enclave_exe.tsv](names/enclave_exe.tsv). IDC-скрипт для IDA строится из неё локально:
`python analysis/tools/mkidc.py analysis/names/enclave_exe.tsv > analysis/ida/enclave_exe_names.idc`
(каталог `analysis/ida/` в репозиторий не входит).

## Модули Steam-версии

Эталон для проверки оригинала. Других версий пока не видели.

| Файл | Байт | MD5 | PDB |
|---|---:|---|---|
| `Enclave.exe` | 667 648 | `66b23535fa31e0620d607ed8285e9b5a` | `...\Projects\Enclave\P3Exe\P3Exe.pdb` |
| `MCCDyn.dll` | 589 824 | `f74fa1c739d5365092161bccd247c097` | `...\SHARED\MCC\Dll_MCC___Win32_RTM0\MCCdyn.pdb` |
| `MSystem.dll` | 2 646 016 | `af5236c782efde567240c089c9e51df3` | `...\SHARED\MOS\MSYSTEM\...\MSystem.pdb` |
| `MXR.dll` | 1 445 888 | `e9c2021225a5e1f637de4e9b57f4d58a` | `...\SHARED\MOS\XR\...\MXR.pdb` |
| `RndrD3D8.dll` | 999 424 | `351c64fa5d9e760230d821866cbd7ebf` | `...\SHARED\MOS\RNDRD3D8\...\RndrD3D8.pdb` |
| `RndrGL.dll` | 671 744 | `8d427ff0e1fcdd98b162910bf85fdd14` | `...\Shared\MOS\RndrGL\Dll_RndrGL.pdb` |
| `Sbz1\GameWorld.dll` | 1 798 144 | `71b0704f51892ae52b6a8bca6eb00919` | `...\PROJECTS\ENCLAVE\P3GAMEWORLD\...\GameWorld.pdb` |
| `Sbz1\GameClasses.dll` | 2 289 664 | `5ae7c1845ee288f14f2252375a16a7f2` | `...\PROJECTS\ENCLAVE\P3GAMECLASSES\...\GameClasses.pdb` |

Все модули собраны 10–11 января 2003 года; корень исходников `S:\Source\Enclave\Port_PC\`.

## Исходники, вошедшие в exe

Имена файлов взяты из строк `__FILE__` в сообщениях об ошибках.

| Файл | Что это |
|---|---|
| `Projects\Enclave\P3Exe\XRApp.cpp` | `CXRealityApp`: создание, опции, бинды, кадр |
| `Shared\MOS\MMain_Win32.cpp` | `Win32_Main` |
| `Shared\MOS\Classes\GameContext\WGameContext.cpp` | `CGameContext`: игра, сервер, клиент, демо, сохранения |
| `Shared\MOS\Classes\GameWorld\WObjCore.cpp`, `WClass.cpp` | базовый `CWObject`: ключи сущностей, физ. примитивы, дельты |
| `Shared\MOS\Classes\Render\MRenderCapture.cpp`, `MRenderUtil.cpp` | запись вызовов рендера (`CAPTURE3`), 2D-утилиты |
| `Shared\MOS\Classes\Video\MAVI.cpp` | `CAviFile` — запись видео через AVIFIL32 |
| `Shared\MOS\Classes\Win\MWinGrph.cpp`, `Win32\MWin32.cpp`, `MWin32Util.cpp` | окна, диалоги, лог-окно, реестр Windows |
| `Shared\MOS\XR\XRBlockNav.cpp` | навигационная сетка ИИ (BlockNav) |
| `Shared\MOS\XR\XRClass.cpp`, `XRMediumDesc.cpp`, `XRUtilRS.cpp`, `XRVertexBuffer.cpp` | свет, среды, вершинные буферы |
| `Shared\MCC\MRTC*.cpp`, `MDA.h`, `MFile_Stream_XDF.h` | статически слинкованная часть MCC: MRTC, строки, потоки, память |

Кроме 1 843 развёрнутых функций в листинге есть 1 198 свёрнутых библиотечных: их опознал FLIRT
(CRT, STL, `std::`), в индекс `q.py` они не попадают. Частый вызов
`??1_Locimp@locale@std@@UAE@XZ_0` после сборки временной строки — почти наверняка деструктор
`CStr`: код тот же, и FLIRT ошибся с именем. Рантайм MCC (строки, потоки, MRTC) тоже слинкован в
exe статически. Ремейку он не нужен.

## Ключевые классы и vtable

`CXRealityApp` (vtable `??_7CXRealityApp@@6B@`, 16 слотов, наследник `CApplication` из `MSystem.dll`):

| Слот | Функция | Роль |
|---:|---|---|
| 6 | `4084F0` | регистрация консольных команд |
| 9 | `40AFA0` | `Create` |
| 12 | `407DC0` | кадр: консоль, клавиши, скрипты, `CGameContext::Refresh` |
| 13 | `40D620` | строка памяти `, %.1fMb/%.1fMb` |
| 15 | `409A70` | отрисовка кадра, оверлей FPS |

`CGameContext` (34 слота). `CGameContextP3` переопределяет 8 из них и добавляет слот 34 (пустой):

| Слот | Базовый | В P3 | Роль |
|---:|---|---|---|
| 2 | `43F800` | `404010` | деструктор |
| 6 | `43CC95` | `403CD0` | регистрация консольных команд |
| 9 | `439665` | `403730` | `ExecuteCommand`; P3 перехватывает команду с кодом 9, остальные отдаёт базовому |
| 11 | `43CF45` | — | `Create`: сеть, порт `28000`, первая игра |
| 12 | `4358F5` | — | создание менеджера ресурсов (`RESOURCECLASS`) |
| 13 | `43A335` | — | чтение реестра игры (`.xrg`, `.cfg`, `User.cfg`) |
| 14 | `43A6C5` | — | `CreateStringTables` |
| 15 | `43B365` | — | `InitLocalGame` |
| 18 | пусто | `402F80` | P3: элементы GUI `GUI_SPLITBAR02_*` |
| 21 | пусто | `4032D0` | P3: шрифт `XFC:CLAIRVAUX` |
| 23 | `437AA5` | `402E20` | P3: копирует 0x134 байт аргумента в свой объект (`+128h`), вызывает базовый метод и слот 34 |
| 24 | `43B6A5` | `403AC0` | `Refresh`; P3 добавляет финальные титры и выход в меню |
| 25 | `434640` | `402D90` | P3: перед базовым методом ставит класс игры `teamdm` |
| 16 / 17 | `434C35` / `437575` | — | кадр одного клиента / деление экрана между клиентами ([engine/client.md](engine/client.md#как-exe-вызывает-клиента)) |
| 31 | `438285` | — | полная выгрузка ресурсов уровня по префиксам (`BSP`, `XW2`, `XWD`, `XMD`, `ANM`, `SND` …; команда 6), [engine/resources.md](engine/resources.md#смена-мира) |
| 33 | `43BF55` | — | запуск мира по имени: команда 8 от `changemap` (`ConsoleBusyMode`, проверка `worlds\%s`, сброс клиентов, `World_Change`), [engine/server.md](engine/server.md#запуск-уровня-из-кампании) |

`MRTC_ObjectManager` (указатель возвращает `415DDA`):

| Смещение | Функция | Роль |
|---:|---|---|
| `+00` | `40EA8A` | реестр классов (`LoadClassLibrary` `41CA1A`, `UnloadClassLibrary` `41CE1A`) |
| `+04` | `41D15A` | `CreateObject(&ptr, class, registerName)` |
| `+08` | `41499A` | создать объект по имени класса, вернуть указатель |
| `+0C` | `40EA5A` | байт `+30h`; только при нём `Win32_Main` вызывает `LoadClassLibrary` |
| `+14` | `41D33A` | `RegisterObject(obj, name)` |
| `+18` | `41D50A` | `UnregisterObject(name)` |
| `+20` | `4129BA` | `GetRegisteredObject(&ptr, name)` |

## Консольные команды

Регистрирует их `CParser::RegCommand(имя<сигнатура>, обработчик, …)`. Полный список с обработчиками
даёт `python q.py (скрипт удалён в acbfc5c, см. git history) regcmd`.

- `CGameContext`: `map`, `changemap <мир>,<флаг>`, `savegame`, `loadgame`, `record`, `stop`, `demo`,
  `play`, `timedemo`, `timedemosnip`, `capture`, `capturedemo`, `connect`, `disconnect`, `list`,
  `dir`, `setgame`, `setgameclass`, `setgamekey`, `freeresources`, `deletecache`, `pause`, `wenable`,
  `wswitch`, `wdump`, `splitscreen`, `splitaxis`, `addlocalclient`, `showbootscreen`,
  `deferredscript`, `setwidescreen` (пустой обработчик), `simulatefractional`.
- `CGameContextP3`: `initcampaign`, `quickchallenge`, `timeleap`. `initcampaign` ставит класс игры
  `campaign`. Если в опциях системы задан `QUICKCHALLENGE`, команда выставляет `current_campaign =
  Quick` и `quick_challenge` и делает `changemap "<уровень>",0`.
- `CXRealityApp`: `option_setdefault`, `option_setdefaultbinding`, `option_update`, `option_save`,
  `xr_worldrender`.
- Вьюпорт: `vp_fov`, `vp_zoom`, `vp_aspectratio`, `vp_frontplane`, `vp_backplane`.
- Реестр: `rcd`, `rdir`, `rdump`, `rset`, `regset`.

Через скрипты консоли exe вызывает и команды из других модулей: `cg_menu "<меню>"`, `cl_set`,
`cl_opengamemenu`, `bind`, `bind2`, `bindrep`, `activateitem`, `stream_play`, `stream_stop`,
`xr_surfoptions`. Меню задаются по имени: `intro`, `menu`, `CREDITS_DARK`, `CREDITS_LIGHT`.
Кампаний две — светлая и тёмная.

## Опции и бинды

`option_update` (`4067B0`) переводит опции в команды. Громкость — `SND_VOLUMESFX` и
`SND_VOLUMEMUSIC`, кровь — `GAME_BLOOD`, качество поверхностей — `XR_SURFOPTIONS`, чувствительность
мыши `MOUSESENS` превращается в `cl_set mousespeedx/y`. Кроме того: `CONTROLLER_INVERTYAXIS`,
`VIDEO_BRIGHTNESS`, `GAME_VIBRATION`, `CONTROL_TARGET_ASSIST=1`, `CONTROL_CAMERA_ASSIST=0`.
Бинды по умолчанию (`404E60`) и соответствующие команды:

| Опция | Клавиша | Команда |
|---|---|---|
| `KB_MOVE_FWD/BWD/LEFT/RIGHT` | W/S/A/D | `moveforward/movebackward/moveleft/moveright 1\|0` |
| `KB_CYCLECAMERA` | G | `cyclecameramode 0, 1` |
| `KB_WEAPON_NEXT/PREV` | Q / Z | `cmd nextweapon`, `cmd prevweapon` |
| `KB_WEAPON_USE` | MOUSE1 | `press/release attack` |
| `KB_ITEM_NEXT/PREV` | E / X | `cmd nextitem`, `cmd previtem` |
| `KB_ITEM_USE` | MOUSE2 | `press/release attack2` |
| `KB_CROUCH` | C | `press/release crouch` |
| `KB_JUMP` | SPACE | `moveup 1; press jump` |
| `KB_DRINK_POTION` | F | `activateitem "0x106"` |
| `KB_INGAME_MENU` | ESC | `releaseall; cl_opengamemenu` |

Движение мыши — `bindrep "mousemove", "look arg0,arg1"`. В `options.cfg` этой установки
предыдущие оружие и предмет стоят на `SHIFT+Q` и `SHIFT+E`, а не на Z и X, как в коде. Кто их
поменял, игрок или поставка, неизвестно.

Где хранятся настройки:
- `environment.cfg` (ASCII) — `VID_RENDER`, `VID_MODE`, `VP_*`, `XR_*`;
- `options.cfg` (UTF-16LE) — опции и бинды выше;
- `Sbz1\User.cfg` (UTF-16LE) — `MOUSESPEEDX/Y`, `THIRDPERSON`, `THIRDPERSONDISTANCE`, `MODEL`
  (`Player_Paladin`) и т. п.;
- ключ реестра Windows `Software\Starbreeze\Enclave`;
- параметры консоли `CON_*`: `CON_SHOWFPS`, `CON_ENABLE` и т. д.

## Реестр игры `Sbz1\P3.xrg`

Ключи, которые читает `CGameContext`: `DLL`, `SERVERCLASS`, `CLIENTCLASS`, `CLIENTGAMECLASS`,
`RESOURCECLASS`, `LOADRESOURCES`, `SERVERREG` (`Registry\Sv`), `DEFAULTGAME` (`TEAMDM`), `GAMENAME`
(`Project3`), `STRINGTABLES`, `WORLDPATH`, `WORLDPATHREL`, `CACHEPATH`. Блок `AsyncCache` с
`Destination "Z:\FileCache\"` раскладывает файлы по трём категориям для кэша. Похоже на остаток
Xbox-версии: там `Z:` — раздел кэша.

## Форматы, которые exe читает сам

- **XFC-шрифт** (`CRC_Font::ReadFromXFC`, `429430`) — формат в
  [formats/xfc.md](formats/xfc.md). Текстуру шрифта из того же `CDataFile` читает
  `CTextureContainer_VirtualXTC` из `MSystem.dll`. Без записи `CHARDESC` код падает с «Currupt
  font-file.». Запись `.xfc` выполняет `42C000`. Есть и текстовый источник шрифта
  (`ReadFromScript`) с ключами `WIDTH`, `HEIGHT`, `SPACING`, `TEXTURENAME`, `CHARPOS`, `CHARSIZE`,
  `CHARTAB_*`: по нему инструменты Starbreeze строили `.xfc`.
- **BlockNav — сетка навигации ИИ** (`CXR_BlockNav_Grid::Read`, `44C490`) — формат в
  [formats/navgrid.md](formats/navgrid.md). Уровни ячейка → тайл → блок, одинаковые тайлы и блоки
  хранятся один раз. Отдельно проверяются версии частей (`44BAB0`, `44BDB0`, `44BF40`, `44C250`).
- **Среды BSP** (`CXR_MediumDesc`, чтение `4574A0`, ключи `456F40`). `MEDIUM_FLAGS` — число или
  список имён через ` ,+`; имя с индексом i даёт бит `1 << i` (`TranslateFlags`, `41551A`):

  | Бит | Имя | Бит | Имя | Бит | Имя |
  |---:|---|---:|---|---:|---|
  | 0 | solid | 8 | air | 16 | addfog |
  | 1 | physsolid | 9 | vis | 17 | fognotess |
  | 2 | playersolid | 10 | dualsided | 18 | sky |
  | 3 | glass | 11 | fog | 19 | navgridflags |
  | 4 | camerasolid | 12 | litfog | 20 | nomerge |
  | 5 | liquid | 13 | invisible | 21 | nostructuremerge |
  | 6 | `$$$` (резерв) | 14 | clipfog | 22 | depthfog |
  | 7 | rain | 15 | navigation | | |

  Числовые ключи: `MEDIUM_CSGPRIORITY`, `MEDIUM_DENSITY`, `MEDIUM_THICKNESS`, `MEDIUM_COLOR`,
  `MEDIUM_VELOCITY`, `MEDIUM_ROTPIVOT`, `MEDIUM_ROTAXIS`, `MEDIUM_ROTATION`, `MEDIUM_FOGPLANE`,
  `MEDIUM_FOGDENSITY`, `MEDIUM_FOGATTENUATION`, `MEDIUM_FOGCOLOR`, `MEDIUM_FOGRESOLUTION`,
  `MEDIUM_USER1/2`.
- **Базовые ключи сущностей** (`CWObject::OnEvalKey`, `4449A0`, слот 16): `NAME`, `COMMENT`,
  `ORIGIN`, `ANGLE`, `ANGLES`, `ROTATION`, `TARGETNAME`, `TARGET`, `PARENT`, `ANIMTIME`,
  `ANIM0..2`, `PHYSPRIM0..2`, `SERVERFLAGS`, `CLIENTFLAGS`, `INTERSECTNOTIFY`, `BRUSHFLAGS`,
  `BRUSH_PLANE_*`, `OGR_*`, `LIGHT_MINLEVEL`, `LIGHT_FLAGS`, `LIGHT_SHADOWMODEL`. Свои ключи классы
  из `GameClasses.dll` добавляют поверх этих.
- **Световая сетка** (`CXR_LightGridPoint::Read/Write`, `452110` и `4522E0`) и **запись вызовов
  рендера** `CAPTURE3` (`425C00` и `425E00`; `HEAP`, `OPCODES`). Для ремейка захват не нужен.

## Тик сервера (`435F75`)

`CGameContext::Refresh` раз в кадр вызывает `435F75`. Там классический фиксированный шаг с
накоплением времени:

```c
if (ctx->pause130) { server->vt260(); return; }            // пауза: только сетевой Refresh сервера
client = FirstLocalClient();          // 4349B5, может быть NULL (гипотеза: первый клиент)
server->vt260();                      // сетевой Refresh сервера (+608): приём и отправка сообщений
tick  = server->vt278();              // длина тика задаёт сервер (GameWorld.dll)
delta = now() - lastSim;              // lastSim хранится в контексте (+58h)
if (delta < 0)        delta = 0;
else if (delta > 1.0) { lastSim = now(); delta = tick; }    // после паузы — ровно один тик
while (delta >= tick) {
    delta -= tick;  lastSim += tick;
    if (client) client->vt31C();      // подготовка клиента к тику
    if (server->vt38C(...)) { lastSim = now(); break; }     // тик сервера; true — прервать
}
if (client) client->vt304(msg(delta / tick));   // доля до следующего тика — для интерполяции
```

Если выставлен режим `simulatefractional` (флаги `+60h & 0x0F`), вместо цикла вызывается
`server->vt390(...)` с долей тика, а в консоль пишется статистика `SimulateAhead`. `+130h` —
счётчик паузы контекста: его ведут `pause 1` (`4353B5`) и `pause 0` (`434A35`), `pause 0` ещё и
обнуляет накопленное время. Длина тика — `0,05 / TIMESCALE` (`GW:100AED10`), подробности тика и
смены мира — в [engine/server.md](engine/server.md#тик). Ремейку из этого нужны три вещи:
фиксированный шаг, предел в 1 с и интерполяция по доле тика.

## Что ещё не разобрано в exe

- `CXRealityApp::OnRender` (`409A70`): порядок проходов. `vid_overbright` (по умолчанию 2,0) уже
  известен: он задаёт масштаб гамма-рампа рендера, и весь кадр на экране удваивается
  ([engine/client.md](engine/client.md#lightingmode-и-fog_disable)).
- Разметка записей `CDataFile` по коду: сам код в `MCCDyn.dll`, в exe только вызовы. По данным
  формат уже снят, см. [formats/datafile.md](formats/datafile.md).

Сжатые битовые плоскости навигационной сетки (`44CEA0`) разобраны по копии кода в `GameWorld.dll`:
[formats/navgrid.md](formats/navgrid.md#сжатие-плоскости).
- Функции `40D7D0` и `40DD00` — копии кода `Win32_Main` без вызывающих; возможно, мёртвый код.
