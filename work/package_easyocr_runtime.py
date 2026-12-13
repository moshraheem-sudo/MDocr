"""Assemble the optional, relocatable Windows EasyOCR CPU runtime."""
from pathlib import Path
import hashlib, json, shutil, zipfile, importlib.metadata as md

root = Path(__file__).resolve().parents[1]
source = Path.home() / 'AppData/Local/Programs/Python/Python314'
out = root / 'dist/runtimes/MDocr-EasyOCR-Runtime.zip'
stage = root / 'work/easyocr-runtime-stage'
site = source / 'Lib/site-packages'
names = ['easyocr','torch','torchvision','opencv-python-headless','scikit-image','python-bidi','PyYAML','Shapely','pyclipper','ninja','numpy','Pillow','scipy','imageio','networkx','tifffile','lazy-loader','packaging','filelock','typing-extensions','setuptools','sympy','Jinja2','fsspec','mpmath','MarkupSafe']
if stage.exists():
    shutil.rmtree(stage)
runtime = stage / 'easyocr'
runtime.mkdir(parents=True)
for name in ['python.exe','pythonw.exe','python3.dll','python314.dll','vcruntime140.dll','vcruntime140_1.dll','LICENSE.txt']:
    shutil.copy2(source/name, runtime/name)
shutil.copytree(source/'DLLs',runtime/'DLLs',ignore=shutil.ignore_patterns('__pycache__','*.pyc'))
shutil.copytree(source/'Lib',runtime/'Lib',ignore=shutil.ignore_patterns('site-packages','__pycache__','*.pyc','test','tests','ensurepip','idlelib','tkinter','turtledemo','venv'))
target = runtime/'Lib/site-packages'
target.mkdir()
manifest=[]
for name in names:
    dist=md.distribution(name)
    info=Path(dist._path)
    if info.parent.resolve()!=site.resolve():
        raise RuntimeError(f'Unexpected package location: {name}: {info}')
    paths=set()
    for entry in dist.files or []:
        rel=Path(str(entry))
        if rel.parts and rel.parts[0] not in ('..',) and (site/rel).is_file():
            paths.add(rel)
    if not paths: raise RuntimeError(f'No installed files: {name}')
    for rel in paths:
        if '__pycache__' in rel.parts or rel.suffix=='.pyc' or any(x in rel.parts for x in ('test','tests')): continue
        dest=target/rel
        dest.parent.mkdir(parents=True,exist_ok=True)
        shutil.copy2(site/rel,dest)
    license_files=[str(p.relative_to(info)) for p in info.rglob('*') if p.is_file() and ('licen' in p.name.lower() or 'copying' in p.name.lower())]
    manifest.append({'name':dist.metadata['Name'],'version':dist.version,'license_files':[str(info.name+'/'+p) for p in license_files]})
(runtime/'python314._pth').write_text('python314.zip\n.\nDLLs\nLib\nLib\\site-packages\nimport site\n',encoding='utf-8')
(runtime/'RUNTIME_MANIFEST.json').write_text(json.dumps({'runtime':'MDocr EasyOCR CPU','architecture':'win-x64','python':'3.14','packages':manifest},indent=2),encoding='utf-8')
out.parent.mkdir(parents=True,exist_ok=True)
temp=out.with_suffix('.zip.partial')
with zipfile.ZipFile(temp,'w',compression=zipfile.ZIP_DEFLATED,compresslevel=6,allowZip64=True) as z:
    for p in runtime.rglob('*'):
        if p.is_file(): z.write(p,p.relative_to(stage))
with zipfile.ZipFile(temp) as z:
    bad=z.testzip()
    if bad: raise RuntimeError(f'Bad archive entry: {bad}')
temp.replace(out)
print(json.dumps({'path':str(out),'bytes':out.stat().st_size,'sha256':hashlib.file_digest(out.open('rb'),'sha256').hexdigest(),'packages':len(manifest)}))
