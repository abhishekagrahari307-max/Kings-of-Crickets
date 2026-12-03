"""Parse C# sources. This is a syntax check, NOT a Unity semantic compilation.
Install: python -m pip install -r tools/requirements-validation.txt
Run: python tools/check_csharp_syntax.py
"""
from pathlib import Path
import sys
from tree_sitter import Language, Parser
import tree_sitter_c_sharp

root = Path(__file__).resolve().parent.parent
parser = Parser(Language(tree_sitter_c_sharp.language()))
files = sorted((root / 'client').rglob('*.cs')) + sorted((root / 'tools/rules-test').glob('*.cs'))
errors = []
for path in files:
    tree = parser.parse(path.read_bytes())
    if not tree.root_node.has_error:
        continue
    stack = [tree.root_node]
    while stack:
        node = stack.pop()
        if node.type == 'ERROR' or node.is_missing:
            errors.append(f'{path.relative_to(root)}:{node.start_point.row + 1}: {node.type}')
        stack.extend(node.children)
for error in errors:
    print(error, file=sys.stderr)
print(f'{len(files)} C# files parsed; {len(errors)} syntax errors. Unity compilation still required.')
sys.exit(bool(errors))
