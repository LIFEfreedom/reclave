"""Таблица корпуса №57 и метрики двух способов управления. Только stdlib."""
import argparse
from collections import Counter
import json
import math
from pathlib import Path
import ai_frame_compare as compare


def check_player_inputs(row, number, entered_at=None):
    scene=row['scene'];name=scene['name']
    if scene['entered'] and entered_at is None:entered_at=number
    for player in row['remake']['players']:
        if player['cutRecords'] or player['dropped'] or player['queueMilliseconds']>100:
            raise ValueError('Ввод игрока потерял время/записи или накопил очередь')
    stopped = name not in ('celadia-cinematic','temple-chase','celadia-smith-trigger')
    stopped |= name=='celadia-cinematic' and number>12
    stopped |= name=='temple-chase' and (number<=40 or number>102)
    stopped |= name=='celadia-smith-trigger' and entered_at is not None and number>entered_at+3
    if stopped:
        for obj in row['remake']['objects']:
            if obj.get('player',-1)>=0 and obj['valid'] and any(abs(v)>1e-7 for v in obj['move']):
                raise ValueError('Игрок продолжает ввод движения после команды остановки')
    return entered_at


def trajectory(rows, actor):
    """rows = (номер такта окна, объект, кадр). Пустой кадр сохраняет Buttons тела."""
    first_reaction = first_attack = first_command = first_move = None
    attacks = 0; pressed = False; distance = 0.; previous = start = None; points = []; states = set()
    for tick, obj, encoded in rows:
        position = obj['position']; ai = obj['ai']
        if start is None: start = position
        if previous is not None: distance += math.dist(previous, position)
        previous = position
        if first_move is None and math.dist(start, position) > 16: first_move = tick
        player_indices = obj.get('metricPlayers', [])
        reacts = ai.get('engageTarget') in player_indices or any(e['target'] in player_indices and e['flags'] & 0x82 for e in ai['knowledge'])
        if reacts and first_reaction is None: first_reaction = tick
        attacking = bool(obj['buttons'] & 2)
        if attacking and not pressed:
            attacks += 1
            if first_attack is None: first_attack = tick
        pressed = attacking
        if encoded and compare.frame(encoded)['buttons'] is not None and compare.frame(encoded)['buttons'] & 2 and first_command is None:
            first_command = tick
        points.append(position); states.add(ai['pathState'])
    return dict(actor=actor, firstReaction=first_reaction, firstAttack=first_attack, firstAttackCommand=first_command,
                attackEdges=attacks, firstMove16=first_move, distance=distance, trajectorySha256=compare.digest(points),
                pathStates=sorted(states), positions=points, samples=[dict(tick=i+1,position=p) for i,p in enumerate(points) if i%10==0 or i==len(points)-1])


def inspect(path, annotations=()):
    with Path(path).open(encoding='utf-8-sig') as stream: header = json.loads(next(stream))
    stand = header['stand']
    if 'stand_type' in stand or set(stand.get('codeHashes',{})) != {'GC.text','GW.text'}:
        raise ValueError('Журнал без исполнения исходных DLL не входит в корпус')
    report = compare.compare([path], annotations)
    first = {entry['npc']:entry for entry in report['first']}
    npc_ticks = Counter(); names = {}; traces = []; original_reaction = None; first_world = None
    active_wraiths = set(); wraith_core_ticks = Counter(); attack_command = first_valid = None; external = 0; roots = 0; frames_applied = 0; skipped_empty = 0; metadata = None
    spawns=[]
    entered_at=None
    for number,row in enumerate(compare.journal_ticks(path),1):
        entered_at=check_player_inputs(row,number,entered_at)
        if first_world is None: first_world = row['tick']
        scene = row['scene']; actor = scene['actor']; lead = row['lead']; players = scene['players']
        current = (row['world'],row['scenario'],players,lead,actor)
        if metadata is not None and current != metadata: raise ValueError('Изменилось описание сценария')
        metadata = current
        objects = {o['index']:o for o in row['remake']['objects']}
        names.update({i:(o['name'],o['coreType']) for i,o in objects.items() if o.get('player',0)<0})
        npc_ticks.update(row['scheduled']); roots += row['original']['entries'].get('10133EE0',0)
        external += len(row['original']['external'])
        for event in row['original']['spawns']:
            if event['entryCalls']!=1 or event['phase']!=0 or event['tick']!=row['tick']:
                raise ValueError('Неверная инициализация появившегося NPC')
            spawns.append(dict(event,windowTick=number))
        player_indices = [i for i,o in objects.items() if o.get('player',-1)>=0]
        frames = {v['index']:v['frame'] for v in row['remake']['frames']}
        originals = {v['index']:v for v in row['original']['npcs']}
        active_wraiths.update(i for i in row['scheduled'] if objects[i]['coreType']=='WRAITH')
        for npc in originals.values():
            if objects[npc['index']]['coreType']=='WRAITH' and any(
                '10086200' in access['path'] and access['tick']==row['tick'] for access in npc['context'].values()):
                wraith_core_ticks[npc['index']]+=1
        if lead>=0:
            applied_indices={v['index'] for v in row['remake']['applied']}
            if lead in originals and lead not in applied_indices:
                if originals[lead]['frame']!='AQA=':raise ValueError('Непустой кадр ведущего NPC не применён')
                skipped_empty+=1
            for applied in row['remake']['applied']:
                if applied['index']!=lead or applied['frame']!=originals[lead]['frame']:
                    raise ValueError('Применённый кадр отличается от оригинала')
                frames_applied+=1
        if actor in objects:
            obj = dict(objects[actor],metricPlayers=player_indices)
            if obj['valid'] and first_valid is None:first_valid=number
            encoded = originals.get(actor,{}).get('frame') if lead>=0 else frames.get(actor)
            traces.append((number,obj,encoded))
        if actor in originals:
            native=originals[actor]
            if original_reaction is None and (native['target'] in player_indices or any(e['index'] in player_indices and e['flags']&0x82 for e in native['knowledge'])):
                original_reaction=number
            buttons=compare.frame(native['frame'])['buttons']
            if attack_command is None and buttons is not None and buttons&2: attack_command=number
    if roots!=sum(npc_ticks.values()): raise ValueError('Не каждый NPC прошёл исходный полный вход')
    world,scenario,players,lead,actor=metadata
    rows=[]
    for npc,(name,core) in sorted(names.items()):
        case=first.get(npc)
        rows.append(dict(npc=npc,name=name,core=core,nativeTicks=npc_ticks[npc],
            firstTick=case['tick'] if case else None, firstWindowTick=case['tick']-first_world+1 if case else None,
            category=case['classification']['category'] if case else 'equal' if npc_ticks[npc] else 'inactive',
            classification=case['classification'].get('id') if case else None,
            firstField=case['differences'][0]['field'] if case else None,signature=case['signature'] if case else None,
            contextComplete=case['contextComplete'] if case else None))
    metrics=trajectory(traces,actor) if actor>=0 else None
    if metrics:
        metrics['nativeFirstReaction']=original_reaction;metrics['nativeFirstAttackCommand']=attack_command
        metrics['firstValid']=first_valid
    return dict(world=world,scenario=scenario,players=players,lead=lead,actor=actor,worldTicks=report['worldTicks'],
        firstWorldTick=first_world,nativeNpcTicks=report['npcTicks'],population=len(names),active=len(npc_ticks),
        codeHashes=stand['codeHashes'],nativeMessageCalls=external,framesApplied=frames_applied,skippedEmptyFrames=skipped_empty,wraiths=sorted(active_wraiths),wraithCoreTicks=dict(wraith_core_ticks),
        classes=report['classes'],fieldDifferences=report['fieldDifferences'],npcs=rows,metrics=metrics,
        spawns=spawns,input=report['inputs'][0])


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('journals',nargs='+',type=Path);p.add_argument('--classifications',type=Path);p.add_argument('--output',required=True,type=Path)
    a=p.parse_args();annotations=json.loads(a.classifications.read_text(encoding='utf-8')) if a.classifications else []
    runs=[inspect(path,annotations) for path in a.journals]
    a.output.write_text(json.dumps(dict(version=1,runs=runs),indent=2,ensure_ascii=False)+'\n',encoding='utf-8')
    print(json.dumps(dict(runs=len(runs),worldTicks=sum(r['worldTicks'] for r in runs),nativeNpcTicks=sum(r['nativeNpcTicks'] for r in runs))))
    return 2 if any(r['classes'].get('unclassified',0) or r['classes'].get('stand-error',0) for r in runs) else 0


if __name__=='__main__':raise SystemExit(main())
