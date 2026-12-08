"""Сверка JSONL полного такта №51. Только stdlib; DLL и ресурсы не нужны для повторного отчёта."""
import argparse
import base64
from collections import Counter
import hashlib
import json
import math
from pathlib import Path
import struct

ROOT = Path(__file__).resolve().parents[2]
CLASSES = {'r15', 'representation', 'remake-defect', 'stand-error', 'original-undefined'}
FIELDS = ('aiTick', 'activation', 'lod', 'priority', 'cost', 'behaviour', 'combat', 'maneuver', 'target',
          'forcedTarget', 'knowledge', 'pathState', 'requestState', 'phase', 'goal', 'weaponClass', 'scripted', 'orders', 'frame', 'messages', 'random')
# 0x132 возвращает номер анимации (GC:10058C10); 0x135 читает подпись персонажа.
# Запросы остаются в исходном журнале, но не являются исходящими действиями ИИ.
READ_ONLY_QUERIES = (0x20, 0x2006, 0x1022, 0x141, 0x210, 0x6401, 0x6501, 0x103E, 0x132, 0x135)


def read_only_message(message):
    # 0x12C к игре запрашивает фильтр урона; к ядру это уведомление о повреждении.
    return message['code'] in READ_ONLY_QUERIES or message['code'] == 0x12C and message['target'] == 1


def digest(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, ensure_ascii=True, allow_nan=False).encode()).hexdigest()


def file_digest(path):
    value = hashlib.sha256()
    with Path(path).open('rb') as stream:
        for chunk in iter(lambda: stream.read(1024*1024), b''):
            value.update(chunk)
    return value.hexdigest()


def journal_ticks(path):
    with Path(path).open(encoding='utf-8-sig') as stream:
        header = json.loads(next(stream, '{}'))
        if header.get('kind') != 'init' or header.get('version') != 1:
            raise ValueError('Неверный заголовок журнала ' + str(path))
        count = 0
        for line in stream:
            row = json.loads(line)
            if row.get('kind') == 'complete':
                if row.get('version') != 1 or row['ticks'] != count or any(line.strip() for line in stream):
                    raise ValueError('Число тактов/конец журнала не совпадает с footer')
                return
            if row.get('version') != 1:
                raise ValueError('Неверная версия такта')
            count += 1
            yield row
    raise ValueError('Незавершённый журнал ' + str(path))


def signed(value):
    return value - 2**32 if value >= 2**31 else value


def frame(encoded):
    raw = base64.b64decode(encoded, validate=True)
    if len(raw) < 2 or raw[0] != 1 or raw[1] > 250 or raw[1] != len(raw) - 2:
        raise ValueError('Повреждён заголовок кадра')
    result = dict(look=[0, 0, 0], move=None, buttons=None, commands=[])
    p = 2
    while p < len(raw):
        if p + 4 > len(raw):
            raise ValueError('Оборван заголовок записи')
        kind, size, time, number = raw[p:p+4]
        if size > 32 or p + 4 + size > len(raw):
            raise ValueError('Оборвана запись')
        data = raw[p+4:p+4+size]
        if kind in (2, 3):
            if size != 6:
                raise ValueError('Размер Look/Move')
            vector = struct.unpack('<hhh', data)
            if kind == 2:
                result['look'] = [a+b for a, b in zip(result['look'], vector)]
            else:
                result['move'] = list(vector)
        elif kind == 1:
            if size != 4:
                raise ValueError('Размер Buttons')
            result['buttons'] = struct.unpack('<I', data)[0]
        else:
            # Number/Time не являются аргументами команды предмета в кадре ИИ.
            result['commands'].append(dict(type=kind, data=list(data)))
        p += 4 + size
    result['look'] = [n / 65536 for n in result['look']]
    return result


def native_messages(outputs, npc):
    result = []
    for output in outputs:
        if isinstance(output, list):
            # server+100: визуальная отладка пути; исходная запись остаётся в JSONL.
            if (len(output) == 6 and output[2] == 'debug-wire'
                and all(type(output[i]) is int for i in (0, 1, 5))
                and 0 <= output[5] <= 0xFFFFFFFF
                and all(isinstance(output[i], list) and len(output[i]) == 3
                        and all(type(v) in (int, float) and math.isfinite(v) for v in output[i]) for i in (3, 4))):
                continue
            raise ValueError('Неизвестный формат исходящего события оригинала')
        # GC:1009E4E0 вызывает API персонажа напрямую; ремейк посылает CharacterAnimation.
        # Нулевая анимация очищает прежнюю замену через AiStopAnimation, без ObjectMessage.
        if output['kind'] == 'character-action' and output['code'] == 0x1024 and output['param0'] > 0 and output['source'] == npc and output.get('scope') not in ('shared-character','stand-query'):
            result.append({key: output[key] for key in ('target', 'code', 'param0', 'param1')})
        elif output['kind'] == 'message' and output['source'] == npc and not read_only_message(output) and output.get('scope') not in ('shared-character','stand-query'):
            result.append({key: output[key] for key in ('target', 'code', 'param0', 'param1')})
    return result


def remake_messages(messages, npc):
    return [dict(target=m['target'], code=m['code'], param0=m['param0'], param1=m['param1'])
            for m in messages if m['source'] == npc and not read_only_message(m) and m.get('scope') not in ('shared-character','stand-query')]


def canonical(original, remake, encoded, outputs, messages, draws):
    def kb(entry, native):
        return dict(target=entry['index' if native else 'target'], flags=entry['flags'],
                    checked=entry['mask' if native else 'checked'], pending=entry['pending'],
                    pendingValue=bool(entry['pval' if native else 'pendingValue']), period=entry['period'])
    o = dict(aiTick=original['ai_tick'], activation=original['activation'], lod=original['lod'],
             priority=original['priority'], cost=original['cost'], behaviour=original['behaviour'],
             maneuver=original['maneuver'], target=original['target'], forcedTarget=original['forced_target'],
             knowledge=sorted((kb(e, True) for e in original['knowledge']), key=lambda e:e['target']),
             pathState=signed(original['path_state']), requestState=signed(original['requestState']),
             phase=original['phase'], goal=original['goal'], weaponClass=original['weapon_class'],
             scripted=bool(original['scripted']), orders=original['orders'], frame=frame(original['frame']))
    o['combat'] = original['combat']
    r = {name:remake[name] for name in FIELDS if name in remake}
    r['knowledge'] = sorted((kb(e, False) for e in remake['knowledge']), key=lambda e:e['target'])
    # У корневого Engage поле +20 хранит назначенный индекс даже до SPOTTED.
    r['target'] = (remake['target'] if remake['behaviour'] == 72 else remake['engageTarget']) if remake['combat'] == 72 else None
    r['forcedTarget'] = remake['forcedTarget'] if remake['combat'] == 72 else None
    r['maneuver'] = remake['maneuver'] if remake['combat'] == 72 else None
    for state in (o, r):
        for name in ('target', 'forcedTarget'):
            if state[name] is not None and state[name] <= 0:
                state[name] = None
    r['frame'] = frame(encoded)
    # Без активного запроса фаза не имеет смысла. Нулевой sentinel оружия — отсутствие.
    if o['requestState'] == -1:
        o['phase'] = -1
    if r['requestState'] == -1:
        r['phase'] = -1
    if o['weaponClass'] == 0 and r['weaponClass'] == -1:
        o['weaponClass'] = -1
    npc = original['index']
    o['messages'] = native_messages(outputs, npc)
    r['messages'] = remake_messages(messages, npc)
    for state, side in ((o, 'original'), (r, 'remake')):
        state['random'] = sorted((dict(rule=d['rule'], occurrence=d['occurrence'], raw=d['raw'])
                                  for d in draws if d['side'] == side and d['npc'] == npc
                                  and d['rule'] not in ('Rpg.MeleeAttack', 'Character.DeathAnimation')), key=lambda d:(d['rule'], d['occurrence']))
    return o, r


def differences(original, remake, path='', tolerances=None):
    """Скалярные float по vectors; целые/отсутствие/длина/порядок точно."""
    floating = path == 'goal' or path.startswith('goal.') or path.startswith('frame.look.')
    if floating and (type(original) is float or type(remake) is float):
        if not isinstance(original, (int, float)) or not isinstance(remake, (int, float)):
            return [dict(field=path, original=original, remake=remake)]
        if not math.isfinite(original) or not math.isfinite(remake):
            raise ValueError('Нефинитное значение ' + path)
        limit = max(1e-7, 2e-7 * abs(original))
        for prefix, tolerance in (tolerances or {}).items():
            if path == prefix or path.startswith(prefix + '.'):
                limit = max(limit, tolerance)
        delta = abs(original-remake)
        return [] if delta <= limit else [dict(field=path, original=original, remake=remake, delta=delta, tolerance=limit)]
    if isinstance(original, dict) and isinstance(remake, dict):
        result = []
        for key in dict.fromkeys([*original, *remake]):
            name = path + '.' + str(key) if path else str(key)
            if key not in original or key not in remake:
                result.append(dict(field=name, original=original.get(key), remake=remake.get(key)))
            else:
                result += differences(original[key], remake[key], name, tolerances)
        return result
    if isinstance(original, list) and isinstance(remake, list):
        if len(original) != len(remake):
            return [dict(field=path, original=original, remake=remake)]
        return [d for i, (a, b) in enumerate(zip(original, remake)) for d in differences(a, b, path+'.'+str(i), tolerances)]
    return [] if type(original) == type(remake) and original == remake else [dict(field=path, original=original, remake=remake)]


def classify(case, annotations):
    matches = [a for a in annotations if a['signature'] == case['signature']]
    if len(matches) > 1:
        raise ValueError('Повтор классификации ' + case['signature'])
    if not matches:
        return dict(category='unclassified', reason='Нужна проверка причины по исходникам и входам')
    annotation = matches[0]
    if annotation['category'] not in CLASSES or not annotation.get('reason') or not annotation.get('evidence'):
        raise ValueError('Класс требует причины и доказательства')
    if annotation['category'] == 'r15':
        row = annotation.get('r15Row', {})
        path = (ROOT / row.get('path', '')).resolve()
        quote = row.get('quote', '')
        if not path.is_relative_to(ROOT) or not path.is_file() or not row.get('id') or not quote.startswith('|') or quote.count('|') < 4 or quote not in path.read_text(encoding='utf-8').splitlines():
            raise ValueError('Р15 требует конкретной существующей строки таблицы')
    if annotation['category'] == 'original-undefined' and not annotation.get('perturbation'):
        raise ValueError('Неопределённость требует пробы с изменением заполнения/адресов')
    return {key:value for key,value in annotation.items() if key != 'signature'}


def compare(paths, annotations=(), tolerances=None):
    first = {}; counts = Counter(); ticks = 0; pairs = 0; inputs = []
    distributions = {'goal': [], 'frame.look': []}
    noise = []; noise_within_base = 0
    input_noise = []; input_noise_ratio = []
    for path in paths:
        resolved = Path(path).resolve()
        name = resolved.relative_to(ROOT).as_posix() if resolved.is_relative_to(ROOT) else str(resolved)
        inputs.append(dict(file=name, sha256=file_digest(path)))
        previous = None
        for row in journal_ticks(path):
            tick = row['tick']; ticks += 1
            if previous is not None and tick != previous+1 or row['original']['tick'] != tick or row['remake']['tick'] != tick:
                raise ValueError('Разрыв/фаза тактов')
            previous = tick
            scenario = row.get('scenario', row['world'])
            for query in row['original'].get('queries', []):
                answer = query['answer']
                points = []
                if isinstance(answer.get('object'), dict):
                    points.append(answer['object']['position'])
                if isinstance(answer.get('point'), list):
                    points.append(answer['point'])
                for point in points:
                    for value in point:
                        value32 = struct.unpack('<f', struct.pack('<f', value))[0]
                        delta = abs(value-value32)
                        input_noise.append(delta)
                        input_noise_ratio.append(delta/max(1e-7,2e-7*abs(value32)))
            remake = {o['index']:o for o in row['remake']['objects'] if 'ai' in o}
            frames = {f['index']:f['frame'] for f in row['remake']['frames']}
            character_count = sum('ai' in obj for obj in row['remake']['objects'])
            if len(remake) != character_count or len(frames) != len(row['remake']['frames']):
                raise ValueError('Повтор объекта/кадра ремейка')
            originals = row['original']['npcs']
            indices = [o['index'] for o in originals]
            expected = row['scheduled']
            if len(set(indices)) != len(indices) or sorted(indices) != expected:
                raise ValueError('Пропущен/повторён NPC')
            for original in originals:
                npc = original['index']; pairs += 1
                o, r = canonical(original, remake[npc]['ai'], frames.get(npc, 'AQA='), row['original']['outputs'], row['remake']['messages'], row['random']['draws'])
                for field in distributions:
                    a, b = o, r
                    for part in field.split('.'):
                        a, b = a[part], b[part]
                    for x, y in zip(a, b):
                        if abs(x) < 1e30 and abs(y) < 1e30:
                            distributions[field].append(abs(x-y))
                            if field == 'goal' and struct.pack('<f', x) == struct.pack('<f', y):
                                noise.append(abs(x-y)); noise_within_base += abs(x-y) <= max(1e-7, 2e-7*abs(x))
                delta = [d for field in FIELDS for d in differences(o[field], r[field], field, tolerances)]
                counts.update(d['field'].split('.')[0] for d in delta)
                key = (scenario, npc)
                if delta and key not in first:
                    primary = delta[0]
                    signature = digest(dict(world=row['world'], scenario=scenario, npc=npc, tick=tick, difference=primary, original=o, remake=r))
                    root = primary['field'].split('.')[0]
                    context = original.get('context', {}).get('behaviour' if root == 'combat' else root)
                    case = dict(scenario=scenario, world=row['world'], npc=npc, name=remake[npc]['name'], tick=tick,
                                signature=signature, first=primary, differences=delta, original=o, remake=r,
                                callContext=context, random=[d for d in row['random']['draws'] if d['npc'] == npc])
                    case['classification'] = classify(case, annotations)
                    case['contextComplete'] = bool(context and context.get('pc') and context.get('path'))
                    first[key] = case
    statistics = {}
    for field, values in distributions.items():
        values.sort()
        statistics[field] = dict(samples=len(values), p50=values[(len(values)-1)//2] if values else None,
                                 p99=values[int((len(values)-1)*.99)] if values else None, maximum=max(values, default=None))
    cases = list(first.values())
    return dict(version=1, inputs=inputs, worldTicks=ticks, npcTicks=pairs, fields=list(FIELDS),
                floatTolerance='max(1e-7, 2e-7*abs(original))', accumulatedTolerances=tolerances or {},
                distributions=statistics, fieldDifferences=dict(counts),
                float32SerializationNoise=dict(samples=len(noise), maximum=max(noise, default=None), withinBaseTolerance=noise_within_base),
                inputPointSerializationNoise=dict(samples=len(input_noise), maximum=max(input_noise,default=None), maximumBaseToleranceRatio=max(input_noise_ratio,default=None)),
                classes=dict(Counter(c['classification']['category'] for c in cases)), first=cases)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('journals', nargs='+', type=Path)
    parser.add_argument('--classifications', type=Path)
    parser.add_argument('--tolerances', type=Path)
    parser.add_argument('--output', required=True, type=Path)
    args = parser.parse_args()
    annotations = json.loads(args.classifications.read_text(encoding='utf-8')) if args.classifications else []
    tolerances = json.loads(args.tolerances.read_text(encoding='utf-8')) if args.tolerances else {}
    if any(k not in ('goal', 'frame.look') or not math.isfinite(v) or v < 0 for k, v in tolerances.items()):
        parser.error('Допуск допускается только для goal/frame.look и должен быть конечным >=0')
    try:
        report = compare(args.journals, annotations, tolerances)
        args.output.write_text(json.dumps(report, ensure_ascii=False, indent=2, allow_nan=False)+'\n', encoding='utf-8')
    except (ValueError, KeyError, OSError) as error:
        parser.error(str(error))
    print(json.dumps({k:report[k] for k in ('worldTicks', 'npcTicks', 'classes')}, ensure_ascii=False))
    return 2 if report['classes'].get('unclassified') or report['classes'].get('stand-error') or any(not c['contextComplete'] for c in report['first']) else 0


if __name__ == '__main__':
    raise SystemExit(main())
