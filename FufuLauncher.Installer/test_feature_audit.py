from pathlib import Path
from tempfile import TemporaryDirectory
import json
import unittest
import xml.etree.ElementTree as ET

from feature_audit import SOURCE, check_catalog, check_languages, verify


class FeatureAuditTests(unittest.TestCase):
    def test_ui_references_available(self):
        languages, keys = check_languages(SOURCE)
        self.assertGreaterEqual(languages, 14)
        self.assertGreaterEqual(keys, 1400)
        self.assertGreaterEqual(check_catalog(SOURCE / 'Assets/achievements.json'), 1924)

    def test_reject_empty_or_duplicate_catalog(self):
        with TemporaryDirectory() as folder:
            path = Path(folder) / 'achievements.json'
            for ids in ([], [1], [2, 2], [0, 2], [True, 3]):
                path.write_text(json.dumps([{'achievements': [{'id': n} for n in ids]}]), encoding='utf-8')
                with self.subTest(ids=ids), self.assertRaises(ValueError):
                    check_catalog(path, minimum=2)

    def test_reject_missing_or_empty_assets(self):
        with TemporaryDirectory() as folder:
            root = Path(folder)
            with self.assertRaisesRegex(ValueError, 'DefaultAvatar'):
                verify(root)
            (root / 'Assets').mkdir()
            (root / 'Assets/DefaultAvatar.png').touch()
            with self.assertRaisesRegex(ValueError, 'DefaultAvatar'):
                verify(root)

    def test_missing_key_and_incorrect_placeholder_are_reported(self):
        with TemporaryDirectory() as folder:
            dest = Path(folder)
            for original in (SOURCE / 'Strings').glob('*/Resources.resw'):
                copy = dest / original.relative_to(SOURCE)
                copy.parent.mkdir(parents=True)
                copy.write_bytes(original.read_bytes())
            copy = dest / 'Strings/zh-TW/Resources.resw'
            doc = ET.parse(copy)
            root = doc.getroot()
            root.remove(root.find("data[@name='AchievementWindow_ImportHelp']"))
            root.find("data[@name='Gacha_ImportedRole_Format']/value").text = '{0}'
            doc.write(copy, encoding='utf-8')
            with self.assertRaisesRegex(ValueError, 'zh-TW.*AchievementWindow_ImportHelp.*Gacha_ImportedRole_Format'):
                check_languages(dest)


if __name__ == '__main__':
    unittest.main()
