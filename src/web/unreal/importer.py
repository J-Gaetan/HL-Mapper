"""Execute par Unreal Engine 4.27 : importe les modeles de l'Atelier de carte, leur fait des materiaux, et range le tout dans un paquet a part."""
import json
import os
import traceback

import unreal

TOOLS = unreal.AssetToolsHelpers.get_asset_tools()
ASSETS = unreal.EditorAssetLibrary
MATERIALS = unreal.MaterialEditingLibrary
P = unreal.MaterialProperty


def load(path, kind):
    asset = ASSETS.load_asset(path)
    if not isinstance(asset, kind):
        raise RuntimeError("import sans resultat : " + path)
    return asset


def run_task(file, dest, name, options=None):
    task = unreal.AssetImportTask()
    task.set_editor_property("filename", file)
    task.set_editor_property("destination_path", dest)
    task.set_editor_property("destination_name", name)
    task.set_editor_property("automated", True)
    task.set_editor_property("replace_existing", True)
    task.set_editor_property("save", True)
    if options is not None:
        task.set_editor_property("options", options)
    TOOLS.import_asset_tasks([task])
    return "{0}/{1}".format(dest, name)


def import_texture(item, dest):
    """kind : couleur, relief (normales) ou surface (metal, rugosite, ombre)."""
    texture = load(run_task(item["file"], dest, item["name"]), unreal.Texture2D)
    if item["kind"] == "relief":
        texture.set_editor_property("compression_settings", unreal.TextureCompressionSettings.TC_NORMALMAP)
    elif item["kind"] == "surface":
        texture.set_editor_property("compression_settings", unreal.TextureCompressionSettings.TC_MASKS)
    else:
        texture.set_editor_property("compression_settings", unreal.TextureCompressionSettings.TC_DEFAULT)
    texture.set_editor_property("srgb", item["kind"] == "couleur")
    ASSETS.save_loaded_asset(texture, False)
    return texture


def make_material(item, dest, textures):
    """Un materiau par emplacement : l'image multipliee par sa teinte, le relief, la rugosite et le metal."""
    material = TOOLS.create_asset(item["name"], dest, unreal.Material, unreal.MaterialFactoryNew())
    if material is None:
        raise RuntimeError("materiau refuse : " + item["name"])
    row = [0]

    def node(kind, **values):
        row[0] += 1
        made = MATERIALS.create_material_expression(material, kind, -700 + 250 * (row[0] % 2), 160 * row[0])
        for key, value in values.items():
            made.set_editor_property(key, value)
        return made

    def sample(name, sampler):
        return node(unreal.MaterialExpressionTextureSample, texture=textures[name], sampler_type=sampler)

    def times(a, pin, b):
        made = node(unreal.MaterialExpressionMultiply)
        MATERIALS.connect_material_expressions(a, pin, made, "A")
        MATERIALS.connect_material_expressions(b, "", made, "B")
        return made

    def number(value):
        return node(unreal.MaterialExpressionConstant, r=float(value))

    def color(value):
        return node(unreal.MaterialExpressionConstant3Vector, constant=unreal.LinearColor(float(value[0]), float(value[1]), float(value[2]), 1.0))

    def plug(a, pin, where):
        if not MATERIALS.connect_material_property(a, pin, where):
            raise RuntimeError("branchement refuse sur " + item["name"])

    material.set_editor_property("two_sided", bool(item["two_sided"]))
    blend = item["blend"]
    if blend == "masque":
        material.set_editor_property("blend_mode", unreal.BlendMode.BLEND_MASKED)
        material.set_editor_property("opacity_mask_clip_value", float(item["clip"]))
    elif blend == "transparent":
        material.set_editor_property("blend_mode", unreal.BlendMode.BLEND_TRANSLUCENT)
        material.set_editor_property("translucency_lighting_mode", unreal.TranslucencyLightingMode.TLM_SURFACE)

    tint = item["tint"]
    plain = all(abs(v - 1.0) < 0.001 for v in tint[:3])
    base = sample(item["base"], unreal.MaterialSamplerType.SAMPLERTYPE_COLOR) if item["base"] else None
    if base is None:
        plug(color(tint), "", P.MP_BASE_COLOR)
    elif plain:
        plug(base, "RGB", P.MP_BASE_COLOR)
    else:
        plug(times(base, "RGB", color(tint)), "", P.MP_BASE_COLOR)

    if blend != "opaque":
        where = P.MP_OPACITY_MASK if blend == "masque" else P.MP_OPACITY
        if base is None:
            plug(number(tint[3]), "", where)
        elif tint[3] >= 0.999:
            plug(base, "A", where)
        else:
            plug(times(base, "A", number(tint[3])), "", where)

    if item["normal"]:
        plug(sample(item["normal"], unreal.MaterialSamplerType.SAMPLERTYPE_NORMAL), "RGB", P.MP_NORMAL)
    if item["surface"]:
        surface = sample(item["surface"], unreal.MaterialSamplerType.SAMPLERTYPE_MASKS)
        plug(times(surface, "R", number(item["metallic"])), "", P.MP_METALLIC)
        plug(times(surface, "G", number(item["roughness"])), "", P.MP_ROUGHNESS)
    else:
        plug(number(item["metallic"]), "", P.MP_METALLIC)
        plug(number(item["roughness"]), "", P.MP_ROUGHNESS)
    if max(item["glow"]) > 0:
        if item["light"]:
            plug(times(sample(item["light"], unreal.MaterialSamplerType.SAMPLERTYPE_COLOR), "RGB", color(item["glow"])), "", P.MP_EMISSIVE_COLOR)
        else:
            plug(color(item["glow"]), "", P.MP_EMISSIVE_COLOR)
    MATERIALS.recompile_material(material)
    ASSETS.save_loaded_asset(material, False)
    return material


def import_mesh(item, dest, own_materials):
    """own_materials faux : Unreal fait lui-meme des materiaux simples, a partir du FBX."""
    ui = unreal.FbxImportUI()
    ui.set_editor_property("automated_import_should_detect_type", False)
    ui.set_editor_property("mesh_type_to_import", unreal.FBXImportType.FBXIT_STATIC_MESH)
    ui.set_editor_property("import_mesh", True)
    ui.set_editor_property("import_as_skeletal", False)
    ui.set_editor_property("import_animations", False)
    ui.set_editor_property("import_materials", not own_materials)
    ui.set_editor_property("import_textures", not own_materials)
    data = ui.get_editor_property("static_mesh_import_data")
    data.set_editor_property("combine_meshes", True)
    data.set_editor_property("transform_vertex_to_absolute", True)
    data.set_editor_property("auto_generate_collision", False)
    data.set_editor_property("generate_lightmap_u_vs", False)
    data.set_editor_property("normal_import_method", unreal.FBXNormalImportMethod.FBXNIM_IMPORT_NORMALS)
    return load(run_task(item["fbx"], dest, item["name"], ui), unreal.StaticMesh)


def dress(mesh, item, dest, textures):
    for index, slot in enumerate(item["materials"]):
        found = mesh.get_material_index(slot["slot"])
        mesh.set_material(found if found >= 0 else index, make_material(slot, dest, textures))


def walkable(mesh):
    """En jeu, on marche sur le modele lui-meme, triangle par triangle."""
    body = mesh.get_editor_property("body_setup")
    body.set_editor_property("collision_trace_flag", unreal.CollisionTraceFlag.CTF_USE_COMPLEX_AS_SIMPLE)
    ASSETS.save_loaded_asset(mesh, False)


def make_label(dest, chunk, meshes):
    factory = unreal.DataAssetFactory()
    factory.set_editor_property("data_asset_class", unreal.PrimaryAssetLabel)
    label = TOOLS.create_asset("HLMapChunk", dest, unreal.PrimaryAssetLabel, factory)
    rules = unreal.PrimaryAssetRules()
    rules.set_editor_property("priority", 100)
    rules.set_editor_property("chunk_id", chunk)
    rules.set_editor_property("apply_recursively", True)
    rules.set_editor_property("cook_rule", unreal.PrimaryAssetCookRule.ALWAYS_COOK)
    label.set_editor_property("rules", rules)
    label.set_editor_property("label_assets_in_my_directory", True)
    label.set_editor_property("explicit_assets", meshes)
    ASSETS.save_loaded_asset(label, False)


def main():
    with open(os.environ["ATELIER_TRAVAIL"], encoding="utf-8") as f:
        job = json.load(f)
    result = {"faits": [], "notes": [], "erreur": None}
    try:
        meshes, dest = [], job["content_path"]
        for item in job["meshes"]:
            mesh = import_mesh(item, dest, True)
            try:
                textures = {t["name"]: import_texture(t, dest) for t in item["textures"]}
                dress(mesh, item, dest, textures)
            except Exception:
                # Mieux vaut des materiaux simples qu'un modele perdu.
                result["notes"].append(item["name"] + " : " + traceback.format_exc())
                unreal.log_warning(traceback.format_exc())
                mesh = import_mesh(item, dest, False)
            walkable(mesh)
            meshes.append(mesh)
            result["faits"].append(item["name"])
        make_label(dest, job["chunk"], meshes)
    except Exception:
        result["erreur"] = traceback.format_exc()
        unreal.log_error(result["erreur"])
    with open(job["result"], "w", encoding="utf-8") as f:
        json.dump(result, f)


main()
