"""Validate the assets and translations used by the local import screens."""
from collections import Counter
from pathlib import Path
import json
import re
import sys
import xml.etree.ElementTree as ET


SOURCE = Path(__file__).resolve().parents[1] / 'FufuLauncher'
REQUIRED = (
    'Assets/DefaultAvatar.png', 'Assets/achievements.json', 'Views/Windows/AchievementWindow.xbf',
    'Views/Windows/InventoryWindow.xbf', 'Views/Windows/GachaAnalysisWindow.xbf',
)
IMPORT_KEYS = {'AchievementWindow_ImportOptions', 'AchievementWindow_ImportHelp',
               'AchievementWindow_KeepOriginal', 'AchievementWindow_NoRecognizedRows',
               'AchievementWindow_SavedLocally', 'AchievementUpdater_Limited',
               'AchievementUpdater_Unavailable', 'Gacha_ReadFailed', 'Gacha_SaveFailed',
               'Gacha_Conflict', 'Gacha_InvalidFile', 'Gacha_RefreshFailed', 'Gacha_Unclassified_Format',
               'Gacha_ImportedCount_Format', 'Gacha_ImportedRole_Format', 'Gacha_RoleRows_Format',
               'Gacha_SelectImport', 'Gacha_AllRoles', 'Inventory_EmptyResponse',
               'Inventory_InvalidResponse', 'Inventory_Timeout', 'Inventory_Offline', 'Inventory_Busy',
               'Inventory_SaveFailed', 'Inventory_CacheError', 'Inventory_Partial'}
REFERENCE = re.compile(r'\bLoc\s+Key\s*=\s*([\w.]+)')
PLACEHOLDER = re.compile(r'\{(\d+)[,:}]')


def check_catalog(path, minimum=1924):
    catalog = json.loads(path.read_text(encoding='utf-8-sig'))
    ids = [item['id'] for group in catalog for item in group['achievements']]
    if any(type(i) is not int or i <= 0 for i in ids) or len(set(ids)) != len(ids) or len(ids) < minimum:
        raise ValueError('Incomplete or duplicate achievement catalog')
    return len(ids)


def strings(path):
    return {item.attrib['name']: item.findtext('value') or '' for item in ET.parse(path).findall('data')}


def check_languages(directory, source=SOURCE):
    keys = set(IMPORT_KEYS)
    for path in source.rglob('*.xaml'):
        if not {'bin', 'obj', 'artifacts'}.intersection(path.relative_to(source).parts):
            keys.update(REFERENCE.findall(path.read_text(encoding='utf-8-sig')))
    reference = strings(source / 'Strings/zh-CN/Resources.resw')
    formats = {k: Counter(PLACEHOLDER.findall(reference[k])) for k in keys}
    languages = sorted(p.parent.name for p in (source / 'Strings').glob('*/Resources.resw'))
    failures = []
    for lang in languages:
        path = directory / 'Strings' / lang / 'Resources.resw'
        catalog = strings(path) if path.is_file() else {}
        missing = sorted(k for k in keys if not catalog.get(k, '').strip())
        mismatched = sorted(k for k in keys.intersection(catalog)
                            if Counter(PLACEHOLDER.findall(catalog[k])) != formats[k])
        if missing or mismatched:
            failures.append(f'{lang}: missing {len(missing)} {missing[:5]}, '
                            f'invalid placeholders {len(mismatched)} {mismatched[:5]}')
    if failures:
        raise ValueError('\n'.join(failures))
    return len(languages), len(keys)


def verify(directory):
    for name in REQUIRED:
        path = directory / name
        if not path.is_file() or path.stat().st_size == 0:
            raise ValueError(f'Missing or empty launcher resource: {name}')
    count = check_catalog(directory / 'Assets/achievements.json')
    langs, keys = check_languages(directory)
    print(f'Local imports verified: {count} achievements, {keys} UI and import keys in {langs} languages.')


if __name__ == '__main__':
    verify(Path(sys.argv[1]))
