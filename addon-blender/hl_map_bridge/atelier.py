"""Aller-retour avec l'Atelier de carte : ouvre ses exports .glb et lui renvoie les changements."""
import json
import math
import struct
import uuid
from pathlib import Path

import bpy
from bpy.props import StringProperty
from bpy_extras.io_utils import ImportHelper
from mathutils import Quaternion

from . import convert

STATE = "hlmap_atelier"  # texte Blender : d'ou vient la scene et ce qu'elle contenait
SEP = "|"                # "cle|2" : troisieme modele d'un objet compose


def read_header(file):
    """Lit le JSON d'un GLB sans charger ses donnees."""
    with open(file, "rb") as f:
        magic, _, _, size, kind = struct.unpack("<5I", f.read(20))
        if magic != 0x46546C67 or kind != 0x4E4F534A:
            raise ValueError("ce n'est pas un fichier .glb")
        return json.loads(f.read(size))


def pose(t):
    """[x, y, z, qx, qy, qz, qw, sx, sy, sz] du jeu -> dictionnaires position, rotation, echelle."""
    x, y, z, w = t[3:7]
    s = z * x - w * y
    yaw = math.degrees(math.atan2(2 * (w * z + x * y), 1 - 2 * (y * y + z * z)))
    if abs(s) > 0.4999995:
        side = -1 if s < 0 else 1
        pitch, roll = side * 90.0, (side * yaw - 2 * math.degrees(math.atan2(x, w)) + 180) % 360 - 180
    else:
        pitch = math.degrees(math.asin(2 * s))
        roll = math.degrees(math.atan2(-2 * (w * x + y * z), 1 - 2 * (x * x + y * y)))
    return (dict(zip("xyz", t[:3])), {"pitch": pitch, "yaw": yaw, "roll": roll}, dict(zip("xyz", t[7:10])))


def ten(position, rotation, scale):
    """L'inverse de pose()."""
    p, y, r = (math.radians(rotation[k]) / 2 for k in ("pitch", "yaw", "roll"))
    sp, cp, sy, cy, sr, cr = math.sin(p), math.cos(p), math.sin(y), math.cos(y), math.sin(r), math.cos(r)
    q = Quaternion((cr * cp * cy + sr * sp * sy, cr * sp * sy - sr * cp * cy, -cr * sp * cy - sr * cp * sy, cr * cp * sy - sr * sp * cy))
    return [*(position[a] for a in "xyz"), q.x, q.y, q.z, q.w, *(scale[a] for a in "xyz")]


def state():
    text = bpy.data.texts.get(STATE)
    return json.loads(text.as_string()) if text else {}


def store(data):
    text = bpy.data.texts.get(STATE) or bpy.data.texts.new(STATE)
    text.clear()
    text.write(json.dumps(data))
    text.use_fake_user = True


def materials_of(obj):
    """Materiaux que le jeu remplace sur cet exemplaire : {"0": "/Game/..."}."""
    pairs = [h.split("=", 1) for h in obj.get("hl_habits", "").split("|") if "=" in h]
    return {k: v for k, v in pairs[:16] if k.isdigit() and int(k) < 64}


class HLMAP_OT_open_atelier(bpy.types.Operator, ImportHelper):
    bl_idname = "hlmap.open_atelier"
    bl_label = "Ouvrir une scene de l'Atelier"
    bl_description = "Importe un export .glb de l'Atelier de carte : objets, materiaux et collections par niveau"
    bl_options = {"REGISTER", "UNDO"}
    filename_ext = ".glb"
    filter_glob: StringProperty(default="*.glb", options={"HIDDEN"})

    def execute(self, context):
        from . import MANIFEST, fingerprint
        try:
            info = read_header(self.filepath)["extras"]["hlAtelier"]
            origin = [float(v) for v in info["origine"]]
        except (OSError, ValueError, KeyError, TypeError, struct.error) as error:
            self.report({"ERROR"}, f"Ce fichier ne vient pas de l'Atelier de carte : {error}")
            return {"CANCELLED"}
        if bpy.data.texts.get(MANIFEST):
            self.report({"ERROR"}, "Cette scene contient deja une zone du jeu : ouvre un nouveau fichier Blender.")
            return {"CANCELLED"}
        before, images = set(bpy.data.objects), set(bpy.data.images)
        bpy.ops.import_scene.gltf(filepath=self.filepath)
        new = [o for o in bpy.data.objects if o not in before]
        settings = context.scene.hlmap
        settings.origin, settings.area, settings.resource = origin, info["carte"], info["nom"]
        manifest, ids = {}, []
        for obj in new:
            level = obj.get("hl_niveau")
            if level and not any(c.name.split(".")[0] == level for c in obj.users_collection):
                self.move(context, obj, level)
            if obj.name.startswith("COL_"):
                obj.display_type = "WIRE"
            obj.hlmap.no_collision = bool(obj.get("hl_libre"))
            if "hl_id" in obj:
                ids.append(obj["hl_id"])
            if "hl_key" not in obj:
                continue
            actor = obj["hl_key"]
            position, rotation, scale = pose(list(obj["hl_t0"]))
            entry = {"position": position, "rotation": rotation, "scale": scale, "mesh": obj["hl_mesh"], "class": obj.get("hl_class", ""), "t0": list(obj["hl_t0"])}
            if "hl_morceau" in obj:
                obj["hl_key"] = f"{actor}{SEP}{obj['hl_morceau']}"
                entry["actor"] = actor
            manifest[obj["hl_key"]] = entry
        for image in set(bpy.data.images) - images:
            if not image.filepath:  # sans nom de fichier propre, l'export FBX confondrait les textures
                image.filepath_raw = f"//textures/{image.name}.{'jpg' if image.file_format == 'JPEG' else 'png'}"
        for mesh in {o.data for o in new if o.type == "MESH" and "hl_mesh" in o}:
            mesh["hl_fp"] = fingerprint(mesh, mesh.materials)
        text = bpy.data.texts.new(MANIFEST)
        text.write(json.dumps(manifest))
        text.use_fake_user = True
        store({"fichier": self.filepath, "nom": info["nom"], "carte": info["carte"], "masques": info.get("masques", []), "ajouts": ids})
        for area in (context.screen.areas if context.screen else ()):
            if area.type == "VIEW_3D":
                space = area.spaces.active
                space.clip_end = max(space.clip_end, 5000)
                space.shading.type = "MATERIAL"
        self.report({"INFO"}, f"{len(new)} objets ouverts. Modifie, puis « Renvoyer a l'Atelier » ou « Exporter vers le serveur ».")
        return {"FINISHED"}

    @staticmethod
    def move(context, obj, name):
        col = bpy.data.collections.get(name) or bpy.data.collections.new(name)
        if name not in context.scene.collection.children:
            context.scene.collection.children.link(col)
        for old in list(obj.users_collection):
            old.objects.unlink(obj)
        col.objects.link(obj)


class HLMAP_OT_send_back(bpy.types.Operator):
    bl_idname = "hlmap.send_back"
    bl_label = "Renvoyer a l'Atelier"
    bl_description = "Ecrit les deplacements, copies et suppressions pour que l'Atelier de carte les reprenne"

    @classmethod
    def poll(cls, context):
        return bpy.data.texts.get(STATE) is not None and context.mode == "OBJECT"

    def execute(self, context):
        from . import MANIFEST, Problem, in_ignored, own_objects, retouched, short_name
        context.view_layer.update()
        info = state()
        manifest = json.loads(bpy.data.texts[MANIFEST].as_string())
        origin = tuple(context.scene.hlmap.origin)
        copies = {}
        for obj in context.scene.objects:
            if obj.get("hl_key") in manifest and not in_ignored(obj):
                copies.setdefault(obj["hl_key"], []).append(obj)

        def place(obj):
            try:
                return ten(*convert.blender_to_unreal(obj.matrix_world, origin)[:3])
            except ValueError as error:
                raise Problem(f'"{obj.name}" : {error}.')

        objects, removed, extra, own, moved = {}, [], [], 0, 0
        try:
            for key, entry in manifest.items():
                actor = entry.get("actor", key)
                there = [o for o in copies.get(key, []) if not retouched(o)]
                own += len(copies.get(key, [])) - len(there)
                home = convert.unreal_to_blender(entry["position"], entry["rotation"], entry["scale"], origin)
                still = next((o for o in there if convert.same_transform(o.matrix_world, home)), None)
                if not there and key in copies:  # retouche : l'Atelier garde l'original, le modele retouche part d'ici
                    still = copies[key][0]
                main = still or (there[0] if there else None)
                extra += [o for o in there if o is not main]
                group = objects.setdefault(actor, {"cle": actor, "classe": entry["class"], "morceaux": []})
                if main is None:
                    group["manque"] = True
                    continue
                moved += still is None
                group["morceaux"].append({"modele": entry["mesh"], "habits": main.get("hl_habits", ""), "t0": entry["t0"], "t": entry["t0"] if still else place(main), "compose": "actor" in entry})
            out = []
            for actor, group in objects.items():
                parts = group["morceaux"]
                if not parts:
                    removed.append(actor)
                    continue
                item = {"cle": actor, "classe": group["classe"], "t0": parts[0]["t0"], "t": parts[0]["t"], "modele": "", "habits": ""}
                if parts[0]["compose"]:
                    item["pieces"], item["partiel"] = parts, bool(group.get("manque"))
                else:
                    item["modele"], item["habits"] = parts[0]["modele"], parts[0]["habits"]
                out.append(item)
            mine = own_objects(context.scene, [])
            extra += [o for o in mine if "hl_mesh" in o and not retouched(o)]
            own += sum(1 for o in mine if o.type == "MESH" and ("hl_mesh" not in o or retouched(o)))
            added, seen = [], set()
            for obj in extra:
                # Un identifiant garde sur l'objet : renvoyer deux fois ne le cree pas deux fois.
                if obj.get("hl_id") in seen or "hl_id" not in obj:
                    obj["hl_id"] = "b" + uuid.uuid4().hex[:11]
                seen.add(obj["hl_id"])
                added.append({"id": obj["hl_id"], "modele": obj["hl_mesh"], "habits": obj.get("hl_habits", ""), "nom": short_name(obj["hl_mesh"]), "t": place(obj)})
        except Problem as error:
            self.report({"ERROR"}, str(error))
            return {"CANCELLED"}
        gone = [i for i in info["ajouts"] if i not in seen]
        file = Path(info["fichier"]).with_suffix("").with_suffix(".retour.json")
        try:
            file.write_text(json.dumps({"format": 1, "nom": info["nom"], "carte": info["carte"], "objets": out, "supprimes": removed, "ajouts": added,
                                        "ajoutsSupprimes": gone, "propres": own, "deplaces": moved}, ensure_ascii=False), encoding="utf-8")
        except OSError as error:
            self.report({"ERROR"}, f"Ecriture impossible : {error}")
            return {"CANCELLED"}
        store({**info, "ajouts": sorted(set(info["ajouts"]) | seen)})
        note = f" {own} modeles retouches ne passent que par « Exporter vers le serveur »." if own else ""
        self.report({"WARNING"} if own else {"INFO"}, f"{moved} deplaces, {len(added)} ajouts, {len(removed)} supprimes. Dans l'Atelier : Reprendre de Blender.{note}")
        return {"FINISHED"}


class HLMAP_PT_atelier(bpy.types.Panel):
    bl_space_type, bl_region_type, bl_category = "VIEW_3D", "UI", "HL Map"
    bl_label = "Atelier de carte"

    def draw(self, context):
        self.layout.operator("hlmap.open_atelier", icon="FILE_FOLDER")
        self.layout.operator("hlmap.send_back", icon="LOOP_BACK")
