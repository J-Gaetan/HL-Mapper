"""Elements poses dans Blender qui ne sont pas des modeles : lumieres, textes, zones, PNJ, trajets..."""
import math

import bpy
from bpy.props import BoolProperty, EnumProperty, FloatProperty, IntProperty, PointerProperty, StringProperty
from mathutils import Vector

from . import convert

STAND = 90.0  # un joueur ou un PNJ se place par son centre, environ 90 cm au-dessus du sol
KINDS = [
    ("NONE", "Aucun", ""),
    ("LABEL", "Texte", "Texte flottant"),
    ("POINT", "Point", "Position nommee, pour /tp et tes scripts"),
    ("ZONE", "Zone", "Zone surveillee par le serveur (entree, sortie, danger)"),
    ("BARRIER", "Barriere", "Mur invisible"),
    ("NPC", "PNJ de combat", "Ennemi ou allie, avec l'IA du jeu"),
    ("BEAST", "Creature", "Creature apprivoisable"),
    ("CHARACTER", "Personnage", "Figurant, marchand, fantome..."),
    ("PATH", "Trajet", "Patrouille a relier a un PNJ"),
]
PEOPLE = {"NPC", "BEAST", "CHARACTER"}


class EntityError(Exception):
    pass


class HLMAP_Item(bpy.types.PropertyGroup):
    kind: EnumProperty(name="Type", items=KINDS, default="NONE")
    no_collision: BoolProperty(name="Sans collision", description="Les joueurs passent a travers")
    text: StringProperty(name="Texte", default="Mon texte")
    font_size: IntProperty(name="Taille", default=22, min=4, max=512)
    draw_distance: FloatProperty(name="Visible jusqu'a (m)", default=60, min=1, max=1000)
    game_id: StringProperty(name="Identifiant du jeu", description="Ex. Goblin_Grunt pour un PNJ, Kneazle pour une creature")
    label: StringProperty(name="Nom affiche")
    disposition: EnumProperty(name="Attitude", items=[("hostile", "Hostile", ""), ("friendly", "Amical", "")], default="friendly")
    health: IntProperty(name="Vie (0 = du jeu)", default=0, min=0, max=10000000)
    respawn: IntProperty(name="Retour apres mort (s)", default=0, min=0, max=86400, description="0 : ne revient pas")
    frozen: BoolProperty(name="Immobile")
    idle: EnumProperty(name="Au repos", items=[("stand", "Reste sur place", ""), ("wander", "Se promene", ""),
                                               ("native", "Comme dans le jeu", "")], default="stand")
    path: PointerProperty(name="Trajet", type=bpy.types.Object, poll=lambda self, o: o.hlmap.kind == "PATH")
    loop: EnumProperty(name="Parcours", items=[("pingpong", "Aller-retour", ""), ("loop", "En boucle", ""),
                                               ("once", "Une fois", "")], default="pingpong")
    gait: EnumProperty(name="Allure", items=[("walk", "Marche", ""), ("jog", "Trot", ""), ("sprint", "Course", "")], default="walk")
    wait: FloatProperty(name="Pause aux points (s)", default=0, min=0, max=3600)
    height: FloatProperty(name="Hauteur (m)", default=5, min=0, max=1000, description="Pour une zone dessinee a la courbe")
    block_characters: BoolProperty(name="Bloque les personnages", default=True)
    block_spells: BoolProperty(name="Bloque les sorts", default=False)
    damage: FloatProperty(name="Degats par seconde", default=0, min=0, max=10000)


def curve_points(obj, origin):
    """Points de controle d'une courbe, en coordonnees du jeu."""
    splines = obj.data.splines if obj.type == "CURVE" else []
    if len(splines) != 1:
        raise EntityError(f'"{obj.name}" : il faut une courbe faite d\'un seul trace.')
    raw = splines[0].bezier_points if splines[0].type == "BEZIER" else splines[0].points
    out = []
    for p in raw:
        w = obj.matrix_world @ p.co.to_3d()
        out.append({"x": round(w.x * 100 + origin[0], 1), "y": round(-w.y * 100 + origin[1], 1),
                    "z": round(w.z * 100 + origin[2], 1)})
    if len(out) > 64:
        raise EntityError(f'"{obj.name}" : 64 points au maximum, il y en a {len(out)}.')
    return out


def shape_of(obj, pos, rot, origin, warnings):
    """Sphere ou cube (objet vide), ou contour dessine a la courbe."""
    if obj.type == "CURVE":
        pts = curve_points(obj, origin)
        if len(pts) < 3:
            raise EntityError(f'"{obj.name}" : un contour demande au moins 3 points.')
        low = min(p["z"] for p in pts)
        return {"type": "polygon", "points": [{"x": p["x"], "y": p["y"]} for p in pts],
                "minZ": low, "maxZ": round(low + obj.hlmap.height * 100, 1)}
    if obj.type != "EMPTY" or obj.empty_display_type not in {"SPHERE", "CUBE"}:
        raise EntityError(f'"{obj.name}" : utilise les boutons de l\'outil pour creer une zone ou une barriere.')
    half = [abs(s) * obj.empty_display_size * 100 for s in obj.matrix_world.to_scale()]
    if min(half) <= 0:
        raise EntityError(f'"{obj.name}" : taille nulle.')
    if obj.empty_display_type == "SPHERE":
        if max(half) - min(half) > 1:
            warnings.append(f'"{obj.name}" : une sphere ne s\'etire pas, sa plus grande dimension est utilisee.')
        return {"type": "sphere", "center": pos, "radius": round(max(half), 1)}
    if abs(rot["pitch"]) > 0.5 or abs(rot["roll"]) > 0.5:
        warnings.append(f'"{obj.name}" : une boite ne tourne que sur la verticale, son inclinaison est ignoree.')
    return {"type": "box", "center": pos, "size": dict(zip("xyz", (round(h * 2, 1) for h in half))), "yaw": rot["yaw"]}


def light_entry(obj, warnings):
    data = obj.data
    if data.type not in {"POINT", "SPOT"}:
        warnings.append(f'"{obj.name}" : seules les lumieres Point et Spot existent en jeu, elle est ignoree.')
        return None
    # Watts Blender -> candelas : 100 W donnent 8 cd, la valeur par defaut d'Arcane MP.
    options = {
        "color": dict(zip("rgb", (round(min(1.0, c), 4) for c in data.color))),
        "intensity": round(min(100000.0, data.energy / (4 * math.pi)), 3),
        "radius": round(max(1.0, min(100000.0, (data.cutoff_distance if data.use_custom_distance else 10) * 100)), 1),
        "sourceRadius": round(data.shadow_soft_size * 100, 1),
        "drawDistance": round(obj.hlmap.draw_distance * 100),
        "streamRange": round(min(100000, max(10000, obj.hlmap.draw_distance * 100))),
        "shadows": False,
    }
    if data.type == "SPOT":
        outer = math.degrees(data.spot_size) / 2
        options["outerCone"] = round(outer, 2)
        options["innerCone"] = round(outer * (1 - data.spot_blend), 2)
    return {"kind": data.type.lower(), "options": options}


def beam_rotation(obj):
    """Une lumiere Blender eclaire selon -Z, une lumiere du jeu selon +X."""
    d = obj.matrix_world.to_3x3() @ Vector((0, 0, -1))
    x, y, z = d.x, -d.y, d.z
    return {"pitch": round(math.degrees(math.atan2(z, math.hypot(x, y))), 3),
            "yaw": round(math.degrees(math.atan2(y, x)), 3), "roll": 0}


def collect(objects, settings, new_id, warnings):
    """Renvoie les listes de map.json pour tout ce qui n'est pas un modele."""
    origin = tuple(settings.origin)
    out = {k: [] for k in ("lights", "labels", "points", "zones", "barriers", "npcs", "beasts", "characters")}
    used_paths = {o.hlmap.path for o in objects if o.hlmap.kind in PEOPLE and o.hlmap.path}
    for obj in objects:
        item, kind = obj.hlmap, obj.hlmap.kind
        if kind == "NONE" and obj.type != "LIGHT":
            continue
        if kind == "PATH":
            if obj not in used_paths:
                warnings.append(f'Trajet "{obj.name}" : aucun PNJ ne le suit, choisis-le dans la fiche du PNJ.')
            continue
        try:
            pos, rot, scale, _ = convert.blender_to_unreal(obj.matrix_world, origin)
        except ValueError as error:
            raise EntityError(f'"{obj.name}" : {error}.')
        base = {"id": new_id(obj), "name": obj.name, "layer": layer_of(obj), "position": pos}
        if obj.type == "LIGHT":
            light = light_entry(obj, warnings)
            if light:
                out["lights"].append({**base, "rotation": beam_rotation(obj), **light})
        elif kind == "LABEL":
            if settings.area != "Overland":
                warnings.append(f'"{obj.name}" : Arcane MP n\'affiche les textes que dans la zone Overland.')
            out["labels"].append({**base, "text": item.text.replace("\\n", "\n"), "options": {
                "fontSize": item.font_size, "drawDistance": round(item.draw_distance * 100), "style": "box"}})
        elif kind == "POINT":
            pos["z"] = round(pos["z"] + STAND, 1)
            out["points"].append({**base, "yaw": rot["yaw"]})
        elif kind in {"ZONE", "BARRIER"}:
            entry = {**base, "shape": shape_of(obj, pos, rot, origin, warnings)}
            if kind == "ZONE":
                if item.damage > 0:
                    entry["hazard"] = {"damagePerSecond": round(item.damage, 2)}
                out["zones"].append(entry)
            else:
                blocks = [n for n, on in (("characters", item.block_characters), ("spells", item.block_spells)) if on]
                if not blocks:
                    raise EntityError(f'Barriere "{obj.name}" : elle ne bloque rien, coche au moins une case.')
                entry["blocks"] = blocks
                out["barriers"].append(entry)
        else:
            out[{"NPC": "npcs", "BEAST": "beasts", "CHARACTER": "characters"}[kind]].append(
                person_entry(obj, base, pos, rot, scale, origin))
    for name, limit in (("labels", 512), ("zones", 4096), ("barriers", 1024)):
        if len(out[name]) > limit:
            raise EntityError(f"Trop d'elements ({name}) : {len(out[name])}, la limite du serveur est {limit}.")
    return out


def person_entry(obj, base, pos, rot, scale, origin):
    item = obj.hlmap
    if not item.game_id.strip():
        raise EntityError(f'"{obj.name}" : renseigne son identifiant du jeu.')
    pos["z"] = round(pos["z"] + STAND, 1)
    entry = {**base, "gameId": item.game_id.strip(), "yaw": rot["yaw"], "scale": abs(scale["z"]), "label": item.label,
             "disposition": item.disposition, "health": item.health, "respawn": item.respawn,
             "frozen": item.frozen, "idle": item.idle}
    if item.path:
        points = curve_points(item.path, origin)
        for p in points:
            p["z"] = round(p["z"] + STAND, 1)
            if item.path.hlmap.wait:
                p["wait"] = round(item.path.hlmap.wait, 2)
        entry["path"] = {"points": points, "loop": item.path.hlmap.loop, "gait": item.path.hlmap.gait}
    return entry


def layer_of(obj):
    cols = obj.users_collection
    return cols[0].name if cols and cols[0].name != "Scene Collection" else "Base"


# ---------------------------------------------------------------- creation dans Blender

def marker_mesh():
    """Silhouette simple de 1,8 m ; la pointe indique ou regarde le personnage (+X)."""
    mesh = bpy.data.meshes.get("HL_Silhouette")
    if mesh:
        return mesh
    v = [(-.2, -.25, 0), (.2, -.25, 0), (.2, .25, 0), (-.2, .25, 0), (-.2, -.25, 1.8), (.2, -.25, 1.8),
         (.2, .25, 1.8), (-.2, .25, 1.8), (.2, -.15, 1.4), (.2, .15, 1.4), (.2, 0, 1.7), (.6, 0, 1.5)]
    f = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7), (8, 9, 11), (9, 10, 11), (10, 8, 11)]
    mesh = bpy.data.meshes.new("HL_Silhouette")
    mesh.from_pydata(v, [], f)
    mesh.update()
    return mesh


def poly_curve(name, points, closed):
    data = bpy.data.curves.new(name, "CURVE")
    data.dimensions = "3D"
    spline = data.splines.new("POLY")
    spline.points.add(len(points) - 1)
    for p, co in zip(spline.points, points):
        p.co = (*co, 1)
    spline.use_cyclic_u = closed
    return data


def create(kind, shape):
    names = {k: label for k, label, _ in KINDS}
    name = names[kind]
    if kind in PEOPLE:
        obj = bpy.data.objects.new(name, marker_mesh())
    elif kind == "PATH":
        obj = bpy.data.objects.new(name, poly_curve(name, [(0, 0, 0), (5, 0, 0)], False))
    elif shape == "CONTOUR":
        obj = bpy.data.objects.new(name, poly_curve(name, [(-5, -5, 0), (5, -5, 0), (5, 5, 0), (-5, 5, 0)], True))
    else:
        obj = bpy.data.objects.new(name, None)
        obj.empty_display_type = {"SPHERE": "SPHERE", "BOX": "CUBE"}.get(shape, "PLAIN_AXES") if kind in {"ZONE", "BARRIER"} else "PLAIN_AXES"
        obj.empty_display_size = 2.5 if kind in {"ZONE", "BARRIER"} else 0.5
    obj.hlmap.kind = kind
    if kind == "NPC":
        obj.hlmap.game_id = "Goblin_Grunt"
    obj.show_name = kind not in {"ZONE", "BARRIER"}
    return obj
