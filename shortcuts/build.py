"""Compile locally with Cherri 3.0.1. Only public, credential-free workflows go to Apple."""
import plistlib
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent


def compile_workflow(compiler, source):
    dest = ROOT / 'build' / source.with_suffix('.shortcut').name
    dest.parent.mkdir(exist_ok=True)
    subprocess.run([compiler, source.name, '--no-ansi', '--skip-sign',
                    '--output=build/' + dest.name], cwd=ROOT, check=True)
    data = plistlib.loads(dest.read_bytes())
    actions = data['WFWorkflowActions']
    outputs = set()
    groups = set()
    for action in actions:
        params = action.setdefault('WFWorkflowActionParameters', {})
        if 'UUID' in params:
            assert params['UUID'] not in outputs
            outputs.add(params['UUID'])
        if params.get('WFControlFlowMode') == 0:
            assert params['GroupingIdentifier'] not in groups
            groups.add(params['GroupingIdentifier'])
        if action['WFWorkflowActionIdentifier'] == 'is.workflow.actions.text.match' and 'text' in params:
            params['WFInput'] = params.pop('text')
    dest.write_bytes(plistlib.dumps(data, fmt=plistlib.FMT_BINARY, sort_keys=False))
    print(f'{dest.name}: {len(actions)} actions')
    return data


if __name__ == '__main__':
    tool = str(Path(sys.argv[1]).resolve()) if len(sys.argv) > 1 else 'cherri'
    for file in sorted(ROOT.glob('HaitNet-*.cherri')):
        compile_workflow(tool, file)
