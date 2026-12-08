# Ark_Moor_L

Источник: Sbz1/Worlds/Ark_Moor_L.XW (выгрузка analysis/work/muse-levels/worlds/Ark_Moor_L.json). Автор мира: Mikael Wahlberg. Ресурсы: Ark_Moor_L.xrs, субкарта Ark_Moor_lands.xmp.

Роль карты — миссия светлой кампании (подтверждено данными). Запись [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg): challenge l_m13, location ArkMoor, type mission, музыка dark_04_a/dark_04_b, backplane 12000, персонажи paladin+archer+druid+boarrider+engineer+wizard+9320+golem, map Ark_Moor_L, награда challenge:l_m14, gold:650, item:paladin:weapon_sword_mordessa. Следующая миссия — l_m14 (Vatar). WORLDSPAWN #0: NAME Ark Moor, PLAYERS SP. Вывод: одиночная сюжетная миссия с финалом за принцессу/Мордессу; тестовой или роликовой картой не является.

Старт и выходы (данные). Старт игрока один: #352 INFO_PLAYER_START, 117,-3474,-1383, углы 0,0,270. Отдельного объекта выхода нет; победа и поражение — сообщениями 0x128 объекту $game: победа через #611 WinTrg → #780 DFXTel2 → #781 EndCam → 0x128;$game;1; поражение через #694 LooseTrg → 0x128;$game;0 при падении #664 FallingPrincess. Дополнительно #862 FLEEZONE (BSP 285, 804 -4732 -1212) — провал побегом при простое 6 с (см. [game.md](../../analysis/gameplay/game.md)). Телепортные назначения: t2a #124, t4a #125, t3 #126, stairfool #480, t2 #395, 2ndFloor #430.

Режим и сложность через SERVERFLAGS (данные + [objects.md](../../analysis/gameplay/objects.md) + [game.md](../../analysis/gameplay/game.md)). У WORLDSPAWN ключа SERVERFLAGS нет — насл. 0xFF. Почти все объекты без SERVERFLAGS — создаются всегда. Исключения: #309 P1D3 явно S0+S1+S2+S3+S4+S5+S6+S7; чекпоинт-группа (#840, #851, #831, #833–#838, #843, #845–#849) — S0+S1+S3+S4+S5+S6+S7, т.е. без S2. Проверено по документации: кампания при DIFFICULTY>1 создаёт только объекты с S2 — на высокой сложности чекпоинтов нет. COST везде 10.

Границы разбора. Всего 872, удержано 766, исключено 106 light. Корневых prefab/flora в исключениях нет (выгрузка сообщает только light:106). Свет, флора и префабы не разбирались; ссылки сценариев на них отмечаются как внешние, отсутствующими не объявляются. Вложенные триггеры из префабов не разворачивались.

## Перепись

По Classes выгрузки (точные количества): worldspawn 1, info_player_start 1, info_intermission 1, worldsky 1, info_teleport_destination 6, func_userportal 14, func_door 2, engine_path 299, engine_rotate 1, dynamic 13, mergedsolid 6, model 100, ext_model 1, static 42, objanim 1, areainfo 1, sound 8, rpg 2, item 33, emitter 60, character 58, fleezone 1, trigger 10, trigger_ext 75, trigger_teleport 5, trigger_damage 2, trigger_destroy 20, trigger_checkpoint 2. Явных trigger*: 114, все перечислены в trigger_indices и ниже.

Семантика кодов и полей — по [objects.md](../../analysis/gameplay/objects.md), [game.md](../../analysis/gameplay/game.md), [world.md](../../analysis/gameplay/world.md), [ai.md](../../analysis/gameplay/ai.md), [physics.md](../../analysis/engine/physics.md). Формат текстовых записей: КОД;ЦЕЛЬ;PARAM0;СТРОКА. У 0x110 отправитель — активатор, Param1 — владелец записи; у остальных наоборот. Имена целей — без учёта регистра; $player/$activator/$game — спеццели, не отсутствующие объекты. Номер пути RESOURCEDATA — номер пути, не координата.

## Каталог trigger (10)

Наследуемые умолчания (класс, [objects.md](../../analysis/gameplay/objects.md)): TRIGGEROBJECTS=CHARACTER, ACTIVE=0 (только уведомления 0x03, без опроса), CLIENTFLAGS NOUPDATE. Все ниже: касание → 0x110 с P0=MODE на TARGET; повторяемые. Ни у одного нет TARGETNAME/ACTIVE/TRIGGEROBJECTS.

- #10 — TRIGGER, безымянный; BSP 4; ORIGIN -192 1128 -600; MODE 2 → d_wu (#98). Открывающее/закрывающее направление двери галереи.
- #11 — TRIGGER, безымянный; BSP 5; ORIGIN 248 1128 -600; MODE 2 → d_eu (#103).
- #12 — TRIGGER, безымянный; BSP 6; ORIGIN 184 1128 -600; MODE 1 → d_eu (#103). Пара к #11 (два направления).
- #140 — TRIGGER, безымянный; BSP 26; ORIGIN 0 560 320; MODE 2 → ut_d (#138, #139 — два совпадения, обе створки).
- #142 — TRIGGER, безымянный; BSP 27; ORIGIN 0 496 320; MODE 1 → ut_d (#138, #139). Пара к #140.
- #160 — TRIGGER, безымянный; BSP 34; ORIGIN -347 423 -74; MODE 1 → stairs (#159 dynamic).
- #163 — TRIGGER, безымянный; BSP 35; ORIGIN -414.6 391.5 -154; MODE 1 → hint (#162 objanim: ACTION0 wait impulse 1, ACTION1 sound wd_creak02b).
- #184 — TRIGGER, безымянный; BSP 38; ORIGIN 232 628 -188; MODE 2 → d_alt (#182, #186 — два совпадения).
- #185 — TRIGGER, безымянный; BSP 39; ORIGIN 184 628 -188; MODE 1 → d_alt (#182, #186). Пара к #184.
- #581 — TRIGGER, безымянный; BSP 203; ORIGIN -168 796 -464; MODE 2 → mainr (#196, #197 — два совпадения).

## Каталог trigger_teleport (5)

Насл.: выбор случайной цели с именем TARGET; перенос с сохранением позиции и поворота относительно триггера; мешающим — 0x106; прибывшему — 0x211; без TELEPORT_SILENT — эффекты/звуки (SFX в .xwc отсутствуют — беззвучен). Повторяемые.

- #127 — безымянный; BSP 22; ORIGIN -372 332 -616; → t2a (#124: 380,400,-644).
- #428 — безымянный; BSP 134; ORIGIN 402 1024 -3008; PARENT TellyFX (#429); → 2ndFloor (#430: 0,1176,-668).
- #479 — TARGETNAME stairfool_t; BSP 148; ORIGIN -328 391 14; → stairfool (#480: -336,408,-264). Удаляется путём #561 (0x30;stairfool_t).
- #711 — безымянный; BSP 221; ORIGIN 380 332 -882.5; → t2 (#395: -428,1024,-1018). Совмещён с #710 (звук+спавн-пакет).
- #712 — безымянный; BSP 222; ORIGIN 380 332 -612; → t4a (#125: -372,402,-632). Совмещён с #803 (звук).

Назначение t3 (#126: -372,434,-908) входящих с триггеров не имеет (данные; запуск извне не установлен).

## Каталог trigger_damage (2)

Насл.: маска PICKUP|CHARACTER; импульсов на TARGET нет.

- #4 — безымянный; BSP 2; ORIGIN 0 464 -1552; DAMAGE 1000, HITSPERSECOND -1 → урон 1000000 (в int16 — 16960) на каждое уведомление, без ограничения раз-в-тик. Зона мгновенной смерти. Повторяемый.
- #870 — безымянный; BSP 286; ORIGIN 64 736 -3232; DAMAGE 1000; HITSPERSECOND нет (насл. интервал 1) → 1000 за тик касания одному объекту в тик. Повторяемый.

## Каталог trigger_destroy (20)

Насл.: MINDAMAGE 0; касаний не замечает; урон 0x102 (и 0x101 по радиусу); на нуле — 0x110 MODE на TARGET, затем тот же импульс на своё TARGETNAME (сам и однофамильцы удаляются молча). Все ниже именованные — одноразовые.

Мост, ряд C (x≈10.5, MODE 2): #262 C9→P1D3 BSP57; #263 C8→P2D3 BSP58; #264 C7→P3D3 BSP59; #265 C6→P4D3 BSP60; #267 C4→P1D1 BSP62; #268 C3→P2D1 BSP63; #269 C2→P3D1 BSP64; #270 C1→P4D1 BSP65. Все HITPOINTS 5.

Мост, ряд D (x≈14.5, MODE 1): #271 D4→P1D1 BSP66; #272 D3→P2D1 BSP67; #273 D2→P3D1 BSP68; #274 D1→P4D1 BSP69; #276 D9→P1D3 BSP71; #277 D8→P2D3 BSP72; #278 D7→P3D3 BSP73; #279 D6→P4D3 BSP74. Все HITPOINTS 5.

Общие доски: #266 C5→PlankDest02 MODE 1 BSP61 (HITPOINTS нет — насл. 100); #275 D5→PlankDest01 MODE 1 BSP70 (HITPOINTS нет — насл. 100).

Скелеты: #446 SkelPack3TrgD→Skelpack3Trg MODE 1 HP5 BSP139 (350 1102 -898); #454 SkelPack4TrgD→Skelpack4Trg MODE 1 HP5 BSP140 (354 950 -898).

Адресаты: P1D1 #305, P2D1 #304, P3D1 #303, P4D1 #302, P1D3 #309, P2D3 #308, P3D3 #307, P4D3 #306, PlankDest01 #280, PlankDest02 #259, Skelpack3Trg #437, Skelpack4Trg #455. Каждый PnDm при срабатывании уничтожает свою пару Cx/Dx (0x30), т.е. цепь двусторонняя.

## Каталог trigger_checkpoint (2)

Насл.: REACTIVEDELAY 60 тиков; вход игрока с золотом≥COST — активация (0x13B игрокам, импульс 0 другим чекпоинтам, MSG_ACTIVATE*), иначе MSG_NOGOLD; смерть с записанным чекпоинтом — возрождение за COST, чекпоинту 0x13C, срабатывает MSG_SPAWN*.

- #840 — CP_trg1; BSP 277; ORIGIN -400 883 -652; COST 10; SERVERFLAGS без S2. MSG_ACTIVATE0 0x35;l_m2;0;World\\Stuff\\Statue (модель), MSG_ACTIVATE3 0x31;ch_iglow;0;ev_event01, MSG_ACTIVATE4 0x110;ch_iglow;1;, MSG_NOGOLD0 0x110;c_nogolds;1;, MSG_SPAWN0 0x31;CP_trg1;0;ev_event04, MSG_SPAWN1 0x110;ch_cam;1;, MSG_SPAWN2 0x35;l_m2;0;, MSG_SPAWN5 0x110;partspawn_s;1;, MSG_SPAWN6 0x12a;$game;0;. Адресаты: l_m2 #830, ch_iglow #831, c_nogolds #838, ch_cam #836, partspawn_s #835.
- #851 — CP_trg12; BSP 280; ORIGIN 0 624 588; COST 10; SERVERFLAGS без S2. Тот же пакет с суффиксом 2: l_m22 #842, ch_iglow2 #843, c_nogolds2 #849, ch_cam2 #848, partspawn_s2 #847, плюс 0x31;CP_trg12;0;ev_event04 и 0x12a;$game;0;. Активируется путём #575 (0x110;CP_trg12;1 через 7 с после cut_prin).

## Каталог trigger_ext (75)

Насл. (класс): INTERSECTIONFLAGS=CHARACTER; TRIGGERFLAGS=0; DELAY=0; IMPULSE=0; HITPOINTS=5. Без INTERSECTOBJECTS и с USE в маске — подсказка 0x101F вместо срабатывания; с INTERSECTOBJECTS — только от именованных. DELAY>0 — перезарядка; DELAY=-1 — одно срабатывание навсегда без удаления; Once при DELAY=0 — удаление после срабатывания. Ключей WAIT/MODE/TARGET/DIALOGUE/RESOURCEDATA класс не читает (здесь не встречаются).

Ворота и платформы (импульсные реле с WaitSpawn):

- #3 — gate_t; BSP 1; 0 228 -1008; TRIGGERFLAGS Impulse+WaitSpawn; условие: импульс 0x110 (касание персонажем тоже возможно, маски нет — насл. CHARACTER, но WaitSpawn блокирует до 0x100b); → MESSAGE 0x110;gate;1; → #15 gate. Результат: запуск пути ворот. Повторяемый после спавна.
- #6 — gate2_t; BSP 3; 0 612 -1008; Impulse+WaitSpawn; → 0x110;gate2;1; → #39 gate2. Открывается также путём #248 (0x110;gate2;1 + 0x100b;gate2_t).
- #215 — platta2t; BSP 47; 0 160 -1051; Player; Impulse+WaitSpawn; касание игрока или импульс → 0x110;platta2s;1; → #218. Снимается путём #219 (0x100b;platta2t).
- #216 — platta3t; BSP 48; 80 160 -1051; Player; Impulse+WaitSpawn; → 0x110;platta3s;1; → #219. Снимается путём #217 (0x100b;platta3t).
- #214 — безымянный; BSP 46; -80 160 -1051; Player; без TRIGGERFLAGS → касание → 0x110;platta1s;1; → #217. Повторяемый.

Начальный коридор и волны:

- #224 — безымянный; BSP 50; 0 452 -1006; Player; → 0x110;be1_s;1; → #223 (спавн sk1/sk2 + Skel01_fx).
- #252 — безымянный; BSP 53; 131.5 -3480 -1391.5; без маски (насл. CHARACTER); без флагов → 0x110;1stWaveCTRL;1; → #258.
- #253 — безымянный; BSP 54; -390 -2246 -1326; Player; → 0x110;2ndWaveEP1;1; → #288.
- #254 — безымянный; BSP 55; -258 -1776 -1184; Player; → 0x110;2ndWaveEP2;1; → #290.
- #255 — MoreSassy; BSP 56; -64 -1288 -1100; Player; Once; касание → 0x110;AutoAssyEP;1; → #283; затем самоуничтожение. Внешне уничтожается путём #733 (0x30;MoreSassy).
- #353 — безымянный; BSP 121; -4 -668 -1048; Player; → 0x110;bsk;1; → #371 (волна bsk1/bsk2/bsk3).

Ловушки TrapP/TrapHugg:

- #325 — TrapP2Trg; BSP 104; -436 567 -979; Player; Impulse+WaitSpawn; → 0x110;TrapP2;1; → #324. Гасится путём #320 (0x100b;TrapP2Trg).
- #326 — TrapP6Trg; BSP 105; -376 575 -934; без маски (CHARACTER); Impulse+WaitSpawn; → 0x110;TrapP6;1; → #317. Гасится путём #318.
- #327 — TrapP5Trg; BSP 106; -376 575 -941; без маски; Impulse+WaitSpawn; → 0x110;TrapP5;1; → #318. Гасится путём #319.
- #329 — безымянный; BSP 108; -432 535 -931; Player; → 0x110;TrapHugg1;1; → #323.
- #330 — Hugg2Trg; BSP 109; -408 529 -970; Player; Impulse+WaitSpawn; → 0x110;TrapHugg4;1; → #314. Спавнится путём #313.
- #331 — безымянный; BSP 110; -376 555 -970; Player; → 0x110;TrapP4;1; → #319.
- #332 — TrapP3Trg; BSP 111; -438 563 -958; Player; Impulse+WaitSpawn; → 0x110;TrapP3;1; → #313. Гасится путём #324.
- #333 — безымянный; BSP 112; -404 607 -952; Player; → 0x110;TrapP1;1; → #320.
- #312 — безымянный; BSP 91; -408 500 -874; без маски; Once; → MESSAGE 0x100b;HiddenOgre2;0; → #311 (спавн огра). Одноразовый.

Скрытые двери 1–2 и ключ:

- #336 — HiddenDoor1T2; BSP 113; -232 728 -968; Impulse; (касание CHARACTER тоже, WaitSpawn нет) → 0x110;HiddenDoor1P2;1; → #335.
- #337 — HiddenDoor1T; BSP 114; -184 728 -968; Impulse; → MESSAGE 0x110;HiddenDoor1P;1; → #338 + MESSAGE_INSTANT0 0x110;Spawner1;1; → #709. Спавнится смертью #392 doorg (0x100b;HiddenDoor1T).
- #341 — безымянный; BSP 115; 146 743 -998; Player; → 0x110;HiddnCoins;1; → #250.
- #343 — HiddenDoor2T2; BSP 117; 184 728 -968; USE; Impulse+Once; USE_RPGOBJECT pickup_arkmoorkey; → MESSAGE 0x110;HiddenDoor2P2;1; → #344 + INSTANT0 0x100b;HiddenOgre3;0; → #349 + INSTANT1 0x100b;HiddenDorNoKe;0; → #756. Корректная USE-цепочка: нужен ключ (предмет с RPGOBJECT pickup_arkmoorkey есть в данных около #796). Одноразовый.
- #347 — HiddenDoor2T; BSP 120; 232 728 -968; Impulse; → 0x110;HiddenDoor2P;1; → #348.
- #756 — HiddenDorNoKe; BSP 230; 184 728 -972; без маски; Impulse+WaitSpawn; → MESSAGE 0x110;HiddenDoor2P2;1; → #344. Спавнится через #343; путь без ключа.
- #797 — UNeedaKey; BSP 257; 182 728 -970; Player; Impulse; DELAY 5; → INSTANT0 0x100c;narr;1; → #798 rpg (DIALOGUE LM13). Реплика-подсказка про ключ. Перезарядка 5 с.

Северный узел (личи, врайты, двери 3–4):

- #401 — HiddnDoor3Trg; BSP 122; -240 1024 -984; без маски; Impulse+WaitSpawn; → 0x110;HiddnDoor3Ctrl;1; → #406. Спавнится путём #738.
- #403 — HiddnDoor3Trg2; BSP 123; -192 1024 -984; без маски; Impulse+WaitSpawn; → 0x110;HiddnDoor3Ctrl2;1; → #402.
- #414 — безымянный; BSP 126; 87 1026 -968; Player; → 0x110;Lich5Ctrl;1; → #417.
- #419 — безымянный; BSP 127; -40 1127 -970; Player; → 0x110;WratsterLeft;1; → #413.
- #420 — безымянный; BSP 128; -40 919 -970; Player; → 0x110;WratsterRight;1; → #411.
- #421 — безымянный; BSP 129; -167 1024 -965; Player; → 0x110;AnGrWrattarCtrl;1; → #409.
- #422 — HiddnDoor4Trg; BSP 130; 192 1024 -982; Player; Impulse+WaitSpawn; → MESSAGE 0x110;HiddnDoor4Ctrl;1; → #423 + INSTANT0 0x100b;TellyOrge;0; → #436. Спавнится путём #743; смертью #349 вызывается HidnDoor4Trg (без второго d — адресат не найден, см. проблемы).
- #424 — HiddnDoor4Trg2; BSP 131; 240 1024 -982; Player+Character; Impulse+WaitSpawn; → 0x110;HiddnDoor4Ctrl2;1; → #425. Спавнится путём #743.
- #457 — безымянный; BSP 141; 334 1024 -996; Player; → 0x110;2ndTellyCtrl;1; → #433.

Лестницы, люки, зеркала:

- #117 — безымянный; BSP 18; 0 1152 544; Player; → INSTANT0 0x110;tdoor;2; → #104, #105.
- #123 — безымянный; BSP 21; 0 1064 541; Player; → INSTANT2 0x110;MurranSpawnCtrl;1; → #665.
- #148 — staird_t; BSP 30; -376 720 -464; Player; WaitSpawn; → INSTANT0 0x110;trappd;2; → #146, #147. Спавнится путём #572.
- #471 — hangbro_t; BSP 146; 384 1132 -488; Player; Impulse; DELAY -1; → MESSAGE 0x110;hangbro_s;1; → #521. Одно срабатывание навсегда, объект остаётся. Внешне гасится путём #510 (0x30;hangbro_t).
- #483 — безымянный; BSP 149; 376 392 -620; Player+Character; → INSTANT0 0x100b;2ndFloMirGu2;0; → #485.
- #484 — безымянный; BSP 150; 376 392 -644; INTERSECTOBJECTS 2ndFMir1Gu (#512); DELAY 20 (1 с); → INSTANT0 0x111;$activator;14;24 — команда ИИ 14 с данными 24 активатору (т.е. #512). Перезарядка 1 с. Без списка имён не срабатывает ни от кого другого.
- #498 — TaggalotTrg; BSP 162; 344 915 -618; Player+Character; → INSTANT0 0x110;Taggalot;1; → #487 mergedsolid. Гасится путями #495 и #510.
- #532 — TagsyTrg; BSP 180; -397 885 -615; Player+Character; → INSTANT0 0x110;ImTraped;1; → #533 + INSTANT1 0x110;CP1count;1; → #837. Гасится путём #507 (0x30;TagsyTrg).
- #534 — BoRoTrapTrg; BSP 181; -340 1020 -621; Player+Character; WaitSpawn; → INSTANT0 0x110;TrapActivator;1; → #538 + INSTANT1 0x110;DoorBlocksi3;-1; → #752. Одноимённый дубликат #571. Спавнится путём #533 (0x100b;BoRoTrapTrg накрывает оба).
- #571 — BoRoTrapTrg (дубликат имени); BSP 198; -340 956 -467; Player; TRIGGERFLAGS 0; DELAY -1; → INSTANT0 0x110;DoorBlocksi2;1; → #568. Одно срабатывание навсегда.
- #535 — безымянный; BSP 182; -240 1120 -600; без маски; Impulse; → MESSAGE 0x110;stairs_up;1; → #469.
- #536 — GallerDoorTrg; BSP 183; -239 1128 -602; без маски; WaitSpawn; → INSTANT0 0x110;d_wu;1; → #98. Спавнится путём #553.
- #537 — GallerDoorTrg2; BSP 184; -238 1128 -600; без маски; TRIGGERFLAGS 0; → INSTANT0 0x110;d_wu;1; → #98. Гасится путём #533. Пара #536/#537 почти совпадают точкой.
- #554 — безымянный; BSP 188; -400 767 -601; Player; → INSTANT0 0x110;DamnScripting;1; → #553.
- #559 — безымянный; BSP 192; -376 496 -464; INTERSECTOBJECTS fly_murra2 (#477); Once; → INSTANT0 0x1012;trapp_dorr1;1; → #749 + INSTANT1 0x1012;trapp_dorr2;1; → #748 + INSTANT3 0x1012;trapp_mitt2;1; → #560 + INSTANT4 0x1012;trapp_mitt1;1; → #750. Маски моделей; одноразовый; срабатывает только от #477.
- #563 — безымянный; BSP 194; -408 368 -492; Player; Once; → INSTANT0 0x110;del_stairs_t1d;1; → #562.
- #564 — stair_e1_t; BSP 195; -336.1 385.1 -10; Player; Once; → INSTANT0 0x100b;stair_e1;1; → #565. Спавнится путём #561 (0x100b;stair_e1_t).
- #567 — stair_p2_t; BSP 196; -376 726 -465; без маски; Once+WaitSpawn; → INSTANT0 0x100b;stair_e2;1; → #566. Спавнится путём #572.
- #576 — безымянный; BSP 199; 192 1128 -632; Player; → INSTANT0 0x100b;HoldingOgre;0; → #577.
- #578 — безымянный; BSP 200; 408 630 -628; Player; → INSTANT0 0x100b;HoldingOgre;0; → #577. Дубль #576 в другой точке.
- #579 — безымянный; BSP 201; -232 796 -464; без маски; → INSTANT0 0x110;mainr;1; → #196, #197.

Скамья/зал:

- #580 — BenchTrg1; BSP 202; -234 794 -464; Player; TRIGGERFLAGS 0; DELAY 2; → INSTANT0 0x110;BenchKickerEP;1; → #595 + INSTANT1 0x110;LichDishCtrl;1; → #585 + INSTANT2 0x110;KuggisTrgSpawn;1; → #601 + INSTANT3 0x110;MurraShow1EP;1; → #607. Перезарядка 2 с; гасится путём #595.
- #582 — безымянный; BSP 204; -128 804 -480; Player; без флагов; → INSTANT0 0x110;BenchKickerEP;2; → #595 + INSTANT1 0x110;LichDishCtrl;2; → #585.
- #583 — безымянный; BSP 205; -184 800 -466; Player; Once; → INSTANT0 0x110;BenchAssyEP;1; → #600.
- #528 — безымянный; BSP 179; 116 1024 -642; Player; → MESSAGE 0x110;t2_sleeping_orc;1; → #530.
- #558 — безымянный; BSP 191; -96 944 -640; Player; → MESSAGE 0x110;t_sleeping_orc;1; → #529.
- #602 — KuggisTrigger; BSP 209; 8 1144 -400; Use; Impulse+Once+WaitSpawn; → INSTANT1 0x110;cam_kjul;1; → #515. USE без предмета (use_generic); спавнится путём #601; одноразовый.
- #520 — cam_kjula_t; BSP 178; 412 588 -632; Use; Impulse+Once; → INSTANT1 0x110;cam_kjula;1; → #519. USE без предмета; одноразовый; спавнится смертью #485.
- #610 — MurraJaktTrg; BSP 211; 299 862 -209; Player; Once+WaitSpawn; → INSTANT0 0x110;fly_murra2_p;2; → #478. Гасится путём #478 (0x100b;MurraJaktTrg — спавн, не гашение: P0=0 снимает WaitSpawn; фактически включает).

Финал и звуки:

- #611 — WinTrg; BSP 212; 0 864 351; Player; без флагов; → INSTANT0 0x110;DFXTel2;1; → #780. Спавнится путём #570 и смертью #569 (0x100b;WinTrg).
- #694 — LooseTrg; BSP 218; 0 864 372; INTERSECTOBJECTS FallingPrincess (#664); TRIGGERFLAGS 0; → INSTANT0 0x128;$game;0; — поражение. Только от принцессы. Гасится путём #698 и смертью #569 (0x30;LooseTrg).
- #700 — Telesound; BSP 219; 382 398 -628; Player; Once; DELAY 5; → INSTANT0 0x31;;0;forc_ether02 (звук в точке триггера). Одноразовый.
- #710 — безымянный; BSP 220; 380 332 -882.5; без маски; DELAY 3; → MESSAGE 0x110;SkeLichRoom;1; → #393 + INSTANT0 0x110;tsound1;1; → #799 + INSTANT1 0x31;;0;forc_ether02. Перезарядка 3 с.
- #733 — безымянный; BSP 227; 104 -1284 -1088; без маски; Once; → INSTANT0 0x30;MoreSassy;0; — уничтожить #255. Одноразовый.
- #753 — безымянный; BSP 229; -382 522 -446; Player; Once; → INSTANT0 0x110;DoorBlocksi3;1; → #752.
- #788 — безымянный; BSP 249; 408 502 -852; Player; Once; → INSTANT0 0x110;FX5;1; → #671 + INSTANT1 0x110;FX6;1; → #672 + INSTANT2 0x100b;Lichy;0; → #350. Одноразовый.
- #801 — безымянный; BSP 258; -374 330 -616; без маски; DELAY 3; → INSTANT0 0x31;;0;forc_ether02 + INSTANT1 0x110;tsound3;1; → #802.
- #803 — безымянный; BSP 259; 382 332 -610; без маски; DELAY 3; → INSTANT0 0x110;tsound4;1; → #804 + INSTANT1 0x31;;0;forc_ether02.
- #805 — безымянный; BSP 260; 402 1022 -3008; PARENT TellyFX (#429); DELAY 3; → INSTANT0 0x110;tsound2;1; → #800 + INSTANT1 0x31;;0;forc_ether02.

Полнота: перечислены все 75 trigger_ext (сверено с TriggerIndices).

## Связанные объекты

Двери-двигатели (engine_path, только звуки 0x31, если не сказано иное): #98 d_wu, #103 d_eu, #139/#138 ut_d, #146/#147 trappd, #186/#182 d_alt, #197/#196 mainr, #105/#104 tdoor (плюс 0x110;up_tdoor;1/0 → #116), #345 HiddenDoor2, #346 HiddenDoor2_2, #624 HiddenDoor1, #623 HiddenDoor1_2, #404 HiddnDoor3 (0x110;br_w → #8), #405 HiddnDoor3_2, #427 HiddnDoor4 (0x110;br_e → #7), #426 HiddnDoor4_2, #555 DoorBlocksi, #568 DoorBlocksi2, #752 DoorBlocksi3, #15 gate → gate_p #1, #39 gate2 → gate2_p #5.

Порталы func_userportal (14): gate_p #1, gate2_p #5, br_e #7, br_w #8, up_wu #9, up_eu #13, up_ws #69, fporr #128, up_ut_d #141, up_trappd #149, up_alt #183, up_mainr #198, up_tdoor #116, trappd_up #527. Прямые импульсы в данных: gate_p/gate2_p, br_w/br_e, up_tdoor; остальные переключаются движком дверей (не установлено по статике) либо внешними связями.

Ворота-блокиратор: #758 gate_block (mergedsolid, BSP 231), дети #764/#769 (только звуки). Запускается путём #570 (0x110;gate_block;1).

Решётки Taggalot: #487 Taggalot и #499 Taggalot2 (mergedsolid), дети-двигатели #488–#498 и #500–#509 (TIMEDMESSAGE 0x1 — внутренние команды пути; #495/#507 гасят триггеры). Запуск: #510 MirOgreEP → Taggalot; #533 ImTraped и смерть #540 → Taggalot2.

Ключевые NPC (только сценарные ключи): sk1 #222 / sk2 #221 (on-die → be2_s #225); be_e1 #226 / be_e2 #227 (on-die → be3_s #240; on-injured → be_e1_a #251 / be_e2_a #310); be_wrat #239 (on-die → be4_s #245); InHoLichFlyer3 #241 (on-die → be5_s #248; on-injured → InHoLichFlyer3ws — адресат не найден, рядом есть InHoLichFlyer3w #351); InHoLichFlyer2 #246 (on-die → be4_s); be_wrat2 #243 (on-die → be5_s); HiddenOgre2 #311 (on-die → TellyBlocker — не найден); HiddenOgre3 #349 (on-die → HidnDoor4Trg — не найден; есть HiddnDoor4Trg #422); doorg #392 (on-die → 0x100b HiddenDoor1T #337; on-spotted → 0x111 doorg 0 себе); HD2_E1 #390 (on-die → HidnDoor2Trgs — не найден); Lichy2 #396 → Lich2DieEP #400; Lichy3 #461 → Lich3DieEP #398; Lichy4 #416 / Lichy5 #418 → DorTrgSpawn2 #743; sleeping_orc #531 (AI_IMPULSE0 2; on-injured → t2_sleeping_orc #530); a_pilar_top #557 (on-injured → себе 24); stair_e1 #565 / stair_e2 #566 (on-injured → себе 0); AssoMeVapen #540 (on-injured → AssoWeapswap #544; on-die → Taggalot2 #499; on-die1 → 0x30 HalflingFys #854); CrazyBomber #546 (on-die → AssoMeVapenP #539); 2ndFloMirGu2 #485 (on-die → 0x100b cam_kjula_t #520); murran #569 (on-injured → MurrTimer #645 и MurranTalk1 #695; on-die → 0x30 LooseTrg #694 и 0x100b WinTrg #611); LichMetaWrat #593 (on-die → MetaBackLichEP #603); BenchKicker #596 (on-injured → себе 0; on-die → KuggisTrgSpawn #601 P0=2); BenchAssy #599 (on-injured → себе 22; on-die → KuggisTrgSpawn P0=2); MetaBackLich #605 (on-die → KuggisTrgSpawn P0=2); OrcSpiralGu #608 (on-injured → себе 24); Lichy #350, LichUnspawn #584 (on-injured → LichDishCtrl #585 P0=2), Wratster #412, Wratten01-03 #407/#408/#410, bsk-семья #354/#365/#359/#377/#378/#384.

Диалоги/ролики: rpg narr #798 (DIALOGUE LM13) — реплика 1 через #797; rpg JassyNar #697 (DIALOGUE Dlg_Jasindra, PARENT Princess_gib #121) — реплики 97–131 через пути #695/#696; персонаж FallingPrincess #664 (AI_SPECIAL_JASINDRA, WaitSpawn); murran #569 (AI_SPECIAL_MORDESSA_ARKMOOR, WaitSpawn).

Эмиттеры/звуки (участвующие): Skel01_fx #228–#237 (от #223), Skel01_fx2 #355–#358+#622, 2a #366–#370, 2b #360–#364, 2x #372–#376, 2xy #379–#383, 2xyz #385–#389; BombEmy1-3 #541/#543/#542 и CoinEp1-3 #549/#547/#548 (от #545); skelly #445/#453; tsound1-4 #799/#800/#802/#804 (звук forc_ether03); gas/lich FX #671–#676, #683–#684, #745–#747, #639–#642; MorFX-модели #643–#644/#651–#652/#655–#658/#660–#661 (от TelFXCtrl1-5), MorFXStair1-2 #754–#755.

## Цепочки

Старт → мост. #252 → 1stWaveCTRL #258 → 1stWaveEP1-3 (#256, #260, + внешний EP3) и BridgeFuse (внешний к разбору); #253/#254 → 2ndWaveEP1 #288 / EP2 #290 (спавн огров #289/#292); #255 → AutoAssyEP #283 (спавн #284). Доски PnDm (#295–#309) рушатся через trigger_destroy C/D; PlankDest01 #280 (импульс 1 всем доскам) и PlankDest02 #259 (импульс 2) — массовое разрушение; каждая доска гасит свою пару C/D.

Платформы → ворота → be-цепь. #214/#215/#216 → platta1s/2s/3s (#217–#219) → платформы #213/#211/#212 + скелеты bsk1x/xyz/xy (#377/#384/#378) + кадры FX; #218 дополнительно открывает gate (#248? нет: #218 шлёт 0x110;gate;1 и 0x100b;gate_t). #224 → be1_s #223 → sk1/sk2 (#222/#221) → их смерть → be2_s #225 (AutoStart; таймеры 10/20 с → be_e2_a/be_e1_a) → ассасины #227/#226 → их смерть → be3_s #240 → be_part #238 (врайт #239, 18 с → InHoLichCtrl2 #242) → личи/врайты → be4_s #245 → be_part2 #244 → be5_s #248 → gate2_t #6 спавн + gate2 #39 старт + уничтожение PowerFeeld1/2 (не найдены), doorblock #249, маски TrollVeggparti(2) #637–#638, спавн doorg #392.

Ловушки зала. #333/#331/#325/#332/#327/#326 → TrapP1 #320 / P4 #319 / P2 #324 / P3 #313 / P5 #318 / P6 #317 с перекрёстными гашениями триггеров; #329/#330 → TrapHugg1 #323 / Hugg4 #314 → Hugg2/3 (#322/#321) и Hugg5/6 (#315–#316).

Скрытые двери. HD1: #336/#337 → HiddenDoor1P2 #335 / P1 #338 → двери #623/#624; #337 также → Spawner1 #709 → HiddenOgre1 #334 + HD2_P1 #391 → HD2_E1 #390 (смерть → HidnDoor2Trgs, не найден). HD2: #347/#343 → HiddenDoor2P #348 / P2 #344 → двери #345–#346; #343 требует ключ и спавнит огра #349 + реле #756; #756 дублирует открытие без ключа после спавна; #797 озвучивает narr. HD3: #401/#403 → Ctrl #406 / Ctrl2 #402 → двери #404/#405 (+br_w #8); спавн через #738 после смертей личей. HD4: #422/#424 → Ctrl #423 / Ctrl2 #425 → двери #427/#426 (+br_e #7); спавн через #743.

Лестница-ловушка. #535/#471/#536/#537/#554/#571/#753 управляют stairs_up #469 / lucka_open #467 / lucka_close #468 / DoorBlocksi(2/3) #555/#568/#752 и DamnScripting #553 / MirOgreEP #510. #559 (только от fly_murra2 #477) ставит маски trapp_*; #561 del_stairs (AutoStart) снимает маски, гасит stairfool_t #479 и включает stair_e1_t #564; #562 del_stairs_t1d запускает #561; #563 — вход; #572 open_staird включает staird_t #148 + stair_p2_t #567 и закрывает DoorBlocksi2. #479 телепортирует в stairfool #480.

Второй этаж и зеркала. #457 → 2ndTellyCtrl #433 → 2ndTellyS1-4 (#435/#431/#434/#432) + t_sleeping_orc #529, затем TellyFX #429 (родитель #428/#805) и SFX1-6 (#677–#682). #483 спавнит 2ndFloMirGu2 #485 (смерть → cam_kjula_t #520 → cam_kjula #519 → PickedKey #486 → Taggalot #487 + уничтожение MooreKey (не найден) + stairs_down #470 + OrcSpiralGuEP #609 + спавн AddonAssy1/2 #685–#686). #484 дёргает ИИ 2ndFMir1Gu #512. #510 MirOgreEP включает Taggalot #487, hangbro_s #521, гасит TaggalotTrg #498 и hangbro_t #471.

Зал скамьи. #580/#582/#583 → BenchKickerEP #595 (орк #596 пинает Bench #594) + LichDishCtrl #585 (спавн LichUnspawn #584 → LichDish01 #586 → LichMetaWrat #593 → LichMetaWratEP #592) + KuggisTrgSpawn #601 (AutoStart; спавн KuggisTrigger #602 → cam_kjul #515 → p_kjul #516/kjul1 #514/kjul2 #513 + fly_murra2 #477 + cut_hgb #463 → hangbro #462) + MurraShow1EP #607 (fly_murra #606) + BenchAssyEP #600 (BenchAssy #599 + Bench2 #598). Смерти троицы (#596/#599/#605) шлют KuggisTrgSpawn P0=2.

Финал. #123 → MurranSpawnCtrl #665 → murran #569 (+murra_p #573, cut_murran #574 → MurranTalk1 #695 → cut_prin #575 → Princesstalk #696 + offra #570 + CP_trg12 #851). offra #570: 0 с rope #122 (120 с → MurranTalk3 #699), 100 с hjul #120, 110 с PortalFXCtrl #663 + gate_block #758 + гашение MurraFakefys #775, 120 с — гашение Princess_gib #121, cam_down1 #522 P0=0, DFXTel1 #779 (FallingPrincess #664 вкл/выкл), спавн WinTrg #611, Jas_scream #704. Победа: #611 → DFXTel2 #780 → EndCam #781 (0x1008 $player + 0x128 $game 1) + FakeTellyWay #782. Поражение: #694 (только FallingPrincess) → 0x128 $game 0. Бой: ранение murran → MurrTimer #645 → цикл TelFXCtrl1 #646 + MurT2/MurT3/MurT2/MurT4/MurT2/MurT1 (#647–#650) с телепортами murran (0x111 16/0/24) и звуком forc_ether02. cut_top #525 / cut_middle #523 / cut_down2 #524 — цепочка финальных камер (cut_down2 также шлёт 0x128 $game 0 — постановочное поражение в ролике; вывод).

Чекпоинты. #532 → CP1count #837 → CP_trg1 #840; #575 → CP_trg12 #851. Пакеты ch_iglow/ch_part/partspawn/ch_cam/c_nogolds (+2) — свет, частицы, камера, звук нехватки золота. На S2 объекты отсутствуют.

## Проблемы, особенности, ремейк

Данные (первичная выгрузка). Дубликат TARGETNAME BoRoTrapTrg: #534 и #571 — одно сообщение 0x100b;BoRoTrapTrg накроет оба. Парные двери с двумя адресатами: ut_d (#138+#139), d_alt (#182+#186), mainr (#196+#197), tdoor (#104+#105), trappd (#146+#147). #159 stairs шлёт 0x110;<NULL> — адресата нет по определению формата. #571 DELAY -1 при флагах 0: разовое навсегда без удаления. #471 DELAY -1 при Impulse: то же. #484 и #559/#694 — фильтры INTERSECTOBJECTS (корректны). #343 — корректная USE-цепочка с ключом (флаг USE есть).

Не найдены в индексе TARGETNAME (в границах разбора; не объявляется сломанным вне его): TellyBlocker (от #311), HidnDoor2Trgs (от #390), MooreKey (от #486), TaggalotTrg2 (от #495), fps_masta_t (от #519), CP1count2 (от #846), PowerFeeld1/2 (от #248), HidnDoor4Trg без второго d (от #349; есть HiddnDoor4Trg #422), InHoLichFlyer3ws с лишним s (от #241; есть InHoLichFlyer3w #351). Вывод: вероятные опечатки/удаленные объекты; цепи помечены разорванными, не домыслены. t3 (#126) без входящих. Циклов зацикливания не выявлено; AutoStart-пути (#225, #240, #561, #601, #646, #653–#654, #659, #662, #738, #743–#744, #751, #834, #846, #464–#465) — штатные таймлайны, часть — одноразовые гасители FX.

Проверено по оригинальной функции (точечно, без повторного RE). trigger/trigger_ext/teleport/damage/destroy/checkpoint/fleezone — семантика по [objects.md](../../analysis/gameplay/objects.md) и [game.md](../../analysis/gameplay/game.md); коды 0x110/0x111/0x100B/0x100C/0x1012/0x128/0x12A/0x30/0x31/0x35 — там же. Известные общие особенности оригинала применимы здесь: радиусный урон trigger_destroy с инвертированным условием (проверено по .asm, см. objects.md); int16/счётчик тика у trigger_damage; префикс префаба и верхний регистр имён (здесь префабов нет).

Ремейк ([Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs), GameServerClasses.cs). Существенное для карты: классы Trigger/TriggerTeleport/TriggerDamage/TriggerDestroy/TriggerExt с INTERSECTOBJECTS и USE_RPGOBJECT есть; Trigger_Checkpoint зарегистрирован. USE включается только явным флагом (решение 5.9.6); у #343 флаг USE стоит. Расхождений, ломающих цепи этой карты, статическим разбором не выявлено; runtime parity не доказывается. Не утверждается отсутствие поддержки по несовпадению имён ключей.

## Проверки (предложены, не выполнены)

1. Мост. Исходно: игрок на старте #352, доски целы. Действие: пройти через #252 и атаковать доски C/D. Ожидается: вызовы PlankDest01/02, падение досок, гашение парных C/D. Результат: проход изменён.
2. Платформы и ворота. Исходно: gate/gate2 закрыты. Действие: наступить на #214/#215/#216, затем зачистить sk1/sk2 и далее по be-цепи. Ожидается: FX скелетов, открытие gate, затем gate2 через be5_s. Результат: gate_p/gate2_p открыты.
3. Ключ HiddenDoor2. Исходно: без ключа. Действие: использовать #343. Ожидается: отказ, реле #756, реплика narr через #797. Повторить с ключом pickup_arkmoorkey. Ожидается: открытие #345–#346, спавн HiddenOgre3 #349.
4. Ловушка галереи. Исходно: BoRoTrapTrg ждёт. Действие: войти в #532. Ожидается: ImTraped #533, закрытие Taggalot2 #499, спавн BoRoTrapTrg (#534+#571), TrapActivator #538 → DoorBlocksi/lucka/засады.
5. Лестница. Исходно: stairfool_t активен. Действие: войти в #563 и зону fly_murra2 #559. Ожидается: del_stairs #561 снимет маски trapp_*, удалит #479, включит stair_e1_t #564.
6. Финал-победа. Исходно: murran заспавнен через #123. Действие: довести cut_prin/offra до 120 с и войти в #611. Ожидается: DFXTel2 → EndCam → 0x128;$game;1.
7. Финал-поражение. Исходно: FallingPrincess падает. Действие: дать ей войти в #694. Ожидается: 0x128;$game;0. Альтернатива: простой во fleezone #862 6 с.
8. Чекпоинт и сложность. Исходно: золото ≥10, обычная сложность. Действие: войти в #840, умереть. Ожидается: возрождение за 10 золота, MSG_SPAWN-пакет. На высокой сложности (S2) объектов #840/#851 нет — возрождения нет.

Источники: выгрузка и сценарий worlds/Ark_Moor_L.json (-scenario.txt), [Campaign.xrg](../../analysis/work/muse-levels/registry/Campaign.xrg) l_m13, [objects.md](../../analysis/gameplay/objects.md), [game.md](../../analysis/gameplay/game.md), [world.md](../../analysis/gameplay/world.md), [ai.md](../../analysis/gameplay/ai.md), [level-objects.md](../../analysis/formats/level-objects.md), [Triggers.cs](../../src/Reclave.Game.Server/Triggers.cs), [TriggerExt.cs](../../src/Reclave.Game.Server/TriggerExt.cs). Адреса классов — по objects.md (GC без префикса, GW для GameWorld.dll).
