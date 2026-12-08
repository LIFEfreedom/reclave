"""Метрики синтетического окна, без претензии на исполнение DLL."""
import unittest
from ai_corpus_report import trajectory, check_player_inputs


class CorpusMetricsTests(unittest.TestCase):
    def test_relative_window_edges_and_trajectory(self):
        def row(tick,x,buttons,target=-1):
            return tick,dict(position=[x,0,0],buttons=buttons,metricPlayers=[9],
                ai=dict(engageTarget=target,knowledge=[],pathState=0)),None
        result=trajectory([row(1,0,0),row(2,10,2,9),row(3,20,2,9),row(4,30,0,9),row(5,40,2,9)],7)
        self.assertEqual((2,2,2,3,40),(result['firstReaction'],result['firstAttack'],result['attackEdges'],result['firstMove16'],result['distance']))
        self.assertEqual([1,5],[v['tick'] for v in result['samples']])
        self.assertIsNone(trajectory([row(1,0,0)],7)['firstAttack'])

    def test_stationary_input_and_queue_guard(self):
        row=dict(scene=dict(name='temple-encounter',entered=False),remake=dict(
            players=[dict(cutRecords=0,dropped=0,queueMilliseconds=100)],objects=[dict(player=0,valid=True,move=[0,0,0])]))
        self.assertIsNone(check_player_inputs(row,3))
        row['remake']['objects'][0]['move']=[1,0,0]
        with self.assertRaisesRegex(ValueError,'остановки'):check_player_inputs(row,3)
        row['scene']['name']='celadia-cinematic'
        check_player_inputs(row,12)
        with self.assertRaisesRegex(ValueError,'остановки'):check_player_inputs(row,13)
        row['remake']['objects'][0]['move']=[0,0,0];row['remake']['players'][0]['cutRecords']=1
        with self.assertRaisesRegex(ValueError,'очередь'):check_player_inputs(row,3)


if __name__=='__main__':unittest.main()
