"""Export reviewed source only; never walk Git, Unity caches, .env or dependencies.
Run from anywhere: python tools/export_source.py
Outputs exports/koc-source.zip and exports/koc-source.txt (not committed).
Review the output before sharing; .env.example is the only allowed env file.
"""
from pathlib import Path
import zipfile

root = Path(__file__).resolve().parent.parent
extensions = {'.cs', '.ts', '.sql', '.json', '.md', '.txt', '.yaml', '.yml', '.py', '.cjs', '.js', '.csproj'}
excluded = {'node_modules', 'dist', 'bin', 'obj', 'Library', 'Temp', 'Logs', 'UserSettings', '__pycache__', '.cache', '.git'}
allowed_names = {'Dockerfile', '.gitignore', '.dockerignore', '.env.example', '.gitkeep'}
files = []
for dirname in ('client', 'server', 'docs', 'tools', '.github'):
    for path in (root / dirname).rglob('*'):
        rel = path.relative_to(root)
        if not path.is_file() or any(part in excluded for part in rel.parts):
            continue
        if path.name.startswith('.env') and path.name != '.env.example':
            continue
        if path.suffix not in extensions and path.name not in allowed_names:
            continue
        files.append(path)
files += [root / 'README.md', root / '.gitignore', root / 'render.yaml']
files = sorted(set(files))
out = root / 'exports'
out.mkdir(exist_ok=True)
with zipfile.ZipFile(out / 'koc-source.zip', 'w', zipfile.ZIP_DEFLATED) as archive, (out / 'koc-source.txt').open('w', encoding='utf-8') as bundle:
    for path in files:
        rel = path.relative_to(root).as_posix()
        text = path.read_text(encoding='utf-8')
        archive.writestr(rel, text)
        bundle.write(f'\n==================== {rel} ====================\n{text}\n')
print(f'Exported {len(files)} source/config files to exports/koc-source.zip and exports/koc-source.txt')
