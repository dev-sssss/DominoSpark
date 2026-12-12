// Import rules for the Juicy kit models in Assets/Resources/Kit (made in Blender, see
// _design_spec/kit). Meshes stay readable so KitLibrary can bake them at runtime, the
// axis conversion is baked into the vertices, and no animation or camera is imported.
using UnityEditor;

public sealed class KitModelImport : AssetPostprocessor
{
    private void OnPreprocessModel()
    {
        if (!assetPath.Replace('\\', '/').Contains("/Resources/Kit/")) return;
        var mi = (ModelImporter)assetImporter;
        mi.isReadable = true;
        mi.bakeAxisConversion = true;
        mi.importAnimation = false;
        mi.importCameras = false;
        mi.importLights = false;
        mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        mi.importNormals = ModelImporterNormals.Import;
    }
}
