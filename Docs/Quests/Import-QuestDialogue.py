"""Run with Python + openpyxl after editing the authored dialogue workbook."""
import json
import re
from pathlib import Path
import openpyxl

root = Path(__file__).resolve().parents[2]
source = Path(__file__).with_name('튜토리얼_퀘스트_대사시트.xlsx')
sheet = openpyxl.load_workbook(source, data_only=True, read_only=True)['대사']
nodes = []
for row in sheet.values:
    if not isinstance(row[0], str) or not re.fullmatch(r'Q\d{2}_\d{3}', row[0]):
        continue
    choices = [{'text': text, 'next': target} for text, target in
               re.findall(r'「([^」]+)」\s*→\s*(Q\d{2}_\d{3}|END)', str(row[7] or ''))]
    nodes.append(dict(id=row[0], quest=row[1], situation=row[2], speaker=row[3],
                      text=row[4], next=row[6], choices=choices))
assert len(nodes) == len({node['id'] for node in nodes}), 'Duplicate dialogue IDs'
destination = root / 'Assets/_Project/Resources/Quests/TutorialDialogue.json'
destination.write_text(json.dumps({'nodes': nodes}, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
print(f'Imported {len(nodes)} dialogue nodes')
