"""Execute dans UE 4.27 : importe les FBX et range le tout dans un chunk a part."""
import json
import os
import traceback

import unreal


def import_mesh(item, dest):
    ui = unreal.FbxImportUI()
    ui.set_editor_property("automated_import_should_detect_type", False)
    ui.set_editor_property("mesh_type_to_import", unreal.FBXImportType.FBXIT_STATIC_MESH)
    ui.set_editor_property("import_mesh", True)
    ui.set_editor_property("import_as_skeletal", False)
    ui.set_editor_property("import_animations", False)
    ui.set_editor_property("import_materials", True)
    ui.set_editor_property("import_textures", True)
    data = ui.get_editor_property("static_mesh_import_data")
    data.set_editor_property("combine_meshes", True)
    data.set_editor_property("transform_vertex_to_absolute", True)
    data.set_editor_property("auto_generate_collision", item["collision"] == "box")

    task = unreal.AssetImportTask()
    task.set_editor_property("filename", item["fbx"])
    task.set_editor_property("destination_path", dest)
    task.set_editor_property("destination_name", item["name"])
    task.set_editor_property("automated", True)
    task.set_editor_property("replace_existing", True)
    task.set_editor_property("save", True)
    task.set_editor_property("options", ui)
    unreal.AssetToolsHelpers.get_asset_tools().import_asset_tasks([task])

    path = "{0}/{1}".format(dest, item["name"])
    mesh = unreal.EditorAssetLibrary.load_asset(path)
    if not isinstance(mesh, unreal.StaticMesh):
        raise RuntimeError("import sans resultat : " + path)
    if item["collision"] == "complex":
        body = mesh.get_editor_property("body_setup")
        body.set_editor_property("collision_trace_flag", unreal.CollisionTraceFlag.CTF_USE_COMPLEX_AS_SIMPLE)
        unreal.EditorAssetLibrary.save_loaded_asset(mesh, False)
    return mesh


def make_label(dest, chunk, meshes):
    factory = unreal.DataAssetFactory()
    factory.set_editor_property("data_asset_class", unreal.PrimaryAssetLabel)
    label = unreal.AssetToolsHelpers.get_asset_tools().create_asset(
        "HLMapChunk", dest, unreal.PrimaryAssetLabel, factory)
    rules = unreal.PrimaryAssetRules()
    rules.set_editor_property("priority", 100)
    rules.set_editor_property("chunk_id", chunk)
    rules.set_editor_property("apply_recursively", True)
    rules.set_editor_property("cook_rule", unreal.PrimaryAssetCookRule.ALWAYS_COOK)
    label.set_editor_property("rules", rules)
    label.set_editor_property("label_assets_in_my_directory", True)
    label.set_editor_property("explicit_assets", meshes)
    unreal.EditorAssetLibrary.save_loaded_asset(label, False)


def main():
    with open(os.environ["HLMAP_JOB"], encoding="utf-8") as f:
        job = json.load(f)
    result = {"imported": [], "error": None}
    try:
        meshes = []
        for item in job["meshes"]:
            meshes.append(import_mesh(item, job["content_path"]))
            result["imported"].append(item["name"])
        make_label(job["content_path"], job["chunk"], meshes)
    except Exception:
        result["error"] = traceback.format_exc()
        unreal.log_error(result["error"])
    with open(job["result"], "w", encoding="utf-8") as f:
        json.dump(result, f)


main()
