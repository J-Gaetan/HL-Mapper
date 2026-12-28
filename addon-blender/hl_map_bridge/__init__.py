bl_info = {
    "name": "HL Map Bridge",
    "author": "",
    "version": (0, 3, 1),
    "blender": (4, 5, 0),
    "location": "Vue 3D > barre laterale (N) > HL Map",
    "description": "Modifie la map de Hogwarts Legacy dans Blender et l'exporte en ressource Arcane MP",
    "category": "Import-Export",
}

import hashlib
import json
import re
import shutil
import threading
import time
from pathlib import Path

import bpy
import numpy as np
from bpy.props import BoolProperty, EnumProperty, FloatProperty, FloatVectorProperty, PointerProperty, StringProperty
from bpy_extras.io_utils import ImportHelper
from mathutils import Matrix

from . import atelier, convert, cooker, entities

ORIGINALS = "HL_Original"
ADDED = "HL_Ajouts"
IGNORED = "HL_Ignorer"
INFOS = "HL_Reperes"
BACKUPS = 20
MANIFEST = "hlmap_scan"
KINDS = {"MESH", "CURVE", "SURFACE", "FONT"}
GAME_PATH = re.compile(r"^/[A-Za-z0-9_]+(?:/[^/.\s]+)+\.[^/.\s]+$")
COOK = {"thread": None, "text": "", "error": False}


# ---------------------------------------------------------------- reglages

class HLMAP_Prefs(bpy.types.AddonPreferences):
    bl_idname = __package__

    resources: StringProperty(name="Dossier resources", subtype="DIR_PATH",
                              description="Le dossier resources/ de ton serveur Arcane MP")
    account: StringProperty(name="Ton accountId",
                            description="Affiche dans la console du serveur au premier /hlscan refuse")
    engine: StringProperty(name="Unreal Engine 4.27", subtype="DIR_PATH",
                           description="Utile seulement pour tes propres modeles, ex. C:\\Epic\\UE_4.27")
    build: StringProperty(name="Dossier de travail", subtype="DIR_PATH", default="C:\\HLMapBuild",
                          description="Projet Unreal temporaire. Ni espace ni accent dans le chemin")
    library: StringProperty(name="Modeles FModel (glTF)", subtype="DIR_PATH",
                            description="Facultatif. Sans lui, les objets du jeu s'affichent en boites")

    def draw(self, context):
        for name in ("resources", "account", "engine", "build", "library"):
            self.layout.prop(self, name)


class HLMAP_Settings(bpy.types.PropertyGroup):
    resource: StringProperty(name="Ressource", default="ma-map", description="Nom de la ressource a generer")
    origin: FloatVectorProperty(name="Origine Unreal (cm)", size=3, precision=2,
                                description="Point du jeu place au centre de la scene Blender")
    area: StringProperty(name="Zone", default="Overland", description="areaId du jeu, rempli par le scan")
    collision: EnumProperty(name="Collisions", default="complex", items=[
        ("complex", "Precises", "Suivent exactement le modele"),
        ("box", "Simples", "Forme simplifiee generee par Unreal, plus legere"),
        ("none", "Aucune", "On passe a travers"),
    ])
    stream: FloatProperty(name="Distance (m)", default=500, min=1, max=2000,
                          description="Distance a laquelle un joueur recoit les objets")
    material: StringProperty(name="Materiau du jeu", description="Facultatif : remplace le materiau de tes modeles")
    allow_mass_hide: BoolProperty(name="Autoriser une suppression massive",
                                  description="Requis si plus d'un tiers des objets scannes ont disparu de la scene")
    prop_path: StringProperty(name="Chemin", description="/Game/Dossier/SM_Objet.SM_Objet")


def prefs(context):
    return context.preferences.addons[__package__].preferences


def folder(text):
    return Path(bpy.path.abspath(text)) if text else None


def collection(scene, name):
    col = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    if name not in scene.collection.children:
        scene.collection.children.link(col)
    return col


# ---------------------------------------------------------------- import du scan

def box_mesh(name, center, half):
    """Boite en metres Blender, a partir d'une boite locale Unreal en cm."""
    c = (center[0] / 100, -center[1] / 100, center[2] / 100)
    h = [v / 100 for v in half]
    verts = [(c[0] + x * h[0], c[1] + y * h[1], c[2] + z * h[2])
             for x in (-1, 1) for y in (-1, 1) for z in (-1, 1)]
    faces = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    return mesh


def library_mesh(root, game_path):
    """Cherche l'export glTF de FModel qui correspond au chemin du jeu."""
    package = game_path.split(".")[0].lstrip("/")
    tail = package[len("Game/"):] if package.startswith("Game/") else package
    for prefix in ("", "Game", "Content", "Phoenix/Content", "Exports/Phoenix/Content"):
        for suffix in ("", "_LOD0"):
            for ext in (".glb", ".gltf"):
                file = root / prefix / (tail + suffix + ext)
                if file.is_file():
                    return load_gltf(file)
    return None


def load_gltf(file):
    before = set(bpy.data.objects)
    try:
        bpy.ops.import_scene.gltf(filepath=str(file))
    except RuntimeError as error:
        print("HL Map : glTF illisible", file, error)
    new = [o for o in bpy.data.objects if o not in before]
    source = next((o for o in new if o.type == "MESH"), None)
    mesh = None
    if source:
        mesh = source.data.copy()
        mesh.transform(source.matrix_world)
    for o in new:
        bpy.data.objects.remove(o, do_unlink=True)
    return mesh


def asset_path(text):
    """Ramene un chemin de mesh a la forme /Game/Dossier/SM_X.SM_X attendue par Arcane MP."""
    path = (text or "").strip().rsplit(" ", 1)[-1].strip("'")
    if path.startswith("/") and "." not in path.rsplit("/", 1)[-1]:
        path += "." + path.rsplit("/", 1)[-1]
    return path if GAME_PATH.match(path) else ""


def short_name(path):
    return path.rsplit(".", 1)[-1]


class HLMAP_OT_import(bpy.types.Operator, ImportHelper):
    bl_idname = "hlmap.import_scan"
    bl_label = "Importer un scan"
    bl_options = {"REGISTER", "UNDO"}
    filename_ext = ".json"
    filter_glob: StringProperty(default="*.json", options={"HIDDEN"})

    def invoke(self, context, event):
        root = folder(prefs(context).resources)
        if root and (root / "hlmap-scanner/scans").is_dir():
            self.filepath = str(root / "hlmap-scanner/scans") + "/"
        return super().invoke(context, event)

    def execute(self, context):
        try:
            scan = json.loads(Path(self.filepath).read_text(encoding="utf-8"))
            objects, center = scan["objects"], scan["center"]
        except (OSError, ValueError, KeyError, TypeError) as error:
            self.report({"ERROR"}, f"Scan illisible : {error}")
            return {"CANCELLED"}
        scene, settings = context.scene, context.scene.hlmap
        stored = bpy.data.texts.get(MANIFEST)
        manifest = json.loads(stored.as_string()) if stored else {}
        if manifest:
            if settings.area != scan["area"]:
                self.report({"ERROR"}, "Ce scan vient d'une autre zone du jeu : ouvre une nouvelle scene.")
                return {"CANCELLED"}
        else:
            settings.origin = (center["x"], center["y"], center["z"])
            settings.area = scan["area"]
        origin = tuple(settings.origin)

        groups = {}
        for o in objects:
            o["mesh"] = asset_path(o["mesh"])
            if o["key"] not in manifest:
                groups.setdefault(o["mesh"] or "", []).append(o)
        root = folder(prefs(context).library)
        col = collection(scene, ORIGINALS)
        count = real = 0
        for path, items in groups.items():
            mesh = library_mesh(root, path) if root and path else None
            real += bool(mesh)
            if mesh is None:
                samples = []
                for o in items:
                    if o["bounds"]:
                        b, r, s, p = o["bounds"], o["rotation"], o["scale"], o["position"]
                        samples.append((convert.rotator_to_matrix(r["pitch"], r["yaw"], r["roll"]),
                                        np.array([s["x"], s["y"], s["z"]]), [p["x"], p["y"], p["z"]],
                                        [b["center"][a] for a in "xyz"], np.array([b["extent"][a] for a in "xyz"])))
                local, half = convert.estimate_local_box(samples) or ((0, 0, 0), (25, 25, 25))
                mesh = box_mesh(short_name(path) if path else "sans_mesh", local, half)
            for o in items:
                name = short_name(path) if path else o["class"]
                obj = bpy.data.objects.new(name, mesh)
                obj["hl_key"], obj["hl_mesh"], obj["hl_class"] = o["key"], path, o["class"]
                obj.matrix_world = Matrix(convert.unreal_to_blender(o["position"], o["rotation"], o["scale"], origin).tolist())
                col.objects.link(obj)
                manifest[o["key"]] = {k: o[k] for k in ("position", "rotation", "scale", "mesh", "class")}
                count += 1
        marks = self.import_infos(scene, scan.get("infos") or [], origin)
        text = stored or bpy.data.texts.new(MANIFEST)
        text.clear()
        text.write(json.dumps(manifest))
        text.use_fake_user = True
        # A 200 m du centre, la distance de vue par defaut coupe la scene.
        for area in (context.screen.areas if context.screen else ()):
            if area.type == "VIEW_3D":
                area.spaces.active.clip_end = max(area.spaces.active.clip_end, 5000)
        note = " Scan tronque : zone tres dense, reduis le rayon." if scan.get("truncated") else ""
        self.report({"WARNING"} if note else {"INFO"},
                    f"{count} objets importes, {real} modeles reels sur {len(groups)}, {marks} reperes.{note}")
        return {"FINISHED"}

    @staticmethod
    def import_infos(scene, infos, origin):
        """Camps, rencontres, PNJ et interactions du jeu : une couche chacun, jamais exportes."""
        if not infos:
            return 0
        parent = collection(scene, INFOS)
        one = {"x": 1, "y": 1, "z": 1}
        for info in infos:
            name = f"HL_{info['type']}"
            col = bpy.data.collections.get(name) or bpy.data.collections.new(name)
            if name not in parent.children:
                parent.children.link(col)
            spot = Matrix(convert.unreal_to_blender(info["position"], {"pitch": 0, "yaw": 0, "roll": 0}, one, origin).tolist())
            if any(o.get("hl_info") == info["name"] and (o.matrix_world.translation - spot.translation).length < 0.1 for o in col.objects):
                continue
            obj = bpy.data.objects.new(info["name"][:60], None)
            obj["hl_info"] = info["name"]
            obj.empty_display_type = "SPHERE" if info["radius"] else "PLAIN_AXES"
            obj.empty_display_size = info["radius"] / 100 if info["radius"] else 0.5
            obj.show_name = True
            obj.matrix_world = spot
            col.objects.link(obj)
        return len(infos)


def place_prop(context, path):
    known = next((o.data for o in bpy.data.objects if o.get("hl_mesh") == path), None)
    root = folder(prefs(context).library)
    mesh = known or (library_mesh(root, path) if root else None) or box_mesh(short_name(path), (0, 0, 50), (50, 50, 50))
    return put(context, bpy.data.objects.new(short_name(path), mesh), path)


def put(context, obj, path=None):
    """Pose un nouvel objet au curseur 3D et le selectionne."""
    if path:
        obj["hl_mesh"] = path
    obj.location = context.scene.cursor.location
    col = context.collection
    reserved = {ORIGINALS, IGNORED, INFOS}
    if col == context.scene.collection or col.name in reserved or col.name.startswith("HL_"):
        col = collection(context.scene, ADDED)
    col.objects.link(obj)
    for other in context.selected_objects:
        other.select_set(False)
    if obj.name in context.view_layer.objects:
        obj.select_set(True)
        context.view_layer.objects.active = obj
    return {"FINISHED"}


def known_assets(context):
    """Tous les modeles connus : scans deja faits et exports FModel."""
    paths = set()
    root = folder(prefs(context).resources)
    for file in (root / "hlmap-scanner/scans").glob("*.json") if root else ():
        try:
            paths.update(asset_path(o["mesh"]) for o in json.loads(file.read_text(encoding="utf-8"))["objects"])
        except (OSError, ValueError, KeyError, TypeError):
            print("HL Map : scan ignore", file)
    paths.update(o["hl_mesh"] for o in bpy.data.objects if "hl_mesh" in o)
    library = folder(prefs(context).library)
    if library and library.is_dir():
        for file in library.rglob("*.gl*"):
            if file.suffix.lower() not in {".glb", ".gltf"}:
                continue
            tail = "/".join(file.relative_to(library).with_suffix("").parts)
            tail = re.sub(r"^(Exports/)?(Phoenix/Content|Game|Content)/", "", tail)
            tail = re.sub(r"_LOD0$", "", tail)
            paths.add(asset_path("/Game/" + tail))
    return sorted(paths - {""}, key=lambda p: short_name(p).lower())


ASSET_ITEMS = []  # Blender exige de garder les textes du menu en memoire


class HLMAP_OT_browse(bpy.types.Operator):
    bl_idname = "hlmap.browse"
    bl_label = "Chercher un prop du jeu"
    bl_description = "Recherche parmi les modeles de tes scans et de tes exports FModel, et le pose au curseur 3D"
    bl_options = {"REGISTER", "UNDO"}
    bl_property = "asset"
    asset: EnumProperty(name="Modele", items=lambda self, context: ASSET_ITEMS)

    def invoke(self, context, event):
        ASSET_ITEMS[:] = [(p, f"{short_name(p)}   {p.rsplit('/', 1)[0]}", p) for p in known_assets(context)]
        if not ASSET_ITEMS:
            self.report({"ERROR"}, "Aucun modele connu : importe un scan, ou indique ton dossier d'exports FModel.")
            return {"CANCELLED"}
        context.window_manager.invoke_search_popup(self)
        return {"RUNNING_MODAL"}

    def execute(self, context):
        return place_prop(context, self.asset)


class HLMAP_OT_add_prop(bpy.types.Operator):
    bl_idname = "hlmap.add_prop"
    bl_label = "Ajouter ce chemin"
    bl_options = {"REGISTER", "UNDO"}

    def execute(self, context):
        path = asset_path(context.scene.hlmap.prop_path)
        if not path:
            self.report({"ERROR"}, "Chemin attendu : /Game/Dossier/SM_Objet.SM_Objet")
            return {"CANCELLED"}
        return place_prop(context, path)


class HLMAP_OT_add_entity(bpy.types.Operator):
    bl_idname = "hlmap.add_entity"
    bl_label = "Ajouter un element"
    bl_options = {"REGISTER", "UNDO"}
    kind: EnumProperty(items=entities.KINDS)
    shape: EnumProperty(items=[("BOX", "Boite", ""), ("SPHERE", "Sphere", ""), ("CONTOUR", "Contour", "")])

    def execute(self, context):
        return put(context, entities.create(self.kind, self.shape))


# ---------------------------------------------------------------- export

class Problem(Exception):
    pass


def slug(text, fallback="objet"):
    return re.sub(r"[^A-Za-z0-9_]+", "_", text).strip("_")[:40] or fallback


def fingerprint(mesh, materials):
    """Change des que la geometrie, les UV ou les materiaux changent."""
    h = hashlib.sha1()
    co = np.empty(len(mesh.vertices) * 3, dtype=np.float32)
    mesh.vertices.foreach_get("co", co)
    loops = np.empty(len(mesh.loops), dtype=np.int32)
    mesh.loops.foreach_get("vertex_index", loops)
    starts = np.empty(len(mesh.polygons), dtype=np.int32)
    mesh.polygons.foreach_get("loop_start", starts)
    slots = np.empty(len(mesh.polygons), dtype=np.int32)
    mesh.polygons.foreach_get("material_index", slots)
    smooth = np.empty(len(mesh.polygons), dtype=bool)
    mesh.polygons.foreach_get("use_smooth", smooth)
    for part in (np.round(co, 5) + 0.0, loops, starts, slots, smooth):
        h.update(part.tobytes())
    for layer in mesh.uv_layers:
        uv = np.empty(len(mesh.loops) * 2, dtype=np.float32)
        layer.data.foreach_get("uv", uv)
        h.update(uv.tobytes())
    for mat in materials:
        h.update(repr(material_state(mat)).encode())
    return h.hexdigest()


def material_state(mat):
    if mat is None:
        return None
    out = [mat.name, tuple(round(v, 4) for v in mat.diffuse_color)]
    for node in (mat.node_tree.nodes if mat.node_tree else ()):
        if node.type == "TEX_IMAGE" and node.image:
            file = Path(bpy.path.abspath(node.image.filepath)) if node.image.filepath else None
            stamp = file.stat().st_mtime if file and file.is_file() else 0
            out.append((node.image.name, tuple(node.image.size), stamp))
        elif node.type == "BSDF_PRINCIPLED":
            for name in ("Base Color", "Metallic", "Roughness"):
                value = node.inputs[name].default_value
                out.append(tuple(round(v, 4) for v in value) if hasattr(value, "__len__") else round(value, 4))
    return out


def retouched(obj):
    """Vrai si ce modele du jeu a ete modifie : il devient un modele a toi, a cooker."""
    if obj.type != "MESH" or "hl_fp" not in obj.data:
        return False
    return bool(obj.modifiers) or obj.data["hl_fp"] != fingerprint(obj.data, obj.data.materials)


def in_ignored(obj):
    ignored = bpy.data.collections.get(IGNORED)
    return bool(ignored) and obj.name in ignored.all_objects


def own_objects(scene, warnings):
    """Ce que l'utilisateur a ajoute lui-meme. Une couche ou un objet masque n'est pas exporte."""
    text = bpy.data.texts.get(MANIFEST)
    scanned = json.loads(text.as_string()) if text else {}
    mine = [o for o in scene.objects if o.get("hl_key") not in scanned and "hl_info" not in o and not in_ignored(o)]
    shown = [o for o in mine if o.visible_get()]
    if len(shown) < len(mine):
        warnings.append(f"{len(mine) - len(shown)} elements masques dans Blender ne sont pas exportes.")
    return shown


def plan_originals(scene, settings, warnings):
    """Compare la scene au scan : renvoie (cles a masquer, objets du jeu a placer)."""
    text = bpy.data.texts.get(MANIFEST)
    manifest = json.loads(text.as_string()) if text else {}
    origin = tuple(settings.origin)
    copies = {}
    loose = []
    for obj in scene.objects:
        key = obj.get("hl_key")
        if key in manifest and not in_ignored(obj):
            copies.setdefault(key, []).append(obj)
    hide = []
    deleted = 0
    whole = {}  # objet compose -> ses morceaux restes en place
    for key, info in manifest.items():
        objs = copies.get(key)
        if not objs:
            hide.append(key)
            deleted += 1
            continue
        home = convert.unreal_to_blender(info["position"], info["rotation"], info["scale"], origin)
        still = next((o for o in objs if convert.same_transform(o.matrix_world, home) and not o.hlmap.no_collision and not retouched(o)), None)
        # Un duplicata garde la cle de sa source : seul celui reste en place est l'original.
        if still is None:
            if not info["mesh"]:
                raise Problem(f'"{objs[0].name}" n\'a pas de modele simple : tu peux le supprimer, pas le deplacer.')
            hide.append(key)
            if "t0" not in info and "StaticMeshActor" not in info["class"] and "#" not in key:
                warnings.append(f'"{objs[0].name}" est un objet compose ({info["class"]}) : seul son modele principal suivra.')
        elif "actor" in info:
            whole.setdefault(info["actor"], []).append(still)
        loose.extend(o for o in objs if o is not still)
    # Un objet compose ne se masque qu'en entier : ses morceaux intacts sont alors reposes a leur place.
    broken = {manifest[key]["actor"] for key in hide if "actor" in manifest[key]}
    hide = [key for key in hide if "actor" not in manifest[key]] + sorted(broken)
    for actor in broken:
        loose.extend(whole.get(actor, []))
    hide += [key for key in atelier.state().get("masques", []) if key not in hide]
    if manifest and deleted > max(20, len(manifest) / 3) and not settings.allow_mass_hide:
        raise Problem(f"{deleted} objets sur {len(manifest)} manquent dans la scene. "
                      "Si c'est voulu, coche « Autoriser une suppression massive ».")
    return hide, loose


def make_entry(obj, item_id, model, settings, warnings):
    try:
        pos, rot, scale, sheared = convert.blender_to_unreal(obj.matrix_world, tuple(settings.origin))
    except ValueError as error:
        raise Problem(f'"{obj.name}" : {error}.')
    if any(not 0.001 <= abs(v) <= 1000 for v in scale.values()):
        raise Problem(f'"{obj.name}" : echelle hors limites (0,001 a 1000).')
    if sheared:
        warnings.append(f'"{obj.name}" est deforme par son parent : applique sa rotation et son echelle.')
    entry = {"id": item_id, "name": obj.name, "layer": entities.layer_of(obj), "model": model,
             "position": pos, "rotation": rot, "scale": scale, "collision": not obj.hlmap.no_collision,
             "streamRange": round(settings.stream * 100)}
    if model == obj.get("hl_mesh") and atelier.materials_of(obj):
        entry["materials"] = atelier.materials_of(obj)
    return entry


def export_fbx(context, mesh, name, file):
    """Exporte un mesh seul, pose a l'origine, puis rend la selection telle quelle."""
    layer = context.view_layer
    previous, active = [o for o in layer.objects if o.select_get()], layer.objects.active
    obj = bpy.data.objects.new(name, mesh)
    context.scene.collection.objects.link(obj)
    try:
        for o in previous:
            o.select_set(False)
        obj.select_set(True)
        layer.objects.active = obj
        bpy.ops.export_scene.fbx(
            filepath=str(file), use_selection=True, object_types={"MESH"}, global_scale=1.0,
            apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE", axis_forward="-Z", axis_up="Y",
            mesh_smooth_type="FACE", bake_anim=False, path_mode="COPY", embed_textures=True)
    finally:
        bpy.data.objects.remove(obj, do_unlink=True)
        for o in previous:
            o.select_set(True)
        layer.objects.active = active


def build_models(context, objects, fbx_dir, content_path, warnings):
    """Exporte chaque modele une seule fois. Renvoie ({objet: chemin du jeu}, [meshes du job])."""
    settings = context.scene.hlmap
    graph = context.evaluated_depsgraph_get()
    paths, jobs = {}, {}
    for obj in objects:
        mesh = bpy.data.meshes.new_from_object(obj.evaluated_get(graph), preserve_all_data_layers=True, depsgraph=graph)
        try:
            if not mesh.polygons:
                warnings.append(f'"{obj.name}" n\'a aucune face, il est ignore.')
                continue
            for i, slot in enumerate(obj.material_slots):
                if i < len(mesh.materials):
                    mesh.materials[i] = slot.material.original if slot.material else None
            for mat in mesh.materials:
                for node in (mat.node_tree.nodes if mat and mat.node_tree else ()):
                    image = node.image if node.type == "TEX_IMAGE" else None
                    if image and not image.packed_file and not Path(bpy.path.abspath(image.filepath)).is_file():
                        warnings.append(f'Texture "{image.name}" : enregistre-la dans un fichier, sinon elle sera perdue.')
            if not mesh.uv_layers:
                warnings.append(f'"{obj.name}" n\'a pas d\'UV : une texture ne s\'affichera pas correctement.')
            code = hashlib.sha1((fingerprint(mesh, mesh.materials) + settings.collision).encode()).hexdigest()[:10]
            name = next((n for n in jobs if n.endswith(code)), None)
            if name is None:
                name = f"SM_{slug(obj.data.name)}_{code}"
                file = fbx_dir / f"{name}.fbx"
                export_fbx(context, mesh, name, file)
                jobs[name] = {"name": name, "fbx": str(file), "collision": settings.collision}
            paths[obj] = f"{content_path}/{name}.{name}"
        finally:
            bpy.data.meshes.remove(mesh)
    return paths, list(jobs.values())


def write_json(file, data):
    temp = file.with_suffix(".tmp")
    temp.write_text(json.dumps(data, indent=1, ensure_ascii=False), encoding="utf-8")
    temp.replace(file)


def merge_admin(file, account):
    try:
        admins = json.loads(file.read_text(encoding="utf-8"))["admins"]
    except (OSError, ValueError, KeyError):
        admins = []
    if account and account not in admins:
        admins.append(account)
    write_json(file, {"admins": admins})


def resources_dir(context):
    root = folder(prefs(context).resources)
    if not root or not root.is_dir():
        raise Problem("Indique le dossier resources/ de ton serveur dans les preferences de l'addon.")
    return root


class HLMAP_OT_scanner(bpy.types.Operator):
    bl_idname = "hlmap.install_scanner"
    bl_label = "Installer le scanner"
    bl_description = "Copie la ressource hlmap-scanner dans ton serveur"

    def execute(self, context):
        try:
            target = resources_dir(context) / "hlmap-scanner"
            source = Path(__file__).parent / "ressources/scanner"
            shutil.copytree(source, target, dirs_exist_ok=True, ignore=shutil.ignore_patterns("config.json"))
            merge_admin(target / "config.json", prefs(context).account.strip())
        except (Problem, OSError) as error:
            self.report({"ERROR"}, str(error))
            return {"CANCELLED"}
        self.report({"INFO"}, "Scanner installe. Console du serveur : refresh, puis ensure hlmap-scanner")
        return {"FINISHED"}


def backup_dir(context):
    build = folder(prefs(context).build)
    return build / "sauvegardes" if build else None


def save_backup(context, name, map_file, warnings):
    """Copie la scene et l'ancienne map avant chaque export ; garde les 20 dernieres."""
    root = backup_dir(context)
    if not root:
        return
    try:
        root = root / name
        root.mkdir(parents=True, exist_ok=True)
        stamp = time.strftime("%Y%m%d-%H%M%S")
        bpy.ops.wm.save_as_mainfile(filepath=str(root / f"{stamp}.blend"), copy=True, check_existing=False)
        if map_file.is_file():
            shutil.copyfile(map_file, root / f"{stamp}-map-precedente.json")
        for pattern in ("*.blend", "*-map-precedente.json"):
            for old in sorted(root.glob(pattern))[:-BACKUPS]:
                old.unlink()
    except (OSError, RuntimeError) as error:
        warnings.append(f"Sauvegarde automatique impossible : {error}")


class HLMAP_OT_restore(bpy.types.Operator, ImportHelper):
    bl_idname = "hlmap.restore"
    bl_label = "Restaurer une sauvegarde"
    bl_description = "Ouvre la scene telle qu'elle etait lors d'un export precedent"
    filename_ext = ".blend"
    filter_glob: StringProperty(default="*.blend", options={"HIDDEN"})

    def invoke(self, context, event):
        root = backup_dir(context)
        if root and (root / context.scene.hlmap.resource).is_dir():
            self.filepath = str(root / context.scene.hlmap.resource) + "/"
        return super().invoke(context, event)

    def execute(self, context):
        if not Path(self.filepath).is_file():
            self.report({"ERROR"}, "Choisis une sauvegarde.")
            return {"CANCELLED"}
        return bpy.ops.wm.open_mainfile(filepath=self.filepath)


def export_resource(context):
    """Ecrit la ressource. Renvoie (dossier, fichier job ou None, avertissements, bilan)."""
    scene, settings = context.scene, context.scene.hlmap
    context.view_layer.update()
    name = settings.resource.strip()
    if not re.fullmatch(r"[a-z0-9][a-z0-9_-]{0,39}", name) or name == "hlmap-scanner":
        raise Problem("Nom de ressource : minuscules, chiffres, - et _ seulement.")
    if settings.material and not GAME_PATH.match(settings.material):
        raise Problem("Materiau attendu : /Game/Dossier/MI_Nom.MI_Nom")
    target = resources_dir(context) / name
    manifest_file = target / "package.json"
    if target.exists() and any(target.iterdir()):
        try:
            ours = json.loads(manifest_file.read_text(encoding="utf-8")).get("hlMapBridge")
        except (OSError, ValueError):
            ours = False
        if not ours:
            raise Problem(f"resources/{name} existe deja et ne vient pas de cet outil : choisis un autre nom.")

    warnings = []
    hide, game_objects = plan_originals(scene, settings, warnings)
    mine = own_objects(scene, warnings)
    game_objects += [o for o in mine if "hl_mesh" in o]
    models = [o for o in mine if o.type in KINDS and "hl_mesh" not in o and o.hlmap.kind == "NONE"]
    models += [o for o in game_objects if retouched(o)]
    game_objects = [o for o in game_objects if not retouched(o)]
    taken = set()

    def new_id(obj):
        base = name = slug(obj.name)
        n = 1
        while name in taken:
            n += 1
            name = f"{base}_{n}"
        taken.add(name)
        return name

    try:
        extras = entities.collect(mine, settings, new_id, warnings)
    except entities.EntityError as error:
        raise Problem(str(error))
    count = sum(map(len, extras.values()))
    if not hide and not game_objects and not models and not count:
        raise Problem("Rien a exporter : la scene est identique au scan.")

    content_path = f"/Game/Mods/HLMap_{slug(name)}"
    paths, meshes = {}, []
    if models:
        build = folder(prefs(context).build)
        if not build:
            raise Problem("Indique un dossier de travail dans les preferences de l'addon.")
        build = build / name
        shutil.rmtree(build / "fbx", ignore_errors=True)
        (build / "fbx").mkdir(parents=True, exist_ok=True)
        paths, meshes = build_models(context, models, build / "fbx", content_path, warnings)

    entries = []
    for obj in game_objects:
        entries.append(make_entry(obj, new_id(obj), obj["hl_mesh"], settings, warnings))
    for obj, path in paths.items():
        entry = make_entry(obj, new_id(obj), path, settings, warnings)
        entry["collision"] = entry["collision"] and settings.collision != "none"
        if settings.material:
            entry["material"] = settings.material
        entries.append(entry)

    source = Path(__file__).parent / "ressources/map"
    for part in ("server", "client"):
        (target / part).mkdir(parents=True, exist_ok=True)
        code = (source / part / "main.js").read_text(encoding="utf-8").replace("__NAME__", name)
        (target / part / "main.js").write_text(code, encoding="utf-8")
    write_json(manifest_file, {
        "name": name, "version": "1.0.0", "description": "Map generee par HL Map Bridge", "hlMapBridge": True,
        "mafiahub": {"clientScripts": ["client/main.js"], "serverScripts": ["server/main.js"],
                     "files": ["client/main.js"], "exports": ["map"]},
    })
    merge_admin(target / "config.json", prefs(context).account.strip())
    save_backup(context, name, target / "map.json", warnings)
    write_json(target / "map.json", {"format": 2, "area": settings.area, "hide": hide, "objects": entries, **extras})

    job_file = None
    if meshes:
        names = sorted(m["name"] for m in meshes)
        try:
            done = set(json.loads((target / "cooked.json").read_text(encoding="utf-8"))["meshes"])
        except (OSError, ValueError, KeyError):
            done = set()
        if not set(names) <= done or not any((target / "paks").glob("*.utoc")):
            job_file = build / "job.json"
            write_json(job_file, {
                "resource": name, "engine": str(folder(prefs(context).engine) or ""), "content_path": content_path,
                "chunk": cooker.chunk_for(name), "meshes": meshes, "fingerprints": names,
                "result": str(build / "result.json"), "paks_dir": str(target / "paks"),
            })
    return target, job_file, warnings, f"{len(entries)} objets, {count} autres elements, {len(hide)} masques"


def cook_worker(job_file, name):
    try:
        cooker.cook(job_file, lambda text: COOK.update(text=text))
        COOK.update(text=f"Paks prets. Console du serveur : ensure {name}", error=False)
    except Exception as error:  # affiche dans le panneau, quel que soit le probleme
        COOK.update(text=str(error), error=True)


def redraw():
    for window in bpy.context.window_manager.windows:
        for area in window.screen.areas:
            if area.type == "VIEW_3D":
                area.tag_redraw()
    return 1.0 if COOK["thread"] and COOK["thread"].is_alive() else None


class HLMAP_OT_export(bpy.types.Operator):
    bl_idname = "hlmap.export"
    bl_label = "Exporter vers le serveur"
    bl_description = "Ecrit la ressource Arcane MP, et cooke tes modeles s'ils ont change"

    @classmethod
    def poll(cls, context):
        return context.mode == "OBJECT" and not (COOK["thread"] and COOK["thread"].is_alive())

    def execute(self, context):
        try:
            target, job_file, warnings, summary = export_resource(context)
        except (Problem, OSError) as error:
            self.report({"ERROR"}, str(error))
            return {"CANCELLED"}
        for text in dict.fromkeys(warnings):
            self.report({"WARNING"}, text)
        COOK.update(text="", error=False)
        if job_file and not prefs(context).engine:
            self.report({"WARNING"}, f"{summary}. Tes modeles restent a cooker : indique Unreal Engine 4.27 "
                                     "dans les preferences, puis exporte a nouveau.")
        elif job_file:
            COOK.update(text="Demarrage du cooking")
            COOK["thread"] = threading.Thread(target=cook_worker, args=(job_file, target.name), daemon=True)
            COOK["thread"].start()
            bpy.app.timers.register(redraw, first_interval=1.0)
            self.report({"INFO"}, f"{summary}. Cooking lance en arriere-plan.")
        else:
            self.report({"INFO"}, f"{summary}. Console du serveur : refresh, puis ensure {target.name}")
        return {"FINISHED"}


# ---------------------------------------------------------------- panneau

class Side:
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = "HL Map"


class HLMAP_PT_zone(Side, bpy.types.Panel):
    bl_label = "1. Recuperer une zone"

    def draw(self, context):
        self.layout.operator("hlmap.install_scanner", icon="IMPORT")
        self.layout.label(text="En jeu : /hlscan 30 mazone")
        self.layout.operator("hlmap.import_scan", icon="FILE_FOLDER")


class HLMAP_PT_add(Side, bpy.types.Panel):
    bl_label = "2. Ajouter (au curseur 3D)"

    def draw(self, context):
        layout = self.layout
        layout.operator("hlmap.browse", icon="VIEWZOOM")
        row = layout.row(align=True)
        row.prop(context.scene.hlmap, "prop_path", text="")
        row.operator("hlmap.add_prop", text="", icon="ADD")
        grid = layout.grid_flow(columns=2, align=True)
        for kind, text in (("NPC", "PNJ de combat"), ("CHARACTER", "Personnage"), ("BEAST", "Creature"), ("PATH", "Trajet"),
                           ("POINT", "Point"), ("LABEL", "Texte")):
            grid.operator("hlmap.add_entity", text=text).kind = kind
        for kind, text in (("ZONE", "Zone"), ("BARRIER", "Barriere")):
            row = layout.row(align=True)
            row.label(text=text)
            for shape, name in (("BOX", "Boite"), ("SPHERE", "Sphere"), ("CONTOUR", "Contour")):
                op = row.operator("hlmap.add_entity", text=name)
                op.kind, op.shape = kind, shape
        layout.label(text="Lumieres : Maj+A, Point ou Spot")


FIELDS = {
    "LABEL": ("text", "font_size", "draw_distance"),
    "ZONE": ("damage",),
    "BARRIER": ("block_characters", "block_spells"),
    "NPC": ("game_id", "disposition", "health", "respawn", "frozen", "idle", "path"),
    "BEAST": ("game_id", "label", "disposition", "frozen", "idle", "path"),
    "CHARACTER": ("game_id", "label", "path"),
    "PATH": ("loop", "gait", "wait"),
}


class HLMAP_PT_item(Side, bpy.types.Panel):
    bl_label = "Fiche de la selection"

    @classmethod
    def poll(cls, context):
        return context.object is not None

    def draw(self, context):
        obj, layout = context.object, self.layout
        item = obj.hlmap
        layout.prop(obj, "name", text="Nom")
        if "hl_info" in obj:
            layout.label(text="Repere du jeu, non exporte")
            layout.label(text=obj["hl_info"][:60])
            return
        if obj.type == "LIGHT":
            layout.prop(item, "draw_distance")
            return
        for name in FIELDS.get(item.kind, ()):
            layout.prop(item, name)
        if item.kind in {"ZONE", "BARRIER"} and obj.type == "CURVE":
            layout.prop(item, "height")
        if item.kind == "NONE":
            layout.prop(item, "no_collision")
            if obj.get("hl_mesh"):
                layout.label(text=obj["hl_mesh"])


class HLMAP_PT_export(Side, bpy.types.Panel):
    bl_label = "3. Exporter"

    def draw(self, context):
        layout, settings = self.layout, context.scene.hlmap
        for name in ("resource", "collision", "stream", "material", "allow_mass_hide"):
            layout.prop(settings, name)
        layout.operator("hlmap.export", icon="EXPORT")
        layout.operator("hlmap.restore", icon="LOOP_BACK")
        if COOK["text"]:
            col = layout.column(align=True)
            col.alert = COOK["error"]
            text = COOK["text"]
            for i in range(0, min(len(text), 360), 45):
                col.label(text=text[i:i + 45])


CLASSES = (HLMAP_Prefs, HLMAP_Settings, entities.HLMAP_Item, atelier.HLMAP_OT_open_atelier, atelier.HLMAP_OT_send_back, HLMAP_OT_import, HLMAP_OT_browse, HLMAP_OT_add_prop,
           HLMAP_OT_add_entity, HLMAP_OT_scanner, HLMAP_OT_restore, HLMAP_OT_export,
           atelier.HLMAP_PT_atelier, HLMAP_PT_zone, HLMAP_PT_add, HLMAP_PT_item, HLMAP_PT_export)


def register():
    for cls in CLASSES:
        bpy.utils.register_class(cls)
    bpy.types.Scene.hlmap = PointerProperty(type=HLMAP_Settings)
    bpy.types.Object.hlmap = PointerProperty(type=entities.HLMAP_Item)


def unregister():
    del bpy.types.Object.hlmap
    del bpy.types.Scene.hlmap
    for cls in reversed(CLASSES):
        bpy.utils.unregister_class(cls)
