"""Exercise preview upgrades without any real binaries, signing keys or user data."""
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch

import preview_plugins as preview
from official_plugins import MAIN_PLUGIN, LITE_PLUGIN, PLUGIN_FILES


class PreviewTests(unittest.TestCase):
    def setUp(self):
        work = TemporaryDirectory()
        self.addCleanup(work.cleanup)
        root = Path(work.name)
        self.desktop = root / '预览'
        self.desktop.mkdir()
        (self.desktop / 'FufuLauncher.exe').write_bytes(b'fixture')
        self.main = self.desktop / MAIN_PLUGIN
        self.lite = self.desktop / LITE_PLUGIN
        self.parked = Path(str(self.lite) + '.disabled')
        self.files = {}
        for name in PLUGIN_FILES | {preview.MAIN_INI}:
            source = root / 'inputs' / name
            source.parent.mkdir(parents=True, exist_ok=True)
            source.write_bytes(name.encode())
            self.files[name] = source

    def publish(self):
        return preview.sync(self.desktop, self.files, preview.destinations(self.desktop))

    def test_clean_repeat_and_repair(self):
        self.assertEqual(self.publish(), len(self.files))
        self.assertTrue(self.main.exists() and self.parked.exists())
        self.assertFalse(self.lite.exists())
        self.assertEqual(self.publish(), 0)
        self.parked.unlink()
        self.main.write_bytes(b'old')
        self.assertEqual(self.publish(), 2)
        self.assertEqual(self.parked.read_bytes(), self.files[LITE_PLUGIN].read_bytes())
        self.assertEqual(self.main.read_bytes(), self.files[MAIN_PLUGIN].read_bytes())

    def test_keep_configs_and_unrelated_files(self):
        self.publish()
        custom = [self.main.parent / 'config.ini', self.lite.parent / 'Config.ini',
                  self.desktop / 'Plugins/Other/example.dll']
        for path in custom:
            path.parent.mkdir(exist_ok=True)
            path.write_bytes(b'custom')
        self.assertEqual(self.publish(), 0)
        self.assertTrue(all(p.read_bytes() == b'custom' for p in custom))

    def test_active_lite_with_missing_main(self):
        self.publish()
        self.main.unlink()
        self.parked.rename(self.lite)
        self.assertEqual(self.publish(), 1)
        self.assertTrue(Path(str(self.main) + '.disabled').exists())
        self.assertTrue(self.lite.exists() and not self.main.exists())

    def test_legacy_disabled_names_and_no_implicit_enable(self):
        self.publish()
        self.main.rename(self.main.with_suffix('.disabled'))
        self.parked.rename(self.lite.with_suffix('.disabled'))
        self.assertEqual(self.publish(), 0)
        self.assertFalse(self.main.exists() or self.lite.exists())

    def test_duplicate_or_both_active_fails(self):
        self.publish()
        self.lite.write_bytes(b'duplicate')
        with self.assertRaises(ValueError):
            self.publish()
        self.parked.unlink()
        with self.assertRaises(ValueError):
            self.publish()

    def test_incomplete_or_extra_sources_fail_before_copy(self):
        self.files['Plugins/private.cpp'] = self.files[MAIN_PLUGIN]
        with self.assertRaises(ValueError):
            self.publish()
        del self.files['Plugins/private.cpp'], self.files[LITE_PLUGIN]
        with self.assertRaises(ValueError):
            self.publish()
        self.assertFalse(self.main.exists() or self.parked.exists())

    def test_locked_module_rolls_back(self):
        self.publish()
        before = {path: path.read_bytes() for path in self.desktop.rglob('*') if path.is_file()}
        self.files[MAIN_PLUGIN].write_bytes(b'updated main')
        self.files[LITE_PLUGIN].write_bytes(b'updated lite')
        original = preview.replace
        written = []

        def locked(source, target, checksum):
            if len(written) == 1:
                written.append('blocked')
                raise PermissionError('busy')
            written.append(target)
            original(source, target, checksum)

        with patch.object(preview, 'replace', locked), self.assertRaises(PermissionError):
            self.publish()
        self.assertEqual(len(written), 3)
        self.assertEqual(before, {p: p.read_bytes() for p in self.desktop.rglob('*') if p.is_file()})


if __name__ == '__main__':
    unittest.main()
