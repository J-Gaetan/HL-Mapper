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
    """Un materiau d'attente : il tient les images ensemble. L'Atelier le remplace ensuite par un materiau du jeu."""
    material = TOOLS.create_asset(item["name"], dest, unreal.Material, unreal.MaterialFactoryNew())
    if material is None:
        raise RuntimeError("materiau refuse : " + item["name"])

    def plug(name, sampler, pin, where, row):
        if not name:
            return
        made = MATERIALS.create_material_expression(material, unreal.MaterialExpressionTextureSample, -500, 260 * row)
        made.set_editor_property("texture", textures[name])
        made.set_editor_property("sampler_type", sampler)
        if not MATERIALS.connect_material_property(made, pin, where):
            raise RuntimeError("branchement refuse sur " + item["name"])

    sampler = unreal.MaterialSamplerType
    plug(item["base"], sampler.SAMPLERTYPE_COLOR, "RGB", P.MP_BASE_COLOR, 0)
    plug(item["normal"], sampler.SAMPLERTYPE_NORMAL, "RGB", P.MP_NORMAL, 1)
    plug(item["surface"], sampler.SAMPLERTYPE_MASKS, "G", P.MP_ROUGHNESS, 2)
    plug(item["light"], sampler.SAMPLERTYPE_COLOR, "RGB", P.MP_EMISSIVE_COLOR, 3)
    MATERIALS.recompile_material(material)
    ASSETS.save_loaded_asset(material, False)
    return material


def import_mesh(item, dest):
    ui = unreal.FbxImportUI()
    ui.set_editor_property("automated_import_should_detect_type", False)
    ui.set_editor_property("mesh_type_to_import", unreal.FBXImportType.FBXIT_STATIC_MESH)
    ui.set_editor_property("import_mesh", True)
    ui.set_editor_property("import_as_skeletal", False)
    ui.set_editor_property("import_animations", False)
    ui.set_editor_property("import_materials", False)
    ui.set_editor_property("import_textures", False)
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
            mesh = import_mesh(item, dest)
            textures = {t["name"]: import_texture(t, dest) for t in item["textures"]}
            dress(mesh, item, dest, textures)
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
