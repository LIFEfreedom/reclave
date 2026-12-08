"""Контракты сравнения: python -m unittest discover -s analysis/tools -p test_ai_frame_compare.py."""
import base64
import copy
import json
from pathlib import Path
import struct
import tempfile
import unittest

import ai_frame_compare as compare


def encode(records):
    raw = b''.join(bytes([kind,len(data),1,0])+data for kind,data in records)
    return base64.b64encode(bytes([1,len(raw)])+raw).decode()


class CompareTests(unittest.TestCase):
    def test_native_animation_api_preserves_number_hold_and_order(self):
        action=dict(kind='character-action',source=3,target=3,code=0x1024,param0=267,param1=1,entry='10137B70')
        message=dict(kind='message',source=3,target=9,code=0x110,param0=5,param1=0)
        self.assertEqual(compare.native_messages([message,action],3),
                         [dict(target=9,code=0x110,param0=5,param1=0),dict(target=3,code=0x1024,param0=267,param1=1)])
        self.assertEqual(compare.native_messages([dict(action,param0=0)],3),[])
        self.assertNotEqual(compare.native_messages([action],3),compare.remake_messages([dict(action,param1=0)],3))

    def test_animation_and_label_queries_are_symmetric_but_damage_is_an_output(self):
        messages=[dict(kind='message',source=3,target=9,code=code,param0=0,param1=0)
                  for code in (0x132,0x135,0x102)]
        messages.append(dict(kind='message',source=3,target=1,code=0x12C,param0=0,param1=0))
        expected=[dict(target=9,code=0x102,param0=0,param1=0)]
        self.assertEqual(compare.native_messages(messages,3),expected)
        self.assertEqual(compare.remake_messages(messages,3),expected)

    def test_shared_character_messages_stay_outside_ai_outputs_on_both_sides(self):
        shared=dict(kind='message',source=3,target=9,code=300,param0=10,param1=0,scope='shared-character')
        ai=dict(kind='message',source=3,target=9,code=300,param0=20,param1=0,scope='ai')
        expected=[dict(target=9,code=300,param0=20,param1=0)]
        query=dict(shared,scope='stand-query')
        self.assertEqual(compare.native_messages([shared,query,ai],3),expected)
        self.assertEqual(compare.remake_messages([shared,query,ai],3),expected)

    def test_registration_and_alert_messages_are_compared_on_both_sides(self):
        messages = [dict(kind='message',source=7,target=9,code=code,param0=0,param1=0)
                    for code in (0x6013,0x6002)]
        self.assertEqual(compare.native_messages(messages,7),compare.remake_messages(messages,7))
        self.assertEqual(2,len(compare.remake_messages(messages,7)))
        self.assertEqual([],compare.remake_messages(messages,8))
        self.assertEqual([],compare.remake_messages([dict(source=7,target=9,code=0x2006,param0=0,param1=0)],7))
        area = dict(kind='message',source=7,target=9,code=0x6501,param0=123456,param1=0)
        self.assertEqual([],compare.native_messages([area],7))
        self.assertEqual([],compare.remake_messages([area],7))

    def test_native_path_debug_preserves_messages_and_rejects_unknown_arrays(self):
        wire = [92, 564, 'debug-wire', [772.,708.,-44.], [556.,916.,-52.], 0xFF00FF00]
        message = dict(kind='message',source=564,target=9,code=273,param0=1,param1=0)
        expected = dict(target=9,code=273,param0=1,param1=0)
        self.assertEqual([expected],compare.native_messages([wire,message],564))
        self.assertEqual([],compare.native_messages([wire,message],737))
        for bad in ([92,564,'unknown'], wire[:3]+[[float('nan'),0,0]]+wire[4:]):
            with self.assertRaises(ValueError):compare.native_messages([bad],564)

    def test_frame_compares_meaning_and_preserves_commands(self):
        one = encode([(2,struct.pack('<hhh',20,-2,3)),(1,struct.pack('<I',8)),(4,b'\x02')])
        split = encode([(2,struct.pack('<hhh',10,-1,1)),(2,struct.pack('<hhh',10,-1,2)),(1,struct.pack('<I',8)),(4,b'\x02')])
        self.assertEqual(compare.frame(one), compare.frame(split))
        self.assertNotEqual(compare.frame('AQA='), compare.frame(encode([(3,bytes(6))])))
        self.assertEqual(compare.frame(one)['commands'],[dict(type=4,data=[2])])

    def test_scalar_and_accumulated_tolerance(self):
        self.assertFalse(compare.differences(100.,100.000019,'goal.0'))
        self.assertTrue(compare.differences(100.,100.000021,'goal.0'))
        self.assertFalse(compare.differences(0.,.9e-7,'goal.0'))
        self.assertTrue(compare.differences(0.,1.1e-7,'goal.0'))
        self.assertTrue(compare.differences(1,2,'cost'))
        self.assertTrue(compare.differences(0,1,'frame.look.0',{'frame.look':5.}))
        self.assertFalse(compare.differences(1.,1.001,'goal.0',{'goal':.002}))

    def test_frame_rejects_truncation_and_bad_sizes(self):
        for raw in (b'',b'\x02\0',b'\x01\x01\x03',bytes([1,5,2,1,1,0,0])):
            with self.assertRaises(ValueError):
                compare.frame(base64.b64encode(raw).decode())

    def test_classification_requires_exact_signature_and_evidence(self):
        case = dict(signature='record')
        for category in compare.CLASSES:
            entry = dict(signature='record',category=category,reason='Проверенная причина',evidence=['source:address'])
            if category in ('r15','original-undefined'):
                with self.assertRaises(ValueError):compare.classify(case,[entry])
            else:
                self.assertEqual(compare.classify(case,[entry])['category'],category)
        self.assertEqual(compare.classify(case,[dict(signature='other')])['category'],'unclassified')
        with self.assertRaises(ValueError):compare.classify(case,[dict(signature='record',category='remake-defect')])

    def test_r15_needs_real_row_and_undefined_needs_perturbation(self):
        case=dict(signature='s');entry=dict(signature='s',category='r15',reason='Тест проверки ссылки',evidence=['test'])
        entry['r15Row']=dict(path='docs/plans/ai-full-frame-parity.md',quote='Отличие на месте без строки — не `Р15`')
        with self.assertRaises(ValueError):compare.classify(case,[entry])
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as directory:
            path=Path(directory)/'row.md';quote='| R15-test-1 | GC:10000000 | Исправление тестовой строки | Ожидаемый исход |'
            path.write_text(quote,encoding='utf-8')
            entry['r15Row']=dict(path=str(path.relative_to(compare.ROOT)),id='R15-test-1',quote=quote)
            self.assertEqual(compare.classify(case,[entry])['category'],'r15')
        entry=dict(signature='s',category='original-undefined',reason='Тест',evidence=['test'],perturbation='00/A5')
        self.assertEqual(compare.classify(case,[entry])['category'],'original-undefined')

    def test_first_tick_per_scenario_npc_and_complete_footer(self):
        o=dict(index=3,ai_tick=1,activation=4,lod=3,priority=10,cost=1,behaviour=64,maneuver=None,target=None,forced_target=None,
               knowledge=[],path_state=2**32-6,requestState=-1,phase=0,goal=[0.,0.,0.],weapon_class=0,scripted=0,frame='AQA=',
               context={'priority':dict(pc='100A9800',path=['100A9800'],access='write')})
        o['combat']=-1
        o['orders']=[0]*6
        r=dict(aiTick=1,activation=4,lod=3,priority=11,cost=1,behaviour=64,combat=-1,maneuver=0,target=-1,engageTarget=-1,forcedTarget=-1,
               knowledge=[],pathState=-6,requestState=-1,phase=-1,goal=[0.,0.,0.],weaponClass=-1,scripted=False)
        r['orders']=[0]*6
        native,remake=compare.canonical(o,r,'AQA=',[],[],[
            dict(side='original',npc=3,rule='Rpg.MeleeAttack',occurrence=1,raw=123),
            dict(side='original',npc=3,rule='Character.DeathAnimation',occurrence=1,raw=321),
            dict(side='original',npc=3,rule='original:DEADBEEF',occurrence=1,raw=456)])
        self.assertEqual(native['random'],[dict(rule='original:DEADBEEF',occurrence=1,raw=456)])
        self.assertEqual(remake['random'],[])
        root = dict(r, behaviour=72, combat=72, target=17, engageTarget=-1, forcedTarget=17)
        _, projected = compare.canonical(o,root,'AQA=',[],[],[])
        self.assertEqual(17,projected['target'])
        root.update(behaviour=67,engageTarget=19)
        _, projected = compare.canonical(o,root,'AQA=',[],[],[])
        self.assertEqual(19,projected['target'])
        row=dict(version=1,scenario='synthetic',world='test',tick=1,scheduled=[3],random={'draws':[]},
                 original=dict(tick=1,npcs=[o],outputs=[]),remake=dict(tick=1,objects=[dict(index=3,name='test',player=-1,valid=True,ai=r)],frames=[],messages=[]))
        second=copy.deepcopy(row);second['tick']=second['original']['tick']=second['remake']['tick']=2
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as directory:
            path=Path(directory)/'trace.jsonl'
            rows=[dict(kind='init',version=1),row,second,dict(kind='complete',version=1,ticks=2)]
            path.write_text('\n'.join(json.dumps(x) for x in rows),encoding='utf-8')
            report=compare.compare([path])
            self.assertEqual((report['npcTicks'],len(report['first']),report['first'][0]['tick']),(2,1,1))
            self.assertEqual(report['first'][0]['first']['field'],'priority')
            self.assertEqual(report['first'][0]['callContext'],o['context']['priority'])
            signature=report['first'][0]['signature']
            classified=compare.compare([path],[dict(signature=signature,category='remake-defect',reason='test',evidence=['test'])])
            self.assertEqual(classified['classes'],{'remake-defect':1})
            rows[1]['remake']['objects'][0]['ai']['cost']=2
            path.write_text('\n'.join(json.dumps(x) for x in rows),encoding='utf-8')
            changed=compare.compare([path],[dict(signature=signature,category='remake-defect',reason='test',evidence=['test'])])
            self.assertEqual(changed['first'][0]['first']['field'],'priority')
            self.assertEqual(changed['classes'],{'unclassified':1})
            rows[-1]['ticks']=3;path.write_text('\n'.join(json.dumps(x) for x in rows),encoding='utf-8')
            with self.assertRaises(ValueError):compare.compare([path])


if __name__ == '__main__':
    unittest.main()
