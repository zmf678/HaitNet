"""Build with Cherri 3.0.1 and compare the public share files with a fresh local build."""
import argparse
import json
import plistlib
from pathlib import Path
import re
import subprocess

ROOT = Path(__file__).resolve().parent
NAMES = ('HaitNet-Portal', 'HaitNet-Login')


def canonical(data):
    # Cherri assigns new action and control-flow UUIDs for every invocation.
    uuids = {}
    text = json.dumps(data, ensure_ascii=False, sort_keys=True)
    return re.sub(r'(?i)\b[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\b',
                  lambda m: 'id' + str(uuids.setdefault(m[0], len(uuids))), text)


def verify(local, shared):
    # Shortcuts updates the exporter version, and may omit empty trigger arrays.
    for obj in (local, shared):
        obj.pop('WFWorkflowClientVersion', None)
        assert not obj.pop('WFWorkflowTriggers', None)
        for action in obj['WFWorkflowActions']:
            action.setdefault('WFWorkflowActionParameters', {})
    assert canonical(local) == canonical(shared), 'Unexpected changes in the shared workflow'


def compile_workflow(compiler, name):
    dest = ROOT / 'build' / (name + '.shortcut')
    dest.parent.mkdir(exist_ok=True)
    subprocess.run([compiler, name + '.cherri', '--no-ansi', '--skip-sign',
                    '--output=build/' + dest.name], cwd=ROOT, check=True)
    data = plistlib.loads(dest.read_bytes())
    actions = data['WFWorkflowActions']
    outputs, groups = set(), set()
    for action in actions:
        params = action.get('WFWorkflowActionParameters', {})
        if 'UUID' in params:
            assert params['UUID'] not in outputs
            outputs.add(params['UUID'])
        if params.get('WFControlFlowMode') == 0:
            assert params['GroupingIdentifier'] not in groups
            groups.add(params['GroupingIdentifier'])
        if action['WFWorkflowActionIdentifier'] == 'is.workflow.actions.text.match':
            assert 'WFInput' in params
    print(f'{dest.name}: {len(actions)} actions')
    return data


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('compiler', nargs='?', type=Path)
    parser.add_argument('--compare', type=Path, help='Directory containing exported workflow plists')
    args = parser.parse_args()
    tool = str(args.compiler.resolve()) if args.compiler else 'cherri'
    for name in NAMES:
        data = compile_workflow(tool, name)
        if args.compare:
            verify(data, plistlib.loads((args.compare / (name + '.plist')).read_bytes()))
            print(name, 'matches the signed export')
