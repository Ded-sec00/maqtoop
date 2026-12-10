"""Source-independent acceptance checks for native UI assets and role boundaries."""
import json
import math
import unittest
from pathlib import Path

ROOT=Path(__file__).resolve().parents[2]
ASSETS=ROOT/'packages/maqtoop_ui/assets'
MANIFEST=json.loads((ASSETS/'screens.json').read_text('utf8'))

class ManifestTests(unittest.TestCase):
    def test_reference_coverage(self):
        source=[s for s in MANIFEST['screens'] if not s.get('planExtension')]
        self.assertEqual(len(source),163)
        self.assertEqual(len({s['id'] for s in MANIFEST['screens']}),len(MANIFEST['screens']))
        self.assertEqual(len([s for s in source if s['role']=='admin']),40)

    def test_approved_platforms(self):
        for s in MANIFEST['screens']:
            self.assertIn(s['platform'],('mobile','windows'))
            if s['role'] in ('customer','courier'):self.assertEqual(s['platform'],'mobile')
            if s['role']=='admin':self.assertEqual(s['platform'],'windows')
            self.assertNotIn(s['id'],MANIFEST['excluded'])

    def test_navigation_stays_in_role_and_platform(self):
        for screen in MANIFEST['screens']:
            allowed={s['id'] for s in MANIFEST['screens']
                     if (s['role'],s['platform'])==(screen['role'],screen['platform'])}
            for node in screen['layers']:
                if node.get('target'):
                    self.assertIn(node['target'],allowed,(screen['id'],node.get('label')))

    def test_desktop_table_ownership_is_present(self):
        for screen in MANIFEST['screens']:
            if screen['platform']=='windows' and not screen.get('planExtension'):
                self.assertTrue(all('nativeTableIndex' in node for node in screen['layers']),screen['id'])

    def test_desktop_tables_preserve_reference_cell_appearance(self):
        for screen in MANIFEST['screens']:
            if screen['platform'] != 'windows' or screen.get('planExtension'):
                continue
            tables = screen[screen['role'] + 'Controls']['tables']
            for index, table in enumerate(tables):
                with self.subTest(screen=screen['id'], table=index):
                    self.assertGreater(table.get('headerHeight', 0), 0)
                    for row in table['rows']:
                        self.assertGreater(row.get('height', 0), 0)
                        self.assertEqual(len(row['styles']), len(row['cells']))
                        for action in row['actions']:
                            self.assertIn('appearance', action)

    def test_desktop_dialogs_preserve_reference_shadows(self):
        for name in ('A05', 'A23', 'A35', 'M19'):
            screen = next(screen for screen in MANIFEST['screens'] if screen['id'] == name)
            shadows = [node['shadow'] for node in screen['layers'] if 'shadow' in node]
            self.assertEqual(len(shadows), 1, name)
            self.assertGreater(shadows[0]['blur'], 0)

    def test_assets_local_and_present(self):
        for s in MANIFEST['screens']:
            for n in s['layers']:
                if 'asset' in n:
                    path=(ASSETS/n['asset']).resolve()
                    self.assertTrue(path.is_relative_to(ASSETS.resolve()))
                    self.assertTrue(path.is_file(),n['asset'])
                    self.assertGreater(path.stat().st_size,0)

    def test_valid_geometry(self):
        for s in MANIFEST['screens']:
            self.assertGreater(s['width'],0)
            for n in s['layers']:
                self.assertIn(n['type'],('rect','image','text','action'))
                self.assertTrue(all(math.isfinite(v) for v in n['box']))
                self.assertGreaterEqual(n['box'][2],0)
                self.assertGreaterEqual(n['box'][3],0)

    def test_no_browser_runtime(self):
        for path in ASSETS.rglob('*'):
            if path.is_file():self.assertNotIn(path.suffix,('.html','.js'))
        for f in MANIFEST['fonts']:self.assertTrue((ASSETS/f['path']).is_file())

    def test_gift_card_naming(self):
        text=' '.join(n.get('text','') for s in MANIFEST['screens'] for n in s['layers'])
        self.assertNotIn('أمد باي',text)
        self.assertIn('بطاقة مقطوب',text)

if __name__=='__main__':unittest.main(verbosity=2)
