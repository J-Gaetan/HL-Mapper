"""Cooke les FBX avec Unreal 4.27 et depose le trio pak/ucas/utoc dans la ressource.

Sans dependance a Blender : `python cooker.py chemin/job.json` marche aussi.
"""
import json
import os
import re
import shutil
import subprocess
import sys
import zlib
from pathlib import Path

HERE = Path(__file__).resolve().parent
MAX_FILE = 512 * 1024 * 1024
MAX_TOTAL = 2 * 1024 * 1024 * 1024
NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0)

ENGINE_INI = """[/Script/EngineSettings.GameMapsSettings]
GameDefaultMap=/Engine/Maps/Entry
EditorStartupMap=/Engine/Maps/Entry
"""

GAME_INI = """[/Script/UnrealEd.ProjectPackagingSettings]
UsePakFile=True
bUseIoStore=True
bGenerateChunks=True
bShareMaterialShaderCode=False
bSharedMaterialNativeLibraries=False
bCompressed=False
+DirectoriesToAlwaysCook=(Path="{content}")
"""


class CookError(Exception):
    pass


def chunk_for(resource):
    """Numero de chunk stable et propre a chaque ressource, pour eviter les collisions entre maps."""
    return 1000 + zlib.crc32(resource.encode()) % 20000


def engine_tools(engine):
    root = Path(engine)
    if root.name.lower() == "engine":
        root = root.parent
    editor = root / "Engine/Binaries/Win64/UE4Editor-Cmd.exe"
    uat = root / "Engine/Build/BatchFiles/RunUAT.bat"
    for tool in (editor, uat):
        if not tool.is_file():
            raise CookError(f"Introuvable : {tool}. Indique le dossier d'Unreal Engine 4.27 (ex. C:\\Epic\\UE_4.27).")
    return editor, uat


def write_project(project, content_path):
    (project / "Config").mkdir(parents=True, exist_ok=True)
    python = project / "Content/Python"
    python.mkdir(parents=True, exist_ok=True)
    # Le jeu s'appelle Phoenix en interne : le projet doit porter le meme nom.
    # Deux .uproject : activer des plugins dans celui du cook obligerait a compiler du C++.
    base = {"FileVersion": 3, "EngineAssociation": "4.27", "Category": "", "Description": ""}
    (project / "Phoenix.uproject").write_text(json.dumps(base, indent=2), encoding="utf-8")
    plugins = [{"Name": n, "Enabled": True} for n in ("PythonScriptPlugin", "EditorScriptingUtilities")]
    (project / "PhoenixImport.uproject").write_text(json.dumps({**base, "Plugins": plugins}, indent=2), encoding="utf-8")
    (project / "Config/DefaultEngine.ini").write_text(ENGINE_INI, encoding="utf-8")
    (project / "Config/DefaultGame.ini").write_text(GAME_INI.format(content=content_path), encoding="utf-8")
    shutil.copyfile(HERE / "ue/hlmap_import.py", python / "hlmap_import.py")


def run(command, log, title, env=None):
    log.write(f"\n===== {title}\n{subprocess.list2cmdline(map(str, command))}\n")
    log.flush()
    return subprocess.run([str(c) for c in command], stdout=log, stderr=subprocess.STDOUT,
                          stdin=subprocess.DEVNULL, env=env, creationflags=NO_WINDOW).returncode


def cook(job_file, status=lambda text: None):
    job_file = Path(job_file).resolve()
    job = json.loads(job_file.read_text(encoding="utf-8"))
    build = job_file.parent
    if " " in str(build) or not str(build).isascii():
        raise CookError(f"Le dossier de travail ne doit avoir ni espace ni accent : {build}")
    editor, uat = engine_tools(job["engine"])
    project = build / "Phoenix"
    staged = build / "Staged"
    imported = project / "Content" / Path(job["content_path"]).relative_to("/Game")
    for old in (imported, staged, project / "Saved/Cooked", project / "Saved/StagedBuilds"):
        shutil.rmtree(old, ignore_errors=True)
    write_project(project, job["content_path"])
    result_file = Path(job["result"])
    result_file.unlink(missing_ok=True)

    log_path = build / "cook.log"
    with open(log_path, "w", encoding="utf-8", errors="replace") as log:
        status("1/3 : import des modeles dans Unreal")
        run([editor, project / "PhoenixImport.uproject", "-run=pythonscript",
             f"-script={(project / 'Content/Python/hlmap_import.py').as_posix()}",
             "-unattended", "-nosplash", "-nullrhi", "-stdout"], log, "IMPORT",
            {**os.environ, "HLMAP_JOB": str(job_file)})
        if not result_file.is_file():
            raise CookError(f"Unreal n'a pas execute l'import. Details : {log_path}")
        result = json.loads(result_file.read_text(encoding="utf-8"))
        if result["error"]:
            raise CookError(f"Import refuse par Unreal : {result['error'].strip().splitlines()[-1]}. Details : {log_path}")

        status("2/3 : cooking (long la premiere fois)")
        code = run([uat, "BuildCookRun", f"-project={project / 'Phoenix.uproject'}", "-noP4", "-utf8output",
                    "-platform=Win64", "-clientconfig=Shipping", "-installed", "-nocompile", "-nocompileeditor",
                    "-cook", "-stage", "-pak", "-iostore", "-manifests",
                    f"-stagingdirectory={staged}"], log, "COOK")
        if code != 0:
            raise CookError(f"Le cooking a echoue (code {code}). Details : {log_path}")

    status("3/3 : copie des paks")
    return collect(staged, job, log_path)


def collect(staged, job, log_path):
    pattern = re.compile(rf"pakchunk{job['chunk']}(?:_s\d+)?-WindowsNoEditor\.(pak|ucas|utoc)$", re.I)
    found = [p for p in staged.rglob("*") if pattern.search(p.name)]
    missing = {"pak", "ucas", "utoc"} - {p.suffix[1:].lower() for p in found}
    if missing:
        raise CookError(f"Chunk {job['chunk']} incomplet, il manque : {', '.join(sorted(missing))}. Details : {log_path}")
    for p in found:
        if p.stat().st_size > MAX_FILE:
            raise CookError(f"{p.name} depasse 512 Mo, la limite d'Arcane MP. Decoupe la map en plusieurs ressources.")
    if sum(p.stat().st_size for p in found) >= MAX_TOTAL:
        raise CookError("Les paks depassent 2 Go. Decoupe la map en plusieurs ressources.")
    paks = Path(job["paks_dir"])
    paks.mkdir(parents=True, exist_ok=True)
    prefix = f"z_{job['resource']}"
    for old in paks.glob(f"{prefix}*_P.*"):
        old.unlink()
    out = []
    for p in found:
        part = re.search(r"_s\d+", p.name)
        target = paks / f"{prefix}{part.group(0) if part else ''}_P{p.suffix.lower()}"
        shutil.copyfile(p, target)
        out.append(target.name)
    (paks.parent / "cooked.json").write_text(json.dumps({"meshes": job["fingerprints"]}, indent=1), encoding="utf-8")
    return sorted(out)


if __name__ == "__main__":
    try:
        print("Paks crees :", ", ".join(cook(sys.argv[1], print)))
    except CookError as error:
        sys.exit(f"ERREUR : {error}")
